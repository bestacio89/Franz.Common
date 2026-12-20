# DynamoDB Provider Architecture

## Status

DDB-01 establishes the provider package boundary, AWS SDK client registration and a repeatable ExtendDB integration fixture. DDB-02 adds typed primary-key values and tenant-aware partition-key resolution. DDB-03 adds explicit document serialization, tenant-resolved point persistence and optimistic concurrency. DDB-04 adds tenant-scoped base-table Query and authenticated pagination. DDB-05 adds native version-aware transactions and explicitly non-atomic batch deletion. DDB-06 is approved: it adds an optional DynamoDB-specific incremental source generator while preserving manual serializers, plus a narrowly scoped AWS SDK/client/serializer Native AOT smoke application. DDB-06A, DDB-06B and DDB-06C are merged and CI-verified. DDB-06D adds the AOT smoke executable, analyzer-only package validation, diagnostic release-tracking governance and release-workflow validation; its CI acceptance remains pending.

The provider is greenfield. Its design must preserve DynamoDB-native semantics rather than emulate relational EF Core behavior.

## Package ownership

| Concern | Owner |
|---|---|
| DynamoDB SDK client and AWS configuration | Franz.Common.DynamoDB |
| Tenant execution context | Franz.Common.MultiTenancy |
| Tenant-aware key resolution | Franz.Common.DynamoDB |
| Explicit document serialization contract | Franz.Common.DynamoDB |
| Concrete document serializer implementation | Consuming application |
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

### Tenant-aware key contract (DDB-02)

Tenant-owned keys are derived exclusively from the validated `ITenantExecutionContextAccessor.Current` supplied by `Franz.Common.MultiTenancy`. The caller supplies only the application-defined logical partition component and optional typed sort key; it cannot provide or override the tenant identifier.

The physical partition key is `TENANT#{tenant-guid:D}#PARTITION#{base64url(utf8(logical-partition-key))}`. The logical component is encoded using strict UTF-8 followed by unpadded Base64URL. This is reversible and prevents delimiter characters from producing ambiguous composite keys. The application owns the logical partition strategy and may use multiple logical partitions per tenant to distribute traffic.

`DynamoDbItemKey` represents a string partition key and optional typed sort key. `DynamoDbKeyValue` supports string, number and binary values. String and binary sort keys are limited to 1024 bytes; partition keys are limited to 2048 UTF-8 bytes. Numeric input retains its original invariant representation and is validated for at most 38 significant digits and adjusted exponent range -130 through 125. Binary input and output are defensively copied.

The resolver requires a present context, a non-empty tenant ID and an active tenant at resolution time. Missing or inactive context fails closed with `TenantIsolationException`. The default accessor and resolver are scoped registrations, and `TryAddScoped` preserves a host-provided accessor.

This resolver is a tenant-key isolation primitive, not authorization. Application boundaries must still authorize tenant access. Pooled AWS deployments should consider IAM `dynamodb:LeadingKeys` policies as defense in depth; key prefixing alone is not authorization.

### Native document persistence contract (DDB-03)

`DynamoDbTableDefinition` describes an existing table name and its partition/sort-key attribute names. The provider does not create tables or infer schemas. The reserved numeric version attribute is `__franz_version`; serializers cannot emit or override the configured primary-key attributes or this version attribute.

`IDynamoDbDocumentSerializer<T>` is an explicit application-owned mapping contract. It converts a document to a fresh `Dictionary<string, AttributeValue>` and deserializes a read-only attribute dictionary. The provider does not inspect CLR members, invoke runtime reflection mapping, or require a source generator. The serializer owns document-specific mapping; the repository owns physical key and version metadata.

`DynamoDbDocumentRepository<T>` accepts only a logical partition component and optional typed sort key. It resolves the physical tenant key internally through `DynamoDbTenantKeyResolver`; callers cannot supply physical partition keys or tenant identifiers. The returned `DynamoDbDocument<T>` carries the deserialized value, resolved key and persisted version.

The repository exposes four point operations:

- `CreateAsync` uses conditional `PutItem` and starts the version at 1. A conditional conflict becomes `DynamoDbDocumentAlreadyExistsException`; the existing item is never overwritten.
- `GetAsync` uses `GetItem` with the complete primary key and returns null for a missing item. Strong consistency is an explicit option for base-table reads.
- `ReplaceAsync` replaces the complete serialized document and atomically increments the version only when the stored version equals the caller's expected version. It does not upsert or perform a read-before-write check.
- `DeleteAsync` deletes only when the stored version equals the caller's expected version.

