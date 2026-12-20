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

[DynamoDbDocument]
public sealed class GeneratedCompositeCollectionsDocument
{
    public GeneratedCompositeCollectionsDocument()
    {
    }

    public List<string> Tags { get; init; } = [];
    public int[] Scores { get; init; } = [];
    public Dictionary<string, string?> Metadata { get; init; } = new(StringComparer.Ordinal);
    public List<int?>? OptionalNumbers { get; init; }
    public IReadOnlyList<Guid> Identifiers { get; init; } = [];
}

[DynamoDbDocument]
public sealed class GeneratedAddressDocument
{
    public GeneratedAddressDocument(string city) => City = city;
    public string City { get; }
    public string? PostalCode { get; init; }
}

[DynamoDbDocument]
public sealed class GeneratedLineItemDocument
{
    public GeneratedLineItemDocument(string sku, int quantity) { Sku = sku; Quantity = quantity; }
    public string Sku { get; }
    public int Quantity { get; }
}

[DynamoDbDocument]
public sealed class GeneratedNestedOrderDocument
{
    public GeneratedNestedOrderDocument(string orderId) => OrderId = orderId;
    public string OrderId { get; }
    public GeneratedAddressDocument? ShippingAddress { get; init; }
    public List<GeneratedLineItemDocument> Items { get; init; } = [];
    public Dictionary<string, GeneratedAddressDocument> Locations { get; init; } = new(StringComparer.Ordinal);
}

public enum GeneratedPaymentState
{
    Pending,
    Settled
}

[DynamoDbDocument]
public sealed class GeneratedNativeSetsDocument
{
    public GeneratedNativeSetsDocument()
    {
    }

    [DynamoDbSet]
    public HashSet<string> Labels { get; init; } = new(StringComparer.Ordinal);

    [DynamoDbSet]
    public ISet<int> SequenceNumbers { get; init; } = new HashSet<int>();

    [DynamoDbSet]
    public HashSet<GeneratedPaymentState> States { get; init; } = [];

    [DynamoDbSet]
    public IReadOnlySet<byte[]> BinaryDigests { get; init; } = new HashSet<byte[]>();

    [DynamoDbSet]
    public HashSet<double>? OptionalMeasurements { get; init; }

}

[DynamoDbPolymorphicDocument("kind")]
[DynamoDbDerivedType(typeof(GeneratedCardPayment), "card")]
[DynamoDbDerivedType(typeof(GeneratedBankTransfer), "bank-transfer")]
public interface IGeneratedPaymentMethod
{
}

public sealed class GeneratedUnregisteredPayment : IGeneratedPaymentMethod
{
}

[DynamoDbDocument]
public sealed class GeneratedCardPayment : IGeneratedPaymentMethod
{
    public GeneratedCardPayment(string lastFourDigits) => LastFourDigits = lastFourDigits;
    public string LastFourDigits { get; }
}

[DynamoDbDocument]
public sealed class GeneratedBankTransfer : IGeneratedPaymentMethod
{
    public GeneratedBankTransfer(string iban) => Iban = iban;
    public string Iban { get; }
}

[DynamoDbDocument]
public sealed class GeneratedPaymentDocument
{
    public GeneratedPaymentDocument(string paymentId) => PaymentId = paymentId;
    public string PaymentId { get; }
    public IGeneratedPaymentMethod Method { get; init; } = new GeneratedCardPayment("0000");
}

[DynamoDbDocument]
public sealed class GeneratedCompositeIntegrationDocument
{
    public GeneratedCompositeIntegrationDocument(string documentId) => DocumentId = documentId;
    public string DocumentId { get; }
    public GeneratedNestedOrderDocument Order { get; init; } =
        new("default-order");
    public IGeneratedPaymentMethod Payment { get; init; } =
        new GeneratedCardPayment("0000");
    [DynamoDbSet]
    public HashSet<string> Labels { get; init; } = new(StringComparer.Ordinal);
}

