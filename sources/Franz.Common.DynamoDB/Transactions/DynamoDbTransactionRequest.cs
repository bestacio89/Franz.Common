namespace Franz.Common.DynamoDB.Transactions;

/// <summary>Defines one bounded native DynamoDB transaction request.</summary>
public sealed class DynamoDbTransactionRequest<T>
{
    public const int MaximumOperationCount = 100;
    public const int MaximumClientRequestTokenLength = 36;

    public DynamoDbTransactionRequest(
        IEnumerable<DynamoDbTransactionOperation<T>> operations,
        string? clientRequestToken = null)
    {
        ArgumentNullException.ThrowIfNull(operations);
        var materialized = operations.ToArray();
        if (materialized.Length is < 1 or > MaximumOperationCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(operations),
                materialized.Length,
                $"A DynamoDB transaction must contain between 1 and {MaximumOperationCount} operations.");
        }

        if (materialized.Any(operation => operation is null))
            throw new ArgumentException("A DynamoDB transaction cannot contain a null operation.", nameof(operations));

        if (clientRequestToken is not null
            && (clientRequestToken.Length is < 1 or > MaximumClientRequestTokenLength))
        {
            throw new ArgumentOutOfRangeException(
                nameof(clientRequestToken),
                $"A DynamoDB client request token must contain between 1 and {MaximumClientRequestTokenLength} characters.");
        }

        Operations = materialized;
        ClientRequestToken = clientRequestToken;
    }

    public IReadOnlyList<DynamoDbTransactionOperation<T>> Operations { get; }
    public string? ClientRequestToken { get; }
}
