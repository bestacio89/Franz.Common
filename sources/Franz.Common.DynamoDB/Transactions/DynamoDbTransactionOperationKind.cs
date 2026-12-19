namespace Franz.Common.DynamoDB.Transactions;

/// <summary>Identifies a native DynamoDB transactional write operation.</summary>
public enum DynamoDbTransactionOperationKind
{
    Create,
    Replace,
    Delete,
    ConditionCheck
}
