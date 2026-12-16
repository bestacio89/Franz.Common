# Franz.Common.Messaging.MongoDB

> MongoDB messaging adapter for Franz.Common, providing inbox, outbox and Saga persistence.

## Overview

This package owns MongoDB-specific messaging infrastructure and can be used independently. `Franz.Common.MongoDB` remains an optional domain-persistence provider. It implements the provider-neutral messaging and Saga contracts while keeping MongoDB driver details outside the domain persistence package and Saga orchestration package.

## Installation

```bash
dotnet add package Franz.Common.Messaging.MongoDB

# Only when the service also uses MongoDB domain persistence:
dotnet add package Franz.Common.MongoDB
```

## General inbox/outbox registration

```csharp
using Franz.Common.MongoDB.Extensions;

services.AddMongoMessageStore(
    connectionString: configuration["MongoDb:ConnectionString"]!,
    dbName: "messaging",
    outboxCollectionName: "OutboxMessages",
    deadLetterCollectionName: "DeadLetterMessages");
```

The registration owns a private messaging Mongo client/database and maps the common `IMessageStore` and `IInboxStore` contracts. It deliberately does not register global `IMongoClient` or `IMongoDatabase` services, so it cannot shadow the domain provider's database registration.

## Saga persistence registration

```csharp
using Franz.Common.MongoDB.Extensions;
using Franz.Common.Messaging.Sagas.Configuration;

services.AddFranzSagas(options => options.Persistence = "Mongo");
services.AddFranzMongoSagaPersistence();
```

Register the Saga adapter after `AddFranzSagas` and after any general messaging-store registration. When `AddMongoMessageStore` is present, Saga state, inbox, outbox and audit use that adapter-owned database. Without it, the host must register an `IMongoDatabase` before calling the Saga extension. It replaces the general inbox/outbox mappings with Saga transaction-aware implementations and maps the Mongo-backed Saga repository, unit of work and audit store.

The Mongo Saga unit of work requires a MongoDB deployment that supports multi-document transactions (normally a replica set or sharded cluster). State, inbox, outbox and audit writes participate in the same MongoDB session transaction when the unit of work is active.

## Package responsibilities

- `Franz.Common.MongoDB`: Mongo client/context configuration, tenant-aware domain repositories and aggregate event persistence.
- `Franz.Common.Messaging.MongoDB`: MongoDB messaging stores and Mongo Saga persistence.
- `Franz.Common.Messaging`: provider-neutral messaging contracts.
- `Franz.Common.Messaging.Sagas`: Saga orchestration, contracts, routing and lifecycle semantics.

Index creation currently remains in the existing store initialization paths. A dedicated index lifecycle checkpoint will address explicit provisioning and remove database I/O from constructors; this extraction does not silently change that operational behavior.

See [MongoDB messaging architecture](../../Docs/Architecture/mongodb-messaging-adapter.md) for package, DI, messaging and transaction diagrams.

## License

MIT. See the repository [LICENSE](../../LICENSE).
