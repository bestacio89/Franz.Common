namespace Franz.Common.DynamoDB.Queries;

/// <summary>Provides the active HMAC key and historical keys needed to validate issued continuation tokens.</summary>
public interface IDynamoDbContinuationTokenKeyProvider
{
    /// <summary>The identifier of the key used to issue new continuation tokens.</summary>
    string CurrentKeyId { get; }

    /// <summary>Resolves an active or historical key by identifier. Returned key material must remain stable for the operation.</summary>
    ValueTask<ReadOnlyMemory<byte>> GetKeyAsync(string keyId, CancellationToken cancellationToken = default);
}
