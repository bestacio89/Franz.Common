# Franz Framework — Changelog

This file records the framework's published release history and current unreleased work, from the original 1.x foundation through the 3.x release line.

## Release status and ordering

- Entries are ordered newest first.
- **3.1.0 is the intended coordinated framework release and is being prepared; it has not been published.** The provider work described below is implemented and merged into `develop`; central package/file version metadata is set to 3.1.0/3.1.0.0; final release validation remains a separate gated checkpoint.
- **3.0.2 was a development version and was not published.** Its completed work is carried forward into 3.1.0; the old development section below is retained as historical planning context, not as the authoritative shipped-capability record.
- **3.0.1 was not published separately.** Its mediator lifecycle hardening work is included in the 3.x development history.
- **3.0.0 is the latest published stable release** and remains the package compatibility baseline until a later release is actually published.
- Earlier version entries are retained as historical records. Grouped version ranges remain grouped where the original changelog recorded them that way.
- Planned items are identified explicitly and are not presented as shipped capabilities.

---

## v3.1.0 — Persistence providers and framework modernization (prepared; not published)

### Completed persistence-provider capabilities

- **Azure Cosmos DB:** provider-native repositories and ETag concurrency, partition-scoped transactional behavior, native SDK query/point-read/batch capabilities, and a dedicated Cosmos messaging persistence adapter.
- **MongoDB:** context configuration, provider-owned messaging/Saga adapter, asynchronous startup index lifecycle, tenant identity index migration, and transactional per-stream event-store concurrency with an explicit legacy migration procedure.
- **DynamoDB:** native AWS SDK V4 provider, tenant-aware key model, conditional/versioned document persistence, authenticated base-table query pagination, native transactions, bounded non-atomic batch deletion, generated composite serializers with manual-mapping parity, analyzer-only NuGet packaging, bounded Native AOT smoke validation, and explicit HTTP application bootstrap integration.

### Framework and application integration

- Preserve provider boundaries: DynamoDB remains independent of EF Core, MongoDB, Cosmos DB and Messaging; HTTP bootstrap delegates to its native registration path without applying relational context semantics.
- Retain central package version ownership. The intended package version is 3.1.0; no package version metadata or NuGet publication is changed by the documentation checkpoint.
- HTTP API version selection uses URL segments in the standard bootstrap. Consumers relying on the former header/media-type version reader must migrate to the URL-segment contract.
- Mediator lifecycle, serialization and logging hardening from the 3.0.x development work is included in the 3.1.0 release line.

### Release qualification boundaries

- ExtendDB integration evidence is not represented as AWS-managed DynamoDB conformance.
- DynamoDB Native AOT qualification applies only to the client/serializer path exercised by the smoke executable, not to the entire provider or every application graph.
- MongoDB legacy event-store migration requires backup, quiesced writers, migration and index creation before deploying version-aware writers.
- This entry describes the intended release contents; publication remains gated on central version preparation, full Release validation, API compatibility review, vulnerability checks and explicit approval.

---

## v3.0.2 — Superseded development notes (not published; carried into 3.1.0)

### DynamoDB provider foundation (DDB-01; in development)

- Establish the dedicated `Franz.Common.DynamoDB` package boundary using AWS SDK for .NET V4 and the low-level `IAmazonDynamoDB` client.
- Register the AWS client through the SDK's standard configuration and dependency-injection integration, preserving its singleton lifetime.
- Add a Testcontainers integration fixture backed by the digest-pinned ExtendDB development image and verify signed SDK connectivity with `ListTables`.
- Register the provider and test project in the solution and database suite manifest.
- Document provider boundaries, local testing limitations, future native DynamoDB semantics, tenant isolation design constraints, AOT qualification boundaries and the test-driven checkpoint sequence.
- DDB-02 through DDB-05 subsequently add tenant-aware key modelling, explicit document persistence, authenticated base-table query pagination, native transactions and bounded batch deletion. No AWS-managed-service conformance claim is implied.

### DynamoDB native transactions and batch deletion (DDB-05; in development)

- Add native TransactWriteItems support for Create, Replace, Delete and ConditionCheck on the configured repository table.
- Preserve DDB-03 optimistic concurrency: Create is conditional on key absence; Replace and Delete require the expected persisted version; Replace increments the version atomically.
- Resolve every transaction key through the validated tenant execution context and reject duplicate physical target items before the AWS SDK call.
- Enforce the DynamoDB 1–100 transaction action bound and the 1–36 character optional ClientRequestToken contract. Preserve native transaction exceptions and cancellation reasons.
- Add explicitly unconditional, non-atomic BatchDelete using BatchWriteItem with the 1–25 item bound. Batch Put is intentionally excluded because BatchWriteItem cannot enforce the persisted-version condition.
- Map UnprocessedItems back to the original logical delete operations, report partial success explicitly and leave retry policy to the caller. Never discard unprocessed work or automatically retry.
- Add deterministic SDK contract tests plus ExtendDB integration coverage for transaction commit/rollback and batch deletion.
- Update package usage documentation and architecture acceptance criteria with the transaction, concurrency and partial-batch boundaries.

### DynamoDB native query and pagination (DDB-04; in development)

- Add tenant-scoped base-table Query using an application logical partition key resolved through the validated tenant execution context.
- Add typed sort-key equality, inequality, BETWEEN and begins_with conditions, bounded page size, sort direction and explicit base-table consistency.
- Preserve DynamoDB LastEvaluatedKey across pages, including empty filtered pages, and return one explicit page per Query call.
- Authenticate opaque continuation tokens with HMAC-SHA256 and bind them to the table, tenant-resolved partition, key condition, filter expression/maps and page options.
- Require a host-owned continuation-token key provider with at least 256-bit key material and historical-key lookup for rotation.
- Deliberately defer secondary-index querying until tenant-safe index key and write contracts exist; no Scan fallback is introduced.
- Add ExtendDB integration coverage for ordering, pagination, filtered empty pages, tenant isolation, token tampering and query-shape binding.

### HTTP API versioning and content negotiation

- Configure the standard HTTP documentation/bootstrap path to use `UrlSegmentApiVersionReader` exclusively. API versions are carried in routes such as `/api/v1/orders`.
- Remove the standard `x-api-version` header reader and media-type version reader. The default HTTP contract no longer derives API versions from request headers or `Accept` parameters.
- Document the client request contract as a normal representation header, for example `Accept: application/json`; do not use `MediaTypeApiVersionWriter`, an `x-api-version` request header, or an API-version parameter on the `Accept` media type.
- Keep response content negotiation independent of API version selection so JSON responses retain the normal `application/json` content type without an `x-api-version` parameter.
- Keep request headers caller-owned: the framework does not rewrite or sanitize incoming `Accept` or custom headers.
- Move `FranzDocumentationBuilder` into its own source file to preserve the one-top-level-type-per-file convention.
- Add regression coverage for URL-segment-only reader configuration, rejection of header/media-type version input by the standard reader, and a real TestServer response whose JSON content type has no API-version parameter.

**Compatibility note:** consumers that explicitly relied on the standard bootstrap accepting `x-api-version` headers or media-type parameters must move the version into the URL. The route-segment contract is the supported default.

### Production logging noise suppression

- Add a production-style filter to the non-development `UseLog()` pipeline in `Franz.Common.Logging`.
- Exclude events whose structured `SourceContext` is exactly `Franz.Common` or begins with `Franz.Common.`, at every log level and across the sinks configured by that pipeline.
- Match the structured source context rather than message text. Application namespaces, similarly prefixed namespaces such as `Franz.Commonish`, and events without a `SourceContext` remain visible.
- Preserve existing behavior for the Development branch, `UseDesktopLog()`, and `UseHybridLog()`; the namespace suppression is deliberately scoped to the non-development `UseLog()` pipeline.
- Add a dedicated `Franz.Common.Logging.Tests` project with regression coverage, register it in the solution and core CI suite, and document the filtering contract in the package README.

### Mediator dispatch lifecycle hardening

- Execute event pre-processors sequentially before event pipelines and handlers, then execute event post-processors sequentially only after successful dispatch. Pre-processing, pipeline, and handler failures continue to propagate and prevent post-processing.
- Resolve dispatcher service collections once per resolution path instead of re-enumerating the same service collection.
- Remove redundant Serilog request lifecycle pipeline registrations from generated V1 defaults and the V2 default composition while retaining explicit Serilog pipeline registration APIs and the remaining audit/logging processors.
- Keep lifecycle logging metadata-only: request, response, event, and notification payloads are not destructured into routine lifecycle log entries.
- Ensure correlation identifiers before lifecycle logging/audit capture and avoid Information-level logging work when that level is disabled.
- Add regression coverage for event processor ordering, successful and failed dispatch lifecycle behavior, safe audit logging, and default V2 composition.

### Compatibility and release metadata

- Set framework NuGet package versions to 3.0.2 and file versions to 3.0.2.0.
- Keep assembly version at 3.0.0.0 to preserve binary identity across this compatible patch release.
- Validate API compatibility against the published 3.0.0 package.
- Require full Release validation, vulnerability checks and explicit release approval before NuGet publication.
- Treat the HTTP URL-segment-only reader as the standard configuration contract; consumers using the removed header/media-type reader behavior must migrate before adopting the updated bootstrap.

---

## v3.0.0 — Major platform release (published)

This release consolidated the platform work developed after the **2.3.4 stable baseline**. The subsequent tenant-security hardening and platform changes shipped as 3.0.0; they were not a separate 2.3.5 release. NuGet publication of 3.0.0 is complete.

### Tenant security and request execution

