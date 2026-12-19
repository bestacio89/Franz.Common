using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using FluentAssertions;
using Franz.Common.DynamoDB.Batch;
using Franz.Common.DynamoDB.Documents;
using Franz.Common.DynamoDB.Keys;
using Franz.Common.DynamoDB.Repositories;
using Franz.Common.DynamoDB.Tenancy;
using Franz.Common.DynamoDB.Transactions;
using Franz.Common.MultiTenancy;
using Franz.Common.MultiTenancy.Models;
using NSubstitute;

namespace Franz.Common.DynamoDB.Tests.Transactions;

public sealed class DynamoDbTransactionAndBatchContractTests
{
    private const string TableName = "Ddb05Documents";

    [Fact]
    public async Task TransactWriteAsync_UsesVersionConditionsAndPreservesClientRequestToken()
    {
        var tenantId = Guid.NewGuid();
        var (repository, client, _) = CreateRepository(tenantId);
        var request = new DynamoDbTransactionRequest<TestDocument>(
        [
            DynamoDbTransactionOperation<TestDocument>.Create("orders", DynamoDbKeyValue.FromString("ORDER#1"), new TestDocument("created")),
            DynamoDbTransactionOperation<TestDocument>.Replace("orders", DynamoDbKeyValue.FromString("ORDER#2"), 4, new TestDocument("replaced")),
            DynamoDbTransactionOperation<TestDocument>.Delete("orders", DynamoDbKeyValue.FromString("ORDER#3"), 7),
            DynamoDbTransactionOperation<TestDocument>.ConditionCheck(
                "orders", DynamoDbKeyValue.FromString("ORDER#4"), "#status = :expected",
                new Dictionary<string, string> { ["#status"] = "status" },
                new Dictionary<string, AttributeValue> { [":expected"] = new() { S = "Ready" } })
        ], "ddb05-idempotency-token");

        await repository.TransactWriteAsync(request);

        await client.Received(1).TransactWriteItemsAsync(
            Arg.Is<TransactWriteItemsRequest>(awsRequest =>
                awsRequest.ClientRequestToken == "ddb05-idempotency-token"
                && awsRequest.TransactItems.Count == 4
                && awsRequest.TransactItems[0].Put != null
                && awsRequest.TransactItems[0].Put.ConditionExpression == "attribute_not_exists(#__franz_pk)"
                && awsRequest.TransactItems[1].Put != null
                && awsRequest.TransactItems[1].Put.ConditionExpression == "#__franz_version = :__franz_expected_version"
                && awsRequest.TransactItems[2].Delete != null
                && awsRequest.TransactItems[2].Delete.ConditionExpression == "#__franz_version = :__franz_expected_version"
                && awsRequest.TransactItems[3].ConditionCheck != null
                && awsRequest.TransactItems[3].ConditionCheck.ConditionExpression == "#status = :expected"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TransactWriteAsync_RejectsDuplicatePhysicalTargetsBeforeCallingAws()
    {
        var (repository, client, _) = CreateRepository(Guid.NewGuid());
        var request = new DynamoDbTransactionRequest<TestDocument>(
        [
            DynamoDbTransactionOperation<TestDocument>.Create("orders", DynamoDbKeyValue.FromString("ORDER#same"), new TestDocument("first")),
            DynamoDbTransactionOperation<TestDocument>.Delete("orders", DynamoDbKeyValue.FromString("ORDER#same"), 1)
        ]);

        Func<Task> execute = () => repository.TransactWriteAsync(request);

        await execute.Should().ThrowAsync<ArgumentException>().WithMessage("*same item*");
        await client.DidNotReceive().TransactWriteItemsAsync(
            Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void TransactionRequest_EnforcesTheServiceOperationAndClientTokenLimits()
    {
        var operations = Enumerable.Range(0, 101)
            .Select(index => DynamoDbTransactionOperation<TestDocument>.Delete(
                "orders", DynamoDbKeyValue.FromString($"ORDER#{index}"), 1));

        FluentActions.Invoking(() => new DynamoDbTransactionRequest<TestDocument>(operations))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("operations");

        FluentActions.Invoking(() => new DynamoDbTransactionRequest<TestDocument>(
            [DynamoDbTransactionOperation<TestDocument>.Delete(
                "orders", DynamoDbKeyValue.FromString("ORDER#1"), 1)],
            new string('x', 37)))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("clientRequestToken");
    }

    [Fact]
    public async Task BatchDeleteAsync_ReturnsOnlyUnprocessedOperationsAndReportsPartialSuccess()
    {
        var (repository, client, resolver) = CreateRepository(Guid.NewGuid());
        var first = new DynamoDbBatchDeleteOperation("orders", DynamoDbKeyValue.FromString("ORDER#1"));
        var second = new DynamoDbBatchDeleteOperation("orders", DynamoDbKeyValue.FromString("ORDER#2"));
        var secondKey = resolver.Resolve("orders", second.SortKey);
        client.BatchWriteItemAsync(Arg.Any<BatchWriteItemRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new BatchWriteItemResponse
            {
                UnprocessedItems = new Dictionary<string, List<WriteRequest>>(StringComparer.Ordinal)
                {
                    [TableName] =
                    [
                        new WriteRequest
                        {
                            DeleteRequest = new DeleteRequest
                            {
                                Key = new Dictionary<string, AttributeValue>(StringComparer.Ordinal)
                                {
                                    ["pk"] = new() { S = secondKey.PartitionKey },
                                    ["sk"] = new() { S = second.SortKey!.StringValue }
                                }
                            }
                        }
                    ]
                }
            }));

        var result = await repository.BatchDeleteAsync(new DynamoDbBatchDeleteRequest([first, second]));

        result.RequestedCount.Should().Be(2);
        result.ProcessedCount.Should().Be(1);
        result.IsComplete.Should().BeFalse();
        result.UnprocessedOperations.Should().ContainSingle().Which.Should().BeSameAs(second);
        await client.Received(1).BatchWriteItemAsync(
            Arg.Is<BatchWriteItemRequest>(awsRequest =>
                awsRequest.RequestItems[TableName].Count == 2
                && awsRequest.RequestItems[TableName].All(write => write.DeleteRequest != null)
                && awsRequest.RequestItems[TableName].All(write => write.PutRequest == null)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BatchDeleteAsync_RejectsDuplicateTargetsBeforeCallingAws()
    {
        var (repository, client, _) = CreateRepository(Guid.NewGuid());
        var key = DynamoDbKeyValue.FromString("ORDER#duplicate");
        var request = new DynamoDbBatchDeleteRequest(
        [
            new DynamoDbBatchDeleteOperation("orders", key),
            new DynamoDbBatchDeleteOperation("orders", key)
        ]);

        Func<Task> execute = () => repository.BatchDeleteAsync(request);

        await execute.Should().ThrowAsync<ArgumentException>().WithMessage("*duplicate*");
        await client.DidNotReceive().BatchWriteItemAsync(
            Arg.Any<BatchWriteItemRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BatchDeleteAsync_PropagatesCancellationTokenToAws()
    {
        var (repository, client, _) = CreateRepository(Guid.NewGuid());
        using var cancellation = new CancellationTokenSource();
        client.BatchWriteItemAsync(Arg.Any<BatchWriteItemRequest>(), cancellation.Token)
            .Returns(Task.FromResult(new BatchWriteItemResponse
            {
                UnprocessedItems = new Dictionary<string, List<WriteRequest>>(StringComparer.Ordinal)
            }));

        await repository.BatchDeleteAsync(new DynamoDbBatchDeleteRequest(
        [
            new DynamoDbBatchDeleteOperation("orders", DynamoDbKeyValue.FromString("ORDER#cancel"))
        ]), cancellation.Token);

        await client.Received(1).BatchWriteItemAsync(Arg.Any<BatchWriteItemRequest>(), cancellation.Token);
    }

    [Fact]
    public void BatchDeleteRequest_EnforcesTheServiceOperationLimit()
    {
        var operations = Enumerable.Range(0, 26)
            .Select(index => new DynamoDbBatchDeleteOperation(
                "orders", DynamoDbKeyValue.FromString($"ORDER#{index}")));

        FluentActions.Invoking(() => new DynamoDbBatchDeleteRequest(operations))
            .Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("operations");
    }

    [Fact]
    public async Task TransactWriteAsync_PropagatesCancellationTokenToAws()
    {
        var (repository, client, _) = CreateRepository(Guid.NewGuid());
        using var cancellation = new CancellationTokenSource();
        client.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), cancellation.Token)
            .Returns(Task.FromResult(new TransactWriteItemsResponse()));

        await repository.TransactWriteAsync(new DynamoDbTransactionRequest<TestDocument>(
        [
            DynamoDbTransactionOperation<TestDocument>.Delete(
                "orders", DynamoDbKeyValue.FromString("ORDER#transaction-cancel"), 1)
        ]), cancellation.Token);

        await client.Received(1).TransactWriteItemsAsync(
            Arg.Any<TransactWriteItemsRequest>(), cancellation.Token);
    }

    [Fact]
    public async Task TransactWriteAsync_PreservesNativeTransactionCancellationException()
    {
        var (repository, client, _) = CreateRepository(Guid.NewGuid());
        var serviceException = new TransactionCanceledException("native transaction cancellation");
        client.TransactWriteItemsAsync(
            Arg.Any<TransactWriteItemsRequest>(),
            Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<TransactWriteItemsResponse>(serviceException));

        Func<Task> execute = () => repository.TransactWriteAsync(new DynamoDbTransactionRequest<TestDocument>(
        [
            DynamoDbTransactionOperation<TestDocument>.Delete(
                "orders", DynamoDbKeyValue.FromString("ORDER#transaction-failure"), 1)
        ]));

        var thrown = await execute.Should().ThrowAsync<TransactionCanceledException>();
        thrown.Which.Should().BeSameAs(serviceException);
    }

    private static (DynamoDbDocumentRepository<TestDocument> Repository, IAmazonDynamoDB Client, DynamoDbTenantKeyResolver Resolver)
        CreateRepository(Guid tenantId)
    {
        var tenant = new TenantInfo(tenantId, "tenant");
        var accessor = new ScopedTenantExecutionContextAccessor();
        accessor.Initialize(new TenantExecutionContext(
            tenant, null, TenantResolutionSource.Header, DateTimeOffset.UtcNow));
        var resolver = new DynamoDbTenantKeyResolver(accessor);
        var client = Substitute.For<IAmazonDynamoDB>();
        var repository = new DynamoDbDocumentRepository<TestDocument>(
            client, resolver, new DynamoDbTableDefinition(TableName, "pk", "sk"), new TestDocumentSerializer());
        return (repository, client, resolver);
    }

    private sealed record TestDocument(string Name);

    private sealed class TestDocumentSerializer : IDynamoDbDocumentSerializer<TestDocument>
    {
        public Dictionary<string, AttributeValue> Serialize(TestDocument value)
            => new(StringComparer.Ordinal) { ["name"] = new AttributeValue { S = value.Name } };

        public TestDocument Deserialize(IReadOnlyDictionary<string, AttributeValue> attributes)
            => new(attributes["name"].S);
    }
}
