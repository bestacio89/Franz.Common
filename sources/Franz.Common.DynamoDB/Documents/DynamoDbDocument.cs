using Franz.Common.DynamoDB.Keys;

namespace Franz.Common.DynamoDB.Documents;

/// <summary>Represents a persisted document together with its tenant-resolved key and concurrency version.</summary>
public sealed record DynamoDbDocument<T>(T Value, DynamoDbItemKey Key, long Version);
