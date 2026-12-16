# Franz.Common.MongoDB

> MongoDB context, tenant-aware repository, and aggregate repository.

## Overview

The package provides a MongoDB context registration helper and native tenant-scoped repositories. It does not provide an EF Core provider or messaging persistence.

## Installation

```bash
dotnet add package Franz.Common.MongoDB
```

## Register a Mongo context

`AddMongoDbContext<TContext>` reads `MongoDb:ConnectionString`, `MongoDb:DatabaseName`, and the optional `MongoDb:Collection` setting. It registers a singleton `IMongoClient`, a scoped `IMongoDatabase`, binds `MongoDBConfig` for the base context, and registers the concrete context as scoped:

```csharp
using Franz.Common.MongoDB.Extensions;

builder.Services.AddMongoDbContext<ApplicationMongoContext>(builder.Configuration);
```

The `MongoDbContext` base class consumes `IOptions<MongoDBConfig>`. Registration maps `MongoDb:DatabaseName` to `MongoDBConfig.Database`, so consumers no longer need a separate `Configure<MongoDBConfig>` call.

```json
{
  "MongoDb": {
    "ConnectionString": "<secret>",
    "DatabaseName": "application",
    "Collection": "customers"
  }
}
```

The collection setting is optional because repositories select their collection explicitly. Store connection strings in a secret manager.

## Tenant-aware native repositories

For documents implementing `IMongoTenantEntity`:

```csharp
builder.Services.AddMongoTenantRepository<CustomerDocument>("customers");
```

The registration adds the concrete `MongoTenantRepository<CustomerDocument>` to DI; it does not register a separate repository interface. The repository requires `IMongoDatabase` and a scoped `ITenantExecutionContextAccessor`, and every read/mutation includes the validated tenant ID in the MongoDB filter. Inserts stamp an empty `TenantId` from the current context and reject cross-tenant ownership.

For event-sourced aggregate repositories:

```csharp
builder.Services.AddMongoTenantAggregateRepository<OrderAggregate, OrderEvent>();
```

This registration adds the concrete `MongoAggregateRepository<TAggregate, TEvent>` to DI and requires the scoped tenant execution context plus Mediator dispatcher. The class implements `IAggregateRepository<TAggregate, TEvent>`, but the helper registers only the concrete type; add an explicit `IAggregateRepository<TAggregate, TEvent>` mapping if the application resolves the repository through that abstraction. It is an event-store repository that persists and replays tenant-filtered domain events.

## Messaging persistence

MongoDB inbox/outbox and Saga persistence are provided by the separate `Franz.Common.Messaging.MongoDB` package. This provider package intentionally has no dependency on messaging contracts.

## License

MIT. See the repository [LICENSE](../../LICENSE).
