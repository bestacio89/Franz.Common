using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Extensions.NETCore.Setup;
using Amazon.Runtime;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using FluentAssertions;
using Franz.Common.DynamoDB.Batch;
using Franz.Common.DynamoDB.Documents;
using Franz.Common.DynamoDB.Exceptions;
using Franz.Common.DynamoDB.Extensions;
using Franz.Common.DynamoDB.Keys;
using Franz.Common.DynamoDB.Repositories;
using Franz.Common.DynamoDB.Queries;
using Franz.Common.DynamoDB.Tenancy;
using Franz.Common.DynamoDB.Transactions;
using Franz.Common.MultiTenancy;
using Franz.Common.MultiTenancy.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Franz.Common.DynamoDB.Tests.Documents;

public sealed class DynamoDbDocumentRepositoryIntegrationTests : IAsyncLifetime
{
    private const string TableName = "Ddb03Documents";
    private const string ExtendDbImage =
        "docker.io/extenddb/extenddb-dev@sha256:bc698ac0eaa45b70d36620e60834c599b0eb2f0331da19cf5623d3e9a95603fd";

    private readonly IContainer _container = new ContainerBuilder(ExtendDbImage)
        .WithPortBinding(18080, true)
        .WithEnvironment("EXTENDDB__STORAGE__SQLITE__PATH", "/tmp/extenddb-dynamodb-tests.sqlite")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilContainerIsHealthy())
        .Build();

    private ServiceProvider _serviceProvider = null!;
    private IAmazonDynamoDB _client = null!;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        var endpoint = $"http://{_container.Hostname}:{_container.GetMappedPublicPort(18080)}";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AWS:Region"] = "us-east-1",
                ["AWS:ServiceURL"] = endpoint
            })
            .Build();

        var awsOptions = configuration.GetAWSOptions();
        awsOptions.Credentials = new BasicAWSCredentials(
            "AKIAIOSFODNN7EXAMPLE",
            "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY");

        var services = new ServiceCollection();
        services.AddFranzDynamoDb(configuration);
        services.RemoveAll<AWSOptions>();
        services.AddDefaultAWSOptions(awsOptions);

        _serviceProvider = services.BuildServiceProvider();
        _client = _serviceProvider.GetRequiredService<IAmazonDynamoDB>();

        await _client.CreateTableAsync(new CreateTableRequest
        {
            TableName = TableName,
            AttributeDefinitions =
            [
                new AttributeDefinition { AttributeName = "pk", AttributeType = ScalarAttributeType.S },
                new AttributeDefinition { AttributeName = "sk", AttributeType = ScalarAttributeType.S }
            ],
            KeySchema =
            [
                new KeySchemaElement { AttributeName = "pk", KeyType = KeyType.HASH },
                new KeySchemaElement { AttributeName = "sk", KeyType = KeyType.RANGE }
            ],
            ProvisionedThroughput = new ProvisionedThroughput
            {
                ReadCapacityUnits = 1,
                WriteCapacityUnits = 1
            }
        });

        await WaitForTableActiveAsync();
    }

    private async Task WaitForTableActiveAsync()
    {
        const int maxAttempts = 40;
        var request = new DescribeTableRequest { TableName = TableName };

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            try
            {
                var response = await _client.DescribeTableAsync(request);
                var status = response.Table.TableStatus?.ToString();

                if (string.Equals(status, "ACTIVE", StringComparison.Ordinal))
                    return;

                if (string.Equals(status, "DELETING", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"DynamoDB test table '{TableName}' entered the DELETING state during fixture initialization.");
                }
            }
            catch (ResourceNotFoundException) when (attempt < maxAttempts - 1)
            {
                // Table metadata may not be visible immediately after CreateTableAsync.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        throw new TimeoutException(
            $"DynamoDB test table '{TableName}' did not become ACTIVE within {maxAttempts * 250} ms.");
    }

    public async Task DisposeAsync()
    {
        if (_serviceProvider is not null)
            await _serviceProvider.DisposeAsync();

        await _container.DisposeAsync();
    }

    [Fact]
    public async Task GeneratedCompositeSerializer_PersistsNestedDocumentsPolymorphismAndNativeSets()
    {
        var tenantId = Guid.NewGuid();
        var repository = new DynamoDbDocumentRepository<GeneratedCompositeIntegrationDocument>(
            _client,
            new DynamoDbTenantKeyResolver(CreateAccessor(tenantId)),
            new DynamoDbTableDefinition(TableName, "pk", "sk"),
            new GeneratedCompositeIntegrationDocumentDynamoDbDocumentSerializer());
        var document = new GeneratedCompositeIntegrationDocument("COMPOSITE-01")
        {
            Order = new GeneratedNestedOrderDocument("ORD-01")
            {
                ShippingAddress = new GeneratedAddressDocument("Toulouse") { PostalCode = "31000" },
                Items = [new GeneratedLineItemDocument("SKU-1", 3)],
                Locations = new Dictionary<string, GeneratedAddressDocument>(StringComparer.Ordinal)
                {
                    ["warehouse"] = new GeneratedAddressDocument("Lyon")
                }
            },
            Payment = new GeneratedBankTransfer("FR761234"),
            Labels = new HashSet<string>(StringComparer.Ordinal) { "priority", "medical" }
        };

        var created = await repository.CreateAsync(
            "generated-composite", DynamoDbKeyValue.FromString("COMPOSITE#01"), document);
        var loaded = await repository.GetAsync(
            "generated-composite", DynamoDbKeyValue.FromString("COMPOSITE#01"), consistentRead: true);

        created.Version.Should().Be(1);
        loaded.Should().NotBeNull();
        loaded!.Value.DocumentId.Should().Be("COMPOSITE-01");
        loaded.Value.Order.ShippingAddress!.City.Should().Be("Toulouse");
        loaded.Value.Order.Items.Should().ContainSingle().Which.Sku.Should().Be("SKU-1");
        loaded.Value.Order.Locations["warehouse"].City.Should().Be("Lyon");
        loaded.Value.Payment.Should().BeOfType<GeneratedBankTransfer>()
            .Which.Iban.Should().Be("FR761234");
        loaded.Value.Labels.Should().BeEquivalentTo("priority", "medical");
    }

    [Fact]
    public async Task CreateAndGetAsync_PersistsDocumentAndInitialVersion()
    {
        var repository = CreateRepository(Guid.NewGuid());
        var sortKey = DynamoDbKeyValue.FromString("ORDER#2026-0001");

        var created = await repository.CreateAsync(
            "orders", sortKey, new TestDocument("diagnostic equipment"));
        var loaded = await repository.GetAsync("orders", sortKey, consistentRead: true);

        created.Version.Should().Be(1);
        loaded.Should().NotBeNull();
        loaded!.Version.Should().Be(1);
        loaded.Value.Name.Should().Be("diagnostic equipment");
        loaded.Key.PartitionKey.Should().Be(created.Key.PartitionKey);
    }

    [Fact]
    public async Task CreateAsync_DoesNotOverwriteAnExistingDocument()
    {
        var repository = CreateRepository(Guid.NewGuid());
        var sortKey = DynamoDbKeyValue.FromString("ORDER#duplicate");
        await repository.CreateAsync("orders", sortKey, new TestDocument("original"));

        Func<Task> createDuplicate = () => repository.CreateAsync(
            "orders", sortKey, new TestDocument("replacement"));

        await createDuplicate.Should().ThrowAsync<DynamoDbDocumentAlreadyExistsException>();
        var loaded = await repository.GetAsync("orders", sortKey);
        loaded!.Value.Name.Should().Be("original");
        loaded.Version.Should().Be(1);
    }

    [Fact]
    public async Task ReplaceAsync_UsesExpectedVersionAndRejectsAStaleWriter()
    {
        var repository = CreateRepository(Guid.NewGuid());
        var sortKey = DynamoDbKeyValue.FromString("ORDER#concurrency");
        await repository.CreateAsync("orders", sortKey, new TestDocument("initial"));

        var updated = await repository.ReplaceAsync(
            "orders", sortKey, expectedVersion: 1, new TestDocument("updated"));
        Func<Task> staleWrite = () => repository.ReplaceAsync(
            "orders", sortKey, expectedVersion: 1, new TestDocument("stale"));

        updated.Version.Should().Be(2);
        await staleWrite.Should().ThrowAsync<DynamoDbConcurrencyException>();
        var loaded = await repository.GetAsync("orders", sortKey, consistentRead: true);
        loaded!.Version.Should().Be(2);
        loaded.Value.Name.Should().Be("updated");
    }

    [Fact]
    public async Task DeleteAsync_RequiresTheCurrentVersionAndRemovesTheDocument()
    {
        var repository = CreateRepository(Guid.NewGuid());
        var sortKey = DynamoDbKeyValue.FromString("ORDER#delete");
        await repository.CreateAsync("orders", sortKey, new TestDocument("to-delete"));

        Func<Task> staleDelete = () => repository.DeleteAsync("orders", sortKey, expectedVersion: 2);
        await staleDelete.Should().ThrowAsync<DynamoDbConcurrencyException>();

        await repository.DeleteAsync("orders", sortKey, expectedVersion: 1);
        var loaded = await repository.GetAsync("orders", sortKey);
        loaded.Should().BeNull();
    }

    [Fact]
    public async Task GetAsync_CannotReadAnotherTenantsDocumentWithTheSameLogicalKey()
    {
        var firstTenant = CreateRepository(Guid.NewGuid());
        var secondTenant = CreateRepository(Guid.NewGuid());
        var sortKey = DynamoDbKeyValue.FromString("ORDER#same-id");
        await firstTenant.CreateAsync("orders", sortKey, new TestDocument("tenant one"));

        var result = await secondTenant.GetAsync("orders", sortKey);

        result.Should().BeNull();
    }

    [Fact]
    public async Task CreateAsync_RejectsSerializerAttemptsToWriteReservedAttributes()
    {
        var repository = CreateRepository(Guid.NewGuid(), new ReservedAttributeSerializer());

        Func<Task> create = () => repository.CreateAsync(
            "orders", DynamoDbKeyValue.FromString("ORDER#reserved"), new TestDocument("invalid"));

        await create.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*provider-reserved*");
    }

    [Fact]
    public async Task Repository_RejectsSortKeyShapeThatDoesNotMatchTheTableDefinition()
    {
        var repository = new DynamoDbDocumentRepository<TestDocument>(
            _client,
            new DynamoDbTenantKeyResolver(CreateAccessor(Guid.NewGuid())),
            new DynamoDbTableDefinition(TableName, "pk"),
            new TestDocumentSerializer());

        Func<Task> create = () => repository.CreateAsync(
            "orders", DynamoDbKeyValue.FromString("ORDER#invalid"), new TestDocument("invalid"));

        await create.Should().ThrowAsync<ArgumentException>()
            .WithParameterName("sortKey");
    }

    [Fact]
    public async Task QueryAsync_ReturnsOrderedPagesAndContinuesFromLastEvaluatedKey()
    {
        var repository = CreateQueryRepository(Guid.NewGuid());
        foreach (var suffix in new[] { "003", "001", "005", "002", "004" })
        {
            await repository.CreateAsync("orders", DynamoDbKeyValue.FromString($"ORDER#{suffix}"), new TestDocument(suffix));
        }

        var query = new DynamoDbQueryRequest(
            "orders",
            DynamoDbSortKeyCondition.BeginsWith("ORDER#"),
            pageSize: 2);

        var first = await repository.QueryAsync(query);
        var second = await repository.QueryAsync(new DynamoDbQueryRequest(
            "orders",
            DynamoDbSortKeyCondition.BeginsWith("ORDER#"),
            pageSize: 2,
            continuationToken: first.ContinuationToken));
        var third = await repository.QueryAsync(new DynamoDbQueryRequest(
            "orders",
            DynamoDbSortKeyCondition.BeginsWith("ORDER#"),
            pageSize: 2,
            continuationToken: second.ContinuationToken));

        first.Items.Select(item => item.Value.Name).Should().Equal("001", "002");
        second.Items.Select(item => item.Value.Name).Should().Equal("003", "004");
        third.Items.Select(item => item.Value.Name).Should().Equal("005");
        first.ContinuationToken.Should().NotBeNullOrWhiteSpace();
        second.ContinuationToken.Should().NotBeNullOrWhiteSpace();
        third.ContinuationToken.Should().BeNull();
    }

    [Fact]
    public async Task QueryAsync_PreservesContinuationWhenFilterProducesAnEmptyPage()
    {
        var repository = CreateQueryRepository(Guid.NewGuid());
        await repository.CreateAsync("orders", DynamoDbKeyValue.FromString("ORDER#001"), new TestDocument("other"));
        await repository.CreateAsync("orders", DynamoDbKeyValue.FromString("ORDER#002"), new TestDocument("other"));
        await repository.CreateAsync("orders", DynamoDbKeyValue.FromString("ORDER#003"), new TestDocument("target"));

        var first = await repository.QueryAsync(new DynamoDbQueryRequest(
            "orders",
            DynamoDbSortKeyCondition.BeginsWith("ORDER#"),
            pageSize: 2,
            filterExpression: "#name = :name",
            expressionAttributeNames: new Dictionary<string, string> { ["#name"] = "name" },
            expressionAttributeValues: new Dictionary<string, AttributeValue> { [":name"] = new() { S = "target" } }));

        first.Items.Should().BeEmpty();
        first.ContinuationToken.Should().NotBeNullOrWhiteSpace();

        var second = await repository.QueryAsync(new DynamoDbQueryRequest(
            "orders",
            DynamoDbSortKeyCondition.BeginsWith("ORDER#"),
            pageSize: 2,
            filterExpression: "#name = :name",
            expressionAttributeNames: new Dictionary<string, string> { ["#name"] = "name" },
            expressionAttributeValues: new Dictionary<string, AttributeValue> { [":name"] = new() { S = "target" } },
            continuationToken: first.ContinuationToken));

        second.Items.Select(item => item.Value.Name).Should().Equal("target");
        second.ContinuationToken.Should().BeNull();
    }

    [Fact]
    public async Task QueryAsync_RejectsTamperedContinuationToken()
    {
        var repository = CreateQueryRepository(Guid.NewGuid());
        await repository.CreateAsync("orders", DynamoDbKeyValue.FromString("ORDER#001"), new TestDocument("one"));
        await repository.CreateAsync("orders", DynamoDbKeyValue.FromString("ORDER#002"), new TestDocument("two"));

        var first = await repository.QueryAsync(new DynamoDbQueryRequest("orders", pageSize: 1));
        var token = first.ContinuationToken!;
        var signatureSeparator = token.IndexOf('.', StringComparison.Ordinal);
        var signatureStart = signatureSeparator + 1;
        var tampered = token[..signatureStart]
            + (token[signatureStart] == 'A' ? "B" : "A")
            + token[(signatureStart + 1)..];

        Func<Task> query = () => repository.QueryAsync(new DynamoDbQueryRequest(
            "orders", pageSize: 1, continuationToken: tampered));

        await query.Should().ThrowAsync<ArgumentException>()
            .WithMessage("*token*");
    }

    [Fact]
    public async Task QueryAsync_RejectsContinuationTokenForDifferentQueryShape()
    {
        var repository = CreateQueryRepository(Guid.NewGuid());
        await repository.CreateAsync("orders", DynamoDbKeyValue.FromString("ORDER#001"), new TestDocument("one"));
        await repository.CreateAsync("orders", DynamoDbKeyValue.FromString("ORDER#002"), new TestDocument("two"));

        var first = await repository.QueryAsync(new DynamoDbQueryRequest("orders", pageSize: 1));
        Func<Task> changedQuery = () => repository.QueryAsync(new DynamoDbQueryRequest(
            "invoices", pageSize: 1, continuationToken: first.ContinuationToken));

        await changedQuery.Should().ThrowAsync<ArgumentException>()
            .WithMessage("*query shape*");
    }

    [Fact]
    public async Task QueryAsync_AcceptsHistoricalSigningKeyAfterHostKeyRotation()
    {
        var tenantId = Guid.NewGuid();
        var initialRepository = CreateQueryRepository(tenantId);
        await initialRepository.CreateAsync("orders", DynamoDbKeyValue.FromString("ORDER#001"), new TestDocument("one"));
        await initialRepository.CreateAsync("orders", DynamoDbKeyValue.FromString("ORDER#002"), new TestDocument("two"));

        var firstPage = await initialRepository.QueryAsync(new DynamoDbQueryRequest("orders", pageSize: 1));
        var rotatedKeyProvider = new TestContinuationTokenKeyProvider(
            "integration-key-v2",
            new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["integration-key-v1"] = TestContinuationTokenKeyProvider.VersionOneKey,
                ["integration-key-v2"] = Enumerable.Range(33, 32).Select(value => (byte)value).ToArray()
            });
        var rotatedRepository = new DynamoDbDocumentRepository<TestDocument>(
            _client,
            new DynamoDbTenantKeyResolver(CreateAccessor(tenantId)),
            new DynamoDbTableDefinition(TableName, "pk", "sk"),
            new TestDocumentSerializer(),
            rotatedKeyProvider);

        var secondPage = await rotatedRepository.QueryAsync(new DynamoDbQueryRequest(
            "orders", pageSize: 1, continuationToken: firstPage.ContinuationToken));

        secondPage.Items.Select(item => item.Value.Name).Should().Equal("two");
        secondPage.ContinuationToken.Should().BeNull();
    }

    [Fact]
    public async Task QueryAsync_IsolatesTenantPartitionAndSupportsSortKeyComparisons()
    {
        var tenantOne = CreateQueryRepository(Guid.NewGuid());
        var tenantTwo = CreateQueryRepository(Guid.NewGuid());
        foreach (var suffix in new[] { "001", "002", "003" })
            await tenantOne.CreateAsync("orders", DynamoDbKeyValue.FromString($"ORDER#{suffix}"), new TestDocument(suffix));
        await tenantTwo.CreateAsync("orders", DynamoDbKeyValue.FromString("ORDER#002"), new TestDocument("other-tenant"));

        var result = await tenantOne.QueryAsync(new DynamoDbQueryRequest(
            "orders",
            DynamoDbSortKeyCondition.GreaterThan(DynamoDbKeyValue.FromString("ORDER#001"))));

        result.Items.Select(item => item.Value.Name).Should().Equal("002", "003");
        result.Items.Should().OnlyContain(item => item.Key.PartitionKey.StartsWith("TENANT#", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TransactWriteAsync_CommitsCreateReplaceDeleteAndConditionCheckAtomically()
    {
        var repository = CreateRepository(Guid.NewGuid());
        var replaceKey = DynamoDbKeyValue.FromString("ORDER#transaction-replace");
        var deleteKey = DynamoDbKeyValue.FromString("ORDER#transaction-delete");
        var checkKey = DynamoDbKeyValue.FromString("ORDER#transaction-check");
        var createKey = DynamoDbKeyValue.FromString("ORDER#transaction-create");

        await repository.CreateAsync("orders", replaceKey, new TestDocument("before"));
        await repository.CreateAsync("orders", deleteKey, new TestDocument("delete-me"));
        await repository.CreateAsync("orders", checkKey, new TestDocument("must-exist"));

        await repository.TransactWriteAsync(new DynamoDbTransactionRequest<TestDocument>(
        [
            DynamoDbTransactionOperation<TestDocument>.Replace(
                "orders", replaceKey, 1, new TestDocument("after")),
            DynamoDbTransactionOperation<TestDocument>.Create(
                "orders", createKey, new TestDocument("created")),
            DynamoDbTransactionOperation<TestDocument>.Delete(
                "orders", deleteKey, 1),
            DynamoDbTransactionOperation<TestDocument>.ConditionCheck(
                "orders",
                checkKey,
                "attribute_exists(#name)",
                new Dictionary<string, string> { ["#name"] = "name" })
        ]));

        var replaced = await repository.GetAsync("orders", replaceKey, consistentRead: true);
        var created = await repository.GetAsync("orders", createKey, consistentRead: true);
        var deleted = await repository.GetAsync("orders", deleteKey, consistentRead: true);
        var checkedDocument = await repository.GetAsync("orders", checkKey, consistentRead: true);

        replaced!.Value.Name.Should().Be("after");
        replaced.Version.Should().Be(2);
        created!.Value.Name.Should().Be("created");
        created.Version.Should().Be(1);
        deleted.Should().BeNull();
        checkedDocument!.Value.Name.Should().Be("must-exist");
    }

    [Fact]
    public async Task TransactWriteAsync_RollsBackEveryActionWhenOneVersionConditionFails()
    {
        var repository = CreateRepository(Guid.NewGuid());
        var existingKey = DynamoDbKeyValue.FromString("ORDER#transaction-stale");
        var newKey = DynamoDbKeyValue.FromString("ORDER#transaction-rollback");
        await repository.CreateAsync("orders", existingKey, new TestDocument("original"));

        var request = new DynamoDbTransactionRequest<TestDocument>(
        [
            DynamoDbTransactionOperation<TestDocument>.Create(
                "orders", newKey, new TestDocument("must-rollback")),
            DynamoDbTransactionOperation<TestDocument>.Replace(
                "orders", existingKey, 9, new TestDocument("stale-replacement"))
        ]);

        Func<Task> execute = () => repository.TransactWriteAsync(request);

        await execute.Should().ThrowAsync<TransactionCanceledException>();
        (await repository.GetAsync("orders", newKey, consistentRead: true)).Should().BeNull();
        var existing = await repository.GetAsync("orders", existingKey, consistentRead: true);
        existing!.Value.Name.Should().Be("original");
        existing.Version.Should().Be(1);
    }

    [Fact]
    public async Task BatchDeleteAsync_DeletesRequestedItemsAndReportsCompleteExecution()
    {
        var repository = CreateRepository(Guid.NewGuid());
        var firstKey = DynamoDbKeyValue.FromString("ORDER#batch-delete-one");
        var secondKey = DynamoDbKeyValue.FromString("ORDER#batch-delete-two");
        await repository.CreateAsync("orders", firstKey, new TestDocument("first"));
        await repository.CreateAsync("orders", secondKey, new TestDocument("second"));

        var result = await repository.BatchDeleteAsync(new DynamoDbBatchDeleteRequest(
        [
            new DynamoDbBatchDeleteOperation("orders", firstKey)
        ]));

        result.RequestedCount.Should().Be(1);
        result.ProcessedCount.Should().Be(1);
        result.IsComplete.Should().BeTrue();
        result.UnprocessedOperations.Should().BeEmpty();
        (await repository.GetAsync("orders", firstKey, consistentRead: true)).Should().BeNull();
        (await repository.GetAsync("orders", secondKey, consistentRead: true)).Should().NotBeNull();
    }

    private DynamoDbDocumentRepository<TestDocument> CreateQueryRepository(Guid tenantId)
        => new(
            _client,
            new DynamoDbTenantKeyResolver(CreateAccessor(tenantId)),
            new DynamoDbTableDefinition(TableName, "pk", "sk"),
            new TestDocumentSerializer(),
            new TestContinuationTokenKeyProvider());

    private sealed class TestContinuationTokenKeyProvider : IDynamoDbContinuationTokenKeyProvider
    {
        public static readonly byte[] VersionOneKey = Enumerable.Range(1, 32).Select(value => (byte)value).ToArray();
        private readonly IReadOnlyDictionary<string, byte[]> _keys;

        public TestContinuationTokenKeyProvider()
            : this("integration-key-v1", new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["integration-key-v1"] = VersionOneKey
            })
        {
        }

        public TestContinuationTokenKeyProvider(
            string currentKeyId,
            IReadOnlyDictionary<string, byte[]> keys)
        {
            CurrentKeyId = currentKeyId;
            _keys = keys;
        }

        public string CurrentKeyId { get; }

        public ValueTask<ReadOnlyMemory<byte>> GetKeyAsync(
            string keyId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_keys.TryGetValue(keyId, out var key))
                throw new KeyNotFoundException($"Unknown test key '{keyId}'.");
            return ValueTask.FromResult<ReadOnlyMemory<byte>>(key);
        }
    }

    private DynamoDbDocumentRepository<TestDocument> CreateRepository(
        Guid tenantId,
        IDynamoDbDocumentSerializer<TestDocument>? serializer = null)
        => new(
            _client,
            new DynamoDbTenantKeyResolver(CreateAccessor(tenantId)),
            new DynamoDbTableDefinition(TableName, "pk", "sk"),
            serializer ?? new TestDocumentSerializer());

    private static ScopedTenantExecutionContextAccessor CreateAccessor(Guid tenantId)
    {
        var tenant = new TenantInfo(tenantId, "tenant");
        var accessor = new ScopedTenantExecutionContextAccessor();
        accessor.Initialize(new TenantExecutionContext(
            tenant, null, TenantResolutionSource.Header, DateTimeOffset.UtcNow));
        return accessor;
    }

    private sealed record TestDocument(string Name);

    private sealed class TestDocumentSerializer : IDynamoDbDocumentSerializer<TestDocument>
    {
        public Dictionary<string, AttributeValue> Serialize(TestDocument value)
            => new(StringComparer.Ordinal)
            {
                ["name"] = new AttributeValue { S = value.Name }
            };

        public TestDocument Deserialize(IReadOnlyDictionary<string, AttributeValue> attributes)
            => new(attributes["name"].S);
    }

    private sealed class ReservedAttributeSerializer : IDynamoDbDocumentSerializer<TestDocument>
    {
        public Dictionary<string, AttributeValue> Serialize(TestDocument value)
            => new(StringComparer.Ordinal)
            {
                ["pk"] = new AttributeValue { S = "caller-controlled" },
                ["name"] = new AttributeValue { S = value.Name }
            };

        public TestDocument Deserialize(IReadOnlyDictionary<string, AttributeValue> attributes)
            => new(attributes["name"].S);
    }
}
