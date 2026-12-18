namespace Franz.Common.DynamoDB.Documents;

/// <summary>Describes the primary-key attribute names for an existing DynamoDB table.</summary>
public sealed class DynamoDbTableDefinition
{
    public const string DefaultVersionAttributeName = "__franz_version";

    public DynamoDbTableDefinition(
        string tableName,
        string partitionKeyAttributeName,
        string? sortKeyAttributeName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKeyAttributeName);

        if (sortKeyAttributeName is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(sortKeyAttributeName);

        if (string.Equals(partitionKeyAttributeName, sortKeyAttributeName, StringComparison.Ordinal))
            throw new ArgumentException("The partition and sort key attribute names must be different.", nameof(sortKeyAttributeName));

        if (string.Equals(partitionKeyAttributeName, DefaultVersionAttributeName, StringComparison.Ordinal)
            || string.Equals(sortKeyAttributeName, DefaultVersionAttributeName, StringComparison.Ordinal))
        {
            throw new ArgumentException($"The attribute name '{DefaultVersionAttributeName}' is reserved by Franz.Common.DynamoDB.");
        }

        TableName = tableName;
        PartitionKeyAttributeName = partitionKeyAttributeName;
        SortKeyAttributeName = sortKeyAttributeName;
    }

    public string TableName { get; }
    public string PartitionKeyAttributeName { get; }
    public string? SortKeyAttributeName { get; }
    public string VersionAttributeName => DefaultVersionAttributeName;
}