public sealed class ManualGeneratedOrderDocumentSerializer : IDynamoDbDocumentSerializer<GeneratedOrderDocument>
{
    public Dictionary<string, AttributeValue> Serialize(GeneratedOrderDocument value)
        => new(StringComparer.Ordinal)
        {
            ["order_id"] = new() { S = value.OrderId },
            ["total_amount"] = new() { N = value.Total.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            ["Note"] = value.Note is null ? new AttributeValue { NULL = true } : new AttributeValue { S = value.Note },
            ["Payload"] = new() { B = new MemoryStream((byte[])value.Payload.Clone(), false) },
            ["Score"] = new() { N = value.Score.ToString(System.Globalization.CultureInfo.InvariantCulture) }
        };

    public GeneratedOrderDocument Deserialize(IReadOnlyDictionary<string, AttributeValue> attributes)
    {
        var document = new GeneratedOrderDocument(
            attributes["order_id"].S!,
            decimal.Parse(attributes["total_amount"].N!, System.Globalization.CultureInfo.InvariantCulture))
        {
            Note = attributes["Note"].NULL == true ? null : attributes["Note"].S,
            Payload = attributes["Payload"].B!.ToArray(),
            Score = double.Parse(attributes["Score"].N!, System.Globalization.CultureInfo.InvariantCulture)
        };
        return document;
    }
}

public sealed class DynamoDbGeneratedSerializerTests
{
    [Fact]
    public void GeneratedAndManualSerializers_AreInterchangeableForTheSameDocumentContract()
    {
        IDynamoDbDocumentSerializer<GeneratedOrderDocument> generated =
            new GeneratedOrderDocumentDynamoDbDocumentSerializer();
        IDynamoDbDocumentSerializer<GeneratedOrderDocument> manual =
            new ManualGeneratedOrderDocumentSerializer();
        var source = new GeneratedOrderDocument("ORD-PARITY", 987.65m)
        {
            Note = "manual-generated-parity",
            Payload = [9, 8, 7],
            Score = 12.5d
        };

        var generatedAttributes = generated.Serialize(source);
        var manualAttributes = manual.Serialize(source);

        generatedAttributes.Keys.Should().BeEquivalentTo(manualAttributes.Keys);
        generatedAttributes["order_id"].S.Should().Be(manualAttributes["order_id"].S);
        generatedAttributes["total_amount"].N.Should().Be(manualAttributes["total_amount"].N);
        generatedAttributes["Note"].S.Should().Be(manualAttributes["Note"].S);
        generatedAttributes["Payload"].B!.ToArray().Should().Equal(manualAttributes["Payload"].B!.ToArray());
        generatedAttributes["Score"].N.Should().Be(manualAttributes["Score"].N);

        manual.Deserialize(generatedAttributes).Should().BeEquivalentTo(source);
        generated.Deserialize(manualAttributes).Should().BeEquivalentTo(source);
    }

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

    [Fact]
    public void GeneratedSerializer_RoundTripsListsArraysAndDictionaries()
    {
        IDynamoDbDocumentSerializer<GeneratedCompositeCollectionsDocument> serializer =
            new GeneratedCompositeCollectionsDocumentDynamoDbDocumentSerializer();
        var source = new GeneratedCompositeCollectionsDocument
        {
            Tags = ["priority", "expedited"],
            Scores = [3, 5, 8],
            Metadata = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["region"] = "eu-west-1",
                ["optional"] = null
            },
            OptionalNumbers = [1, null, 3],
            Identifiers = [Guid.Parse("9fbd6e31-7c7d-4c7f-8fd5-80c81d2f3f11")]
        };

        var attributes = serializer.Serialize(source);
        var restored = serializer.Deserialize(attributes);

        attributes["Tags"].L.Should().HaveCount(2);
        attributes["Scores"].L.Should().HaveCount(3);
        attributes["Metadata"].M.Should().ContainKey("region");
        attributes["Metadata"].M["optional"].NULL.Should().BeTrue();
        attributes["OptionalNumbers"].L.Should().HaveCount(3);
        attributes["Identifiers"].L.Should().ContainSingle();
        restored.Tags.Should().Equal(source.Tags);
        restored.Scores.Should().Equal(source.Scores);
        restored.Metadata.Should().BeEquivalentTo(source.Metadata);
        restored.OptionalNumbers.Should().Equal(source.OptionalNumbers);
        restored.Identifiers.Should().Equal(source.Identifiers);
    }

    [Fact]
    public void GeneratedSerializer_RoundTripsNestedDocumentsInPropertiesCollectionsAndDictionaries()
    {
        IDynamoDbDocumentSerializer<GeneratedNestedOrderDocument> serializer = new GeneratedNestedOrderDocumentDynamoDbDocumentSerializer();
        var source = new GeneratedNestedOrderDocument("ORD-NESTED")
        {
            ShippingAddress = new GeneratedAddressDocument("Toulouse") { PostalCode = "31000" },
            Items = [new GeneratedLineItemDocument("SKU-1", 2), new GeneratedLineItemDocument("SKU-2", 4)],
            Locations = new Dictionary<string, GeneratedAddressDocument>(StringComparer.Ordinal) { ["warehouse"] = new GeneratedAddressDocument("Lyon") }
        };
        var attributes = serializer.Serialize(source);
        var restored = serializer.Deserialize(attributes);
        attributes["ShippingAddress"].M.Should().ContainKey("City");
        attributes["Items"].L.Should().HaveCount(2);
        attributes["Locations"].M.Should().ContainKey("warehouse");
        restored.ShippingAddress!.City.Should().Be("Toulouse");
        restored.ShippingAddress.PostalCode.Should().Be("31000");
        restored.Items.Should().BeEquivalentTo(source.Items);
        restored.Locations["warehouse"].City.Should().Be("Lyon");
    }

