# MongoDB messaging adapter architecture

## Scope and ownership

`Franz.Common.MongoDB` owns MongoDB domain persistence: client/context configuration, tenant-aware repositories and aggregate event persistence.

`Franz.Common.Messaging.MongoDB` owns MongoDB-specific messaging persistence: general inbox/outbox stores and Saga persistence (Saga repository, unit of work, inbox, outbox and audit store).

`Franz.Common.Messaging` owns provider-neutral messaging contracts. `Franz.Common.Messaging.Sagas` owns Saga orchestration and lifecycle contracts; MongoDB implementation details are supplied by the adapter package.

## Package dependency diagram

```mermaid
flowchart TB
    APP["Franz application / microservice"]
    MONGO["Franz.Common.MongoDB"]
    MSGMONGO["Franz.Common.Messaging.MongoDB"]
    MSG["Franz.Common.Messaging"]
    SAGAS["Franz.Common.Messaging.Sagas"]
    EF["Franz.Common.EntityFramework"]
    COSMOS["Franz.Common.AzureCosmosDB"]
    DRIVER["MongoDB.Driver"]
    DB[("MongoDB deployment")]

    APP --> MONGO
    APP --> MSGMONGO
    APP --> SAGAS
    MONGO --> DRIVER
    MSGMONGO --> MSG
    MSGMONGO --> SAGAS
    MSGMONGO --> DRIVER
    SAGAS --> MSG
    SAGAS --> EF
    SAGAS --> COSMOS
    MONGO --> DB
    MSGMONGO --> DB
```

The dependency direction is intentional: the database provider does not reference messaging, and Saga orchestration does not reference MongoDB.Driver. The application composes the provider and messaging adapter independently; the adapter references messaging contracts and Saga core and uses MongoDB.Driver.

## Registration and composition flow

```mermaid
flowchart TD
    START["Application composition"]
    DBREG["AddMongoDbContext or register IMongoDatabase"]
    MSGREG["AddMongoMessageStore"]
    SAGA["AddFranzSagas(Persistence = Mongo)"]
    SAGAREG["AddFranzMongoSagaPersistence"]
    BUILD["Build service provider"]
    RESOLVE["Resolve scoped Saga services"]
    UOW["MongoSagaUnitOfWork"]
    STORES["Mongo Saga repository / inbox / outbox / audit"]

    START --> DBREG
    START --> MSGREG
    START --> SAGA
    SAGA --> SAGAREG
    DBREG --> BUILD
    MSGREG --> BUILD
    SAGAREG --> BUILD
    BUILD --> RESOLVE
    RESOLVE --> UOW
    RESOLVE --> STORES
```

For a Saga-enabled service, register `AddFranzMongoSagaPersistence` after `AddFranzSagas`. This is explicit provider composition, not runtime discovery. The adapter registration maps Saga-specific inbox/outbox services after any general messaging store registration so the Saga transaction-aware implementations are the active mappings for that service.

The general `AddMongoMessageStore` overload owns a private client/database for messaging and does not register global `IMongoClient` or `IMongoDatabase` services. This prevents a messaging database from shadowing the domain provider database. If Saga persistence is configured without `AddMongoMessageStore`, the adapter uses the host-provided `IMongoDatabase` registration.

## General messaging persistence flow

```mermaid
sequenceDiagram
    participant Host as Application host
    participant DI as Dependency injection
    participant Adapter as MongoDB messaging adapter
    participant DB as MongoDB

    Host->>DI: AddMongoMessageStore(connection, database)
    DI->>Adapter: Own private Mongo database and register IMessageStore / IInboxStore
    Host->>DI: Resolve inbox/outbox service
    DI->>Adapter: Construct store with IMongoDatabase
    Adapter->>DB: Execute indexed inbox/outbox operations
    DB-->>Adapter: Stored message / duplicate-key result
    Adapter-->>Host: Messaging storage contract result
```

The inbox uses a unique message identifier as its concurrency primitive. Concurrent duplicate deliveries cannot both register successfully. The outbox persists pending messages, retries and dead-letter records through the common messaging contracts.

