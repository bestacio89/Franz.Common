; Unshipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md
; Keep diagnostics in Unshipped until the generator package is published. CI validates descriptor/tracking parity.

## Unshipped

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
FRZDDB001 | DynamoDB.Serialization | Error | Invalid DynamoDB document target.
FRZDDB002 | DynamoDB.Serialization | Error | Unsupported inherited document shape.
FRZDDB003 | DynamoDB.Serialization | Error | Duplicate persisted DynamoDB attribute name.
FRZDDB004 | DynamoDB.Serialization | Error | Unsupported DynamoDB property type.
FRZDDB005 | DynamoDB.Serialization | Error | Ambiguous public constructor binding.
FRZDDB006 | DynamoDB.Serialization | Error | Missing eligible deserialization constructor.
FRZDDB007 | DynamoDB.Serialization | Error | Invalid typed value converter.
FRZDDB008 | DynamoDB.Serialization | Error | Inaccessible or non-assignable persisted property.
FRZDDB009 | DynamoDB.Serialization | Error | Invalid native DynamoDB set metadata or collection shape.
FRZDDB010 | DynamoDB.Serialization | Error | Recursive nested DynamoDB document graph.
FRZDDB011 | DynamoDB.Serialization | Error | Unsupported DynamoDB set element type.
FRZDDB012 | DynamoDB.Serialization | Error | Invalid polymorphic DynamoDB interface contract.
FRZDDB013 | DynamoDB.Serialization | Error | Invalid polymorphic derived document type.
FRZDDB014 | DynamoDB.Serialization | Error | Duplicate or empty polymorphic discriminator value.
FRZDDB015 | DynamoDB.Serialization | Error | Discriminator attribute collides with a persisted or provider-reserved attribute.
FRZDDB016 | DynamoDB.Serialization | Error | Empty, whitespace-only or provider-reserved persisted attribute name.
FRZDDB017 | DynamoDB.Serialization | Error | Unsupported public instance field on a DynamoDB document.