    [Fact]
    public void GeneratedSerializer_RoundTripsNativeStringNumberEnumAndBinarySets()
    {
        IDynamoDbDocumentSerializer<GeneratedNativeSetsDocument> serializer =
            new GeneratedNativeSetsDocumentDynamoDbDocumentSerializer();
        var source = new GeneratedNativeSetsDocument
        {
            Labels = new HashSet<string>(StringComparer.Ordinal) { "priority", "expedited" },
            SequenceNumbers = new HashSet<int> { 2, 5, 8 },
            States = new HashSet<GeneratedPaymentState> { GeneratedPaymentState.Pending, GeneratedPaymentState.Settled },
            BinaryDigests = new HashSet<byte[]>
            {
                new byte[] { 1, 2, 3 }
            },
            OptionalMeasurements = null
        };

        var attributes = serializer.Serialize(source);
        var restored = serializer.Deserialize(attributes);

        attributes["Labels"].SS.Should().BeEquivalentTo("priority", "expedited");
        attributes["SequenceNumbers"].NS.Should().BeEquivalentTo("2", "5", "8");
        attributes["States"].SS.Should().BeEquivalentTo("Pending", "Settled");
        attributes["BinaryDigests"].BS!.Select(stream => stream.ToArray()).Should()
            .BeEquivalentTo(new[] { new byte[] { 1, 2, 3 } });
        attributes["OptionalMeasurements"].NULL.Should().BeTrue();
        restored.Labels.Should().BeEquivalentTo(source.Labels);
        restored.SequenceNumbers.Should().BeEquivalentTo(source.SequenceNumbers);
        restored.States.Should().BeEquivalentTo(source.States);
        restored.BinaryDigests.Should().BeEquivalentTo(source.BinaryDigests, options => options.WithStrictOrdering());
        restored.OptionalMeasurements.Should().BeNull();
    }

    [Fact]
    public void GeneratedSerializer_RejectsEmptyDuplicateAndNonFiniteSetValues()
    {
        IDynamoDbDocumentSerializer<GeneratedNativeSetsDocument> serializer =
            new GeneratedNativeSetsDocumentDynamoDbDocumentSerializer();

        var empty = new GeneratedNativeSetsDocument { Labels = [] };
        Action serializeEmpty = () => serializer.Serialize(empty);
        serializeEmpty.Should().Throw<ArgumentException>().WithMessage("*sets cannot be empty*");

        var duplicateBinary = new GeneratedNativeSetsDocument
        {
            Labels = new HashSet<string> { "valid" },
            SequenceNumbers = new HashSet<int> { 1 },
            States = new HashSet<GeneratedPaymentState> { GeneratedPaymentState.Pending },
            BinaryDigests = new HashSet<byte[]>
            {
                new byte[] { 4, 5 },
                new byte[] { 4, 5 }
            },
            OptionalMeasurements = new HashSet<double> { 1d }
        };
        Action serializeDuplicateBinary = () => serializer.Serialize(duplicateBinary);
        serializeDuplicateBinary.Should().Throw<ArgumentException>().WithMessage("*duplicate values*");

        var nonFinite = new GeneratedNativeSetsDocument
        {
            Labels = new HashSet<string> { "valid" },
            SequenceNumbers = new HashSet<int> { 1 },
            States = new HashSet<GeneratedPaymentState> { GeneratedPaymentState.Pending },
            BinaryDigests = new HashSet<byte[]> { new byte[] { 1, 2 } },
            OptionalMeasurements = new HashSet<double> { double.NaN }
        };
        Action serializeNonFinite = () => serializer.Serialize(nonFinite);
        serializeNonFinite.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*DynamoDB numbers must be finite*");
    }

