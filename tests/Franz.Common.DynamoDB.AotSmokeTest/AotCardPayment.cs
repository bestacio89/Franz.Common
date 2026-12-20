using Franz.Common.DynamoDB.Documents;

namespace Franz.Common.DynamoDB.AotSmokeTest;

[DynamoDbDocument]
public sealed class AotCardPayment(string lastFourDigits) : IAotPaymentMethod
{
    public string LastFourDigits { get; } = lastFourDigits;
}
