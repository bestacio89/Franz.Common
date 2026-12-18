using System.Text;

namespace Franz.Common.DynamoDB.Keys;

public sealed class DynamoDbItemKey
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public DynamoDbItemKey(string partitionKey, DynamoDbKeyValue? sortKey = null)
    {
        ArgumentNullException.ThrowIfNull(partitionKey);
        if (string.IsNullOrWhiteSpace(partitionKey))
            throw new ArgumentException("A DynamoDB partition key cannot be empty or whitespace.", nameof(partitionKey));

        int byteCount;
        try { byteCount = StrictUtf8.GetByteCount(partitionKey); }
        catch (EncoderFallbackException exception)
        {
            throw new ArgumentException("The DynamoDB partition key contains invalid UTF-16 data.", nameof(partitionKey), exception);
        }

        if (byteCount > 2048)
            throw new ArgumentOutOfRangeException(nameof(partitionKey), byteCount, "A DynamoDB partition key cannot exceed 2048 UTF-8 bytes.");

        PartitionKey = partitionKey;
        SortKey = sortKey;
    }

    public string PartitionKey { get; }
    public DynamoDbKeyValue? SortKey { get; }
}
