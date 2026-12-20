namespace Franz.Common.DynamoDB.Documents;

/// <summary>Requires a persisted attribute to exist and contain a non-null value.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class DynamoDbRequiredAttribute : Attribute
{
}
