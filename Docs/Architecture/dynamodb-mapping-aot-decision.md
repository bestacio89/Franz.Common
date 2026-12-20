# DDB-06 Decision — DynamoDB Document Mapping and Native AOT Qualification

## Status

**Approved — DDB-06A/B/C complete; DDB-06D implementation pending CI verification**

This decision records the approved architecture for DDB-06. It does not claim that the DynamoDB provider is package-wide Native AOT-compatible.

## Implementation progress

- DDB-06A established the runtime typed value-converter contract.
- DDB-06B introduced the optional incremental generator, document metadata, constructor binding and stable diagnostics for the initial scalar/value matrix.
- DDB-06C is complete and merged. Ordered collections, string-keyed dictionaries, explicitly annotated nested documents, explicit DynamoDB SS/NS/BS sets and closed interface polymorphism are covered by generated serializer tests, ExtendDB repository integration, manual/generated parity and an isolated NuGet package consumer. The final DDB-06C CI run passed all 12 jobs.
- DDB-06D adds the bounded Native AOT smoke executable, analyzer-only package validation, diagnostic release-tracking governance and release-workflow validation. Its CI acceptance remains pending.
- CI status is authoritative for implementation acceptance; the presence of these source changes is not a claim that the checkpoint has passed validation.

## Context

DDB-03 introduced `IDynamoDbDocumentSerializer<T>` as an explicit application-owned boundary between CLR documents and DynamoDB `AttributeValue` dictionaries. The repository owns physical key and version metadata; the serializer owns document-specific conversion.

The framework also contains `Franz.Common.Mapping`, which provides generic CLR object-to-object mapping through generated `IMapper<TSource, TDestination>` implementations, alongside a reflection-based manual mapper. DynamoDB serialization is not ordinary object-to-object mapping: it must preserve DynamoDB attribute types, numeric precision, binary values, collection semantics and provider-reserved metadata.

The AWS SDK V4 low-level `IAmazonDynamoDB` client is the provider foundation. AOT claims must be established by publishing and executing a trimmed native consumer, not inferred from the absence of reflection in the repository code.

## Decision

### 1. Keep the serialization contract in the runtime provider

- `Franz.Common.DynamoDB` continues to own `IDynamoDbDocumentSerializer<T>`.
- Existing manually implemented serializers remain fully supported.
- The serializer contract is not replaced, wrapped or made dependent on a generator.
- Manual and generated serializers must be interchangeable at the existing repository constructor/DI boundary.
- The repository exclusively owns the configured primary-key attributes and `__franz_version`; serializers cannot emit or override them.

### 2. Add an optional DynamoDB-specific incremental generator

- Introduce a separate analyzer package named `Franz.Common.DynamoDB.Generators`.
- Generate concrete implementations of `IDynamoDbDocumentSerializer<T>`.
- Use Roslyn compile-time symbol analysis and emit direct typed code.
- Do not use runtime reflection for member discovery, object construction or value conversion.
- Do not make `Franz.Common.DynamoDB` reference the generator or compiler tooling. Consumer projects reference the generator as an analyzer.
- Do not extend `Franz.Common.Mapping` with DynamoDB-specific `AttributeValue`, table-key or persistence behavior.
- Keep the first supported CLR/DynamoDB type matrix intentionally bounded and documented.
- Unsupported or ambiguous mappings must produce stable, actionable compiler diagnostics. No silent reflection fallback, lossy conversion or implicit serializer substitution is allowed.
- Custom value conversion uses the runtime `IDynamoDbValueConverter<TValue>` contract in `Franz.Common.DynamoDB.Documents`. It converts one non-null value to and from one native `AttributeValue`; generated code invokes the concrete converter type directly.
- Converter implementations must be deterministic, thread-safe, culture-independent and return non-null attribute values. Null semantics are owned by the generated document serializer, not delegated to converters.
- The generator must validate converter type compatibility and construction accessibility at compile time. It must not discover or instantiate converters through runtime reflection.

### 3. Preserve the mapping layer boundary

`Franz.Common.Mapping` remains responsible for generic CLR object-to-object mapping. The DynamoDB generator is a persistence-specific serializer generator because DynamoDB's typed attribute model and reserved metadata rules are not generic mapping concerns.

This avoids introducing a dependency from the domain-agnostic mapping package to a concrete persistence provider and prevents duplicated mapping semantics.

### 4. Add a narrow Native AOT smoke consumer

Create `tests/Franz.Common.DynamoDB.AotSmokeTest` as a minimal executable consumer.

The smoke application must:

- Enable `PublishAot`, trimming and trim analysis.
- Treat relevant linker/AOT warnings in the supported path as errors; do not suppress warnings broadly.
- Register `IAmazonDynamoDB` through `AddFranzDynamoDb`.
- Exercise both a hand-written serializer and a generated serializer.
- Exercise representative supported attribute conversion and the SDK client construction/DI path.
- Publish and execute as a native binary.
- Avoid requiring a live AWS account or managed DynamoDB resource for the normal smoke run; use a controlled local endpoint or test double for the operation path.

The smoke test qualifies only the exact SDK/client/serializer path it executes. It does not establish package-wide database AOT support, certify arbitrary consumer document models, or prove every AWS SDK operation is trim-safe.

**Database-provider AOT remains explicitly deferred.**

## Consequences

### Positive

