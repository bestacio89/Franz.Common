using Franz.Common.Business.Domain;
using Franz.Common.Business.Events;
using Franz.Common.Mediator.Dispatchers;
using Franz.Common.Mediator.Messages;
using Franz.Common.MultiTenancy;
using Franz.Common.MongoDB.Events;
using Franz.Common.MongoDB.Exceptions;
using MongoDB.Driver;
using System.Text.Json;

namespace Franz.Common.MongoDB.Repositories.Implementations;

public sealed class MongoAggregateRepository<TAggregate, TEvent>
    : IAggregateRepository<TAggregate, TEvent>
    where TAggregate : AggregateRoot<TEvent>
    where TEvent : IDomainEvent
{
    private readonly IMongoCollection<StoredEvent> _eventCollection;
    private readonly IDispatcher _dispatcher;
    private readonly ITenantExecutionContextAccessor? _tenantContextAccessor;

    public MongoAggregateRepository(IMongoDatabase database, IDispatcher dispatcher)
        : this(database, dispatcher, null)
    {
    }

    public MongoAggregateRepository(
        IMongoDatabase database,
        IDispatcher dispatcher,
        ITenantExecutionContextAccessor? tenantContextAccessor)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(dispatcher);

        _eventCollection = database.GetCollection<StoredEvent>("Events");
        _dispatcher = dispatcher;
        _tenantContextAccessor = tenantContextAccessor;
    }

    public async Task<TAggregate?> GetByIdAsync(Guid id)
    {
        var tenantId = GetTenantIdOrThrow();
        var filter = TenantFilter(tenantId)
            & Builders<StoredEvent>.Filter.Eq(item => item.AggregateId, id);

        var storedEvents = await _eventCollection
            .Find(filter)
            .SortBy(item => item.StreamVersion)
            .ToListAsync()
            .ConfigureAwait(false);

        if (storedEvents.Count == 0)
            throw new NotFoundException(
                $"{typeof(TAggregate).Name} with ID '{id}' was not found for the current tenant.");

        if (storedEvents.Any(item => item.StreamVersion is null))
            throw new InvalidOperationException(
                $"The event stream for aggregate '{id}' contains legacy events. Run MongoEventStoreMigration before replay.");

        var domainEvents = storedEvents.Select(item =>
        {
            var eventType = Type.GetType(item.EventType, throwOnError: true)!;
            return (TEvent)item.DeserializePayload(eventType);
        }).ToList();

        var aggregate = (TAggregate)Activator.CreateInstance(typeof(TAggregate), nonPublic: true)!;
        aggregate.Rehydrate(id, domainEvents);
        return aggregate;
    }

    public async Task SaveAsync(TAggregate aggregate)
    {
        ArgumentNullException.ThrowIfNull(aggregate);

        var tenantId = GetTenantIdOrThrow();
        var changes = aggregate.GetUncommittedChanges().Cast<TEvent>().ToArray();
        if (changes.Length == 0)
            return;

        var aggregateId = aggregate.Id;
        if (aggregateId == Guid.Empty)
            throw new InvalidOperationException("An event-sourced aggregate must have a non-empty identifier.");

        foreach (var domainEvent in changes)
        {
            if (domainEvent.AggregateId != aggregateId)
                throw new InvalidOperationException(
                    "A domain event cannot be appended to a stream with a different aggregate identifier.");
        }

        var expectedVersion = (long)aggregate.Version - changes.Length;
        var storedEvents = changes.Select((domainEvent, index) => new StoredEvent
        {
            EventId = domainEvent.EventId,
            AggregateId = aggregateId,
            TenantId = tenantId,
            AggregateType = domainEvent.AggregateType,
            EventType = domainEvent.GetType().AssemblyQualifiedName!,
            OccurredOn = domainEvent.OccurredOn,
            CorrelationId = domainEvent.CorrelationId ?? Guid.Empty,
            StreamVersion = expectedVersion + index + 1,
            Payload = JsonSerializer.Serialize(domainEvent)
        }).ToArray();

        using var session = await _eventCollection.Database.Client
            .StartSessionAsync(cancellationToken: CancellationToken.None)
            .ConfigureAwait(false);

        session.StartTransaction();

        try
        {
            var streamFilter = TenantFilter(tenantId)
                & Builders<StoredEvent>.Filter.Eq(item => item.AggregateId, aggregateId);

            var legacyEventCount = await _eventCollection.CountDocumentsAsync(
                session,
                streamFilter & Builders<StoredEvent>.Filter.Exists(item => item.StreamVersion, false),
                cancellationToken: CancellationToken.None).ConfigureAwait(false);

            if (legacyEventCount > 0)
                throw new InvalidOperationException(
                    $"The event stream for aggregate '{aggregateId}' contains legacy events. Run MongoEventStoreMigration before appending.");

            var latestEvent = await _eventCollection
                .Find(session, streamFilter)
                .SortByDescending(item => item.StreamVersion)
                .FirstOrDefaultAsync()
                .ConfigureAwait(false);

            if (latestEvent?.StreamVersion is null && latestEvent is not null)
                throw new InvalidOperationException(
                    $"The event stream for aggregate '{aggregateId}' contains legacy events. Run MongoEventStoreMigration before appending.");

            var actualVersion = latestEvent?.StreamVersion ?? -1L;
            if (actualVersion != expectedVersion)
                throw new MongoAggregateConcurrencyException(aggregateId, expectedVersion, actualVersion);

            await _eventCollection.InsertManyAsync(
                session,
                storedEvents,
                new InsertManyOptions { IsOrdered = true },
                CancellationToken.None).ConfigureAwait(false);

            await session.CommitTransactionAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (MongoBulkWriteException<StoredEvent> exception)
            when (exception.WriteErrors.Any(error => error.Code == 11000))
        {
            await AbortTransactionSafelyAsync(session).ConfigureAwait(false);
            await ThrowIfStreamAdvancedAsync(tenantId, aggregateId, expectedVersion, exception)
                .ConfigureAwait(false);
            throw;
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Code == 11000)
        {
            await AbortTransactionSafelyAsync(session).ConfigureAwait(false);
            await ThrowIfStreamAdvancedAsync(tenantId, aggregateId, expectedVersion, exception)
                .ConfigureAwait(false);
            throw;
        }
        catch (MongoCommandException exception) when (exception.Code == 112)
        {
            await AbortTransactionSafelyAsync(session).ConfigureAwait(false);
            await ThrowIfStreamAdvancedAsync(tenantId, aggregateId, expectedVersion, exception)
                .ConfigureAwait(false);
            throw;
        }
        catch
        {
            await AbortTransactionSafelyAsync(session).ConfigureAwait(false);
            throw;
        }

        aggregate.MarkChangesAsCommitted();

        foreach (var domainEvent in changes)
            await _dispatcher.PublishEventAsync(domainEvent).ConfigureAwait(false);
    }

    public Task DeleteAsync(Guid id)
    {
        var tenantId = GetTenantIdOrThrow();
        var filter = TenantFilter(tenantId)
            & Builders<StoredEvent>.Filter.Eq(item => item.AggregateId, id);

        return _eventCollection.DeleteManyAsync(filter);
    }

    public async Task CreateTenantIndexesAsync(CancellationToken cancellationToken = default)
    {
        var replayKeys = Builders<StoredEvent>.IndexKeys
            .Ascending(item => item.TenantId)
            .Ascending(item => item.AggregateId)
            .Ascending(item => item.OccurredOn);

        var eventIdentityKeys = Builders<StoredEvent>.IndexKeys
            .Ascending(item => item.TenantId)
            .Ascending(item => item.EventId);

        var streamVersionKeys = Builders<StoredEvent>.IndexKeys
            .Ascending(item => item.TenantId)
            .Ascending(item => item.AggregateId)
            .Ascending(item => item.StreamVersion);

        await _eventCollection.Indexes.CreateManyAsync(
            new[]
            {
                new CreateIndexModel<StoredEvent>(
                    replayKeys,
                    new CreateIndexOptions { Name = "ix_tenant_aggregate_replay" }),
                new CreateIndexModel<StoredEvent>(
                    eventIdentityKeys,
                    new CreateIndexOptions { Name = "ux_tenant_event_id", Unique = true }),
                new CreateIndexModel<StoredEvent>(
                    streamVersionKeys,
                    new CreateIndexOptions
                    {
                        Name = "ux_tenant_aggregate_stream_version",
                        Unique = true
                    })
            },
            cancellationToken).ConfigureAwait(false);
    }

    private Guid? GetTenantIdOrThrow()
    {
        if (_tenantContextAccessor is null)
            return null;

        var tenantId = _tenantContextAccessor.Current?.TenantId;
        if (tenantId is null || tenantId == Guid.Empty)
            throw new TenantIsolationException(
                "MongoDB aggregate operations require a validated tenant execution context.");

        return tenantId.Value;
    }

    private static FilterDefinition<StoredEvent> TenantFilter(Guid? tenantId)
        => Builders<StoredEvent>.Filter.Eq(item => item.TenantId, tenantId);

    private async Task ThrowIfStreamAdvancedAsync(
        Guid? tenantId,
        Guid aggregateId,
        long expectedVersion,
        Exception originalException)
    {
        var filter = TenantFilter(tenantId)
            & Builders<StoredEvent>.Filter.Eq(item => item.AggregateId, aggregateId);

        var latestEvent = await _eventCollection
            .Find(filter)
            .SortByDescending(item => item.StreamVersion)
            .FirstOrDefaultAsync()
            .ConfigureAwait(false);

        var actualVersion = latestEvent?.StreamVersion;
        if (actualVersion is not null && actualVersion.Value > expectedVersion)
            throw new MongoAggregateConcurrencyException(
                aggregateId,
                expectedVersion,
                actualVersion,
                originalException);
    }

    private static async Task AbortTransactionSafelyAsync(IClientSessionHandle session)
    {
        if (!session.IsInTransaction)
            return;

        try
        {
            await session.AbortTransactionAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (MongoException)
        {
            // Preserve the original transaction failure.
        }
    }
}

public sealed class NotFoundException : Exception
{
    public NotFoundException(string message) : base(message)
    {
    }
}
