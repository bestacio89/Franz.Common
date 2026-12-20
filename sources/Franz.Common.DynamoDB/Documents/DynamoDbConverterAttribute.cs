namespace Franz.Common.DynamoDB.Documents;

/// <summary>Specifies a concrete typed converter for a generated document property.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class DynamoDbConverterAttribute(Type converterType) : Attribute
{
    public Type ConverterType { get; } = converterType ?? throw new ArgumentNullException(nameof(converterType));
}
