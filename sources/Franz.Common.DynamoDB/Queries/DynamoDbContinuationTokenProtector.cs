using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Amazon.DynamoDBv2.Model;

namespace Franz.Common.DynamoDB.Queries;

internal sealed class DynamoDbContinuationTokenProtector
{
    private const int TokenVersion = 1;
    private const int MinimumKeyLength = 32;
    private const int MaximumTokenLength = 32_768;
    private readonly IDynamoDbContinuationTokenKeyProvider _keyProvider;

    public DynamoDbContinuationTokenProtector(IDynamoDbContinuationTokenKeyProvider keyProvider)
    {
        ArgumentNullException.ThrowIfNull(keyProvider);
        _keyProvider = keyProvider;
    }

    public async ValueTask<string> ProtectAsync(
        IReadOnlyDictionary<string, AttributeValue> lastEvaluatedKey,
        string queryFingerprint,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lastEvaluatedKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(queryFingerprint);
        var keyId = _keyProvider.CurrentKeyId;
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);

        var key = await _keyProvider.GetKeyAsync(keyId, cancellationToken).ConfigureAwait(false);
        ValidateKey(key.Span);

        var payload = new TokenPayload(
            TokenVersion,
            keyId,
            queryFingerprint,
            lastEvaluatedKey.ToDictionary(
                pair => pair.Key,
                pair => TokenScalar.FromAttributeValue(pair.Value),
                StringComparer.Ordinal));

        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, DynamoDbContinuationTokenJsonContext.Default.TokenPayload);
        var signature = HMACSHA256.HashData(key.Span, payloadBytes);
        return $"{Base64UrlEncode(payloadBytes)}.{Base64UrlEncode(signature)}";
    }

    public async ValueTask<IReadOnlyDictionary<string, AttributeValue>> UnprotectAsync(
        string token,
        string expectedQueryFingerprint,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedQueryFingerprint);
        if (token.Length > MaximumTokenLength)
            throw new ArgumentException("The DynamoDB continuation token exceeds the maximum supported size.", nameof(token));

        var segments = token.Split('.', StringSplitOptions.None);
        if (segments.Length != 2)
            throw new ArgumentException("The DynamoDB continuation token has an invalid format.", nameof(token));

        byte[] payloadBytes;
        byte[] suppliedSignature;
        TokenPayload? payload;
        try
        {
            payloadBytes = Base64UrlDecode(segments[0]);
            suppliedSignature = Base64UrlDecode(segments[1]);
            payload = JsonSerializer.Deserialize(payloadBytes, DynamoDbContinuationTokenJsonContext.Default.TokenPayload);
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            throw new ArgumentException("The DynamoDB continuation token is malformed.", nameof(token), exception);
        }

        if (payload is null || payload.Version != TokenVersion
            || string.IsNullOrWhiteSpace(payload.KeyId)
            || string.IsNullOrWhiteSpace(payload.QueryFingerprint)
            || payload.LastEvaluatedKey is null
            || payload.LastEvaluatedKey.Count == 0)
        {
            throw new ArgumentException("The DynamoDB continuation token payload is invalid or unsupported.", nameof(token));
        }

        var key = await _keyProvider.GetKeyAsync(payload.KeyId, cancellationToken).ConfigureAwait(false);
        ValidateKey(key.Span);
        var expectedSignature = HMACSHA256.HashData(key.Span, payloadBytes);
        if (suppliedSignature.Length != expectedSignature.Length
            || !CryptographicOperations.FixedTimeEquals(suppliedSignature, expectedSignature))
        {
            throw new ArgumentException("The DynamoDB continuation token signature is invalid.", nameof(token));
        }

        if (!string.Equals(payload.QueryFingerprint, expectedQueryFingerprint, StringComparison.Ordinal))
            throw new ArgumentException("The DynamoDB continuation token does not belong to this query shape.", nameof(token));

        return payload.LastEvaluatedKey.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToAttributeValue(),
            StringComparer.Ordinal);
    }

    private static void ValidateKey(ReadOnlySpan<byte> key)
    {
        if (key.Length < MinimumKeyLength)
            throw new InvalidOperationException($"DynamoDB continuation-token HMAC keys must contain at least {MinimumKeyLength} bytes.");
    }

    private static string Base64UrlEncode(ReadOnlySpan<byte> value)
        => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        var normalized = value.Replace('-', '+').Replace('_', '/');
        normalized = normalized.PadRight(normalized.Length + ((4 - normalized.Length % 4) % 4), '=');
        return Convert.FromBase64String(normalized);
    }

    public sealed record TokenPayload(
        int Version,
        string KeyId,
        string QueryFingerprint,
        Dictionary<string, TokenScalar> LastEvaluatedKey);

    public sealed record TokenScalar(string Type, string Value)
    {
        public static TokenScalar FromAttributeValue(AttributeValue value)
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.S is not null) return new TokenScalar("S", value.S);
            if (value.N is not null) return new TokenScalar("N", value.N);
            if (value.B is not null) return new TokenScalar("B", Convert.ToBase64String(value.B.ToArray()));
            throw new InvalidOperationException("DynamoDB continuation keys must contain supported scalar S, N or B values.");
        }

        public AttributeValue ToAttributeValue()
            => Type switch
            {
                "S" => new AttributeValue { S = Value },
                "N" => new AttributeValue { N = Value },
                "B" => new AttributeValue { B = new MemoryStream(Convert.FromBase64String(Value), writable: false) },
                _ => throw new ArgumentException("The DynamoDB continuation token contains an unsupported key scalar type.")
            };
    }
}
