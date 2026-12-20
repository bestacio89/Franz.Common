namespace Franz.Common.DynamoDB.Documents;

/// <summary>
/// Selects DynamoDB set semantics for a supported collection property.
/// </summary>
/// <remarks>
/// Sets are unordered and cannot be empty or contain duplicate or null elements.
/// Supported element families are strings, enums, numeric scalars and binary values.
/// Boolean and document-valued sets are not supported.
/// </remarks>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class DynamoDbSetAttribute : Attribute
{
}
