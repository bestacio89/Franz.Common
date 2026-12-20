namespace Franz.Common.DynamoDB.Documents;

/// <summary>Excludes a property from generated DynamoDB document serialization.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class DynamoDbIgnoreAttribute : Attribute
{
}
