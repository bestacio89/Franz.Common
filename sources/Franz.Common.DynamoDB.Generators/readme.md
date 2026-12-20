# Franz.Common.DynamoDB.Generators

> Roslyn incremental source generator for compile-time, strongly typed DynamoDB document serializers in Franz.Common.

## Installation

Install the runtime provider and the generator package in the consuming project:

```bash
dotnet add package Franz.Common.DynamoDB
dotnet add package Franz.Common.DynamoDB.Generators
```

The generator package is consumed as a Roslyn analyzer. The generated serializer implements the existing `IDynamoDbDocumentSerializer<T>` contract and can be supplied directly to `DynamoDbDocumentRepository<T>`.

## Overview

Annotate public document classes with `[DynamoDbDocument]` to generate strongly typed serialization code at compile time. The generator avoids runtime reflection and reports unsupported document shapes as compiler diagnostics rather than silently omitting persisted data. Explicit manual implementations of `IDynamoDbDocumentSerializer<T>` remain supported and interchangeable with generated serializers.

The current checkpoint supports scalar string, boolean, numeric, Guid, DateTime, DateTimeOffset, enum and byte-array attributes; nullable members; explicit property names; ignored and required members; constructor-bound immutable documents; and statically constructed value converters. Generated code performs invariant numeric conversion, validates finite floating-point values, and defensively copies binary buffers.

DDB-06C adds one-dimensional arrays and supported list interfaces as DynamoDB L attributes, string-keyed dictionaries and explicitly annotated nested documents as M attributes, and opt-in native sets as SS/NS/BS. Set metadata is limited to HashSet<T>, ISet<T> and IReadOnlySet<T> with non-nullable string, enum, numeric or byte[] elements. Empty sets, null members, duplicate logical values and non-finite floating-point numbers are rejected; binary set equality uses byte content. Closed interface polymorphism uses [DynamoDbPolymorphicDocument] and explicit [DynamoDbDerivedType] registrations with stable discriminator values. Registered derived documents must be public, sealed, top-level DynamoDbDocument classes. Unknown runtime types and persisted discriminators fail closed. Nested serializer instances are reused through generated static readonly fields. Unsupported member shapes produce compiler diagnostics; there is no runtime reflection fallback.

## Native AOT boundary

Generated serializers contain direct typed conversions and do not use runtime reflection for document discovery or construction. The runtime provider remains usable with hand-written serializers and does not depend on this analyzer package.

The repository's Native AOT smoke executable validates a bounded consumer path: the low-level AWS SDK V4 `IAmazonDynamoDB` client registered through `AddFranzDynamoDb`, a hand-written serializer, and a generated composite serializer. It publishes and executes with full trimming and linker warnings treated as errors. This is evidence for that exact path only; it is not a package-wide database AOT certification and does not certify arbitrary application document graphs or every AWS SDK operation.

The generator assembly is packaged only under `analyzers/dotnet/cs`. It is not a runtime library dependency and does not expose Roslyn dependencies to consuming applications.

## License

MIT
