# Cosmos DB — First-class persistence provider

## Architectural intent

`Franz.Common.AzureCosmosDB` is a persistence provider for domain entities and aggregate roots. It is not a messaging persistence package. The provider reuses the framework's domain and persistence contracts while preserving Cosmos-native partitioning, consistency, concurrency, and transaction boundaries.

The primary persistence path is EF Core Cosmos. The native Azure Cosmos SDK is an explicit capability surface for operations that EF Core does not express adequately. Messaging adapters consume these persistence capabilities but do not define them.

## Provider component diagram

```mermaid
flowchart TB
    subgraph Application["Franz application / service"]
        APP["Application services"]
        DOMAIN["Domain entities and aggregate roots"]
    end

    subgraph Contracts["Franz.Common contracts"]
        ENTITY["IEntityRepository<TEntity,TId>"]
        AGG["IAggregateRootRepository<TAggregate,TEvent,TId>"]
        FACTORY["IEntityFactory / IIdGenerator"]
        UOW["IUnitOfWork contract"]
        TENANT["Tenant execution context"]
        AUDIT["Auditing / soft-delete / concurrency contracts"]
    end

    subgraph Provider["Franz.Common.AzureCosmosDB"]
        REG["Explicit Cosmos DI composition"]
        CONTEXT["CosmosDbContextBase"]
        REPO["Cosmos entity repository"]
        AGGREGATE["Cosmos aggregate repository"]
        NATIVE["Native Cosmos SDK capabilities"]
        MODEL["Container / partition-key / JSON conventions"]
        SEMANTICS["Cosmos persistence semantics"]
    end

    EF["EF Core Cosmos provider"]
    SDK["Azure Cosmos SDK"]
    DB[("Azure Cosmos DB")]

    APP --> DOMAIN
    APP --> ENTITY
    APP --> AGG
    APP --> FACTORY
    ENTITY --> REPO
    AGG --> AGGREGATE
    FACTORY --> REG
    UOW --> SEMANTICS
    TENANT --> CONTEXT
    AUDIT --> CONTEXT
    REG --> CONTEXT
    REG --> REPO
    REG --> AGGREGATE
    CONTEXT --> MODEL
    REPO --> CONTEXT
    AGGREGATE --> CONTEXT
    CONTEXT --> EF
    NATIVE --> SDK
    SEMANTICS --> EF
    SEMANTICS --> SDK
    MODEL --> DB
    EF --> DB
    SDK --> DB
```

## Persistence request flow

```mermaid
sequenceDiagram
    participant App as Application service
    participant Repo as Cosmos repository
    participant Ctx as CosmosDbContextBase
    participant EF as EF Core Cosmos
    participant DB as Azure Cosmos DB

    App->>Repo: Add / Get / Update / Delete
    Repo->>Ctx: Query or track domain entity
    Ctx->>Ctx: Apply tenant ownership, audit and lifecycle rules
    Repo->>Ctx: SaveChangesAsync
    Ctx->>EF: Provider-translated write
    EF->>DB: Partition-scoped operation
    DB-->>EF: Result / ETag / failure
    EF-->>Ctx: Persistence outcome
    Ctx-->>Repo: Outcome
    Repo-->>App: Result
```

## Contract mapping

| Framework capability | Cosmos implementation responsibility |
|---|---|
| `IEntityRepository<TEntity,TId>` | Standard entity CRUD using EF Core Cosmos; no unsupported relational bulk contract leakage |
| `IAggregateRootRepository<TAggregate,TEvent,TId>` | Explicit aggregate registration, state loading, persistence and post-persistence event dispatch |
| `IEntityFactory<TId,TEntity>` / `IIdGenerator<TId>` | Reuse framework identity and factory contracts |
| Auditing and soft-delete | Reuse `DbContextBase` lifecycle behavior and Cosmos-compatible query filters |
| Tenant execution context | Validate ownership and align tenant identity with the Cosmos partition key |
| Optimistic concurrency | Use Cosmos ETags; do not treat relational row-version behavior as equivalent |
| Unit of work | Expose only guarantees supported by the actual Cosmos container and partition boundary |
| Native document operations | Provide explicit SDK capabilities for continuation tokens, request charge, ETags, point reads and transactional batches |

## Native SDK capability surface

`CosmosTenantRepository<TDocument>` is an explicit, tenant-scoped extension for
operations that need direct Azure Cosmos SDK behavior. It provides point reads,
single-page continuation-token queries, ETag conditional replacement/deletion,
multi-item reads, request-charge/activity metadata, and transactional batches.
Every operation obtains its partition key from the validated tenant execution
context; callers cannot select an arbitrary tenant partition.

Transactional batches execute atomically only inside the repository's configured
container and current tenant partition. A failed batch returns its HTTP status,
request charge and activity ID so callers can inspect the provider result. It does
not translate Cosmos transactions into relational transaction semantics.

