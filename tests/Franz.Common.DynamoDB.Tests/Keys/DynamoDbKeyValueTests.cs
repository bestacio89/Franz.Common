using FluentAssertions;
using Franz.Common.DynamoDB.Keys;

namespace Franz.Common.DynamoDB.Tests.Keys;

public sealed class DynamoDbKeyValueTests
{
    [Fact]
    public void FromString_PreservesTheExactValue()
    {
        var value = DynamoDbKeyValue.FromString("orders|region");

        value.Kind.Should().Be(DynamoDbKeyValueKind.String);
        value.StringValue.Should().Be("orders|region");
    }

    [Fact]
    public void FromString_RejectsNullEmptyAndWhitespaceValues()
    {
        var nullAction = () => DynamoDbKeyValue.FromString(null!);
        var emptyAction = () => DynamoDbKeyValue.FromString(string.Empty);
        var whitespaceAction = () => DynamoDbKeyValue.FromString("  \t ");

        nullAction.Should().Throw<ArgumentNullException>();
        emptyAction.Should().Throw<ArgumentException>();
        whitespaceAction.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void FromString_RejectsValuesExceedingTheSortKeyByteLimit()
    {
        var action = () => DynamoDbKeyValue.FromString(new string('x', 1025));

        action.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void FromString_RejectsInvalidUtf8Input()
    {
        var action = () => DynamoDbKeyValue.FromString("\uD800");

        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void FromNumber_PreservesValidInvariantNumericRepresentation()
    {
        var value = DynamoDbKeyValue.FromNumber("-123.4500e+2");

        value.Kind.Should().Be(DynamoDbKeyValueKind.Number);
        value.NumberValue.Should().Be("-123.4500e+2");
    }

    [Theory]
    [InlineData("")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1,25")]
    [InlineData("1e999")]
    [InlineData("1e-999")]
    [InlineData("123456789012345678901234567890123456789")]
    public void FromNumber_RejectsInvalidOrOutOfRangeNumbers(string number)
    {
        var action = () => DynamoDbKeyValue.FromNumber(number);

        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void FromBinary_CopiesInputAndDoesNotExposeMutableInternalStorage()
    {
        var source = new byte[] { 1, 2, 3 };
        var value = DynamoDbKeyValue.FromBinary(source);
        source[0] = 99;

        var returned = value.GetBinaryValue();
        returned[1] = 88;

        value.Kind.Should().Be(DynamoDbKeyValueKind.Binary);
        value.GetBinaryValue().Should().Equal(1, 2, 3);
    }

    [Fact]
    public void FromBinary_RejectsEmptyAndOversizedValues()
    {
        var emptyAction = () => DynamoDbKeyValue.FromBinary([]);
        var oversizedAction = () => DynamoDbKeyValue.FromBinary(new byte[1025]);

        emptyAction.Should().Throw<ArgumentException>();
        oversizedAction.Should().Throw<ArgumentOutOfRangeException>();
    }
}
