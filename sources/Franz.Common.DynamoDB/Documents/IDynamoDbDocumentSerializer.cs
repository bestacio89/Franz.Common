using Amazon.DynamoDBv2.Model;

namespace Franz.Common.DynamoDB.Documents;

/// <summary>Defines an application-owned, explicit mapping between a document and DynamoDB attributes.</summary>
/// <typeparam name="T">The application document type.</typeparam>
public interface IDynamoDbDocumentSerializer<T>
{
    /// <summary>Serializes a document into a new attribute dictionary owned by the caller.</summary>
    Dictionary<string, AttributeValue> Serialize(T value);

    /// <summary>Deserializes document attributes after provider-reserved attributes have been removed.</summary>
    T Deserialize(IReadOnlyDictionary<string, AttributeValue> attributes);
}
