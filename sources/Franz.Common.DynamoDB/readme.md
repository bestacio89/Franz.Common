# Franz.Common.DynamoDB

> Native AWS DynamoDB client integration for Franz.Common applications.

## Overview

Franz.Common.DynamoDB provides the AWS SDK V4 low-level DynamoDB client and standard dependency-injection registration for .NET 10 applications. It establishes a provider boundary without introducing relational persistence abstractions or coupling to other database providers.

## Current capability boundary

DDB-01 provides AWS SDK V4 client registration. DDB-02 adds a typed DynamoDB primary-key model and tenant-aware partition-key resolution. DDB-03 adds explicit document serialization, tenant-resolved point persistence and optimistic concurrency. DDB-04 adds tenant-scoped base-table Query and authenticated pagination. DDB-05 adds version-aware native transactions and explicitly unconditional, non-atomic batch deletion. DDB-06B now provides the first optional DynamoDB-specific incremental generator baseline. It supports documented scalar types, nullable values, explicit converters, immutable constructor-bound documents and compile-time diagnostics. DDB-06C now adds generated ordered list/array serialization using DynamoDB L attributes, string-keyed dictionaries and nested documents using M attributes, plus explicit native DynamoDB sets using SS, NS and BS. Nullable containers and nullable list/dictionary values retain distinct NULL semantics. Set writers reject empty sets, null members, duplicate logical values and non-finite floating-point numbers; binary set equality is based on byte content. Closed interface polymorphism is generated through explicit discriminator metadata and a closed set of sealed derived document types; unknown types and discriminator values fail closed. Generated nested serializer instances are reused. DDB-06C package-consumption and manual/generated parity validation passed in CI. DDB-06D adds a bounded Native AOT consumer qualification for the low-level SDK client registration and representative serializer path; this does not certify the database provider as a whole. Secondary-index queries, table provisioning and database-provider AOT remain out of scope.

The package uses the AWS SDK low-level **IAmazonDynamoDB** client. It does not depend on Entity Framework Core, MongoDB, Azure Cosmos DB or Franz messaging packages.

## Installation

```bash
dotnet add package Franz.Common.DynamoDB
```

## Registration

Configure the standard AWS configuration section and register the client:

```csharp
using Franz.Common.DynamoDB.Extensions;

builder.Services.AddFranzDynamoDb(builder.Configuration);
```

Example local configuration for ExtendDB:

```json
{
  "AWS": {
    "Region": "us-east-1",
    "ServiceURL": "http://localhost:18080",
    "AccessKey": "AKIAIOSFODNN7EXAMPLE",
    "SecretKey": "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY"
  }
}
```

The example credentials are seeded by ExtendDB's development image. They are not AWS credentials and must never be used against an AWS account. Do not commit real credentials. In AWS environments, use the standard SDK credential provider chain and omit the local ServiceURL override.

The AWS SDK integration registers service clients as singletons. AWS clients are thread-safe and intended to be reused. Do not construct a new AmazonDynamoDBClient per request.

The registration also supplies a scoped `ITenantExecutionContextAccessor` when the host has not registered one and adds `DynamoDbTenantKeyResolver` as scoped. A host-specific accessor registered before this extension is preserved.

## Local integration testing

The test project uses Testcontainers with the version-pinned ExtendDB development image. ExtendDB speaks the DynamoDB wire protocol and verifies AWS Signature Version 4 requests. The fixture binds its HTTP port to a dynamically assigned host port and uses in-memory SQLite storage so every test starts with an empty database.

ExtendDB is a DynamoDB-compatible local development and test adapter, not the managed DynamoDB service. It has documented behavioral differences and is not sufficient evidence for every AWS production guarantee. A separately gated AWS contract suite will be considered for service semantics that the local adapter cannot validate.

The development image serves plain HTTP and does not provide production access control. Use it only on an isolated local/container network and never as a production service or on a shared network.

## Architecture and roadmap

See [DynamoDB Provider Architecture](../../Docs/Architecture/dynamodb-provider.md) for package boundaries, local testing limitations, native DynamoDB semantics, tenant isolation constraints and the TDD checkpoint sequence.

## Native transactions and batch deletion (DDB-05)

Transactions execute through the native DynamoDB TransactWriteItems API and remain scoped to the repository's configured table and injected AWS client. Every logical partition is tenant-resolved internally:

```csharp
await repository.TransactWriteAsync(new DynamoDbTransactionRequest<OrderDocument>(
[
    DynamoDbTransactionOperation<OrderDocument>.Create(
        "orders", DynamoDbKeyValue.FromString("ORDER#1001"), new OrderDocument("new")),
    DynamoDbTransactionOperation<OrderDocument>.Replace(
        "orders", DynamoDbKeyValue.FromString("ORDER#1002"), expectedVersion: 3,
        new OrderDocument("updated")),
    DynamoDbTransactionOperation<OrderDocument>.Delete(
        "orders", DynamoDbKeyValue.FromString("ORDER#1003"), expectedVersion: 2),
    DynamoDbTransactionOperation<OrderDocument>.ConditionCheck(
        "orders",
        DynamoDbKeyValue.FromString("ORDER#1004"),
        "attribute_exists(#status)",
        new Dictionary<string, string> { ["#status"] = "status" })
],
clientRequestToken: "orders-command-2026-0001"), cancellationToken);
```

