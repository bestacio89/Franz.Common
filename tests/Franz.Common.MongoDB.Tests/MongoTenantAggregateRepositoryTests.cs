using Franz.Common.Business.Domain;
using Franz.Common.Business.Events;
using Franz.Common.Mediator.Dispatchers;
using Franz.Common.Mediator.Messages;
using Franz.Common.MultiTenancy;
using Franz.Common.MultiTenancy.Models;
using Franz.Common.MongoDB.Events;
using Franz.Common.MongoDB.Exceptions;
using Franz.Common.MongoDB.Repositories.Implementations;
using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;
using Testcontainers.MongoDb;

namespace Franz.Common.MongoDB.Tests;

public sealed class MongoTenantAggregateRepositoryTests : IAsyncLifetime
{
    private readonly MongoDbContainer _container = new MongoDbBuilder("mongo:7.0")
        .WithReplicaSet("rs0")
        .Build();

    private IMongoDatabase _database = default!;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        var settings = MongoClientSettings.FromConnectionString(_container.GetConnectionString());
        settings.DirectConnection = true;
        var client = new MongoClient(settings);
        var adminDatabase = client.GetDatabase("admin");

        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var hello = await adminDatabase.RunCommandAsync<BsonDocument>(
                    new BsonDocument("hello", 1));

