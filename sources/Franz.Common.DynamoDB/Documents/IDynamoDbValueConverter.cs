using Amazon.DynamoDBv2.Model;

namespace Franz.Common.DynamoDB.Documents;

/// <summary>
/// Converts one application value to and from a single native DynamoDB attribute value.
/// </summary>
/// <typeparam name="TValue">The application value represented by the DynamoDB attribute.</typeparam>
/// <remarks>
/// Implementations are instantiated and called directly by generated serializers. They must be
/// deterministic, thread-safe, and independent of ambient culture and machine-local time settings.
/// Null handling belongs to the generated document serializer; converters receive only non-null
/// values and must return a non-null <see cref="AttributeValue"/>.
/// </remarks>
public interface IDynamoDbValueConverter<TValue>
{
    /// <summary>Converts a non-null application value to its DynamoDB attribute representation.</summary>
    /// <param name="value">The value to convert.</param>
    /// <returns>A non-null DynamoDB attribute value.</returns>
    AttributeValue ToAttributeValue(TValue value);

    /// <summary>Converts a DynamoDB attribute representation to an application value.</summary>
    /// <param name="attributeValue">The attribute value to convert.</param>
    /// <returns>The converted application value.</returns>
    TValue FromAttributeValue(AttributeValue attributeValue);
}
