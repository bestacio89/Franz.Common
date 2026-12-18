using System.Globalization;
using System.Text;

namespace Franz.Common.DynamoDB.Keys;

public sealed class DynamoDbKeyValue
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly byte[]? _binaryValue;

    private DynamoDbKeyValue(DynamoDbKeyValueKind kind, string? value, byte[]? binaryValue)
    {
        Kind = kind;
        StringValue = kind == DynamoDbKeyValueKind.String ? value : null;
        NumberValue = kind == DynamoDbKeyValueKind.Number ? value : null;
        _binaryValue = binaryValue;
    }

    public DynamoDbKeyValueKind Kind { get; }
    public string? StringValue { get; }
    public string? NumberValue { get; }

    public static DynamoDbKeyValue FromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("A DynamoDB key string cannot be empty or whitespace.", nameof(value));

        int byteCount;
        try { byteCount = StrictUtf8.GetByteCount(value); }
        catch (EncoderFallbackException exception)
        {
            throw new ArgumentException("The DynamoDB key string contains invalid UTF-16 data.", nameof(value), exception);
        }

        if (byteCount > 1024)
            throw new ArgumentOutOfRangeException(nameof(value), byteCount, "A DynamoDB sort key cannot exceed 1024 UTF-8 bytes.");

        return new DynamoDbKeyValue(DynamoDbKeyValueKind.String, value, null);
    }

    public static DynamoDbKeyValue FromNumber(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!IsValidDynamoDbNumber(value))
            throw new ArgumentException("The value must be an invariant DynamoDB number with at most 38 significant digits and an adjusted exponent between -130 and 125.", nameof(value));

        return new DynamoDbKeyValue(DynamoDbKeyValueKind.Number, value, null);
    }

    public static DynamoDbKeyValue FromBinary(ReadOnlySpan<byte> value)
    {
        if (value.IsEmpty)
            throw new ArgumentException("A DynamoDB binary key cannot be empty.", nameof(value));
        if (value.Length > 1024)
            throw new ArgumentOutOfRangeException(nameof(value), value.Length, "A DynamoDB sort key cannot exceed 1024 bytes.");

        return new DynamoDbKeyValue(DynamoDbKeyValueKind.Binary, null, value.ToArray());
    }

    public byte[] GetBinaryValue()
    {
        if (Kind != DynamoDbKeyValueKind.Binary || _binaryValue is null)
            throw new InvalidOperationException("The key value is not binary.");

        return (byte[])_binaryValue.Clone();
    }

    private static bool IsValidDynamoDbNumber(string value)
    {
        if (value.Length == 0 || !string.Equals(value, value.Trim(), StringComparison.Ordinal))
            return false;

        var index = 0;
        if (value[index] == '-')
        {
            index++;
            if (index == value.Length) return false;
        }

        var significantDigits = 0;
        var fractionDigits = 0;
        var hasNonZeroDigit = false;
        var hasIntegerDigit = false;
        var hasFractionDigit = false;

        while (index < value.Length && IsAsciiDigit(value[index]))
        {
            hasIntegerDigit = true;
            CountSignificantDigit(value[index], ref hasNonZeroDigit, ref significantDigits);
            index++;
        }

        var hasDecimalPoint = index < value.Length && value[index] == '.';
        if (hasDecimalPoint)
        {
            index++;
            while (index < value.Length && IsAsciiDigit(value[index]))
            {
                hasFractionDigit = true;
                fractionDigits++;
                CountSignificantDigit(value[index], ref hasNonZeroDigit, ref significantDigits);
                index++;
            }
        }

        if (!hasIntegerDigit || (hasDecimalPoint && !hasFractionDigit))
            return false;

        long explicitExponent = 0;
        if (index < value.Length && (value[index] == 'e' || value[index] == 'E'))
        {
            index++;
            var exponentStart = index;
            if (index < value.Length && (value[index] == '+' || value[index] == '-')) index++;
            var exponentDigitsStart = index;
            while (index < value.Length && IsAsciiDigit(value[index])) index++;

            if (exponentDigitsStart == index ||
                !long.TryParse(value.AsSpan(exponentStart, index - exponentStart), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out explicitExponent))
                return false;
        }

        if (index != value.Length) return false;
        if (!hasNonZeroDigit) return true;
        if (significantDigits > 38) return false;

        try
        {
            var adjustedExponent = checked(explicitExponent - fractionDigits + significantDigits - 1L);
            return adjustedExponent is >= -130 and <= 125;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static void CountSignificantDigit(char digit, ref bool hasNonZeroDigit, ref int significantDigits)
    {
        if (digit != '0') hasNonZeroDigit = true;
        if (hasNonZeroDigit) significantDigits++;
    }

    private static bool IsAsciiDigit(char value) => value is >= '0' and <= '9';
}