                if (hello.TryGetValue("isWritablePrimary", out var isPrimary)
                    && isPrimary.AsBoolean
                    && hello.TryGetValue("setName", out var setName)
                    && setName.AsString == "rs0")
                {
                    _database = client.GetDatabase($"franz_tenant_events_{Guid.NewGuid():N}");
                    return;
                }
            }
            catch (MongoException)
            {
                // The replica set is still electing its primary.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100));
        }

        throw new TimeoutException("MongoDB replica set did not elect a primary within 30 seconds.");
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    [Fact]
    public async Task EventStore_ReplaysAndDeletesOnlyEventsOwnedByTheExecutionTenant()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var aggregateId = Guid.NewGuid();
        var accessor = new TestTenantExecutionContextAccessor();
        var repository = CreateRepository(accessor);

        await repository.CreateTenantIndexesAsync();

        accessor.Initialize(CreateTenantContext(tenantA));
        var aggregateA = new TestAggregate(aggregateId);
        aggregateA.Rename("tenant-a");
        await repository.SaveAsync(aggregateA);

        accessor.Clear();
        accessor.Initialize(CreateTenantContext(tenantB));
        var aggregateB = new TestAggregate(aggregateId);
        aggregateB.Rename("tenant-b");
        await repository.SaveAsync(aggregateB);

        var loadedB = await repository.GetByIdAsync(aggregateId);
        loadedB!.Name.Should().Be("tenant-b");
        loadedB.Id.Should().Be(aggregateId);

        accessor.Clear();
        accessor.Initialize(CreateTenantContext(tenantA));
        var loadedA = await repository.GetByIdAsync(aggregateId);
        loadedA!.Name.Should().Be("tenant-a");
        loadedA.Id.Should().Be(aggregateId);

        await repository.DeleteAsync(aggregateId);
        await Assert.ThrowsAsync<NotFoundException>(() => repository.GetByIdAsync(aggregateId));

        accessor.Clear();
        accessor.Initialize(CreateTenantContext(tenantB));
        var stillPresent = await repository.GetByIdAsync(aggregateId);
        stillPresent!.Name.Should().Be("tenant-b");
    }

    [Fact]
    public async Task EventStore_RejectsConcurrentAppendFromStaleAggregateVersion()
    {
        var tenantId = Guid.NewGuid();
        var aggregateId = Guid.NewGuid();
        var accessor = new TestTenantExecutionContextAccessor();
        accessor.Initialize(CreateTenantContext(tenantId));

        var repository = CreateRepository(accessor);
        await repository.CreateTenantIndexesAsync();

        var firstWriter = new TestAggregate(aggregateId);
        firstWriter.Rename("first");

        var secondWriter = new TestAggregate(aggregateId);
        secondWriter.Rename("second");

        var outcomes = await Task.WhenAll(
            TrySaveAsync(repository, firstWriter),
            TrySaveAsync(repository, secondWriter));

        outcomes.Count(saved => saved).Should().Be(1);

        var persisted = await repository.GetByIdAsync(aggregateId);
        persisted.Should().NotBeNull();
        persisted!.Version.Should().Be(0);
    }

    [Fact]
    public async Task EventStore_RollsBackEntireBatchWhenOneEventViolatesUniqueIdentity()
    {
        var tenantId = Guid.NewGuid();
        var aggregateId = Guid.NewGuid();
        var accessor = new TestTenantExecutionContextAccessor();
        accessor.Initialize(CreateTenantContext(tenantId));

        var repository = CreateRepository(accessor);
        await repository.CreateTenantIndexesAsync();

        var aggregate = new TestAggregate(aggregateId);
        aggregate.RenameTwiceWithDuplicateEventId();

        await Assert.ThrowsAsync<MongoBulkWriteException<StoredEvent>>(
            () => repository.SaveAsync(aggregate));

        var persistedCount = await _database
            .GetCollection<StoredEvent>("Events")
            .CountDocumentsAsync(Builders<StoredEvent>.Filter.Empty);

        persistedCount.Should().Be(0);
        aggregate.GetUncommittedChanges().Should().HaveCount(2);
    }

    [Fact]
    public async Task EventStore_ReplaysByStreamVersionWhenTimestampsAreIdentical()
    {
        var tenantId = Guid.NewGuid();
        var aggregateId = Guid.NewGuid();
        var accessor = new TestTenantExecutionContextAccessor();
        accessor.Initialize(CreateTenantContext(tenantId));

        var repository = CreateRepository(accessor);
        await repository.CreateTenantIndexesAsync();

        var aggregate = new TestAggregate(aggregateId);
        var occurredOn = DateTimeOffset.UtcNow;
        aggregate.RenameAt("first", occurredOn);
        aggregate.RenameAt("second", occurredOn);

        await repository.SaveAsync(aggregate);

        var replayed = await repository.GetByIdAsync(aggregateId);
        replayed!.Name.Should().Be("second");
        replayed.Version.Should().Be(1);
    }

    [Fact]
    public async Task Migration_AssignsStableStreamVersionsAndIsIdempotent()
    {
        var tenantId = Guid.NewGuid();
        var aggregateId = Guid.NewGuid();
        var collection = _database.GetCollection<BsonDocument>("Events");
        var occurredOn = new BsonDateTime(DateTime.UtcNow);

        await collection.InsertManyAsync(
        [
            CreateLegacyEvent(Guid.NewGuid(), tenantId, aggregateId, occurredOn, "first"),
            CreateLegacyEvent(Guid.NewGuid(), tenantId, aggregateId, occurredOn, "second")
        ]);

        await MongoEventStoreMigration.MigrateLegacyEventsAsync(_database);
        await MongoEventStoreMigration.MigrateLegacyEventsAsync(_database);

        var migrated = await collection
            .Find(new BsonDocument("AggregateId", new BsonBinaryData(aggregateId, GuidRepresentation.Standard)))
            .Sort(new BsonDocument("StreamVersion", 1))
            .ToListAsync();

        migrated.Should().HaveCount(2);
        migrated[0]["StreamVersion"].AsInt64.Should().Be(0);
        migrated[1]["StreamVersion"].AsInt64.Should().Be(1);
    }

    [Fact]
    public async Task EventStore_FailsClosedWhenTenantExecutionContextIsMissing()
    {
        var repository = CreateRepository(new TestTenantExecutionContextAccessor());

        await Assert.ThrowsAsync<TenantIsolationException>(
            () => repository.GetByIdAsync(Guid.NewGuid()));
    }

    private MongoAggregateRepository<TestAggregate, TestDomainEvent> CreateRepository(
        TestTenantExecutionContextAccessor accessor)
        => new(_database, Substitute.For<IDispatcher>(), accessor);

    private static async Task<bool> TrySaveAsync(
        MongoAggregateRepository<TestAggregate, TestDomainEvent> repository,
        TestAggregate aggregate)
    {
        try
        {
            await repository.SaveAsync(aggregate);
            return true;
        }
        catch (MongoAggregateConcurrencyException)
        {
            return false;
        }
    }

    private static BsonDocument CreateLegacyEvent(
        Guid eventId,
        Guid tenantId,
        Guid aggregateId,
        BsonDateTime occurredOn,
        string name)
        => new()
        {
            ["_id"] = ObjectId.GenerateNewId(),
            ["EventId"] = new BsonBinaryData(eventId, GuidRepresentation.Standard),
            ["AggregateId"] = new BsonBinaryData(aggregateId, GuidRepresentation.Standard),
            ["TenantId"] = new BsonBinaryData(tenantId, GuidRepresentation.Standard),
            ["AggregateType"] = nameof(TestAggregate),
            ["EventType"] = typeof(TestDomainEvent).AssemblyQualifiedName,
            ["OccurredOn"] = occurredOn,
            ["CorrelationId"] = new BsonBinaryData(Guid.Empty, GuidRepresentation.Standard),
            ["Payload"] = name
        };

    private static TenantExecutionContext CreateTenantContext(Guid tenantId)
        => new(
            new TenantInfo(tenantId, tenantId.ToString("D")),
            domainId: null,
            TenantResolutionSource.Unknown,
            DateTimeOffset.UtcNow);

    private sealed class TestTenantExecutionContextAccessor : ITenantExecutionContextAccessor
    {
        public TenantExecutionContext? Current { get; private set; }

        public void Initialize(TenantExecutionContext context)
        {
            if (Current is not null)
                throw new TenantIsolationException("Tenant context is already initialized.");

            Current = context;
        }

        public void Clear() => Current = null;
    }

    private sealed class TestAggregate : AggregateRoot<TestDomainEvent>
    {
        public string Name { get; private set; } = string.Empty;

        public TestAggregate()
        {
            RegisterHandlers();
        }

        public TestAggregate(Guid id) : base(id)
        {
            RegisterHandlers();
        }

        private void RegisterHandlers()
            => Register<TestDomainEvent>(domainEvent => Name = domainEvent.Name);

        public void Rename(string name)
            => RenameAt(name, DateTimeOffset.UtcNow);

        public void RenameAt(string name, DateTimeOffset occurredOn)
            => RaiseEvent(CreateEvent(Guid.NewGuid(), name, occurredOn));

        public void RenameTwiceWithDuplicateEventId()
        {
            var eventId = Guid.NewGuid();
            var occurredOn = DateTimeOffset.UtcNow;
            RaiseEvent(CreateEvent(eventId, "first", occurredOn));
            RaiseEvent(CreateEvent(eventId, "second", occurredOn));
        }

        private TestDomainEvent CreateEvent(
            Guid eventId,
            string name,
            DateTimeOffset occurredOn)
            => new(
                eventId,
                Guid.NewGuid(),
                Id,
                nameof(TestAggregate),
                typeof(TestDomainEvent).AssemblyQualifiedName!,
                occurredOn,
                name);
    }

    private sealed record TestDomainEvent(
        Guid EventId,
        Guid? CorrelationId,
        Guid? AggregateId,
        string AggregateType,
        string EventType,
        DateTimeOffset OccurredOn,
        string Name) : IDomainEvent;
}
