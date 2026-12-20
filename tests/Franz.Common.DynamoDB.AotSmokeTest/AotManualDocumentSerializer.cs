using System.Globalization;
using Amazon.DynamoDBv2.Model;
using Franz.Common.DynamoDB.Documents;

namespace Franz.Common.DynamoDB.AotSmokeTest;

public sealed class AotManualDocumentSerializer : IDynamoDbDocumentSerializer<AotManualDocument>
{
    public Dictionary<string, AttributeValue> Serialize(AotManualDocument value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return new Dictionary<string, AttributeValue>(StringComparer.Ordinal)
        {
            ["id"] = new AttributeValue { S = value.Id },
            ["revision"] = new AttributeValue
            {
                N = value.Revision.ToString(CultureInfo.InvariantCulture)
            }
        };
    }

    public AotManualDocument Deserialize(IReadOnlyDictionary<string, AttributeValue> attributes)
    {
        ArgumentNullException.ThrowIfNull(attributes);

        if (!attributes.TryGetValue("id", out var id) || string.IsNullOrWhiteSpace(id.S))
            throw new FormatException("The manual DynamoDB document is missing its id string.");

        if (!attributes.TryGetValue("revision", out var revision)
            || string.IsNullOrWhiteSpace(revision.N))
        {
            throw new FormatException("The manual DynamoDB document is missing its revision number.");
        }

        return new AotManualDocument(
            id.S,
            long.Parse(revision.N, NumberStyles.Integer, CultureInfo.InvariantCulture));
    }
}
