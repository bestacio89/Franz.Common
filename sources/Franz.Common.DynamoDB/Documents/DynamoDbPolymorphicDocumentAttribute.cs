namespace Franz.Common.DynamoDB.Documents;

/// <summary>
/// Declares an explicitly closed set of concrete document types for an interface-valued property.
/// </summary>
/// <param name="discriminatorAttributeName">The DynamoDB map attribute used to store the derived-type discriminator.</param>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class DynamoDbPolymorphicDocumentAttribute(string discriminatorAttributeName) : Attribute
{
    /// <summary>Gets the persisted discriminator attribute name.</summary>
    public string DiscriminatorAttributeName { get; } = discriminatorAttributeName;
}
