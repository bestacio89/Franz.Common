using Amazon.DynamoDBv2.Model;
using FluentAssertions;
using Franz.Common.DynamoDB.Documents;

namespace Franz.Common.DynamoDB.Tests.Documents;

public sealed class DynamoDbValueConverterContractTests
{
    [Fact]
    public void ValueConverter_CanRoundTripAnApplicationValueThroughANativeAttribute()
    {
        IDynamoDbValueConverter<OrderCode> converter = new OrderCodeConverter();
        var value = new OrderCode("ORD-2026-001");

        var attribute = converter.ToAttributeValue(value);
        var restored = converter.FromAttributeValue(attribute);

        attribute.S.Should().Be("ORDER#ORD-2026-001");
        restored.Should().Be(value);
    }

    [Fact]
    public void ValueConverter_RejectsAnAttributeWithAnUnexpectedDynamoDbType()
    {
        IDynamoDbValueConverter<OrderCode> converter = new OrderCodeConverter();
        var attribute = new AttributeValue { N = "42" };

        Action convert = () => converter.FromAttributeValue(attribute);

        convert.Should().Throw<FormatException>()
            .WithMessage("OrderCode requires a DynamoDB String (S) attribute.");
    }

    private sealed record OrderCode(string Value);

    private sealed class OrderCodeConverter : IDynamoDbValueConverter<OrderCode>
    {
        public AttributeValue ToAttributeValue(OrderCode value)
        {
            ArgumentNullException.ThrowIfNull(value);
            ArgumentException.ThrowIfNullOrWhiteSpace(value.Value);

            return new AttributeValue { S = $"ORDER#{value.Value}" };
        }

        public OrderCode FromAttributeValue(AttributeValue attributeValue)
        {
            ArgumentNullException.ThrowIfNull(attributeValue);

            if (string.IsNullOrEmpty(attributeValue.S)
                || !attributeValue.S.StartsWith("ORDER#", StringComparison.Ordinal))
            {
                throw new FormatException("OrderCode requires a DynamoDB String (S) attribute.");
            }

            return new OrderCode(attributeValue.S["ORDER#".Length..]);
        }
    }
}
