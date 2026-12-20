namespace Franz.Common.DynamoDB.Documents;

/// <summary>
/// Registers one permitted concrete document implementation for a polymorphic document interface.
/// </summary>
/// <param name="derivedType">The concrete type with a generated document serializer.</param>
/// <param name="discriminator">The stable discriminator value persisted in DynamoDB.</param>
[AttributeUsage(AttributeTargets.Interface, AllowMultiple = true, Inherited = false)]
public sealed class DynamoDbDerivedTypeAttribute(Type derivedType, string discriminator) : Attribute
{
    /// <summary>Gets the concrete document type.</summary>
    public Type DerivedType { get; } = derivedType;

    /// <summary>Gets the stable discriminator value.</summary>
    public string Discriminator { get; } = discriminator;
}
