using Amazon.DynamoDBv2.Model;
using Franz.Common.DynamoDB.Keys;

namespace Franz.Common.DynamoDB.Transactions;

/// <summary>Describes one tenant-scoped operation in a native DynamoDB transaction.</summary>
public sealed class DynamoDbTransactionOperation<T>
{
    private DynamoDbTransactionOperation(
        DynamoDbTransactionOperationKind kind,
        string logicalPartitionKey,
        DynamoDbKeyValue? sortKey,
        T? value,
        long? expectedVersion,
        string? conditionExpression,
        IReadOnlyDictionary<string, string>? expressionAttributeNames,
        IReadOnlyDictionary<string, AttributeValue>? expressionAttributeValues)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalPartitionKey);
        LogicalPartitionKey = logicalPartitionKey;
        Kind = kind;
        SortKey = sortKey;
        Value = value;
        ExpectedVersion = expectedVersion;
        ConditionExpression = conditionExpression;
        ExpressionAttributeNames = expressionAttributeNames is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(expressionAttributeNames, StringComparer.Ordinal);
        ExpressionAttributeValues = expressionAttributeValues is null
            ? new Dictionary<string, AttributeValue>(StringComparer.Ordinal)
            : expressionAttributeValues.ToDictionary(
                pair => pair.Key,
                pair => CloneAttributeValue(pair.Value),
                StringComparer.Ordinal);
    }

    public DynamoDbTransactionOperationKind Kind { get; }
    public string LogicalPartitionKey { get; }
    public DynamoDbKeyValue? SortKey { get; }
    public T? Value { get; }
    public long? ExpectedVersion { get; }
    public string? ConditionExpression { get; }
    public IReadOnlyDictionary<string, string> ExpressionAttributeNames { get; }
    public IReadOnlyDictionary<string, AttributeValue> ExpressionAttributeValues { get; }

    public static DynamoDbTransactionOperation<T> Create(
        string logicalPartitionKey,
        DynamoDbKeyValue? sortKey,
        T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new DynamoDbTransactionOperation<T>(
            DynamoDbTransactionOperationKind.Create, logicalPartitionKey, sortKey, value, null, null, null, null);
    }

    public static DynamoDbTransactionOperation<T> Replace(
        string logicalPartitionKey,
        DynamoDbKeyValue? sortKey,
        long expectedVersion,
        T value)
    {
        ValidateExpectedVersion(expectedVersion);
        if (expectedVersion == long.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(expectedVersion), "The DynamoDB document version cannot be incremented beyond Int64.MaxValue.");
        ArgumentNullException.ThrowIfNull(value);
        return new DynamoDbTransactionOperation<T>(
            DynamoDbTransactionOperationKind.Replace, logicalPartitionKey, sortKey, value, expectedVersion, null, null, null);
    }

    public static DynamoDbTransactionOperation<T> Delete(
        string logicalPartitionKey,
        DynamoDbKeyValue? sortKey,
        long expectedVersion)
    {
        ValidateExpectedVersion(expectedVersion);
        return new DynamoDbTransactionOperation<T>(
            DynamoDbTransactionOperationKind.Delete, logicalPartitionKey, sortKey, default, expectedVersion, null, null, null);
    }

    public static DynamoDbTransactionOperation<T> ConditionCheck(
        string logicalPartitionKey,
        DynamoDbKeyValue? sortKey,
        string conditionExpression,
        IReadOnlyDictionary<string, string>? expressionAttributeNames = null,
        IReadOnlyDictionary<string, AttributeValue>? expressionAttributeValues = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conditionExpression);
        return new DynamoDbTransactionOperation<T>(
            DynamoDbTransactionOperationKind.ConditionCheck,
            logicalPartitionKey,
            sortKey,
            default,
            null,
            conditionExpression,
            expressionAttributeNames,
            expressionAttributeValues);
    }

    private static void ValidateExpectedVersion(long expectedVersion)
    {
        if (expectedVersion <= 0)
            throw new ArgumentOutOfRangeException(nameof(expectedVersion), "A persisted DynamoDB document version must be positive.");
    }

    private static AttributeValue CloneAttributeValue(AttributeValue value)
        => new()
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
