using Franz.Common.DynamoDB.Keys;

namespace Franz.Common.DynamoDB.Batch;

/// <summary>Identifies one explicitly unconditional tenant-scoped DynamoDB delete.</summary>
public sealed record DynamoDbBatchDeleteOperation
{
    public DynamoDbBatchDeleteOperation(string logicalPartitionKey, DynamoDbKeyValue? sortKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalPartitionKey);
        LogicalPartitionKey = logicalPartitionKey;
        SortKey = sortKey;
    }

    public string LogicalPartitionKey { get; }
    public DynamoDbKeyValue? SortKey { get; }
}