## Saga transaction boundary

```mermaid
sequenceDiagram
    participant Saga as Saga orchestrator
    participant UoW as MongoSagaUnitOfWork
    participant State as MongoSagaRepository
    participant Inbox as MongoSagaInboxStore
    participant Outbox as MongoSagaMessageStore
    participant Audit as MongoSagaAuditStore
    participant DB as MongoDB session transaction

    Saga->>UoW: BeginAsync
    UoW->>DB: Start session and transaction
    Saga->>Inbox: Register incoming message
    Saga->>State: Save saga state
    Saga->>Outbox: Save outgoing / retry message
    Saga->>Audit: Write audit metadata
    Note over Inbox,Audit: All stores use the same scoped unit of work
    Saga->>UoW: CommitAsync
    UoW->>DB: Commit transaction
    DB-->>UoW: Commit outcome
    UoW-->>Saga: Completion
```

The transaction is available only on MongoDB deployments supporting multi-document transactions (normally a replica set or sharded cluster). It covers operations enlisted in the active session. It does not imply a transaction across independent MongoDB clients, databases or external message brokers.

The Saga inbox/outbox implementations use the scoped `MongoSagaUnitOfWork` session when one is active. Calls outside an active Saga transaction retain their existing standalone operation semantics. Outbox lease ownership and expiry remain enforced by the store's conditional updates.

## Persistence lifecycle and index provisioning

```mermaid
flowchart TD
    RESOLVE["Resolve messaging store"]
    CTOR["Construct store"]
    INDEX["Create or ensure MongoDB indexes"]
    READY["Store ready"]
    OPERATE["Execute inbox/outbox operations"]

    RESOLVE --> CTOR
    CTOR --> INDEX
    INDEX --> READY
    READY --> OPERATE
```

The extraction deliberately preserves current index initialization behavior. Some store constructors still perform synchronous index creation. This remains a known lifecycle concern: service resolution can cause database I/O. A separate bounded checkpoint should introduce explicit asynchronous index initialization and remove database I/O from constructors, with idempotent index definitions and integration coverage. This extraction does not introduce hidden retries or silently change that operational behavior.

## Package responsibility matrix

| Concern | Owning package |
|---|---|
| Mongo client and database provider configuration | `Franz.Common.MongoDB` |
| Tenant-aware domain repositories and aggregate event store | `Franz.Common.MongoDB` |
| General Mongo inbox/outbox | `Franz.Common.Messaging.MongoDB` |
| Mongo Saga repository and unit of work | `Franz.Common.Messaging.MongoDB` |
| Mongo Saga inbox/outbox and audit persistence | `Franz.Common.Messaging.MongoDB` |
| Provider-neutral messaging contracts | `Franz.Common.Messaging` |
| Saga orchestration, routing, lifecycle and currently retained EF/Cosmos adapters | `Franz.Common.Messaging.Sagas` |

## Compatibility and migration

The messaging store implementations move from the MongoDB provider assembly to the dedicated adapter assembly. Consumers using MongoDB messaging persistence must add `Franz.Common.Messaging.MongoDB`. The extension namespace and `AddMongoMessageStore` method name are retained to minimize source migration, but assembly/package ownership changes and require a major-version compatibility review.

The Mongo Saga implementation types move from the Saga package assembly into the adapter assembly while retaining their namespaces. Consumers should depend on the adapter package rather than the Saga core package for MongoDB persistence implementation types.

## Validation gates

- Provider package has no project or package reference to `Franz.Common.Messaging`.
- Saga core has no `MongoDB.Driver` reference and no Mongo implementation source.
- EF Core and Cosmos dependencies remain in Saga core as explicitly documented legacy adapters; their extraction is outside MDB-02.
- Adapter package owns every Mongo-specific messaging/Saga implementation.
- Mongo Testcontainers tests cover inbox deduplication, Saga state concurrency, tenant-scoped identity, transaction commit/rollback, outbox lease recovery and audit retention.
- Hosting tests compile against the dedicated adapter package.
- Impact-driven CI selects database-provider, messaging, architecture and package/security validation according to the actual dependency graph.
