# DynamoDB Provider Architecture

## Status

DDB-01 establishes the provider package boundary, AWS SDK client registration and a repeatable ExtendDB integration fixture. It does not yet provide document persistence abstractions.

The provider is greenfield. Its design must preserve DynamoDB-native semantics rather than emulate relational EF Core behavior.

## Package ownership

| Concern | Owner |
|---|---|
| DynamoDB SDK client and AWS configuration | Franz.Common.DynamoDB |
| Tenant execution context | Franz.Common.MultiTenancy |
| Tenant-aware key resolution (future checkpoint) | Franz.Common.DynamoDB |
| Explicit document serialization (future checkpoint) | Franz.Common.DynamoDB |
| Application access patterns and table/key design | Consuming application |
| Local DynamoDB-compatible integration service | Test infrastructure only |
| AWS-managed-service contract validation | Separately gated integration environment |

The provider must not depend on EF Core, MongoDB, Cosmos DB, Messaging, or concrete business domains. Provider-native operations remain inside this package. Common contracts may be reused only when their semantics match DynamoDB.

## SDK and client lifecycle

Use AWS SDK for .NET V4 and the low-level IAmazonDynamoDB API as the provider foundation. This keeps request and response behavior explicit, avoids imposing a reflection-based object-persistence model, and retains access to DynamoDB-native operations.

AddFranzDynamoDb(IConfiguration) reads the standard AWS configuration section, registers the default AWS options, and registers IAmazonDynamoDB through AWSSDK.Extensions.NETCore.Setup. The AWS SDK registers service clients as singletons; clients are thread-safe and relatively expensive to construct. Applications must reuse the registered client rather than create clients per request.

Production hosts should use the normal AWS credential provider chain (workload identity, role credentials, profile or other supported SDK provider). Credentials must not be stored in source control or embedded in application configuration.

A local endpoint override is supported through the AWS ServiceURL setting for development and tests. The provider does not introduce custom credential handling or production behavior based on emulator detection.

## Local integration environment

The integration suite uses the official extenddb/extenddb-dev:0.1.12 image pinned by its multi-architecture digest:

    docker.io/extenddb/extenddb-dev@sha256:bc698ac0eaa45b70d36620e60834c599b0eb2f0331da19cf5623d3e9a95603fd

The container exposes DynamoDB's wire protocol on port 18080, uses AWS Signature Version 4, and is configured with EXTENDDB__STORAGE__SQLITE__PATH=:memory: for isolated test state. Testcontainers maps the container port to an ephemeral host port. Tests use the documented development credential pair and a local AWS Region value.

ExtendDB is an independently maintained DynamoDB-compatible adapter, not the DynamoDB managed service. It provides a useful SDK-level integration target, but documented behavioral differences mean it cannot prove all service guarantees. It is not to be used in production or exposed on shared networks: the development image uses plain HTTP and does not provide production access control.

Any behavior whose correctness depends on AWS-managed-service semantics must receive a separately gated AWS contract test before being advertised as supported.

## DDB-01 contract

The first integration test establishes only these behaviors:

1. AWS configuration is read from the standard AWS section.
2. ServiceURL, Region and local SigV4 credentials are honored.
3. IAmazonDynamoDB is registered once and reused as a singleton.
4. The SDK client can execute ListTables against the local DynamoDB-compatible endpoint.

No document repository, key schema, tenant partitioning, table lifecycle, transaction, query or AOT guarantee is implied by DDB-01.

## Native data-model constraints

Future persistence APIs must preserve DynamoDB's actual model:

- Partition keys and optional sort keys define primary access paths.
- Query operations are designed around partition-key conditions; scans must not become a hidden fallback for repository lookups.
- Secondary indexes are explicit access paths with their own projection and consistency limitations.
- Conditional expressions are the native mechanism for atomic compare-and-set and optimistic concurrency.
- Transactions are explicit, bounded operations with service-defined limits and cannot target the same item more than once within a transaction.
- Batch write operations are not atomic and can return unprocessed items; callers must be able to observe and handle partial completion.
- Read consistency must be explicit where the service offers a choice.

The framework must not silently choose a universal table-per-entity or single-table design. Applications own their access patterns; the provider supplies tested primitives and enforces tenant boundaries.

Tenant-owned data must use validated server-side tenant context. The framework must not accept a caller-selected tenant identifier as authority or assume that a single tenant partition key is a safe universal distribution strategy. The exact tenant-aware key contract is deferred to DDB-02 and must be established through tests before public API approval.

## Test-driven checkpoint sequence

| Checkpoint | Test-first scope | Production scope |
|---|---|---|
| DDB-01 | Client registration, singleton lifetime, ExtendDB connectivity | AWS SDK V4 DI bootstrap |
| DDB-02 | Tenant-aware key construction, isolation and collision cases | Explicit key contracts and tenant resolver |
| DDB-03 | Conditional create/read/update/delete and stale-version behavior | Native document persistence primitives |
| DDB-04 | Partition queries, sort conditions, index access and continuation | Query and pagination contracts |
| DDB-05 | Transaction atomicity, duplicate target validation, partial batch behavior | Transaction and batch primitives |
| DDB-06 | Manual mapping and trimmed/AOT smoke consumers | Serialization contract and generator feasibility |

Each checkpoint starts with executable tests, records the expected red result, implements the minimum production change, then validates the targeted suite and required cross-cutting gates. No later checkpoint is pulled forward to make an early API appear complete.

## Native AOT

DDB-01 makes no package-wide Native AOT claim. AWS SDK V4's DI integration has AOT-oriented improvements, but that does not prove that every DynamoDB operation, serialization path or consumer model is trim-safe. AOT qualification is deferred until the explicit serialization and persistence contracts exist. Prefer source-generated or manually registered metadata over runtime reflection when mapping is introduced.

## References

- [AWS SDK for .NET V4 dependency injection](https://docs.aws.amazon.com/sdk-for-net/v4/developer-guide/net-dg-config-netcore.html)
- [ExtendDB setup](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ExtendDB.html)
- [ExtendDB container startup](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ExtendDB.Starting.html)
- [ExtendDB request signing](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ExtendDB.Credentials.html)
- [ExtendDB application endpoint configuration](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ExtendDB.Endpoint.html)
- [ExtendDB release 0.1.12 and image digest](https://github.com/ExtendDB/extenddb/releases/tag/v0.1.12)