- Existing consumers retain manual serializer control and do not need a generator dependency.
- Generated serializers avoid runtime reflection and provide compile-time feedback.
- Generic mapping remains persistence-agnostic.
- The runtime provider remains independent from compiler tooling.
- AOT claims become evidence-based and narrowly scoped.

### Constraints

- Generator support must be explicit and conservative.
- Generator diagnostics and serializer behavior require dedicated tests.
- Manual and generated serializers must be tested against equivalent documents.
- The Native AOT smoke project must be included in quality/impact planning.
- A green smoke test must not be presented as database-provider AOT certification.

## Required validation

| Area | Acceptance evidence |
|---|---|
| Generator | Unit tests for supported members, unsupported types, nullability, naming and diagnostics |
| Generated serializer | Round-trip tests for supported DynamoDB AttributeValue types |
| Manual serializer | Existing contract and repository tests remain valid |
| Parity | Equivalent manual and generated serializers produce equivalent attribute maps and documents |
| Provider | Existing DynamoDB/ExtendDB integration suite remains green |
| AOT | Trimmed Native AOT publish succeeds and the native executable runs |
| Architecture | Runtime provider has no generator/compiler dependency; generic Mapping has no DynamoDB dependency |
| CI | Generator tests and AOT smoke project are included in impact ownership and quality validation |

## Explicitly out of scope

- Database-provider AOT certification.
- Table provisioning or schema inference.
- Secondary-index contracts or query support.
- Changes to optimistic concurrency, transactions, batch operations or tenant-key resolution.
- Reflection-based serializer fallback.
- Changes to the public `Franz.Common.Mapping` contracts.


## DDB-06B implementation boundary

DDB-06B introduces the first generated serializer baseline:

- Runtime metadata attributes: `DynamoDbDocumentAttribute`, `DynamoDbPropertyNameAttribute`, `DynamoDbIgnoreAttribute`, `DynamoDbRequiredAttribute` and `DynamoDbConverterAttribute`.
- Separate analyzer package: `Franz.Common.DynamoDB.Generators`; the runtime provider has no Roslyn dependency.
- The generator emits a public concrete `IDynamoDbDocumentSerializer<T>` implementation and direct typed attribute conversions.
- Supported initial shapes: string, bool, integral and floating-point numeric values, decimal, Guid, UTC DateTime, DateTimeOffset, enums and byte arrays; nullable values/references; public constructor-bound immutable models; public writable/init-only members; explicit converters.
- Missing required attributes, explicit NULL on required members, duplicate persisted names, unsupported member types, invalid converters and ambiguous constructors are compile-time/runtime contract errors as appropriate. Unsupported types do not silently disappear.
- Generator diagnostics use stable FRZDDB001–FRZDDB008 identifiers.
- Provider tests compile and exercise generated serializers; a separate generator test project validates unsupported shapes, duplicate names and constructor ambiguity. Both are registered in the solution and CI suite manifest.

DDB-06C adds generated ordered array/list and string-keyed dictionary serialization using native DynamoDB L and M attributes. Null containers remain distinct from empty collections; nullable elements are represented as DynamoDB NULL. Only explicitly supported collection interfaces and scalar element types are accepted. Nested documents, explicit sets and closed interface polymorphism are implemented in DDB-06C and validated through generated serializer and package-consumer coverage. No package-wide Native AOT claim is made.

### DDB-06C — composite document metadata contracts

The runtime metadata surface now includes:

- `[DynamoDbSet]` to opt a collection property into DynamoDB set semantics. Empty sets, null members and duplicate members are invalid; supported element families are strings, enums, numeric scalars and binary values.
- `[DynamoDbPolymorphicDocument("kind")]` to declare the discriminator attribute on a document interface.
- Repeatable `[DynamoDbDerivedType(typeof(...), "value")]` declarations to define the closed set of permitted concrete document implementations and stable discriminator values.

These attributes are declarations only. They do not activate reflection-based serialization or imply that the generator already supports the associated shapes. The generator must validate the complete closed type graph and emit direct typed dispatch before these declarations are considered operational.


### DDB-06C — ordered collections and dictionaries

The generator now recognizes one-dimensional arrays (excluding `byte[]`, which retains binary B semantics), `List<T>`, `IList<T>`, `ICollection<T>`, `IReadOnlyList<T>`, `IReadOnlyCollection<T>`, `IEnumerable<T>`, `Dictionary<string,T>`, `IDictionary<string,T>` and `IReadOnlyDictionary<string,T>`, when their element/value type is a supported scalar or explicitly supported nullable scalar.

- Ordered collections serialize to DynamoDB `L`; deserialization materializes arrays or `List<T>` assignable to the declared collection contract.
- String-keyed dictionaries serialize to DynamoDB `M`; deserialization materializes `Dictionary<string,T>`.
- Null collection references serialize as DynamoDB `NULL`; empty lists and maps serialize as empty `L` and `M`, preserving their distinction.
- Nullable scalar elements/values serialize as DynamoDB `NULL`; missing attributes remain distinct from explicit null.
- Custom collection implementations, multidimensional arrays, non-string dictionary keys, sets and nested document values remain unsupported and produce compile-time diagnostics rather than reflection fallback.
- `[DynamoDbSet]` is explicitly rejected until the set-specific checkpoint adds SS/NS/BS semantics.
- The generator emits direct LINQ operations over statically known generic types; it does not use reflection or runtime type discovery.

Validation includes generated serializer round trips for arrays, lists, dictionaries, nullable elements, empty collections and null containers, plus a diagnostic test proving unsupported collection implementations are rejected.
