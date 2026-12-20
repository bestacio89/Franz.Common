using Franz.Common.DynamoDB.Documents;

namespace Franz.Common.DynamoDB.AotSmokeTest;

[DynamoDbPolymorphicDocument("kind")]
[DynamoDbDerivedType(typeof(AotCardPayment), "card")]
public interface IAotPaymentMethod
{
}