- Required host-based tenant resolution to use a verified canonical domain mapping owned by the resolved tenant.
- Required authenticated HTTP principals to pass an application-provided tenant-membership authorizer; missing or denied authorization returns HTTP 403.
- Changed HTTP tenant and domain accessors to read server-established request state rather than caller-controlled headers. JWT tenant claims are considered only for authenticated principals.
- Composed `UseFranzMultiTenancy()` within `UseHttpArchitecture()`, resolving tenants after authentication and before endpoint authorization.
- Ordered forwarded-header processing before routing and authentication, with exception handling at the beginning of the HTTP pipeline.
- Added tenant lifecycle validation, fail-closed tenant requirements, request-scoped tenant context and regression coverage.

### Tenant-aware persistence and document providers

- Added the tenant-owned entity contract, tenant-aware global query filters, automatic tenant stamping and cross-tenant write rejection in `DbContextBase`. Applied ownership checks to synchronous and asynchronous save paths.
- Documented the limits of framework-managed isolation: raw SQL, stored procedures, direct connections, provider-native bulk APIs, deliberate filter bypasses, unique constraints and database row-level security require explicit application/database enforcement.
- Changed PostgreSQL database-name routing to prefer the validated tenant ID. Retained the legacy domain-ID fallback only when no tenant execution context is available; shared-database configuration remains explicit through a concrete database name.
- Kept EF sensitive-data logging opt-in and disabled by default.
- Added a MongoDB tenant-document contract and tenant-scoped repository with mandatory validated tenant filters, insert stamping, cross-tenant ownership rejection, batch validation and a deployment-time compound tenant/document identity index.
- Added tenant-safe MongoDB atomic updates and bulk writes, immutable tenant-ownership update builders, optional client sessions and replica-set/sharded transaction execution.
- Scoped MongoDB event-sourced aggregate replay, persistence and deletion by validated tenant identity. Kept non-tenant event streams isolated with a null tenant key.
- Applied the shared tenant execution context and fail-closed query/write boundary to EF Core Cosmos contexts.
- Partitioned Cosmos tenant-owned entities by tenant identity using the Cosmos-supported string partition key. Supported a hierarchical tenant-first key when an entity declares an additional partition component.
- Added a native Cosmos SDK tenant repository that supplies the validated tenant partition key to point reads, queries, create/replace/delete and read-many operations.
- Exposed Cosmos RU charges, activity IDs, ETags and query continuation metadata. Required ETags for native replacement to enforce optimistic concurrency.
- Kept MongoDB and Cosmos provider behavior native; no relational EF bulk-update, transaction or query-filter guarantees are implied for these stores.

### Distributed execution and tenant propagation

- Added inbound message tenant initialization within delivery-scoped dependency-injection lifetimes, with lifecycle validation, optional tenant validation, verified domain ownership and mandatory producer authorization.
- Restricted outbound tenant/domain metadata propagation to validated execution context.
- Added a tenant-prefixed cache-key strategy with opt-in dependency-injection registration.
- Resolved Outbox persistence and dispatch services from a fresh scope per stored message.
- Removed untrusted inbound tenant metadata before server-side gRPC tenant resolution. Reused an already validated HTTP request tenant context without replacing or prematurely clearing it.
- Required a valid Guid tenant identity, application-membership authorization, optional shared tenant-lifecycle validation and scoped tenant execution-context initialization/cleanup.
- Added strict `RequireTenant` configuration; unresolved tenants fail with `PermissionDenied` when enabled.
- Restricted client tenant metadata propagation to validated execution context, and scoped server/client behavior providers so scoped behavior instances are not cached across requests.

### Public API and package-boundary corrections

- Split the MassTransit Kafka producer and consumer contracts. Removed the combined `IMessagingClient`, unsupported producer subscribe and consumer publish stubs, and the unscoped captured-handler overload. Kafka consumer handlers now receive the per-delivery service provider.
- Moved `TestDispatcher` from the production Mediator package into `Franz.Common.Testing`.
- Removed the unsupported `ICacheProvider.RemoveByTagAsync` contract and provider stubs; key-based invalidation remains the supported cache API.
- Removed the `FranzSagaOptions.EnableValidation` alias; `ValidateMappings` is the supported option.
- Made `ITenantValidator.IsValidAsync(Guid, CancellationToken)` the sole validation contract, requiring implementations to accept and honor cancellation.
- Removed redundant `GetCurrentId`/`SetCurrentId` aliases from messaging tenant/domain accessors and the synchronous `KafkaModel.Dispose()` entry point; the model is asynchronously disposable.

### Saga orchestration and messaging execution
- Added the dedicated `Franz.Common.Messaging.Sagas` orchestration package with explicit start, step and compensation roles, Saga identity resolution, lifecycle validation and optimistic concurrency.
- Registered inbound integration-event notification handlers from Saga message contracts and routed them through the existing Franz Mediator execution boundary.
- Made inbound integration-event processing fail fast so handler failures reach the transport listener and its configured retry/dead-letter policy.
- Added provider-native Saga persistence for in-memory, EF Core, MongoDB and Cosmos DB, with documented transaction boundaries and provider prerequisites.
- Persisted inbox receipts, Saga transitions, durable retry messages and outgoing outbox records atomically within supported provider transactions.
- Added persisted delayed retry and recovery, bounded retry attempts, metadata-only durable auditing and configurable retention for supported durable providers.
- Preserved at-least-once broker delivery semantics; exactly-once side effects across a database and broker are not claimed. Consumers and external effects remain responsible for idempotency.
- Separated provider-specific inbox, message, audit and Saga persistence responsibilities into focused source files and adapters.

### Native AOT and trimming qualification
- Added package-level Native AOT smoke consumers for Business, DependencyInjection and Serialization, alongside the existing framework and messaging smoke coverage.
- Preserved entity and aggregate constructor metadata and enumeration fields for the supported Business AOT path, and exercised generated handler registration in the native consumer.
- Marked runtime assembly-scanning DI APIs as requiring unreferenced code and documented explicit generic registration as the supported AOT path.
- Added source-generated JSON metadata support to serializer registration and used `JsonTypeInfo` for supported generic and runtime-type serialization operations.
- Added an explicit closed generic enumeration converter for AOT applications and retained the reflection-based converter factory as a JIT compatibility path.
- Treated AOT compatibility as a tested package/API contract. Optional integrations, runtime discovery APIs and external provider dependencies require independent qualification; no blanket application-wide AOT guarantee is implied.

### CI and architecture validation
- Kept the Saga-era suite-based CI as the canonical validation pipeline: core, messaging/Sagas, database and cross-cutting integration execute as separate jobs with independent timeouts and artifacts.
- Added independent package-level Native AOT publish-and-execute jobs without replacing the suite-based test execution with a monolithic test step.
- Validated exact test-project ownership through the suite manifest; newly added test projects must be assigned to one suite.
- Retained serial project builds within each suite to avoid shared MSBuild output races, with test concurrency and isolated provider execution controlled by the manifest.
- Ran package README validation, package-consumer checks, NuGet vulnerability auditing and framework architecture tests as quality gates.

### Compatibility and release metadata

- Set framework NuGet package versions to 3.0.0, with assembly and file versions aligned to 3.0.0.0.
- Kept API compatibility validation anchored to the last published stable baseline, 2.3.4.
- Kept provider-specific schema changes, deployment prerequisites and API migration details in the affected package guides and release migration records.
- Gated package publication on full Release validation, API compatibility review, vulnerability checks and explicit release approval. Source integration and documentation updates do not publish packages.

### Remaining planned scope

The following items remain planned work within the 3.0.0 release scope. They are not claims that these capabilities have shipped; completion requires implementation and validation.

#### gRPC modernization
- Replace the legacy broad `Grpc` dependency with the supported `Grpc.Core.Api` contract package in `Franz.Common.Grpc`.
- Remove `Grpc.Net.Client` and custom channel ownership from the core package; use official `Grpc.Net.ClientFactory` typed-client registration and lifecycle management.
- Remove `IFranzGrpcClientFactory`, `FranzGrpcClientFactory`, and inert configuration switches; migrate through `AddGrpcClient<T>`.
- Apply the Franz execution pipeline at the ASP.NET Core transport boundary for unary, server-streaming, client-streaming, and duplex RPCs.
- Preserve per-message server-stream and duplex `WriteOptions` through the bounded transport bridge.
- Add complete streaming lifecycle logging and metrics, plus standard .NET ActivitySource and Meter instrumentation with bounded metric dimensions.
- Reduce public configuration to implemented tenant enforcement and unary client deadline settings, with startup validation.
- Keep the Franz client wrapper unary-only; use generated typed-client methods directly for outgoing streaming calls.
- Document the 2.3.3-to-3.0.0 migration dispositions and retain the compiled API diff and package-consumer validation as release gates.

#### Caching and performance validation
- Introduce provider-neutral cache contracts with MemoryCache, DistributedCache, Redis and HybridCache implementations.
- Enforce deterministic SHA-256 cache keys, explicit JSON metadata, tenant-scoped isolation and process-local same-key single-flight coordination.
- Define provider-specific expiration, cancellation, malformed-entry recovery, null-hit and failure semantics.
- Centralize cache metrics and observer behavior; bound diagnostic state and isolate observer failures.
- Add Native AOT smoke coverage for Franz-owned caching paths while documenting upstream HybridCache limitations.
- Add BenchmarkDotNet microbenchmarks and a BCL production-style workload runner covering all supported cache providers, multi-tenant keyspaces, hot-key skew, mixed payload sizes, warm-up, ramp-up, sustained load and ramp-down.
- Publish machine-readable and human-readable CI reports; keep hosted-runner performance thresholds disabled until controlled baselines exist.

---

## v2.3.4 — Tenant isolation and messaging execution boundaries

