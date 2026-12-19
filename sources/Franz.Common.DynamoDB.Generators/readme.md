# Franz.Common.DynamoDB.Generators

Roslyn incremental source generator for strongly typed DynamoDB document serializers.

Reference this package as an analyzer alongside `Franz.Common.DynamoDB`. Annotate public document classes with `[DynamoDbDocument]`. Generated serializers implement the existing `IDynamoDbDocumentSerializer<T>` contract and can be supplied directly to `DynamoDbDocumentRepository<T>`.

The initial generator supports scalar string, boolean, numeric, Guid, DateTime, DateTimeOffset, enum and byte-array attributes, nullable members, explicit property names, ignored members, required members, constructor-bound immutable documents and statically constructed value converters. Unsupported member shapes produce compiler diagnostics; there is no runtime reflection fallback.

Nested documents, collections, dictionaries, sets and explicit polymorphism are reserved for the subsequent DDB-06C checkpoint.