SDK bulk execution is opt-in through `Cosmos:EnableBulkExecution`. When enabled,
the shared `CosmosClient` uses the SDK bulk scheduler for concurrent item
operations. It does not create cross-partition atomicity and should be enabled
only after workload-specific throughput and latency qualification.

## Cosmos-specific invariants

1. Tenant-owned entities use the tenant identity as a partition-key component. Writes must reject a document whose tenant differs from the validated execution context.
2. Queries must remain tenant-scoped. Continuation tokens are valid only in the same query and partition context.
3. Cosmos ETags are the provider's optimistic-concurrency authority. A stale conditional write must surface a concurrency failure; it must not silently overwrite.
4. A transactional batch is atomic only within the Cosmos-supported container and logical partition constraints. The provider must not promise relational cross-container or cross-partition transactions.
5. EF Core bulk update/delete interfaces are not registered unless the Cosmos provider demonstrably translates the operation with the required audit, tenant and concurrency semantics.
6. Aggregate repositories are explicitly registered. Entity discovery must exclude aggregate roots.
7. Native SDK APIs are specialized provider capabilities, not a second incompatible implementation of the common entity repository contract.
8. Messaging persistence is an adapter concern. It may use Cosmos, but it does not own the database provider's domain persistence contracts.

## Saga unit-of-work transaction boundary

The Cosmos Saga adapter maps saga state, inbox, outbox and audit documents to the
`SagaStates` container with `TenantId` as the logical partition key. A Saga
unit of work is therefore one transactional batch for exactly one tenant partition.

```mermaid
sequenceDiagram
    participant Saga as Saga execution
    participant UoW as CosmosSagaUnitOfWork
    participant EF as EF Core Cosmos
    participant DB as Cosmos / SagaStates

    Saga->>UoW: BeginAsync
    Saga->>EF: Stage saga, inbox, outbox and audit documents
    Saga->>UoW: CommitAsync
    UoW->>UoW: Validate one TenantId partition
    UoW->>UoW: Validate maximum 100 operations
    UoW->>EF: SaveChangesAsync
    EF->>DB: One partition-scoped transactional batch
    DB-->>EF: Atomic success or failure
    EF-->>UoW: Persistence outcome
    UoW-->>Saga: Commit result
```

The adapter rejects a pending change set when it spans tenant partitions, attempts
to mutate a document's partition key, or exceeds the Cosmos transactional batch
operation limit. These checks occur before `SaveChangesAsync`, preventing EF Core
from submitting multiple partition-scoped batches under one misleading unit-of-work
boundary.

A successful commit is atomic only for the staged operations in that one container
and tenant partition. It does not provide cross-tenant or cross-container atomicity.
Rollback clears uncommitted EF Core tracked changes; it cannot reverse operations
that were already persisted outside the unit of work. Outbox dispatch, lease claims,
and retention cleanup remain independent operations and are not enlisted in a Saga
execution batch.

## Package boundary

```mermaid
flowchart LR
    APP["Franz application"]
    COMMON["Franz.Common contracts"]
    COSMOS["Franz.Common.AzureCosmosDB"]
    MSG["Franz.Common.Messaging.AzureCosmosDB"]
    SAGAS["Franz.Common.Messaging.Sagas"]
    EF["Franz.Common.EntityFramework"]

    APP --> COMMON
    APP --> COSMOS
    APP --> MSG
    APP --> SAGAS
    COSMOS --> COMMON
    MSG --> COSMOS
    MSG --> COMMON
    SAGAS --> COMMON
    SAGAS --> EF
    SAGAS -. "Cosmos Saga persistence remains embedded; CDB follow-up" .-> COSMOS
```

The general Cosmos inbox/outbox adapter is owned by `Franz.Common.Messaging.AzureCosmosDB`; the provider package does not depend on messaging. Cosmos Saga persistence is not yet fully extracted: its provider-specific implementation remains in `Franz.Common.Messaging.Sagas`, which still references the Cosmos provider. Track that as a separate CDB Saga-adapter checkpoint.

## Qualification requirements

The provider is not qualified by compilation alone. Its integration suite must verify standard CRUD, aggregate load/save, audit metadata, soft-delete, tenant partition isolation, ETag concurrency, cancellation, failure recovery, and the precise atomicity boundaries of supported transactional operations. Native AOT and trimming claims require dedicated consumer-level publish tests.

## Delivery checkpoints

- **CDB-01:** Standard entity and aggregate persistence contracts, explicit registration, tenant ownership, auditing, soft-delete and concurrency.
- **CDB-02:** Cosmos unit-of-work and transactional-batch semantics.
- **CDB-03:** Native SDK capability surface.
- **CDB-04:** Messaging adapter boundary separation.
- **CDB-05:** Provider qualification, AOT evidence and documentation reconciliation.
