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
}

public sealed class DynamoDbGeneratedSerializerTests
{
    [Fact]
    public void GeneratedSerializer_RoundTripsConstructorBoundAndNullableProperties()
    {
        IDynamoDbDocumentSerializer<GeneratedOrderDocument> serializer = new GeneratedOrderDocumentDynamoDbDocumentSerializer();
        var source = new GeneratedOrderDocument("ORD-42", 123.45m) { Note = "priority" };

        var attributes = serializer.Serialize(source);
        var restored = serializer.Deserialize(attributes);

        attributes["order_id"].S.Should().Be("ORD-42");
        attributes["total_amount"].N.Should().Be("123.45");
        attributes["Note"].S.Should().Be("priority");
        restored.OrderId.Should().Be(source.OrderId);
        restored.Total.Should().Be(source.Total);
        restored.Note.Should().Be(source.Note);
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