- Create is conditional on key absence and initializes the persisted version to 1.
- Replace and Delete require the supplied expected version. Replace increments the version atomically.
- ConditionCheck accepts an application-owned condition expression and expression maps.
- Transactions contain 1–100 unique physical target items. Duplicate targets are rejected before the SDK call, including a ConditionCheck combined with a write to the same item.
- The optional ClientRequestToken must contain 1–36 characters. AWS owns the idempotency window and behavior.
- Conditional failure rolls back the complete transaction. Native AWS transaction exceptions and ordered cancellation reasons propagate unchanged.
- Transaction payload-size enforcement remains with DynamoDB; the provider does not estimate serialized request size.

Batch deletion is intentionally narrower:

```csharp
var result = await repository.BatchDeleteAsync(new DynamoDbBatchDeleteRequest(
[
    new DynamoDbBatchDeleteOperation("orders", DynamoDbKeyValue.FromString("ORDER#1005")),
    new DynamoDbBatchDeleteOperation("orders", DynamoDbKeyValue.FromString("ORDER#1006"))
]), cancellationToken);

if (!result.IsComplete)
{
    // Resubmit only these operations; already processed deletes are excluded.
    var retry = await repository.BatchDeleteAsync(
        new DynamoDbBatchDeleteRequest(result.UnprocessedOperations),
        cancellationToken);
}
```

- BatchDelete accepts 1–25 unique physical item targets.
- It is unconditional and non-atomic. It does not enforce the persisted document version and may delete an already-missing item without error.
- Batch Put is deliberately not exposed: BatchWriteItem cannot express the version condition required to preserve DDB-03 optimistic concurrency.
- Partial success is explicit through RequestedCount, ProcessedCount, UnprocessedOperations and IsComplete.
- The provider never discards UnprocessedItems and does not retry automatically. Callers control whether and when to resubmit the returned unprocessed operations.
- Cancellation is propagated to the AWS SDK.

Use transaction Delete when optimistic concurrency is required. Do not use BatchDelete as a substitute for version-conditional business deletion.

## License

MIT


## Tenant-aware keys

Resolve keys only after the request or message execution boundary has established a validated active tenant context:

```csharp
using Franz.Common.DynamoDB.Keys;
using Franz.Common.DynamoDB.Tenancy;

var key = tenantKeyResolver.Resolve(
    logicalPartitionKey: "orders",
    sortKey: DynamoDbKeyValue.FromString("ORDER#2026-0001"));
```

The resolver derives the tenant identifier from `ITenantExecutionContextAccessor.Current`; callers cannot supply or override it. The physical partition key is:

```text
TENANT#{tenant-guid:D}#PARTITION#{base64url(utf8(logical-partition-key))}
```

Applications choose the logical partition strategy, including multiple logical partitions per tenant where needed to distribute traffic. The framework contributes the tenant boundary but does not prescribe a table layout or universal access pattern.

`DynamoDbItemKey` supports a string partition key and an optional typed sort key. `DynamoDbKeyValue` supports string, number and binary sort-key values. String and binary sort keys are limited to 1024 bytes; partition keys are limited to 2048 UTF-8 bytes. Numeric values are validated against DynamoDB's 38-significant-digit and exponent constraints without conversion through floating point or decimal. Binary values are defensively copied.

Missing or inactive tenant context fails closed with `TenantIsolationException`. The resolver is a key-isolation primitive, not authorization. Applications must still authorize tenant access at service boundaries; pooled AWS deployments should additionally consider IAM `dynamodb:LeadingKeys` policies.

## Native document persistence (DDB-03)

The provider exposes a point-oriented document repository without imposing a CLR reflection mapper or a universal table layout. The consuming application supplies an explicit `IDynamoDbDocumentSerializer<T>`, and configures the existing table's primary-key attributes:

```csharp
var table = new DynamoDbTableDefinition(
    tableName: "Orders",
    partitionKeyAttributeName: "pk",
    sortKeyAttributeName: "sk");

var repository = new DynamoDbDocumentRepository<OrderDocument>(
    dynamoDbClient,
    tenantKeyResolver,
    table,
    orderDocumentSerializer);
```

Repository methods accept an application logical partition key and optional typed sort key. The repository resolves the tenant-scoped physical partition key internally; callers never pass a tenant identifier or physical key.

