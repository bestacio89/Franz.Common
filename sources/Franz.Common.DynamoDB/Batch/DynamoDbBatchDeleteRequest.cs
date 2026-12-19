namespace Franz.Common.DynamoDB.Batch;

/// <summary>Defines one non-atomic DynamoDB BatchWriteItem delete request.</summary>
public sealed class DynamoDbBatchDeleteRequest
{
    public const int MaximumOperationCount = 25;

    public DynamoDbBatchDeleteRequest(IEnumerable<DynamoDbBatchDeleteOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);
        var materialized = operations.ToArray();
        if (materialized.Length is < 1 or > MaximumOperationCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(operations),
                materialized.Length,
                $"A DynamoDB batch delete must contain between 1 and {MaximumOperationCount} operations.");
        }

        if (materialized.Any(operation => operation is null))
            throw new ArgumentException("A DynamoDB batch delete cannot contain a null operation.", nameof(operations));

        Operations = materialized;
    }

    public IReadOnlyList<DynamoDbBatchDeleteOperation> Operations { get; }
}
