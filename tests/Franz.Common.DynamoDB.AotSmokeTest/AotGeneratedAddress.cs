using Franz.Common.DynamoDB.Documents;

namespace Franz.Common.DynamoDB.AotSmokeTest;

[DynamoDbDocument]
public sealed class AotGeneratedAddress(string city)
{
    public string City { get; } = city;
}
