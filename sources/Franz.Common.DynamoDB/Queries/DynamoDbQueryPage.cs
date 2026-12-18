using Franz.Common.DynamoDB.Documents;

namespace Franz.Common.DynamoDB.Queries;

/// <summary>Represents one DynamoDB query response page and its optional continuation token.</summary>
public sealed class DynamoDbQueryPage<T>
{
    public DynamoDbQueryPage(IReadOnlyList<DynamoDbDocument<T>> items, string? continuationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        Items = items.ToArray();
        ContinuationToken = continuationToken;
    }

    public IReadOnlyList<DynamoDbDocument<T>> Items { get; }
    public string? ContinuationToken { get; }
}