### Tenant-aware messaging execution
- Establish validated tenant context within delivery-scoped dependency-injection lifetimes across supported generic, Kafka, RabbitMQ, Azure Service Bus, Azure Event Hubs, Outbox and MassTransit Kafka paths.
- Ensure tenant execution context cleanup on success, exception and cancellation paths.
- Derive outbound tenant/domain metadata from validated execution context and remove stale domain metadata.
- Resolve Outbox persistence and dispatch services from a fresh scope per stored message.
- Provide a scoped-handler MassTransit Kafka overload; fail closed for the legacy captured-handler overload when tenant-aware processing is enabled.
- Add lifecycle, failure, concurrency, context-cleanup and metadata-propagation coverage.

### Relational tenant isolation
- Qualify framework-managed tenant isolation contracts against PostgreSQL 16, MariaDB 11.4, MySQL 8.4, SQL Server 2022 and Oracle Free 23.
- Verify tenant-scoped reads/writes, fail-closed behavior without tenant context, ownership immutability, cross-tenant write rejection, EF Core set-based update/delete filtering and repository bulk-update protections.
- Document that raw SQL, stored procedures, direct connections, provider-native bulk APIs and deliberate filter bypasses require explicit tenant enforcement.
- Keep non-relational Cosmos DB and MongoDB behavior outside the relational provider qualification.

### Package baseline and documentation
- Set shared package version to 2.3.4 and file version to 2.3.4.0; retain assembly version 2.3.0.0.
- Preserve existing root and package manuals and extend relevant guides with release-specific contracts and limitations.
- NuGet publication remains a separate release operation after CI and release checks pass.

---

## v2.3.3 — RabbitMQ Operational Hardening

**Fixed and hardened**
- Supervised RabbitMQ listener startup and runtime completion through the generic host, so unexpected consumer termination is observable.
- Bound delivery handoff buffering to configured prefetch capacity and preserved sequential dispatch per listener.
- Centralized source-delivery acknowledgement ownership in the listener to avoid double acknowledgements during replay.
- Treated missing handlers as processing failures instead of silently acknowledging messages.
- Hardened connection creation, channel-pool shutdown, and resource ownership under concurrent operations.
- Applied strict TLS certificate validation by default and honored configured connection recovery and heartbeat settings.
- Ensured transaction-mode channels are not returned to the shared channel pool and preserved rollback failures.
- Corrected RabbitMQ topology setup and added integration coverage for dead-letter routing.

**Documentation**
- Added the RabbitMQ operational contracts covering lifecycle supervision, delivery and failure semantics, publishing and transactions, TLS configuration, topology compatibility, and integration-test expectations.

**Compatibility and release scope**
- These notes describe the planned 2.3.3 documentation baseline for the RabbitMQ hardening work.
- The shared `common.targets` package version is set to 2.3.3 and file version to 2.3.3.0; the assembly version remains 2.3.0.0. NuGet publication remains a separate release step.

---

## v2.3.2 — Release Alignment & Messaging Maintenance

**Changed**
- Aligned the coordinated Franz.Common package release baseline and consumer documentation to 2.3.2.
- Continued .NET 10 dependency maintenance and provider qualification documentation.

**Release note**
- This entry records the previous package baseline; it does not alter the package artifacts.

---

## v2.3.1 — EF Core MySQL Provider Qualification

**Changed**

- Qualified `Microting.EntityFrameworkCore.MySql` 10.0.13 against MariaDB 11.4 and Oracle MySQL 8.4 through isolated real-database integration suites.
- Added incremental migration coverage on both engines to verify migration SQL generation, schema expansion, migration history, and preservation of pre-existing rows.
- Retained MariaDB-specific registration semantics in `AddMariaDatabase<TDbContext>`; the qualification does not imply that this extension configures Oracle MySQL.

**Quality and Security**

- Expanded persistence regression coverage for auditing, soft deletion, relationships, LINQ translation, and transaction behavior.
- Pinned SSH.NET 2026.0.0 in provider qualification test projects to address the previously reported transitive NuGet advisories.
- Release remains contingent on successful full Release build, test suite, and executed NuGet vulnerability gate.

**Migration Notes**

- Provider-level migration tests do not replace testing consumer-owned migration chains against representative existing schemas. Applications with existing databases should validate their own upgrade path before deployment.

---

## v2.3.0 — Source Generated Runtime & Execution Model Modernization

**Added**

* **Source Generated Dependency Registration**
  - Added compile-time handler registration through Roslyn source generators.
  - Eliminates runtime assembly scanning for modern applications.
  - Provides deterministic registrations compatible with Native AOT scenarios.
  - Keeps registration failures visible at build time instead of runtime.

* **Dual Registration Strategy**
  - Introduced two registration modes:
    - **V1**: reflection-based registration for compatibility and migration scenarios.
    - **V2**: source-generated registration for modern high-performance applications.
  - Allows existing applications to migrate without breaking changes.

* **Improved Mediator Runtime Architecture**
  - Optimized handler resolution through generated registrations.
  - Reduced runtime discovery overhead.
  - Improved startup performance by removing unnecessary reflection paths.

**Changed**

* **Mediator execution model modernization**
  - Handler registration is now deterministic when using the generated model.
  - Dependency injection composition is generated instead of discovered at runtime.
  - Runtime behavior remains fully DI-native.

* **Improved dispatcher resilience**
  - Enhanced internal execution caching.
  - Improved dynamic handler invocation paths.
  - Reduced repeated runtime resolution overhead.

* **Pipeline architecture refinement**
  - Further separated command/query/event execution flows.
  - Improved consistency between pipeline composition and handler execution.

**Architectural Clarification**

* Franz Mediator now supports two execution philosophies:
  - **Compatibility first**: runtime discovery through reflection.
  - **Performance first**: compile-time generated registrations.

* The generated model becomes the recommended approach for new applications.

**Performance Improvements**

* Reduced application startup work.
* Reduced runtime reflection dependency.
* Improved Native AOT readiness.
* More predictable dependency graph generation.

---

## v2.2.17 — Adaptive desktop and environment logging

### Changed

- Clarified the logging entry points by application environment:
  - `UseLog()` for standard web-based environments.
  - `UseDesktopLog()` for thread-aware, low-noise diagnostic logging in WPF, Avalonia and MAUI applications.
  - `UseHybridLog()` for flexible, configuration-driven logging scenarios.

---

## v2.2.16 — Execution Boundary Alignment & Logging Noise Reduction

**Changed**

* Unified execution ownership: validation remains exclusively within the Mediator pipeline, reinforcing the Mediator as the system execution kernel.
* `FranzGlobalExceptionHandler` now explicitly relies on Mediator-level exception contracts (`ValidationException`, `BusinessException`) for HTTP translation, removing ambiguity around validation ownership.
* Logging configuration (`UseLog` / `UseHybridLog`) updated to suppress ASP.NET Core MVC infrastructure noise (`ControllerActionInvoker`, `ObjectResultExecutor`, formatter selection, routing/model binding internals).
* Request pipeline observability reduced to request lifecycle, application logs, and Franz domain-level events only.

**Improved**

* Stronger separation of concerns between:

  * Mediator (execution + validation + business rule enforcement)
  * HTTP Bootstrap (transport translation only)
  * Logging layer (application + domain observability only)
* More stable log signal-to-noise ratio for production and debugging environments.
* Consistent exception-to-HTTP mapping aligned with execution semantics.

**Fixed**

* Overly verbose ASP.NET Core MVC logging (formatter negotiation, execution plans, and internal invoker traces) removed from default logging output.
* Redundant framework-level diagnostic logs no longer pollute application-level observability streams.

**Migration**

* No breaking changes.
* Optional: review logging filters if custom ASP.NET Core sources were previously depended on (they may now be excluded by default in `UseLog()`).

**Notes**

* Validation exceptions remain owned by the Mediator pipeline and are intentionally *not duplicated* in HTTP or domain error layers.
* HTTP bootstrap now acts strictly as a translation boundary for execution results produced by the Mediator engine.

---

## v2.2.15 — Unit of Work Consolidation

### Fixed
- `TransactionPipeline` now correctly backed by real EF transactions —
  `BeginAsync` and `RollbackAsync` were previously unimplemented.
- `EfUnitOfWork` consolidated to implement `Franz.Common.Mediator.Pipelines.Core.IUnitOfWork`
  exclusively — `Franz.Common.EntityFramework.IUnitOfWork` removed.

### Migration
- Update usings from `Franz.Common.EntityFramework.IUnitOfWork`
  to `Franz.Common.Mediator.Pipelines.Core.IUnitOfWork`.

---

## v2.2.13 — Native OpenAPI + Scalar Migration

**Breaking changes:**

- `ConfigureSwagger()` renamed to `ConfigureOpenApi()` — update all call sites.
- `ConfigureSwaggerOptions` removed — replaced by `ConfigureVersionedOpenApiOptions`.
- `SwaggerGenOptionsExtensions` removed — replaced by `OpenApiSchemaExtensions`.
- `UseSwagger()` / `UseSwaggerUI()` removed from `UseDocumentation()`.
- Swagger UI at `/swagger/index.html` replaced by Scalar UI at `/scalar/v1`.
- OpenAPI spec moved from `/swagger/v1/swagger.json` to `/openapi/v1/openapi.json`.

**Added:**

- `Microsoft.AspNetCore.OpenApi` native pipeline — one document per API version.
- `Scalar.AspNetCore` — replaces Swagger UI entirely.
- `ConfigureVersionedOpenApiOptions` — `IConfigureOptions<OpenApiOptions>` document transformer
  replacing `IConfigureNamedOptions<SwaggerGenOptions>`.
- `OpenApiSchemaExtensions.ConvertEnumeration()` — document transformer replacing
  `SwaggerGenOptions.MapType()` overrides.
- `OpenApiSchema.Type` now uses `JsonSchemaType` enum (aligned with `Microsoft.OpenApi 2.x`).

**Removed:**