Conditional replace/delete failures become `DynamoDbConcurrencyException`. DynamoDB does not establish from that failure alone whether the item is missing or its version is stale, so the provider deliberately does not perform a racy follow-up read or claim to distinguish those cases. Unrelated AWS service exceptions are allowed to propagate. All SDK operations propagate the supplied cancellation token. No operation uses Scan or table provisioning.

### Native query and authenticated pagination (DDB-04)

`DynamoDbDocumentRepository<T>.QueryAsync` executes one native DynamoDB `QueryAsync` request against the configured base table. The caller supplies an application logical partition key; the repository resolves the physical tenant partition from the active execution context. The API does not accept a physical partition key, index name or arbitrary key-condition expression.

`DynamoDbQueryRequest` supports a required logical partition key, optional typed sort-key condition, bounded page size (1–1000), sort direction, base-table consistency preference, optional filter expression and its expression-name/value maps, and an optional opaque continuation token. Sort-key conditions are limited to equality, less-than, less-than-or-equal, greater-than, greater-than-or-equal, BETWEEN and begins_with. Range bounds must use the same DynamoDB scalar type; begins_with is string-only.

The repository constructs the partition equality expression and optional sort-key expression using provider-generated aliases and values. Filter expressions are evaluated by DynamoDB after key selection and do not reduce the read capacity consumed. Filter aliases and values are supplied separately and cannot override provider-reserved placeholders. No Scan fallback exists.

Each call returns one `DynamoDbQueryPage<T>` containing documents, resolved keys, persisted versions and an optional continuation token. The repository does not automatically fetch subsequent pages. It preserves `LastEvaluatedKey` even when DynamoDB returns an empty filtered page; an empty `Items` collection is not treated as end-of-query when continuation state exists. Query results preserve DynamoDB sort-key ordering and honor `ScanIndexForward`.

Continuation tokens are versioned, opaque payloads authenticated with HMAC-SHA256. They contain the scalar `LastEvaluatedKey`, key identifier and a fingerprint of the table, tenant-resolved physical partition, key condition, filter expression and maps, page size, sort direction and consistency. Signature validation uses constant-time comparison. Malformed, unsupported, tampered or query-mismatched tokens fail before a DynamoDB request.

The host must register an `IDynamoDbContinuationTokenKeyProvider` and supply stable HMAC key material of at least 256 bits. `CurrentKeyId` identifies the key used to issue new tokens; `GetKeyAsync` must resolve both the current key and retained historical keys until tokens issued with them have expired. Keep key material in the host's secret-management system, share it across application instances, and rotate it deliberately. The provider does not generate, persist or distribute secrets. Losing a historical key invalidates tokens signed with it; this is a pagination continuity failure, not a data consistency failure.

DDB-04 intentionally supports only the base table. GSI/LSI query support is deferred until the framework has a tenant-safe secondary-index key contract and write path. Strongly consistent reads are valid for the base table; secondary-index consistency rules are therefore not part of this checkpoint.

## Test-driven checkpoint sequence

Tests are added to the existing Franz.Common.DynamoDB.Tests project in the same checkpoint as the behavior they specify. Each checkpoint follows this sequence:

1. Add executable tests first and run the narrowest relevant test filter.
2. Capture the expected red result. A test must fail because the specified behavior is not implemented, not because of compilation, container startup, test discovery or infrastructure errors.
3. Implement the minimum production contract required by those tests.
4. Run the focused tests to green, then the database suite and impact-selected cross-cutting gates.
5. Update this document and package README when the public behavior or operational constraints change.

Do not check in a permanently failing test project, speculative test files excluded from compilation, or placeholder tests that only assert constants. Tests for future checkpoints are specified below as acceptance contracts; their executable classes are introduced incrementally so each checkpoint retains a usable red/green signal.

### DDB-01 — AWS client registration and integration foundation

**Unit tests**

- Null service collection throws ArgumentNullException with parameter name services.
- Null IConfiguration throws ArgumentNullException with parameter name configuration.
- Registration returns the original IServiceCollection to preserve fluent composition.
- Registration adds an IAmazonDynamoDB service descriptor.

**ExtendDB integration tests**

- The standard AWS configuration section supplies the configured Region and ServiceURL.
- SigV4 local credentials are accepted by the local endpoint.
- Repeated resolution from one root provider returns the same IAmazonDynamoDB instance.
- The client successfully executes ListTablesAsync against the configured endpoint.
- A fresh ephemeral ExtendDB instance has no tables before any test provisions one.

**Infrastructure invariants**

