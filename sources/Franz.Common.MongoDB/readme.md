# Franz.Common.MongoDB

> MongoDB context, tenant-aware repositories, and aggregate event-store persistence.

## Overview

The package provides MongoDB context registration, native tenant-scoped repositories, and a tenant-aware event store. It does not provide an EF Core provider or messaging persistence.

## Installation

~~~bash
dotnet add package Franz.Common.MongoDB
~~~

## Register a Mongo context

AddMongoDbContext<TContext> reads MongoDb:ConnectionString, MongoDb:DatabaseName, and the optional MongoDb:Collection setting. It registers a singleton IMongoClient, a scoped IMongoDatabase, binds MongoDBConfig for the base context, and registers the concrete context as scoped.

The collection setting is optional because repositories select their collection explicitly. Store connection strings in a secret manager.

## Tenant-aware native repositories

For documents implementing IMongoTenantEntity:

~~~csharp
builder.Services.AddMongoTenantRepository<CustomerDocument>("customers");
~~~

The repository requires IMongoDatabase and a scoped ITenantExecutionContextAccessor. Every read and mutation includes the validated tenant ID in the MongoDB filter. Inserts stamp an empty TenantId from the current context and reject cross-tenant ownership.

### Tenant identity index

Call `CreateTenantIdentityIndexAsync` during deployment or index initialization for each tenant-owned collection. It enforces a unique compound index over `TenantId` and `Id`, preventing duplicate document identities within one tenant while allowing the same document ID in different tenants.

The index initializer upgrades the previous non-unique `ix_tenant_id` index by creating `ux_tenant_id` first and dropping the legacy index only after the unique index is established. The operation is idempotent and does not delete or rewrite documents.

If existing documents contain duplicate `(TenantId, Id)` pairs, MongoDB rejects the unique index build and the initializer leaves the legacy index intact. Resolve the conflicting records, then rerun the initializer. The index build itself is the final integrity check, including writes that occur while the index is being built.

## Tenant-aware aggregate event store

Register the event-store repository:

~~~csharp
builder.Services.AddMongoTenantAggregateRepository<OrderAggregate, OrderEvent>();
~~~

The registration adds the concrete MongoAggregateRepository<TAggregate, TEvent>. The repository implements IAggregateRepository<TAggregate, TEvent> and requires a scoped tenant execution context plus Mediator dispatcher.

### Stream consistency

Every event receives a monotonically increasing StreamVersion within its tenant and aggregate stream. Replay uses StreamVersion, not timestamps. Appends compare the aggregate's expected version with the persisted stream head and write the complete event batch in a MongoDB transaction.

The provider creates a unique compound index over TenantId, AggregateId, and StreamVersion. A stale writer or duplicate stream version fails with MongoAggregateConcurrencyException. The append transaction is aborted, so no partial event batch is committed.

MongoDB transactions require a replica set or sharded cluster. A standalone MongoDB deployment is not supported for aggregate event appends.

### Existing event-store migration

Existing event documents do not contain StreamVersion. Before enabling the new repository behavior, run the migration against the application database while the event store is quiesced:

~~~csharp
await MongoEventStoreMigration.MigrateLegacyEventsAsync(database);
await repository.CreateTenantIndexesAsync();
~~~

The migration processes each aggregate stream in its own transaction and assigns versions in deterministic OccurredOn then ObjectId order. It is safe to rerun after successful completion. A partially versioned stream is rejected for manual reconciliation rather than silently renumbered.

Take a database backup before migration. Run the migration once per database before deploying application instances that append events. Do not run legacy and version-aware writers concurrently.

## Messaging persistence

MongoDB inbox/outbox and Saga persistence are provided by the separate Franz.Common.Messaging.MongoDB package. This provider package intentionally has no dependency on messaging contracts.

## License

MIT. See the repository LICENSE.