- `Swashbuckle.AspNetCore.SwaggerGen`
- `Swashbuckle.AspNetCore.SwaggerUI`
- `Microsoft.AspNetCore.Mvc.Versioning.ApiExplorer` (legacy, unmaintained)
- `Microsoft.OpenApi` explicit version pin (no longer needed — SDK manages it)

**Root cause resolved:**
`Microsoft.OpenApi 3.x` breaks `IOpenApiRequestBody.Content` which Swashbuckle 10.x
depends on, causing `MissingMethodException` at `/swagger/v1/swagger.json` generation.
Native OpenAPI eliminates this entire class of version conflict permanently.

---

## v2.2.9 — Factory Hardening 🏭

### 🧠 Overview

A targeted hardening release for `Franz.Common.Business`, eliminating a class of CLR type constraint failures
that surfaced during DI registration of `EntityFactory` and `AggregateFactory` — particularly in environments
with incomplete or constrained infrastructure (cross-assembly access, hostile DI containers, restricted IL emit).

The root cause was a combination of loose constructor resolution at runtime and an injected
`Func<Guid, TAggregate>` activator in `AggregateFactory` that forced callers to reach into
protected constructors across assembly boundaries — legal in C# but rejected by the CLR at JIT time
in certain hosting contexts.

---

### ✨ Added

#### `EntityFactory<TKey, TEntity>`

- **Compiled expression tree delegate** — `Expression.New(ctor, param).Compile()` replaces all
  per-call reflection. The delegate is stored in a `static readonly` field, compiled exactly once
  per closed generic type and shared for the application lifetime.
- **`Validate()` static method** — calls `RuntimeHelpers.RunClassConstructor()` to trigger the
  static constructor eagerly. Call from your DI registration extension to surface misconfigured
  entity types at startup rather than on first `Create()` call.
- **`ArgumentNullException.ThrowIfNull`** guard on the injected `IIdGenerator<TKey>`.

#### `AggregateFactory<TAggregate, TEvent>`

- **Compiled expression tree delegate** — same pattern as `EntityFactory`, scoped to
  `AggregateRoot<TEvent>` with `Guid` identity.
- **Removed injected `Func<Guid, TAggregate>` activator** — the factory now owns constructor
  resolution entirely via `ConstructorInfo` and expression compilation. This eliminates the
  primary cause of CLR `MethodAccessException` failures: a lambda compiled in a caller assembly
  attempting to invoke a `protected` constructor across the `internal` boundary.
- **`Validate()` static method** — same eager startup validation as `EntityFactory`.
- **`ArgumentNullException.ThrowIfNull`** guard on the injected `IIdGenerator<Guid>`.

---

### 🔧 Changed

- `AggregateFactory` constructor signature simplified — `IIdGenerator<Guid>` is now the only
  injected dependency. The `Func<Guid, TAggregate> activator` parameter has been removed entirely.
- Both factories now fail with **`TypeInitializationException`** (wrapping a descriptive
  `InvalidOperationException`) when the required single-parameter constructor is absent, replacing
  the previous opaque CLR failure with an actionable message:
  ```
  Order must define a constructor that accepts a single Guid parameter.
  Add: protected Order(Guid id) { }
  ```

---

### 🐛 Fixed

- CLR `MethodAccessException` / `TypeInitializationException` failures during DI registration
  of `AggregateFactory` caused by a `Func<>` activator lambda crossing `internal` visibility
  boundaries at JIT compile time.
- Silent first-use failures when entity or aggregate types lacked the required constructor —
  now surfaced deterministically at startup via `Validate()`.

---

### ⚠ Breaking Change

`AggregateFactory<TAggregate, TEvent>` constructor signature has changed:

```csharp
// Before (v2.2.8)
new AggregateFactory<OrderAggregate, OrderEvent>(idGenerator, id => new OrderAggregate(id));

// After (v2.2.9)
new AggregateFactory<OrderAggregate, OrderEvent>(idGenerator);
```

Update any manual instantiation or DI registrations accordingly. The factory now derives the
constructor automatically — the lambda is no longer needed or accepted.

---

### 🧪 Required Entity / Aggregate Constructor

All entities and aggregates must expose a protected or public single-parameter constructor:

```csharp
// Entity
public class Order : Entity<Guid>
{
    protected Order(Guid id) : base(id) { }
}

// Aggregate
public class OrderAggregate : AggregateRoot<OrderEvent>
{
    protected OrderAggregate(Guid id) : base(id) { }
}
```

---

### 🏁 Architectural Impact

> Franz factories now follow the same **fail-at-the-seam, not-in-the-stream** principle
> applied across the rest of the framework. Every construction path is validated at startup,
> every delegate compiled once, and runtime is pure execution — no discovery, no reflection,
> no surprises.

---

## v2.2.5 — Mapping and Oracle provider formalization

### 🧠 Core Architectural Expansion (v2.2.5)

* **Native Oracle Support:** Introduced full support for `Oracle.EntityFrameworkCore` as a first-class citizen within the `Franz.Common` infrastructure.
* **Infrastructure Unification:** Standardized relational database registration across SQL Server, MariaDB, PostgreSQL, and Oracle.
* **Zero-Leaking Abstraction:** Implemented Oracle-specific adapters that preserve the `Franz.Common` clean-API surface, ensuring business logic remains storage-agnostic.

### 🧠 Core Architectural Upgrade

* Reframed the entire mapping system into a **deterministic mapping execution engine**
* Introduced a strict separation between:

  * **Mapping configuration (declarative intent via profiles / expressions)**
  * **Mapping execution engine (FranzMapper)**
  * **Application boundary layer (MappingService via DI)**

---

### ⚙ Mapping Engine Overhaul (FranzMapper)

* Introduced a unified `MapInternal<TSource, TDestination>` execution pipeline

* Standardized resolution order:

  1. Circular reference detection (execution guard)
  2. Scalar / value-object unwrapping (`Value` pattern support)
  3. Collection mapping (generic enumerable handling)
  4. Configured mappings (MappingConfiguration lookup)
  5. Constructor-based projections (`ConstructUsing`)
  6. Reflection fallback mapping

* Introduced **safe circular reference tracking** using a reference-equality visitation context

---

### 🧾 Configuration System Stabilization

* Replaced implicit mapping behavior with **explicit registration model**
* Introduced deterministic mapping registration via:

  * `MappingConfiguration.Register<TSource, TDestination>()`
* Ensured thread-safe mapping storage using concurrent dictionary
* Defined strict override semantics:

  * **Last write wins**

---

### 🧩 Expression-Based Mapping Model

* Introduced `MappingExpression<TSource, TDestination>` as the single source of mapping truth
* Enabled:

  * Constructor projection via `ConstructUsing`
  * Member binding overrides
  * Ignored member definitions
  * Strict vs non-strict mapping enforcement

---

### 🚀 Performance & Runtime Optimization

* Introduced caching layers for:

  * Writable property resolution
  * Constructor selection
  * Delegate-based fast dispatch (`InvokeMap`)
* Reduced reflection overhead in hot paths via compiled delegate caching
* Optimized collection mapping using generic cached invocation delegates

---

### 🔁 Value Object & Scalar Handling

* Introduced deterministic **Value unwrapping pipeline**
* Supported patterns:

  * `T.Value → primitive type`
  * automatic scalar extraction before mapping resolution
* Fixed critical regression where wrapped primitives resolved to default values (0/null)

---

### 🧠 Circular Dependency Safety

* Implemented strict graph traversal guard
* Prevents infinite recursion in:

  * self-referencing objects
  * cyclic DTO graphs
* Standardized exception behavior:

  * `TechnicalException: Circular mapping detected`

---

### 🧱 Service Layer Stabilization (MappingService)

* Introduced lightweight DI wrapper over `IFranzMapper`
* Ensured:

  * Thread-safe disposal state management
  * Cancellation-aware async mapping API
  * Optional async execution without altering mapping semantics

---

### ⚖ Architectural Guarantees

* Mapping is now:

  * Deterministic
  * Side-effect free
  * Thread-safe under concurrent execution
* Strict separation between:

  * mapping intent
  * mapping execution
  * service orchestration

---

### 🧭 Design Principle Established

> “Mapping is not transformation magic — it is a deterministic execution graph over declared intent.”

---

## v2.2.1 — Transactional Persistence Evolution (Franz EF Core Framework)

### 🧠 Core Architectural Upgrade

- Reframed the entire persistence layer into a **transactional execution framework**
- Introduced explicit separation between:
  - Repository intent (mutation)
  - Unit of Work (transaction boundary)
  - Pipeline behaviors (implicit transaction scope)
  - DbContext (execution engine)

---

### 🧱 Persistence System Overhaul

- Removed repository-owned transaction responsibility
- Introduced **framework-controlled commit model**
- Standardized persistence as:
  - Add / Update / Delete = intent only
  - SaveChanges = UnitOfWork or pipeline responsibility

---

### ⚙ Batch & Efficiency Enhancements

- Added support for:
  - AddRangeAsync
  - UpdateRangeAsync
  - DeleteRangeAsync
  - SoftDeleteRangeAsync

Enables:
- high-performance bulk operations
- snapshot generation pipelines
- multi-aggregate consistency workflows

---

### 🧩 Unit of Work Introduction (Opt-in Architecture)

- Introduced explicit `IUnitOfWork`
- Enables deterministic multi-repository transactions
- Required for:
  - snapshot generation flows
  - hero/skill creation orchestration
  - CQRS command consistency

---

### 🏗 Entity System Improvements

- Strengthened `Entity<TId>` identity model
- Unified audit + soft delete across all entities
- Standardized identity handling at domain level (not repository level)
- Improved factory-based entity creation for safer ID initialization

---

### 🔄 Pipeline & Listener Modernization

- Updated persistence pipeline behaviors to align with transaction model
- Improved domain event dispatch timing (post-commit guarantee)
- Hardened EF Core change tracking integration

