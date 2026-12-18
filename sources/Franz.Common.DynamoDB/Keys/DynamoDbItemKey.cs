namespace Franz.Common.DynamoDB.Keys;

public sealed class DynamoDbItemKey
{
    public DynamoDbItemKey(string partitionKey, DynamoDbKeyValue? sortKey = null)
    {
        throw new NotImplementedException("DDB-02 primary-key validation is not implemented.");
    }

    public string PartitionKey { get; }

    public DynamoDbKeyValue? SortKey { get; }
}