- Image reference is pinned by digest, never latest.
- Host port is dynamically mapped; tests use IContainer.Hostname and GetMappedPublicPort.
- Readiness is bounded using the Testcontainers wait-strategy options callback.
- Container disposal occurs even when assertions fail.
- Unit tests do not start a container.

### DDB-02 — Tenant-aware key model

**Key value tests**

- Partition-only and partition-plus-sort key values preserve exact input values.
- Null, empty, whitespace-only and invalid DynamoDB key values are rejected consistently.
- Key lengths and allowed scalar key types follow DynamoDB constraints.
- Key construction is deterministic for the same tenant and logical key.
- Different tenant identifiers cannot produce the same tenant-scoped key for an identical logical key.
- Composite-key encoding is unambiguous: delimiter-like input values cannot collide through concatenation.
- Sort-key ordering is preserved and does not depend on current culture or machine locale.
- Key serialization round-trips without losing type or value information.

**Tenant resolver tests**

- A valid tenant execution context is required for tenant-owned key resolution.
- Missing tenant context fails closed; no default, empty or ambient fallback tenant is invented.
- An invalid or unvalidated tenant context is rejected.
- The caller cannot override the tenant identifier independently of the trusted execution context.
- Two tenants resolving the same logical document key receive distinct partition-key values.
- Non-tenant/global keys require an explicit separate contract rather than bypassing tenant checks.
- Resolver behavior is deterministic across process cultures and repeated calls.

**Architecture tests**

- DynamoDB package depends on MultiTenancy but not EF Core, MongoDB, Cosmos DB or Messaging.
- Tenant key resolution does not introduce tenant-specific logic into Franz.Common.Business.

### DDB-03 — Native document persistence

**Contract and table definition**

- `IDynamoDbDocumentSerializer<T>` explicitly maps application documents to DynamoDB attributes; no runtime reflection mapper is introduced.
- `DynamoDbTableDefinition` requires explicit table and primary-key attribute names and never provisions a table.
- The provider reserves `__franz_version` and the configured primary-key attributes; serializer collisions fail before an SDK request.
- `DynamoDbDocument<T>` returns the document, resolved physical key and persisted version.
- Repository methods accept logical partition keys and resolve tenant identity internally through the validated tenant execution context.
- Sort-key presence and type are checked against the configured table definition.

**Create and read tests**

- Create inserts an item using conditional `PutItem` and initializes version 1.
- Duplicate create raises `DynamoDbDocumentAlreadyExistsException` and does not overwrite the existing item.
- Point read uses the complete primary key and returns null for a missing item.
- Tenant-scoped reads cannot return another tenant's item even when logical partition and sort keys match.
- Consistent reads are passed explicitly to base-table `GetItem`.
- Persisted version metadata is validated before deserialization; malformed or missing versions fail closed.
- The serializer receives document attributes without provider-owned key/version attributes.

**Replace and delete tests**

- Replace performs a complete document replacement; partial attribute updates are not implied.
- Replace increments the version atomically only when the expected version matches.
- Replace never upserts a missing item.
- Delete requires the expected persisted version.
- Conditional replace/delete failures raise `DynamoDbConcurrencyException`; the provider does not claim to distinguish missing items from stale versions using a racy follow-up read.
- Duplicate-create conflicts are distinct from optimistic-concurrency failures.
- Unrelated AWS service exceptions propagate unchanged.
- CancellationToken is propagated through every SDK operation.
- No operation silently falls back to Scan or provisions tables.

### DDB-04 — Query and pagination

**Query semantics**

- Query requires a partition-key equality condition.
- Sort-key equality, range, prefix and supported comparison operators map to the correct DynamoDB expressions.
- Query uses the requested table or explicitly configured index.
- Index names are validated and are never inferred from arbitrary caller strings.
- Filter expressions are applied after key selection and are not represented as key conditions.
- Empty result pages with a non-empty LastEvaluatedKey continue pagination.
- Query result ordering follows DynamoDB sort-key semantics.
- Query never falls back to a table scan when key conditions are missing or invalid.

**Continuation state**

- First page has no incoming continuation state.
- A returned LastEvaluatedKey is encoded into an opaque continuation token.
- A subsequent page sends the exact decoded ExclusiveStartKey.
- Tokens round-trip composite keys and supported DynamoDB scalar types.
- Malformed, truncated, unsupported-version and tampered tokens are rejected.
- A token cannot be reused with a different table, index, partition-key query or incompatible query shape.
- Page-size limits are validated and cannot exceed service constraints.
- CancellationToken is propagated across all pages.
- Pagination does not duplicate or omit items when the service returns continuation state.