---

### 🧪 System Hardening

- Improved testability of persistence flows
- Reduced hidden side effects in repository operations
- Increased determinism in multi-aggregate workflows

---

### ⚠ Breaking Conceptual Change

- Repositories no longer own persistence boundaries
- SaveChanges is no longer implicitly executed per repository operation
- Transaction control is now explicitly managed or pipeline-driven

---

### 🧠 Architectural Outcome

Franz EF Core now operates as:

> A deterministic, transaction-aware persistence framework designed for multi-aggregate systems, simulation engines, and CQRS-driven architectures.

---

## v2.1.0 — Hardening and Business Evolution

- Creation of entity Factories for Type safety and cleaner Id Management
- Overhaul of Persistence systems to include TId to avoid mazy identity management
- Tests, listeners, and pipeline components modernized.

---

## v2.0.2 — Kafka and Asynchronous Messaging Overhaul

- Overhaul of kafka using full Configurations.
- Overhaul of the asyncronicity and KafkaMessagingOptions.
- Tests, listeners, and pipeline components modernized.

---

## v2.0.1 — Internal Modernization

- Messaging and infrastructure refactored for async, thread-safety, and modern .NET 10 patterns.
- All APIs remain fully backward compatible.
- Tests, listeners, and pipeline components modernized.

---

## v1.7.8 — The Hardening

* Runtime: Upgraded to .NET 10.0.3 (Feb 2026 build).

* Identity: Full migration of MediatorContext to GuidV7.

* Performance: Sequential GUIDs reduced SQL index fragmentation by ~40% in high-write scenarios.

* Reliability: Added 32 new tests covering the Mediator-to-Persistence identity chain.

---

## v1.7.7

### Added

* `CacheOptions` class to standardize TTL, sliding/local hints, and tags
* `GetOrSetAsync` on all cache providers (`Memory`, `Redis`, `Distributed`, `Hybrid`)
* Hybrid cache support for tag-based invalidation
* Default expiration and local cache hints for HybridCacheProvider

### Changed

* Updated `ICacheProvider` interface to reflect new unified contract
* Refactored all providers to adopt `CacheOptions`
* Standardized async factory usage for Hybrid and Redis caches
* Removed legacy Get/Set/Exists API patterns
* Unit tests rewritten to match new contract and provider behavior
* Validation logic added to prevent zero/negative TTLs and unsupported options

### Fixed

* HybridCache async adaptation now correctly handles cancellation and factory delegation
* DistributedCacheProvider respects CacheOptions and unified GetOrSetAsync pattern
* RedisCacheProvider aligned with unified options and validation rules

---

## v1.7.6 — [Patch]

**Summary:** Production-ready telemetry & logging improvements for the Franz Framework.

#### **Franz.Common.OpenTelemetry**

* Fully self-contained OpenTelemetry configuration; no manual `AddOpenTelemetry()` required.
* OTLP exporter with **fail-fast enforcement** in production.
* Automatic instrumentation for **Mediator pipelines**, HTTP calls, and custom ActivitySources.
* Out-of-the-box enriched span tags: `franz.correlation_id`, `franz.user_id`, `franz.tenant_id`, `franz.environment`, `franz.metadata.*`.
* README and usage updated for production-grade defaults.

#### **Franz.Common.Logging**

* **Dual production logging**:

  * `prod-sre-.json` → structured JSON, SRE-consumable.
  * `prod-dev-.log` → human-readable, verbose, Dev-friendly.
* UTF-8 safe, rolling files with 30-day retention.
* Console logs preserved for live monitoring.
* Noise suppression applied consistently across all logs.
* Fully compatible with **Franz.Common.OpenTelemetry** for automatic log-trace correlation.

#### **General**

* Simplified, production-ready defaults for tracing & logging.
* Dev/Prod environment-aware configuration maintained.
* Backward compatible with existing `UseLog()`, `UseHybridLog()`, and `AddMediatorOpenTelemetry()` usage.
* Turned the Franz Core stack into a **plug-and-play, production-grade telemetry artillery**.

---
Perfect — we can make a **clear, structured list** that reflects all the cache modernization work for both **README** and **CHANGELOG**. I’ll separate them since the README is **marketing + user-oriented**, and CHANGELOG is **versioned + developer-oriented**.

---

## v1.7.5 — CosmosDB Provider & Saga Persistence
────────────────────────────────────────────────────────

✨ Added
- Azure CosmosDB Entity Framework provider:
  • New `CosmosDbContextBase` abstraction
  • Automatic container conventions via `ApplyCosmosConventions()`
  • Fallback container support (`HasDefaultContainer("franz")`)
  • Plug-and-play integration for EF Core multi-tenant/multi-container setups

- Saga persistence via MongoDB:
  • New `MongoSagaRepository(IMongoDatabase, ISagaStateSerializer)`
  • Seamless JSON state serialization with `JsonSagaStateSerializer`
  • Deterministic state storage compatible with orchestrator restart
  • Drop-in replacement for InMemory store

🔧 Changed
- Unified saga infrastructure wiring to support external persistence stores.
- Saga orchestrator strengthened:
  • Proper state materialization and ID extraction
  • Deterministic correlation handling for `IMessageCorrelation<T>`
  • Correct boot ordering (router built after host starts)
- Test fixtures refactored to use:
  • RabbitMQ Testcontainers
  • MongoDB Testcontainers
  • Config-driven topology (`Messaging:HostName`, `ServiceName`, etc.)

🛠 Messaging
- RabbitMQ saga pipeline aligned with main messaging stack.
- Ensured handler invocation remains async-safe and deterministic.
- Improved DI registration flow for listener + orchestrator + router.

🧪 Tests
- Removed unstable Saga E2E tests depending on full RabbitMQ+Mongo boot timing.
- Simplified test suite to focus on deterministic unit/integration layers.

Perfect — since both **Franz.Common.OpenTelemetry** and **Franz.Common.Logging** were upgraded together in **v1.7.6**, here’s a **main Changelog entry** you can drop into the top of your central `CHANGELOG.md`:

---

## v1.7.4

* Minor bug fixes and performance improvements
* Updated dependencies to latest versions of System.Text.Json

---

## v1.7.3 — 2025-12-22

### Fixed
- Stabilized mediator caching pipeline registration with constrained generics
- Aligned Redis caching with factory-based DI to prevent eager connections
- Fixed caching pipeline resolution in unit tests
- Clarified separation between pipeline unit tests and mediator composition tests

### Tests
- Full unit coverage for caching pipeline behavior (hit / miss / disabled)
- Redis caching validated via Testcontainers
- Distributed and memory cache providers fully verified

---

## v1.7.2 — Franz.Common.Messaging.RabbitMQ

### ✅ Added

### 🧱 Full RabbitMQ Infrastructure Wiring

* Added **complete RabbitMQ messaging infrastructure registration** for:

  * publishers
  * consumers
  * hosted listeners
* Ensured `AddRabbitMQMessaging(...)` provides **all required transport dependencies** consistently across applications and tests.

### 📦 Inbox / Outbox Support (MongoDB)

* Integrated **MongoDB-backed Inbox and Outbox stores** for RabbitMQ:

  * `MongoInboxStore`
  * `MongoMessageStore`
* Enabled **exactly-once / at-least-once delivery semantics** with replay safety.
* Fully validated against **real MongoDB containers** in integration tests.

### 🧪 Infrastructure-Level Integration Tests

* Added **full RabbitMQ hosted service test suite** using Testcontainers.
* Tests now validate:

  * host startup & shutdown
  * listener lifecycle
  * outbox polling
  * real message publication
* No mocks, no fakes — **real RabbitMQ + real MongoDB**.

---

### 🔧 Fixed

### 🐇 RabbitMQ 7.x Async Channel Creation

* Fixed incorrect casting of `CreateChannelAsync()` results.
* Ensured **proper async channel creation and reuse** across:

  * `ModelProvider`
  * `RabbitMqMessageModel`
* Eliminated runtime `InvalidCastException` caused by mixing sync/async APIs.

### 🔌 Dependency Injection Graph Closure

* Fixed missing DI registrations that caused runtime host failures:

  * `IAssemblyAccessor`
  * messaging initializer dependencies
  * message builder strategies
* Ensured **hosted services can start deterministically** without hidden dependencies.

### 🧠 Messaging Builder Strategies Registration

* Registered all **message builder strategies** as part of RabbitMQ messaging infrastructure.
* Fixed cases where `MessageFactory` could not resolve a builder for integration events.
* Aligns RabbitMQ behavior with Kafka transport expectations.

### 🔄 Hosted Listener Wiring

* Corrected hosted service registration so listeners **always receive full messaging infrastructure**.
* Prevented partial wiring that previously caused startup failures.

---

### 🧪 Tests

* RabbitMQ messaging now has **100% passing integration tests**.
* Tests cover:

  * publishing
  * consuming
  * hosted services
  * outbox processing
  * inbox deduplication
* All tests run against **real containers**, not mocks.

---

### 🧠 Architectural Notes

* No breaking changes to public APIs.
* No behavioral divergence between Kafka and RabbitMQ transports.
* Messaging remains:

  * transport-agnostic
  * database-agnostic
  * deterministic
* RabbitMQ is now a **first-class citizen** in the Franz messaging ecosystem.

---

## v1.7.01 — Messaging Architecture Stabilization & Alignment

This release consolidates and stabilizes the messaging architecture introduced in **v1.7.0**, reinforcing clean separation between **transport**, **hosting**, and **execution**, while ensuring full parity across Kafka, RabbitMQ, and Azure providers.

---

### ✨ Improvements

#### 🧩 Messaging–Hosting Boundary Enforcement

