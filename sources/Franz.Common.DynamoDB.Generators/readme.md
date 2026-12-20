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

Nested documents, collections, dictionaries, DynamoDB sets and explicit polymorphism are reserved for the subsequent DDB-06C checkpoint. Unsupported member shapes produce compiler diagnostics; there is no runtime reflection fallback.

## License

MIT