    [Fact]
    public void GeneratedSerializer_RejectsNullNonNullableSetContainers()
    {
        IDynamoDbDocumentSerializer<GeneratedNativeSetsDocument> serializer =
            new GeneratedNativeSetsDocumentDynamoDbDocumentSerializer();
        var source = new GeneratedNativeSetsDocument { Labels = null! };

        Action serialize = () => serializer.Serialize(source);

        serialize.Should().Throw<ArgumentNullException>()
            .WithParameterName("values");
    }

    [Fact]
    public void GeneratedSerializer_RejectsNullStringSetElements()
    {
        IDynamoDbDocumentSerializer<GeneratedNativeSetsDocument> serializer =
            new GeneratedNativeSetsDocumentDynamoDbDocumentSerializer();
        var source = new GeneratedNativeSetsDocument
        {
            Labels = new HashSet<string>(StringComparer.Ordinal) { null! }
        };

        Action serialize = () => serializer.Serialize(source);

        serialize.Should().Throw<ArgumentException>().WithMessage("*sets cannot contain null values*");
    }

    [Fact]
    public void GeneratedPolymorphicSerializer_RoundTripsEveryRegisteredDerivedType()
    {
        IDynamoDbDocumentSerializer<IGeneratedPaymentMethod> serializer =
            new IGeneratedPaymentMethodDynamoDbDocumentSerializer();
        var cardAttributes = serializer.Serialize(new GeneratedCardPayment("1234"));
        var bankAttributes = serializer.Serialize(new GeneratedBankTransfer("FR761234"));

        cardAttributes["kind"].S.Should().Be("card");
        bankAttributes["kind"].S.Should().Be("bank-transfer");
        serializer.Deserialize(cardAttributes).Should().BeOfType<GeneratedCardPayment>()
            .Which.LastFourDigits.Should().Be("1234");
        serializer.Deserialize(bankAttributes).Should().BeOfType<GeneratedBankTransfer>()
            .Which.Iban.Should().Be("FR761234");
    }

    [Fact]
    public void GeneratedPolymorphicSerializer_RejectsUnknownRuntimeTypesAndDiscriminators()
    {
        IDynamoDbDocumentSerializer<IGeneratedPaymentMethod> serializer =
            new IGeneratedPaymentMethodDynamoDbDocumentSerializer();

        Action serializeUnknown = () => serializer.Serialize(new GeneratedUnregisteredPayment());
        serializeUnknown.Should().Throw<NotSupportedException>()
            .WithMessage("*not registered in the closed DynamoDB polymorphic contract*");

        var unknownDiscriminator = new Dictionary<string, AttributeValue>
        {
            ["kind"] = new() { S = "cash" }
        };
        Action deserializeUnknown = () => serializer.Deserialize(unknownDiscriminator);
        deserializeUnknown.Should().Throw<FormatException>()
            .WithMessage("*discriminator is unknown*");
    }

    [Fact]
    public void GeneratedSerializer_RoundTripsPolymorphicNestedDocumentProperties()
    {
        IDynamoDbDocumentSerializer<GeneratedPaymentDocument> serializer =
            new GeneratedPaymentDocumentDynamoDbDocumentSerializer();
        var source = new GeneratedPaymentDocument("PAY-01")
        {
            Method = new GeneratedBankTransfer("FR761234")
        };
        var attributes = serializer.Serialize(source);
        var restored = serializer.Deserialize(attributes);

        attributes["Method"].M["kind"].S.Should().Be("bank-transfer");
        restored.Method.Should().BeOfType<GeneratedBankTransfer>()
            .Which.Iban.Should().Be("FR761234");
    }

    [Fact]
    public void GeneratedSerializer_PreservesNullAndEmptyCollectionSemantics()
    {
        IDynamoDbDocumentSerializer<GeneratedCompositeCollectionsDocument> serializer =
            new GeneratedCompositeCollectionsDocumentDynamoDbDocumentSerializer();
        var source = new GeneratedCompositeCollectionsDocument
        {
            Tags = [],
            Scores = [],
            Metadata = new Dictionary<string, string?>(StringComparer.Ordinal),
            OptionalNumbers = null,
            Identifiers = []
        };

        var attributes = serializer.Serialize(source);
        var restored = serializer.Deserialize(attributes);

        attributes["Tags"].L.Should().BeEmpty();
        attributes["Scores"].L.Should().BeEmpty();
        attributes["Metadata"].M.Should().BeEmpty();
        attributes["OptionalNumbers"].NULL.Should().BeTrue();
        restored.Tags.Should().BeEmpty();
        restored.Scores.Should().BeEmpty();
        restored.Metadata.Should().BeEmpty();
        restored.OptionalNumbers.Should().BeNull();
    }
}