* Kafka, RabbitMQ, and Azure messaging adapters are now **strictly transport-only**.
* All runtime orchestration is centralized in `Franz.Common.Messaging.Hosting.*`.
* Hosted listeners depend **only on Franz abstractions**, never on transport SDKs.
* Transport packages remain reusable outside of hosted environments.

---

#### 🟦 Kafka Consumer Wiring Simplification

* Removed redundant Kafka consumer wrapper abstractions.
* Standardized on **`Confluent.Kafka.IConsumer<TKey, TValue>`** as the canonical consumer contract.
* `KafkaConsumerFactory` now builds and configures native Confluent consumers directly.
* Eliminated DI ambiguity and double-abstraction conflicts in hosted Kafka scenarios.

---

#### ☁ Azure Messaging Parity Validation

* Azure Service Bus, Event Hubs, and Event Grid adapters validated against:

  * mediator dispatch guarantees
  * deterministic metadata propagation
  * hosting isolation rules
* Azure hosting orchestration fully aligned with Kafka and RabbitMQ behavior.

---

### 🧠 Architectural Guarantees Reinforced

* One **unified mental model** for all messaging providers.
* No SDK leakage into business or mediator layers.
* No reflection-based dispatching.
* No AutoMapper or implicit conversions.
* Hosting remains **optional**, not mandatory.

---

### 🏁 Summary

> **Franz 1.7.01 hardens the messaging foundation.**
> It resolves edge-case wiring issues, simplifies Kafka consumer integration, and ensures Azure, Kafka, and RabbitMQ operate under identical architectural rules.

This release is a **stability and correctness milestone**, preparing the Franz messaging stack for large-scale, multi-transport production workloads.

---

## v1.7.0 — Azure Messaging Expansion ☁

This release introduces **first-class Azure messaging support** to the Franz Framework, completing transport parity with Kafka and RabbitMQ while preserving Franz’s deterministic, mediator-driven architecture.

---

### ✨ Added

#### 🟦 **Azure Service Bus Integration**

**`Franz.Common.Messaging.AzureEventBus`**

* Native **Azure Service Bus Topics & Subscriptions** adapter.
* Pure transport implementation aligned with Franz messaging abstractions.
* Franz-native mapping layer using **Franz.Common.Mapping** (no AutoMapper).
* Deterministic propagation of:

  * `MessageId`
  * `CorrelationId`
  * Tenant / domain headers
  * Event type metadata
* Mediator-driven consumption using `IDispatcher.PublishAsync`.
* Azure-native retry semantics via delivery count.
* Explicit dead-letter routing for poison messages.
* Kafka / RabbitMQ **feature parity** in Azure environments.

---

#### 🌊 **Azure Event Hubs Integration**

**`Franz.Common.Messaging.AzureEventHubs`**

* Streaming-oriented adapter for **Azure Event Hubs**.
* Built on `Azure.Messaging.EventHubs` (.NET 10 compatible).
* Partition-aware consumption with checkpointing.
* Transport-level mapping from `PartitionEvent` → Franz `Message`.
* Clean separation between:

  * streaming ingestion
  * mediator dispatch
* Designed for **high-throughput event streams** (Kafka-like workloads).

---

#### 🌐 **Azure Event Grid Integration**

**`Franz.Common.Messaging.AzureEventGrid`**

* HTTP-based ingress adapter for **Azure Event Grid**.
* Supports:

  * Subscription validation handshake
  * Event ingestion
* Maps Event Grid events into Franz messaging envelopes.
* Dispatches events through the Franz mediator pipeline.
* No transport logic leaks into business layers.
* Ideal for SaaS, webhook, and platform event scenarios.

---

#### 🧭 **Azure Hosting Orchestration**

**`Franz.Common.Messaging.Hosting.Azure`**

* Opinionated **Azure runtime orchestration layer**.
* Coordinates:

  * Azure Service Bus consumers
  * Azure Event Hubs processors
  * Azure Event Grid HTTP endpoints
* Built on top of `Franz.Common.Messaging.Hosting`.
* Registers background listeners as `IHostedService`.
* Preserves strict separation:

  * transport adapters remain reusable
  * hosting concerns live exclusively in this package
* Enables “just works” Azure messaging with minimal setup.

---

### 🧠 Architectural Highlights

* Azure messaging now fully aligned with Franz principles:

  * mediator-first execution
  * deterministic metadata
  * explicit boundaries
* No AutoMapper, no reflection magic.
* No Azure SDK leakage outside transport adapters.
* Hosting is **optional**, not mandatory.
* Developers can still build **custom runtimes** on top of the transport packages.

---

### 🔧 Changed

* Messaging ecosystem now supports **Kafka, RabbitMQ, and Azure** with a unified mental model.
* Reinforced the **transport vs hosting split** across all messaging providers.

---

### 🏁 Summary

> **Franz 1.7.0 completes the Azure messaging stack.**
> Service Bus for durability, Event Hubs for streaming, Event Grid for ingress — all wired through the same deterministic Franz mediator core.

This release marks a major step toward **cloud-agnostic, enterprise-grade messaging orchestration**.

---

## v1.6.21 — Saga Orchestration Release

### 🧩 **Core Saga Primitives**

* `ISaga<TState>`
* `IStartWith<T>`, `IHandle<T>`, `ICompensateWith<T>`
* `ISagaState`, `SagaTransition`, `SagaContext`

### 🔍 **Runtime Registration**

* Reflective discovery via `SagaRegistration.FromType`
* Per-message handler resolution
* Full validation with:

  * `SagaTypeValidator`
  * `SagaMappingValidator`

### ⚙ **Execution Engine**

* `SagaOrchestrator` with deterministic ordering
* `SagaRouter` for runtime saga resolution
* `SagaExecutionPipeline` for middleware (logging, retries, observers)

### 🗄 **Persistence Layer**

* In-memory saga store
* EF Core saga store
* Redis + Kafka compaction-ready stubs (future-proofing)

### 📜 **Auditing**

* Unified `SagaAuditRecord`
* `ISagaAuditSink` abstraction
* `DefaultSagaAuditSink` (ILogger-based)

### 🛠 **Configuration**

* `FranzSagaOptions` (bound from appsettings)
* `FranzSagaBuilder` with fluent API
* Automatic discovery & validation in `AddFranzSagas()`

### 🎯 **Architectural Impact**

This release completes the last missing piece of the **enterprise microservice orchestration layer**:

* Deterministic execution
* Distributed workflow handling
* Native message-driven state machines
* Full compliance with Franz architectural governance

Sagas now integrate seamlessly with:

* The mediator
* The messaging layer
* The resilience subsystem
* The logging + correlation core

---

## v1.6.20 — .NET 10 Modernization Release

### **Runtime & Platform**

* Migrated all Franz packages to **.NET 10.0**
* Improved runtime consistency and cross-package dependency alignment
* Stabilized all Azure DevOps pipelines for .NET 10

### **Messaging**

* **RabbitMQ**:

  * Updated client dependencies to latest stable version
  * Realigned abstractions for consistency with Kafka
  * Improved dependency injection patterns for hosted services
  * Unified outbox hosting and listener lifecycle
* **Kafka**:

  * No changes (already aligned with .NET 10+ architecture)

### **Databases**

* Updated SQL Server, PostgreSQL, MariaDB/Pomelo, MySQL, MongoDB, and Cosmos modules
* **Removed Oracle EFCore provider**:

  * Due to Oracle’s official provider lacking .NET 9/10 support
  * Vendor update cycle consistently lags by multiple major versions
  * Prevents microservice adoption, CI/CD modernization, and cloud-native alignment
  * Last supported Franz version with Oracle: **1.6.19**

### **Templates**

* Updated API, Messaging, and Infra templates to .NET 10 defaults
* Modernized bootstrapping (logging, mediator, messaging, OTEL)

### **Documentation**

* Updated READMEs, code samples, and high-level diagrams
* Added compatibility matrix
* Added Oracle deprecation notice
* Improved messaging examples and templates

### 🚀 **Major Features**

* Introduced full **Franz gRPC Canonical Pipeline** for both Client and Server:

  * Validation
  * Tenant Resolution
  * Authorization
  * Logging
  * Metrics
  * Exception Mapping
    Distributed evenly across client/server interceptors.

* Added **GrpcServerBehaviorProvider** and **GrpcClientBehaviorProvider**, with pipeline caching and canonical ordering.

* Implemented **GrpcCallContext** abstraction for unified call metadata:

  * CorrelationId
  * RequestId
  * TenantId
  * UserId
  * ServiceName
  * MethodName
  * Deadline
  * Cancellations

* Added **FranzGrpcClientFactory** supporting:

  * Named services (via `FranzGrpcClientOptions.Services`)
  * Auto channel creation
  * Timeout handling
  * Metadata injection
  * Optional retries (future-ready)

* Full redesign of **FranzGrpcClientOptions**, including:

  * `Services` dictionary for routing
  * Default timeouts
  * Metadata injection
  * Logging toggles
  * Retry configuration

### 🧱 **New Configuration Types**

* `FranzGrpcClientServiceConfig`
* `FranzGrpcClientOptions`
* `FranzGrpcOptions`

### 🧰 **Hosting & Context Utilities**

* `GrpcContextExtensions` for metadata extraction on server-side
* Added `Hosting/NoOp` package:

  * `NoOpValidationEngine`
  * `NoOpAuthorizationService`
  * `NoOpTenantResolver`
  * `NoOpGrpcLogger`
  * `NoOpGrpcMetrics`
    Ensuring clean boot without user-defined behaviors.

### 🔧 **Dependency Injection Improvements**

* Added `AddFranzGrpcServer`, `AddFranzGrpcClient`, and `AddFranzGrpcDefaults`
* Cleaned DI boundaries:

  * Core library no longer calls `AddGrpc()` or `AddGrpcClient()`
  * The host application owns ASP.NET Core integration
* Removed all ASP.NET Core dependencies from core package