### DDB-05 — Transactions and batch operations

**Transactions**

- DynamoDbTransactionRequest accepts 1–100 operations and rejects empty or oversized requests before SDK execution.
- The current repository transaction is scoped to its configured table and one injected AWS client/Region/account context; it cannot compose arbitrary table or client contexts.
- Every operation resolves its physical partition from the current validated tenant execution context.
- A transaction cannot target the same physical item more than once, including a ConditionCheck paired with a write to that item.
- Create uses a conditional Put that requires the primary-key item to be absent and initializes __franz_version to 1.
- Replace uses a conditional Put against the expected __franz_version and increments it atomically.
- Delete requires the expected __franz_version.
- ConditionCheck accepts an explicit application-owned condition expression and expression maps; provider-reserved placeholders are rejected.
- A conditional failure rolls back every operation in the transaction.
- Optional ClientRequestToken values are limited to 1–36 characters; the AWS service owns idempotency behavior and its time window.
- CancellationToken is propagated. Native AWS transaction exceptions, including ordered CancellationReasons, propagate without flattening or reclassification.
- DynamoDB enforces aggregate transaction payload size; the provider does not use an approximate local byte estimator.
- Transaction semantics do not pretend to provide relational EF Core change tracking or a generic UnitOfWork.

**Batch operations**

- DDB-05 exposes delete-only BatchWriteItem through BatchDeleteAsync; Batch Put is intentionally excluded because BatchWriteItem cannot condition writes on __franz_version and would weaken DDB-03 optimistic concurrency.
- A batch delete accepts 1–25 unique tenant-resolved physical item targets and rejects duplicates before SDK execution.
- BatchDelete is explicitly unconditional and non-atomic. It does not provide optimistic concurrency and may succeed when an item is already absent.
- UnprocessedItems are mapped back to the original logical delete operations and returned; unknown or malformed response items fail closed rather than being silently discarded.
- DynamoDbBatchDeleteResult distinguishes requested, processed and unprocessed counts and exposes IsComplete.
- The provider does not retry automatically. A caller may resubmit only the returned UnprocessedOperations; already processed deletes are not included.
- CancellationToken is propagated to BatchWriteItem.
- Batch operations are never described or tested as atomic; conditional writes are not emulated through BatchWriteItem.

### DDB-06 — Mapping and Native AOT qualification (approved design; DDB-06A/B/C complete; DDB-06D active)

### DDB-06C implementation progress

DDB-06C is merged and CI-verified. The generator emits ordered lists/arrays as DynamoDB L attributes, string-keyed dictionaries and explicitly annotated nested documents as M attributes, and opt-in native sets as SS/NS/BS. Set metadata is accepted only for HashSet<T>, ISet<T> and IReadOnlySet<T> with non-nullable string, enum, numeric or byte[] elements. Empty sets, null members, duplicate logical values and non-finite floating-point values are rejected. Binary set values use byte-content equality and defensive copies. Closed interface polymorphism is implemented through explicit discriminator metadata and a closed set of sealed derived document types. Unknown runtime types and persisted discriminators fail closed. Nested serializers are reused through generated static readonly fields. The final package-consumption, manual/generated parity, ExtendDB integration and isolated NuGet consumer checks passed in CI run 50681720252 (12/12 jobs).

**Architecture decision**

The mapping boundary is deliberately split:

- `Franz.Common.Mapping` owns CLR object-to-object mapping. Its generated `IMapper<TSource, TDestination>` contract and existing manual mapping support remain independent of persistence providers.
- `Franz.Common.DynamoDB` owns DynamoDB document serialization through `IDynamoDbDocumentSerializer<T>`. This contract maps application documents to and from AWS `AttributeValue` structures and remains the runtime provider boundary.
- DynamoDB-specific source generation belongs in a separate analyzer package, `Franz.Common.DynamoDB.Generators`. It generates implementations of the existing serializer contract; it does not replace or extend the generic object mapper with DynamoDB-specific behavior.
- The runtime `Franz.Common.DynamoDB` package must not depend on compiler tooling or the generator assembly. Consumer projects reference the generator as an analyzer.
- Generated and hand-written serializers are interchangeable at the existing repository boundary. Manual serializers remain a supported first-class path when generation is disabled, unavailable or unsuitable.
- The generator must use compile-time symbol analysis and emit direct typed code. It must not use runtime reflection for member discovery, construction or conversion.
- Unsupported or ambiguous document shapes produce deterministic compile-time diagnostics. No silent reflection fallback, lossy conversion or implicit serializer substitution is permitted.
- The initial generator scope is intentionally bounded to a documented set of CLR and DynamoDB attribute types. Any expansion requires explicit tests and diagnostics; it must not infer unsupported collection/set/null semantics.
- Provider-owned primary-key and `__franz_version` metadata remain exclusively controlled by `DynamoDbDocumentRepository<T>`. Generated serializers cannot write or override those attributes.

