namespace Franz.Common.DynamoDB.Keys;

public sealed class DynamoDbKeyValue
{
    private DynamoDbKeyValue(DynamoDbKeyValueKind kind, string? value, byte[]? binaryValue)
    {
        Kind = kind;
        StringValue = kind == DynamoDbKeyValueKind.String ? value : null;
        NumberValue = kind == DynamoDbKeyValueKind.Number ? value : null;
        _binaryValue = binaryValue;
    }

    private readonly byte[]? _binaryValue;

    public DynamoDbKeyValueKind Kind { get; }

    public string? StringValue { get; }

    public string? NumberValue { get; }

    public static DynamoDbKeyValue FromString(string value)
        => throw new NotImplementedException("DDB-02 key validation is not implemented.");

    public static DynamoDbKeyValue FromNumber(string value)
        => throw new NotImplementedException("DDB-02 key validation is not implemented.");

    public static DynamoDbKeyValue FromBinary(ReadOnlySpan<byte> value)
        => throw new NotImplementedException("DDB-02 key validation is not implemented.");

    public byte[] GetBinaryValue()
        => throw new NotImplementedException("DDB-02 binary immutability is not implemented.");
}