- `CreateAsync` conditionally inserts and starts at version 1. Duplicate keys raise `DynamoDbDocumentAlreadyExistsException`.
- `GetAsync` performs a point read and returns null when no item exists. Strongly consistent reads can be requested for the base table.
- `ReplaceAsync` replaces the complete document and increments its version only if the expected version matches.
- `DeleteAsync` requires the expected version.
- Conditional replace/delete failures raise `DynamoDbConcurrencyException`. The provider does not claim to distinguish missing items from stale versions when DynamoDB's conditional failure does not provide that distinction.

The provider reserves `__franz_version` and the configured primary-key attribute names. Serializers must not emit those attributes. Table creation and partial updates are outside the current provider contract. The serializer contract is explicit and application-owned; no runtime reflection mapping is performed by the provider.

## Mapping and Native AOT roadmap (DDB-06)

The approved DDB-06 design preserves `IDynamoDbDocumentSerializer<T>` as the single runtime serialization contract. Hand-written serializers remain fully supported and do not require analyzer registration.

The optional `Franz.Common.DynamoDB.Generators` analyzer generates implementations of that contract using compile-time symbol analysis and direct typed code. Reference it as an analyzer alongside `Franz.Common.DynamoDB` and annotate document classes with `[DynamoDbDocument]`. It will be DynamoDB-specific: the generic `Franz.Common.Mapping` object-to-object mapper will not acquire `AttributeValue`, table-key or persistence semantics. The runtime `Franz.Common.DynamoDB` package will not reference compiler tooling or the generator package. Generated and manual serializers will be interchangeable at the existing repository boundary.

The initial generator supports strings, booleans, integral/floating-point/decimal numbers, Guid, UTC DateTime, DateTimeOffset, enums and byte arrays; nullable values/references; explicit property names, ignored/required properties, constructor-bound immutable classes/records, init-only members and statically constructed custom converters. Unsupported shapes, duplicate persisted names, invalid converters and ambiguous constructors produce stable compile-time diagnostics; no reflection fallback or lossy conversion is permitted. Nested documents, explicit sets and explicit polymorphism remain DDB-06C follow-up checkpoints. Ordered lists/arrays and string-keyed dictionaries are supported by the current generator checkpoint. Repository-owned primary-key and `__franz_version` attributes remain outside serializer control.

DDB-06 also adds a trimmed Native AOT smoke executable that validates the AWS SDK client registration and representative manual/generated serializer execution path. A successful smoke test qualifies only the exact exercised path. It does not establish package-wide database-provider AOT compatibility, and database AOT remains deferred.

See [DynamoDB Provider Architecture](../../Docs/Architecture/dynamodb-provider.md) and the [DDB-06 architecture decision](../../Docs/Architecture/dynamodb-mapping-aot-decision.md) for the approved design, generator boundary, validation matrix and acceptance criteria.
## Native query and pagination (DDB-04)

Use a typed sort-key condition and a host-provided continuation-token key provider to query one tenant-scoped base-table partition:

```csharp
var repository = new DynamoDbDocumentRepository<OrderDocument>(
    dynamoDbClient,
    tenantKeyResolver,
    tableDefinition,
    orderSerializer,
    continuationTokenKeyProvider);

var page = await repository.QueryAsync(new DynamoDbQueryRequest(
    logicalPartitionKey: "orders",
    sortKeyCondition: DynamoDbSortKeyCondition.BeginsWith("ORDER#"),
    pageSize: 100,
    scanIndexForward: true),
    cancellationToken);

if (page.ContinuationToken is not null)
{
    var nextPage = await repository.QueryAsync(new DynamoDbQueryRequest(
        logicalPartitionKey: "orders",
        sortKeyCondition: DynamoDbSortKeyCondition.BeginsWith("ORDER#"),
        pageSize: 100,
        scanIndexForward: true,
        continuationToken: page.ContinuationToken),
        cancellationToken);
}
```

Supported sort-key operators are equality, less-than, less-than-or-equal, greater-than, greater-than-or-equal, BETWEEN and string begins_with. Query page size is bounded from 1 to 1000. Optional filter expressions use separate expression-name and expression-value maps; filters are post-query and do not replace partition/sort-key conditions.

`QueryAsync` performs exactly one DynamoDB Query operation. An empty page may still carry a continuation token when a filter removes all evaluated items. Continue until the token is null; do not stop based only on an empty `Items` collection.

Continuation tokens are authenticated with HMAC-SHA256 and bound to the tenant-resolved partition and query shape. The host must implement `IDynamoDbContinuationTokenKeyProvider` using stable key material of at least 32 bytes, shared across instances. DDB-04 tokens do not currently expire, so retain historical keys indefinitely unless the application intentionally revokes outstanding tokens by removing the old key. Store keys in the host's secret manager; never hard-code them. Tampered, malformed or query-mismatched tokens are rejected.

DDB-04 deliberately supports the configured base table only. Secondary-index querying is deferred until tenant-safe index key and write contracts are established. Query does not use Scan as a fallback.
