namespace Franz.Common.DynamoDB.Batch;

/// <summary>Reports processed and unprocessed operations from one non-atomic batch delete call.</summary>
public sealed class DynamoDbBatchDeleteResult
{
    public DynamoDbBatchDeleteResult(
        int requestedCount,
        IReadOnlyList<DynamoDbBatchDeleteOperation> unprocessedOperations)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requestedCount);
        ArgumentNullException.ThrowIfNull(unprocessedOperations);
        if (unprocessedOperations.Count > requestedCount)
            throw new ArgumentException("Unprocessed operation count cannot exceed the requested operation count.", nameof(unprocessedOperations));

        RequestedCount = requestedCount;
        UnprocessedOperations = unprocessedOperations.ToArray();
    }

    public int RequestedCount { get; }
    public IReadOnlyList<DynamoDbBatchDeleteOperation> UnprocessedOperations { get; }
    public int ProcessedCount => RequestedCount - UnprocessedOperations.Count;
    public bool IsComplete => UnprocessedOperations.Count == 0;
}
