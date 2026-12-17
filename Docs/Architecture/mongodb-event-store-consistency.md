# MongoDB event-store consistency

## Stream versioning

MongoDB aggregate event streams are ordered by the persisted StreamVersion field, not by OccurredOn. Each tenant/aggregate stream starts at version zero. The unique compound index on TenantId, AggregateId, and StreamVersion prevents two committed events from occupying the same stream position.

The aggregate's existing AggregateRoot.Version is the expected stream version. An append compares the expected version with the persisted head inside a MongoDB transaction. The full append is committed atomically. Stale writers and duplicate stream positions fail with MongoAggregateConcurrencyException.

## Transaction requirement

MongoDB multi-document transactions require a replica set or sharded cluster. Standalone MongoDB deployments cannot use the event-store append path.

## Legacy migration

Run MongoEventStoreMigration.MigrateLegacyEventsAsync(database) before creating the new stream-version index and before deploying version-aware writers. The migration processes each aggregate stream in a transaction and assigns versions using OccurredOn then ObjectId as a deterministic tie-breaker. It can be rerun after completed streams; partially versioned streams fail closed for manual reconciliation.

Take a backup, quiesce event-store writes, migrate, then call CreateTenantIndexesAsync. Do not mix old and new writers during migration.

## Scope

This change applies only to Franz.Common.MongoDB event-store persistence. It does not alter Saga persistence, messaging delivery semantics, or the domain aggregate contract.
