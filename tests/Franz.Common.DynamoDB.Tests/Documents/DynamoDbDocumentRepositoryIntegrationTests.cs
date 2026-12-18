using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Extensions.NETCore.Setup;
using Amazon.Runtime;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using FluentAssertions;
using Franz.Common.DynamoDB.Documents;
using Franz.Common.DynamoDB.Exceptions;
using Franz.Common.DynamoDB.Extensions;
using Franz.Common.DynamoDB.Keys;
using Franz.Common.DynamoDB.Repositories;
using Franz.Common.DynamoDB.Tenancy;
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
