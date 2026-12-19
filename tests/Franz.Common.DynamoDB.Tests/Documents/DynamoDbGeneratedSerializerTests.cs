using Amazon.DynamoDBv2.Model;
using FluentAssertions;
using Franz.Common.DynamoDB.Documents;

namespace Franz.Common.DynamoDB.Tests.Documents;

[DynamoDbDocument]
public sealed class GeneratedOrderDocument
{
    public GeneratedOrderDocument(string orderId, decimal total)
    {
        OrderId = orderId;
        Total = total;
    }

    [DynamoDbPropertyName("order_id")]
    [DynamoDbRequired]
    public string OrderId { get; }

    [DynamoDbPropertyName("total_amount")]
    public decimal Total { get; }

    public string? Note { get; init; }

    public byte[] Payload { get; init; } = [];

    public double Score { get; init; }
}

public sealed class DynamoDbGeneratedSerializerTests
{
    [Fact]
    public void GeneratedSerializer_RoundTripsConstructorBoundAndNullableProperties()
    {
        IDynamoDbDocumentSerializer<GeneratedOrderDocument> serializer = new GeneratedOrderDocumentDynamoDbDocumentSerializer();
        var source = new GeneratedOrderDocument("ORD-42", 123.45m) { Note = "priority", Payload = [1, 2, 3], Score = 1.5d };

        var attributes = serializer.Serialize(source);
        var restored = serializer.Deserialize(attributes);

        attributes["order_id"].S.Should().Be("ORD-42");
        attributes["total_amount"].N.Should().Be("123.45");
        attributes["Note"].S.Should().Be("priority");
        attributes["Payload"].B!.ToArray().Should().Equal(1, 2, 3);
        attributes["Score"].N.Should().Be("1.5");
        restored.OrderId.Should().Be(source.OrderId);
        restored.Total.Should().Be(source.Total);
        restored.Note.Should().Be(source.Note);
        restored.Payload.Should().Equal(source.Payload);
        restored.Score.Should().Be(source.Score);
    }

    [Fact]
    public void GeneratedSerializer_PreservesExplicitNullForNullableReferenceProperties()
    {
        IDynamoDbDocumentSerializer<GeneratedOrderDocument> serializer = new GeneratedOrderDocumentDynamoDbDocumentSerializer();
        var source = new GeneratedOrderDocument("ORD-43", 10m);

        var attributes = serializer.Serialize(source);
        var restored = serializer.Deserialize(attributes);

        attributes["Note"].NULL.Should().BeTrue();
        restored.Note.Should().BeNull();
    }

    [Fact]
    public void GeneratedSerializer_RejectsNonFiniteFloatingPointValues()
    {
        IDynamoDbDocumentSerializer<GeneratedOrderDocument> serializer = new GeneratedOrderDocumentDynamoDbDocumentSerializer();
        var source = new GeneratedOrderDocument("ORD-45", 10m) { Score = double.NaN };

        Action serialize = () => serializer.Serialize(source);

        serialize.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*DynamoDB numbers must be finite.*");
    }

    [Fact]
    public void GeneratedSerializer_RejectsMissingRequiredAttributes()
    {
        IDynamoDbDocumentSerializer<GeneratedOrderDocument> serializer = new GeneratedOrderDocumentDynamoDbDocumentSerializer();
        var source = new GeneratedOrderDocument("ORD-44", 10m);
        var attributes = serializer.Serialize(source);
        attributes.Remove("order_id");

        Action deserialize = () => serializer.Deserialize(attributes);

        deserialize.Should().Throw<FormatException>()
            .WithMessage("Required DynamoDB attribute 'order_id' is missing.");
    }
}
