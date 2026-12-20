using Franz.Common.DynamoDB.Documents;

namespace Franz.Common.DynamoDB.AotSmokeTest;

[DynamoDbDocument]
public sealed class AotGeneratedOrder(string orderId)
{
    public string OrderId { get; } = orderId;

    public AotGeneratedAddress Address { get; init; } = new("Toulouse");

    public List<string> LineItems { get; init; } = [];

    public Dictionary<string, string> Metadata { get; init; } = new(StringComparer.Ordinal);

    [DynamoDbSet]
    public HashSet<string> Tags { get; init; } = new(StringComparer.Ordinal);

    public IAotPaymentMethod Payment { get; init; } = new AotCardPayment("0000");
}
