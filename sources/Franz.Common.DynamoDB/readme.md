# Franz.Common.DynamoDB

> Native AWS DynamoDB client integration for Franz.Common applications.

## Overview

Franz.Common.DynamoDB provides the AWS SDK V4 low-level DynamoDB client and standard dependency-injection registration for .NET 10 applications. It establishes a provider boundary without introducing relational persistence abstractions or coupling to other database providers.

## Current capability boundary

DDB-01 provides AWS SDK V4 client registration. DDB-02 adds a typed DynamoDB primary-key model and tenant-aware partition-key resolution. DDB-03 adds explicit document serialization, tenant-resolved point persistence and optimistic concurrency. DDB-04 adds tenant-scoped base-table Query and authenticated pagination. Secondary-index queries, transactions, batch operations, table provisioning and generated mapping remain out of scope.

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

The provider reserves `__franz_version` and the configured primary-key attribute names. Serializers must not emit those attributes. Table creation, query/pagination, partial updates, transactions, batch operations and source-generated mapping belong to later checkpoints. The serializer contract is explicit and application-owned; no runtime reflection mapping is performed by the provider.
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