This decision avoids forcing DynamoDB's typed attribute model through `Franz.Common.Mapping`, while preserving the framework's existing manual-plus-generated mapping philosophy. It also keeps the runtime provider domain-agnostic and independent from compiler tooling.

**Manual mapping**

- Explicit serializers map supported CLR values to DynamoDB AttributeValue values.
- Null, boolean, string, binary, number, list, map and set representations round-trip correctly where supported.
- Numeric conversion is invariant-culture and preserves supported precision.
- Unsupported CLR shapes fail with actionable diagnostics rather than lossy string conversion.
- Unknown attributes follow an explicit preservation/ignore/reject policy.
- Empty string/binary/set behavior follows DynamoDB service constraints.
- Nested collections and null values are covered.
- Manual serializers remain usable without source-generator registration.

**Generated mapping compatibility**

- Generated serializers match the manual serializer contract for equivalent documents.
- Generator diagnostics identify unsupported types at compile time.
- Generated code does not use runtime reflection for member discovery or construction.
- Explicit manual mapping remains available when generation is disabled or unsupported.
- Generated mapping does not introduce a dependency from the runtime provider package back to compiler tooling.

**AOT and trimming**

- Add `tests/Franz.Common.DynamoDB.AotSmokeTest` as a minimal consumer executable with `PublishAot`, trimming and trim analysis enabled; linker warnings in the supported path are treated as errors.
- The smoke app registers `IAmazonDynamoDB` through `AddFranzDynamoDb`, exercises both a generated composite serializer and a hand-written serializer, and executes `ListTablesAsync` against a one-request local HTTP endpoint without requiring a live AWS account or managed DynamoDB resource.
- The test validates the client construction/DI path and the serializer pipeline only. It is not a database-provider AOT qualification and does not prove all SDK operations, AWS service behaviors or arbitrary consumer models are AOT-safe.
- Publish with PublishAot and trimming enabled completes without unexplained warnings.
- The native executable runs the smoke scenario.
- No unbounded reflection, dynamic assembly loading or runtime generic construction is introduced by the supported path.
- AWS SDK warnings are recorded and classified; they are not hidden with broad warning suppression.
- AOT support is claimed only for the exact operations exercised by the smoke application.

### AWS-managed-service contract suite

ExtendDB remains the default local integration target. A separately gated AWS suite is required for behavior whose service semantics cannot be faithfully verified by ExtendDB, including transaction contention/cancellation details, IAM/LeadingKeys tenant enforcement, service-specific conditional failures, secondary-index consistency and other documented compatibility gaps.

AWS contract tests must use an isolated account/role and unique resource namespace, provision only the resources required by the test, clean them up deterministically, and never run implicitly on every developer build. No production code path may branch based on emulator detection.

## Native AOT

DDB-03 made no package-wide Native AOT claim. DDB-06's approved smoke app will qualify only the exact AWS SDK client registration and serializer execution path it exercises. A successful smoke publish does not establish database-provider AOT compatibility or guarantee arbitrary AWS SDK operations and consumer models are trim-safe. Database AOT remains explicitly deferred. Prefer manual or generated serialization metadata; keep the runtime provider independent of compiler tooling.

## Decision record

See [DDB-06 — DynamoDB Document Mapping and Native AOT Qualification](dynamodb-mapping-aot-decision.md) for the approved decision, rationale, consequences and acceptance criteria.

## References

- [AWS SDK for .NET V4 dependency injection](https://docs.aws.amazon.com/sdk-for-net/v4/developer-guide/net-dg-config-netcore.html)
- [ExtendDB setup](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ExtendDB.html)
- [ExtendDB container startup](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ExtendDB.Starting.html)
- [ExtendDB request signing](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ExtendDB.Credentials.html)
- [ExtendDB application endpoint configuration](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ExtendDB.Endpoint.html)
- [ExtendDB release 0.1.12 and image digest](https://github.com/ExtendDB/extenddb/releases/tag/v0.1.12)
- [Testcontainers wait strategies](https://dotnet.testcontainers.org/api/wait_strategies/)
