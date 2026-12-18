using Amazon.DynamoDBv2.Model;

namespace Franz.Common.DynamoDB.Queries;

/// <summary>Describes one tenant-scoped base-table Query page.</summary>
public sealed class DynamoDbQueryRequest
{
    public const int MaximumPageSize = 1000;

    public DynamoDbQueryRequest(
        string logicalPartitionKey,
        DynamoDbSortKeyCondition? sortKeyCondition = null,
        int pageSize = 100,
        bool scanIndexForward = true,
        bool consistentRead = false,
        string? filterExpression = null,
        IReadOnlyDictionary<string, string>? expressionAttributeNames = null,
        IReadOnlyDictionary<string, AttributeValue>? expressionAttributeValues = null,
        string? continuationToken = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalPartitionKey);
        if (pageSize is < 1 or > MaximumPageSize)
            throw new ArgumentOutOfRangeException(nameof(pageSize), pageSize, $"Page size must be between 1 and {MaximumPageSize}.");

        if (consistentRead && filterExpression is not null && string.IsNullOrWhiteSpace(filterExpression))
            throw new ArgumentException("A supplied filter expression cannot be whitespace.", nameof(filterExpression));
        if (filterExpression is not null && string.IsNullOrWhiteSpace(filterExpression))
            throw new ArgumentException("A supplied filter expression cannot be whitespace.", nameof(filterExpression));
        if (continuationToken is not null && string.IsNullOrWhiteSpace(continuationToken))
            throw new ArgumentException("A supplied continuation token cannot be whitespace.", nameof(continuationToken));

        LogicalPartitionKey = logicalPartitionKey;
        SortKeyCondition = sortKeyCondition;
        PageSize = pageSize;
        ScanIndexForward = scanIndexForward;
        ConsistentRead = consistentRead;
        FilterExpression = filterExpression;
        ExpressionAttributeNames = expressionAttributeNames is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(expressionAttributeNames, StringComparer.Ordinal);
        ExpressionAttributeValues = expressionAttributeValues is null
            ? new Dictionary<string, AttributeValue>(StringComparer.Ordinal)
            : expressionAttributeValues.ToDictionary(
                pair => pair.Key,
                pair => CloneAttributeValue(pair.Value),
                StringComparer.Ordinal);
        ContinuationToken = continuationToken;

        if (FilterExpression is null && (ExpressionAttributeNames.Count != 0 || ExpressionAttributeValues.Count != 0))
            throw new ArgumentException("Filter expression attribute maps require a filter expression.");
    }

    public string LogicalPartitionKey { get; }
    public DynamoDbSortKeyCondition? SortKeyCondition { get; }
    public int PageSize { get; }
    public bool ScanIndexForward { get; }
    public bool ConsistentRead { get; }
    public string? FilterExpression { get; }
    public IReadOnlyDictionary<string, string> ExpressionAttributeNames { get; }
    public IReadOnlyDictionary<string, AttributeValue> ExpressionAttributeValues { get; }
    public string? ContinuationToken { get; }

    private static AttributeValue CloneAttributeValue(AttributeValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new AttributeValue
        {
            S = value.S,
            N = value.N,
            B = value.B is null ? null : new MemoryStream(value.B.ToArray(), writable: false),
            BOOL = value.BOOL,
            NULL = value.NULL,
            SS = value.SS is null ? null : [.. value.SS],
            NS = value.NS is null ? null : [.. value.NS],
            BS = value.BS is null ? null : value.BS.Select(stream => new MemoryStream(stream.ToArray(), writable: false)).ToList(),
            L = value.L is null ? null : value.L.Select(CloneAttributeValue).ToList(),
            M = value.M is null ? null : value.M.ToDictionary(pair => pair.Key, pair => CloneAttributeValue(pair.Value), StringComparer.Ordinal)
        };
    }
}