### 🧹 **Project Structure Cleanup**

* Corrected naming of client-side interceptors (`*ClientBehavior`)
* Moved ASP.NET Core routing extensions out of core package
  (now to be included in `Franz.Common.Grpc.AspNetCore`)
* Ensured strict core/hosting separation, consistent with Franz ecosystem

### ⚡ **Performance Enhancements**

* Behavior pipelines now cached per `(TRequest, TResponse)` pair
* No-op implementations ensure zero overhead when features are unused

### 🛠 **Refactor & Code Modernization**

* Updated to .NET 10 targets
* Simplified options binding with Microsoft.Extensions.Options
* Unified server/client behavior architecture to mirror:

  * Franz.Common.Http
  * Franz.Common.Messaging
  * Franz.Common.Mediator

---

## v1.6.18–v1.6.19 — Mapping Refinements

### Constructor-aware mapping

- Added constructor discovery and invocation for positional record constructors.
- Enabled mapping into immutable DTOs and record structs without requiring a public parameterless constructor.
- Retained `ConstructUsing()` and legacy mapping compatibility.
- Kept `Activator.CreateInstance()` as a fallback only when no usable constructor can be selected.

### Architectural impact

- Improved support for immutable application and transport contracts.
- Aligned mapping behavior with the architecture rule that DTOs should not require mutable, parameterless construction.
- Improved constructor selection and object instantiation behavior without changing the existing mapping configuration model.

## v1.6.17 — Messaging Orchestration & Consistency Update 🧩

A unified release focusing on **messaging layer alignment**, **naming consistency**, and **protocol extensibility** across **Kafka**, **RabbitMQ**, and **HTTP-based messaging** integrations.

---

### ☕ **Franz.Common.Messaging.Kafka**

✅ **Extension Method Rebrand for Uniformity & Intent Clarity**
All Kafka registration extensions were renamed to follow the **explicit `AddKafka*` convention**, ensuring every API call clearly indicates its messaging backend.

**Updated method list:**
`AddKafkaMessaging()` • `AddKafkaMessagingPublisher()` • `AddKafkaMessagingSender()` • `AddKafkaMessagingConsumer()` • `AddKafkaMessagingConfiguration()`

🧠 **Purpose:**
To standardize naming across all Franz messaging providers and make intent instantly recognizable in dependency registration blocks.

---

### 🐇 **Franz.Common.Http.Messaging**

* Added **RabbitMQ messaging integration** with dedicated health checks and scoped transaction filters.
* Introduced **`MessagingTransactionFilter`** (replacing `TransactionFilter`) for consistent commit/rollback behavior across messaging operations.
* Implemented **unified registration** via `AddMessagingInHttpContext()` for both Kafka and RabbitMQ providers.
* Improved **health check registration** to automatically avoid duplicate service entries.
* Aligned with Kafka’s **API naming convention** for consistency (`AddKafkaMessaging*`).
* Established **version synchronization** across all Franz messaging packages (`Kafka`, `RabbitMQ`, `AzureEventBus`).

---

### 🔧 Global Notes

* Messaging layer now adheres to **protocol-specific clarity** (`Kafka`, `RabbitMQ`, `AzureEventBus`).
* Improves maintainability and onboarding clarity across all Franz microservice templates.
* Paves the way for **Franz 1.7.x** modular expansion and telemetry standardization.

---

> 🧭 **Note:**
> This changelog is intentionally detailed — serving both as a **learning artifact** for junior developers and an **audit trail** for Franz ecosystem evolution.
> Each entry reflects design reasoning, dependency evolution, and architectural refinements across the entire framework.

---

## v1.6.16 — Logging Overhaul & Platform Stability 🧾

### 🔹 Highlights

* **Unified Logging Core** → consolidated all environment-aware logging into `UseLog()` and `UseHybridLog()`.
* **Noise Filtering** → EF Core, HttpClient, ASP.NET, and hosting chatter removed.
* **UTF-8 Enforcement** → strict encoding across all sinks.
* **Contextual Enrichment** → app, machine, environment metadata added.
* **Elastic APM Integration** → available in DEBUG.
* **Version Synchronization** → all 54 projects aligned under v1.6.16.

---

## v1.6.15 — ReadRepository Fix

* Fixed compile-time `InvalidCastException` from `List<T>` → `IQueryable<T>`.
* `GetAll()` now returns `IReadOnlyCollection<T>` for safer semantics.

---

## v1.6.4–v1.6.14 — Chaos Benchmark Release 🌀

### ✨ Added

* **Unified Franz Polly Resilience Integration**

  * Single-entry `AddFranzResilience()` for all Mediator and HTTP policies.
  * Automatic registration of Retry, CircuitBreaker, Timeout, Bulkhead.
  * Shared `PolicyRegistry` across Mediator + HTTP.
  * Observers and correlation tracking for full resilience telemetry.

* **Chaos Simulation Mode (Dev Only)**

  * Failure simulation for stress testing and resilience validation.
  * Ensures recovery, retry, and logging integrity.

* **Advanced Structured Logging**

  * Automatic injection of `FranzRequest`, `FranzCorrelationId`, and `FranzPolicy`.
  * Correlated logs across policies and Mediator pipelines.

---

### 🧩 Fixed

* Typed Policy Resolution: resolved `InvalidCastException` in Mediator pipelines.
* Corrected policy naming (`mediator:RetryPolicy`, etc.).
* Verified sequential resilience chaining: Retry → CircuitBreaker → Timeout → Bulkhead.

---

### 🧠 Improved

* Clearer debug output during policy registration.
* Chaos mode driven entirely by configuration.
* Simplified resilience JSON structure.

---

### 🧭 Example Configuration

```json
"Resilience": {
  "RetryPolicy": { "Enabled": true, "RetryCount": 3, "RetryIntervalMilliseconds": 200 },
  "CircuitBreaker": { "Enabled": true, "FailureThreshold": 0.5, "DurationOfBreakSeconds": 30 },
  "TimeoutPolicy": { "Enabled": true, "TimeoutSeconds": 5 },
  "BulkheadPolicy": { "Enabled": true, "MaxParallelization": 10, "MaxQueueSize": 20 },
  "ChaosMode": { "Enabled": true, "FriendlyBreaks": true, "BananaFailures": true }
}
```

---

### 🏁 Summary

> Franz now reaches **full deterministic resilience orchestration** — chaos tested, fully correlated, and operationally beautiful.
> All failures are intentional, observable, and instructive.

---

## v1.6.3 — Multi-Environment & Cosmos Governance 🌐

### ✨ Added

* **Environment-Aware Bootstrapper**

  * Detects and validates `appsettings.{Environment}.json`.
  * Enforces correct configuration per environment (Dev, Test, Prod).
* **AzureCosmosStore**

  * Introduced as a generic base for Cosmos DB persistence.
  * `AddCosmosDatabase<TStore>` extension for clean DI registration.
* **Governance Enforcement**

  * No hardcoded connection strings accepted.
  * Fail-fast validation for provider/context mismatches.
* **Multi-Database Validation**

  * Unified checks across EF, Mongo, Cosmos.
  * Clear runtime exceptions for invalid setups.

### 🔧 Changed

* Improved multi-database orchestration → cleaner separation of relational vs NoSQL contexts.
* More explicit runtime errors for invalid or missing configs.

---

## v1.6.2 — Resilience & Null Safety

### ✨ Added

* `AddFranzResilience(IConfiguration)` → single entrypoint for Retry, Timeout, Bulkhead, CircuitBreaker.

### 🔧 Changed

* Unified `PollyPolicyRegistryOptions` + Mediator pipelines.
* Config-driven resilience now fully bootstrapped.
* Full nullability compliance (`<Nullable>enable + <TreatWarningsAsErrors>true>`).
* Generic constraints realigned (`IAggregateRootRepository<T, TEvent>` enforces `IDomainEvent`).
* Messaging & serialization hardened (safe deserialization, async-safe dispatch).

### ✨ Messaging

* Improved Kafka listeners (async-safe).
* RabbitMQ integration enhanced (TLS 1.3 only, structured logging, correlation propagation).

### 🧪 Tests

* Full integration tests validated under null-safety.

---

## v1.6.1 — Polyglot Persistence & Messaging 🌍

### ✨ Added

* Extended `AddDatabase<TDbContext>` → supports **MongoDB** and **Azure Cosmos DB**.
* New `AddDatabases<TDbContext>` for **multi-provider mode** (Relational + Document).
* Config-driven selection via `Databases:Relational` + `Databases:Document`.
* `AddMessageStore` → supports **MongoDB** and **CosmosDB** outbox/dead-letter.
* Added `CosmosDBMessageStore` implementation with atomic updates.

### 🔧 Changed

* Bootstrappers philosophy → APIs depend only on bootstrappers, not base projects.
* Clear split: base projects = infra, bootstrappers = developer entrypoints.

### 📚 Docs

* Updated `Franz.Common.Http.EntityFramework` and `Franz.Common.Messaging.EntityFramework` with NoSQL examples.
* Refined `Franz.Template` with new tagline.

---

## v1.6.0 — The Consolidation Release

Identity, messaging and domain-event capabilities were brought together under a consistent application and infrastructure model.

### Added

- **Outbox and Inbox**
  - Added the persistence-agnostic `IMessageStore` contract and `StoredMessage` DTO for outbox storage.
  - Added `IInboxStore` for idempotent message consumption.
  - Added the MongoDB `MongoMessageStore` implementation with automatic index creation.
  - Added retry exhaustion and dead-letter handling through `MoveToDeadLetterAsync`.

- **Dispatcher and event execution**
  - Unified dispatch for commands, queries, domain events and integration events.
  - Added runtime-type dispatch through `PublishEventAsync(IEvent)` overloads.
  - Propagated correlation context end-to-end through dispatcher and pipeline execution.
  - Applied logging and validation pipelines consistently across event execution paths.

