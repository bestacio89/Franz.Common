# Franz.Common.Messaging.Hosting.Mediator

> Hosted-messaging strategy executor that deserializes Franz message envelopes and dispatches commands, queries, and integration events through the Franz mediator.

## Overview

This package provides the broker-neutral messaging execution strategy that converts inbound Franz message envelopes into typed commands, queries, or integration-event notifications. It uses the configured Franz JSON serializer and dispatches through the framework-owned mediator contracts.

## Installation

```bash
dotnet add package Franz.Common.Messaging.Hosting.Mediator
```

## Integration contract

The package integrates with `Franz.Common.Mediator.Dispatchers.IDispatcher` and the generic contracts from `Franz.Common.Messaging.Hosting`. It does not depend on an external mediator library or on a specific broker transport.

The executor implements `IMessagingStrategyExecuter`. Its `CanExecuteAsync` method selects messages containing the `MessagingConstants.ClassName` header.

## Dispatch behavior

The executor resolves the runtime message type from the class-name header, deserializes the body through the configured `Franz.Common.Serialization.IJsonSerializer`, and dispatches by the resolved contract:

| Runtime contract | Dispatch operation |
|---|---|
| `Franz.Common.Mediator.IIntegrationEvent` | `IDispatcher.PublishNotificationAsync` |
| `ICommand` | `IDispatcher.SendAsync` |
| `IQuery<object>` | `IDispatcher.SendAsync` |
| Any other type | Throws `TechnicalException` |

Integration events are checked before commands so they are published as notifications.

## Serialization and Native AOT

The adapter does not construct a serializer or use a package-specific serialization fallback. Register the shared serializer through the messaging bootstrap composition:

```csharp
builder.Services.AddMessagingArchitecture(
    builder.Environment,
    builder.Configuration,
    typeof(Program).Assembly);
```

For Native AOT, supply application-owned source-generated metadata for every message contract consumed by this adapter:

```csharp
builder.Services.AddSerializers(AppJsonSerializerContext.Default);
```

The context must be registered before the service provider is built. Message types must also be present in the generated `MessagingManifest.KnownTypes` registry. The adapter resolves class-name headers from those manifests and does not use runtime `Type.GetType` resolution or a reflection-based fallback.

## Message envelope and trust boundary

The message must contain:
- A class-name header matching a type in a registered generated messaging manifest.
- A non-null JSON body compatible with the resolved runtime type.
- JSON metadata for the resolved type in the configured serializer.

The class name is resolved against the application's generated message-type allowlist. Only process messages from trusted producers and enforce broker-level authentication/authorization, schema governance, and payload validation. Arbitrary external type names that are absent from the generated manifest are rejected.

Missing bodies, unresolved types, failed deserialization, and unsupported message types fail dispatch. The configured message action-filter pipeline continues to wrap execution.

## Concurrency and lifecycle

The executor retains the existing message-filter execution lifecycle. Its filter enumerator and per-message execution contexts are instance state; keep it scoped to message execution and do not register or share it as a concurrent singleton. A separate lifecycle/concurrency refactor is intentionally outside this package-identity and serializer migration.

## License

MIT. See [LICENSE](../../LICENSE).
