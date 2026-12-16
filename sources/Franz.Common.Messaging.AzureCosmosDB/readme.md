# Franz.Common.Messaging.AzureCosmosDB

> Cosmos DB persistence adapter for Franz messaging inbox and outbox contracts.

## Overview

This package owns the Cosmos EF Core implementations of `IMessageStore` and `IInboxStore`. It composes the Cosmos persistence provider and does not own transport hosting, broker clients, or the general Cosmos repository surface.

## Installation

```bash
dotnet add package Franz.Common.Messaging.AzureCosmosDB
```

## Registration

```csharp
using Franz.Common.Messaging.AzureCosmosDB.Extensions;

builder.Services.AddFranzCosmosMessaging(builder.Configuration);
```

The extension binds shared `Cosmos` connection settings through `Franz.Common.AzureCosmosDB`, configures messaging options under `Cosmos:Messaging`, and registers the messaging context and stores.

## Major-version migration

Cosmos messaging persistence types now ship from this package and use the `Franz.Common.Messaging.AzureCosmosDB` namespace. This includes `CosmosMessagingDbContext`, `CosmosEfMessageStore`, `CosmosEfInboxStore`, `InboxRecord`, and `CosmosMessagingOptions`. Add this package alongside `Franz.Common.AzureCosmosDB`; the latter remains required for application persistence.

The `AddFranzCosmosMessaging` registration method moves to this package. The messaging options bind directly from the existing `Cosmos:Messaging` configuration section; the messaging-specific nested property is no longer part of the provider-owned `CosmosOptions` contract.

## Persistence boundaries

- The outbox and inbox use separate Cosmos containers.
- The inbox uses the message identifier as its document identity and partition key to arbitrate duplicate deliveries.
- The outbox uses EF Core Cosmos concurrency through the native ETag.
- Cosmos transactional batches remain restricted to one container and one logical partition. This package does not promise relational transaction semantics.
- Broker and transport registration remain in the corresponding messaging-hosting packages.

## License

MIT. See the repository [LICENSE](../../LICENSE).
