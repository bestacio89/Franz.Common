namespace Franz.Common.DynamoDB.Documents;

/// <summary>Overrides the DynamoDB attribute name used for a document property.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class DynamoDbPropertyNameAttribute(string name) : Attribute
{
    public string Name { get; } = string.IsNullOrWhiteSpace(name)
        ? throw new ArgumentException("A DynamoDB attribute name cannot be empty.", nameof(name))
        : name;
}