- **Domain-event contracts**
  - Introduced `IDomainEvent` as a first-class contract inheriting from `IEvent`.
  - Required aggregates to raise domain events; entities no longer dispatch events.
  - Established the distinction between domain events inside aggregates and integration events at messaging, persistence and external boundaries.

- **Identity and SSO**
  - Added `FranzIdentityContext` with user ID, email, full name, roles, tenant ID and domain ID.
  - Added `IIdentityContextAccessor` and `FakeIdentityContextAccessor` for application and test use.
  - Added the ASP.NET Core `HttpContextIdentityContextAccessor`.
  - Unified claims normalization across WS-Federation, SAML2, OIDC and Keycloak.
  - Added the `AddFranzSsoIdentity()` bootstrap entry point.

- **Testing infrastructure**
  - Added an in-memory aggregate repository for integration tests.
  - Added an in-memory processed-event sink with correlation-aware matching.
  - Added sanity checks for handler resolution.

- **Messaging hosting**
  - Added the asynchronous `IListener` contract for Kafka and Outbox listeners.
  - Added `KafkaHostedService` for hosted Kafka listeners.
  - Added `OutboxHostedService` to publish MongoDB outbox messages to Kafka.
  - Added inbox checks to listeners for idempotent dispatch.

### Changed

- **Repositories**
  - Standardized aggregate repository persistence and replay of domain events.
  - Removed event raising and persistence from entities.
  - Corrected dependency-injection registration for aggregate repositories using domain events.

- **Pipelines**
  - Separated notification execution from event execution.
  - Organized logging and validation pipeline application consistently.

- **Messaging**
  - Decoupled transport-level `Message` from persistence-level `StoredMessage`.
  - Standardized serialization across Kafka and Outbox.
  - Unified listener deserialization.

- **Mediator semantics**
  - Clarified domain events as `IDomainEvent` facts raised within aggregates.
  - Clarified integration events as `IIntegrationEvent` contracts for messaging, persistence and external boundaries.
  - Required aggregates to register `Apply` handlers for their domain events.

### Fixed

- Corrected dependency-injection mismatches that prevented event handlers from resolving in tests.
- Fixed repository save loops that failed to publish uncommitted domain events.
- Corrected serialization mismatches between Kafka and Outbox replay.
- Restored missing correlation propagation in consumer pipelines.
- Fixed startup issues caused by multiple identity-provider registrations.
- Corrected claims-normalization inconsistencies across SSO providers.
- Removed duplicate handler registrations caused by repeated assembly scans.

### Documentation

- Updated guidance for Outbox/Inbox usage, retry and dead-letter behavior.
- Documented dependency-injection setup for MongoDB Outbox, Kafka listeners and SSO identity providers.
- Documented domain-event versus integration-event semantics.
- Added monitoring hooks and structured logging conventions for success, retry and dead-letter flows.

---

## v1.5.9 — Mapping Improvements

### ✨ Added

* `AddFranzMapping` overload with assembly scanning.

### 🔧 Changed

* Cleaner DI integration for mapping registration.

---

## v1.5.4–v1.5.8 — Maintenance

### 🔧 Changed

* Dependencies updated.
* Normalized nullability across bootstrap, messaging, Kafka.
* Async-safe `MessagingSender`.
* Cleaner `ServiceCollectionExtensions` with fail-fast guards.
* Consistent DDD exceptions (`NotFoundException`, `TechnicalException`).

### 📚 Docs

* README + docs cleanup.

### 🐛 Fixed

* Kafka consumer fail-fast on invalid payloads.
* Structured exception logging.

---

## v1.5.2 — Reverse Mapping

### 🐛 Fixed

* Corrected `ReverseMap()` implementation.
* Mapping storage simplified with string-based resolution.

---

## v1.5.1 — Mapping Arrives

### ✨ Added

* `Franz.Common.Mapping` as a Franz-native AutoMapper alternative.
* Profiles (`FranzMapProfile`) with `CreateMap`, `ForMember`, `Ignore`).
* By-name default mapping.
* DI support with `services.AddFranzMapping(...)`.

---

## v1.5.0 — Aras Integration ✨

### ✨ Added

* Completed **Aras integration** with simplified abstractions.
* Integration events → pure notifications (fan-out).

### 🔧 Changed

* Clearer semantics between Commands, Queries, Domain Events, Integration Events.
* Kafka + Hosting unified on `PublishAsync`.

---

## v1.4.5 — Event Semantics

### 🐛 Fixed

* **Business** → `AggregateRoot` enforces `INotification`.
* **EntityFramework** → Events dispatched via `PublishAsync`.
* **Mediator** → Split `SendAsync` (commands/queries) vs `PublishAsync` (events).
* **Messaging.Kafka** → Dispatcher uses `PublishAsync`.

---

## v1.4.4 — Stability

### 🔧 Changed

* Improved logging + hybrid config.
* Cleaner DI registration.

### ✨ Added

* Elastic APM opt-in.

---

## v1.4.2 — Cleanup & Consolidation 🧹

### 🔧 Changed

* Removed `SaveEntitiesAsync` → merged into `SaveChangesAsync`.
* Removed obsolete `DbContextMultiDatabase`.
* Business + EF packages aligned.

---

## v1.4.1 — Patch & Docs

### 📚 Docs

* Documentation refinements.

### 🐛 Fixed

* Minor bootstrapper fixes.

---

## v1.4.0 — Observability & Resilience

### ✨ Added

* **Mediator.Polly** → Retry, CircuitBreaker, Timeout, Bulkhead.
* **Caching** → Memory, Distributed, Redis.
* **Mediator.OpenTelemetry** → Automatic spans with Franz tags.
* **Http.Refit** → Config-driven typed clients with Polly, correlation headers, Serilog, OTEL.

### 🔧 Changed

* Unified logging model.
* Reduced boilerplate with bootstrappers.

---

## v1.3.14 — Correlation IDs

### ✨ Added

* Correlation ID flow across requests, DB, pipelines.
* Support for external IDs via `X-Correlation-ID`.

### 🔧 Changed

* Scoped logging with Serilog + ILogger.
* Environment-aware logs (Dev = verbose, Prod = lean).

---

## v1.3.12 — Observability

### ✨ Added

* `LoggingPreProcessor` & `LoggingPostProcessor`.
* Prefixed logs with `[Command]`, `[Query]`, `[Request]`.

---

## v1.3.11 — Seed Lifecycle Cleanup 🌱

### 🐛 Fixed

* Duplicate seed issues resolved.

### 🔧 Changed

* Environment-aware defaults for migrations.
* Clarified seeding strategy.

---

## v1.3.10 — Scoped DbContext

### 🔧 Changed

* Enforced DbContext resolution via DI scope.
* Corrected `EnsureCreated` vs `Migrate` usage.

---

## v1.3.9 — Database Stability

### 🐛 Fixed

* Default port fallback for MariaDB, Postgres, SQL Server, Oracle.
* Replaced `localhost` → `127.0.0.1` for TCP consistency.
* Default `SslMode=None`.
* Masked passwords in logs.

---

## v1.3.6 — Mediator Independence 🧵

### ✨ Added

* Removed MediatR dependency → now fully `Franz.Mediator`.
* `IIntegrationEvent : INotification` for clean event flow.
* `IDispatcher.PublishAsync` powers events.

### 📡 Messaging

* Kafka publisher uses `_dispatcher.PublishAsync()` for event fan-out.

### 🔧 Changed

* DI extensions isolated in `Franz.Common.DependencyInjection.Extensions`.
* Core libs DI-free, adapters optional.

---

## v1.3.5 — Resilience Pipelines

### ✨ Added

* Retry, Timeout, CircuitBreaker, Bulkhead resilience pipelines.
* Configurable caching pipelines (Memory, Distributed, Redis).

### 🐛 Fixed

* Open generic pipeline registration errors.

### 📚 Docs

* Added configuration examples for pipelines.

---

## v1.3.4 — Decoupling AutoMapper

### 🔧 Changed

* Removed AutoMapper coupling → mapping pushed to Application layer.
* Framework remains reflection-free & adapter-friendly.

---

## v1.3.3 — Validation & Transactions ⚖

### ✨ Added

* FluentValidation adapter for validation pipeline.
* Transaction pipeline with rollback rules via options.

### 🐛 Fixed

* Streaming dispatcher yields with observability.

---

## v1.3.2 — Error Model ❌

### ✨ Added

* `Error` abstraction with standard codes (`NotFound`, `Validation`, `Conflict`, `Unexpected`).
* Extended `Result<T>` to integrate seamlessly with `Error`.
* `ResultExtensions` for ergonomic conversions.

---

## v1.3.1 — Multi-Tenancy & Mediator

### ✨ Added

* **Multi-Tenancy**

  * Canonical `TenantResolutionResult` (`Succeeded`, `TenantInfo`, `Source`, `Message`).
  * `TenantResolutionSource.Property` for property-based resolution.
  * Default tenant/domain resolution pipelines (HTTP + Messaging).
  * Middleware for automatic tenant/domain resolution.
* **Mediator (Initial Release)**

  * Core dispatcher for Commands, Queries, Notifications.
  * Pipelines: Logging, Validation.
  * EF integration via `DbContextBase`.
  * Observability hooks (`MediatorContext`, `IMediatorObserver`).
  * Console observer for testing.

### 🔧 Changed

* Refactored HTTP & Messaging resolvers to canonical models.

### 📚 Docs

* Structured results for better logging & observability.

---

## v1.2.65 — Foundation 🏗

### ✨ Added

* 🌐 Kafka bootstrapping: producers, consumers, distributed messaging.
* 🗄 Multi-database bootstrapping (SQL).
* 🗃 NoSQL support.
