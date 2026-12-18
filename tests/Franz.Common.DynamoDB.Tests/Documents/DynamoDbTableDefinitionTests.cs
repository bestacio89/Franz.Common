using FluentAssertions;
using Franz.Common.DynamoDB.Documents;

namespace Franz.Common.DynamoDB.Tests.Documents;

public sealed class DynamoDbTableDefinitionTests
{
    [Fact]
    public void Constructor_PreservesExplicitTableAndKeyAttributeNames()
    {
        var definition = new DynamoDbTableDefinition("orders", "tenant_partition", "order_sort");

        definition.TableName.Should().Be("orders");
        definition.PartitionKeyAttributeName.Should().Be("tenant_partition");
        definition.SortKeyAttributeName.Should().Be("order_sort");
        definition.VersionAttributeName.Should().Be(DynamoDbTableDefinition.DefaultVersionAttributeName);
    }

    [Fact]
    public void Constructor_RejectsPartitionAndSortKeyNameCollision()
    {
        var action = () => new DynamoDbTableDefinition("orders", "pk", "pk");

        action.Should().Throw<ArgumentException>()
            .WithParameterName("sortKeyAttributeName");
    }

    [Fact]
    public void Constructor_RejectsReservedVersionAttributeAsPartitionKey()
    {
        var action = () => new DynamoDbTableDefinition(
            "orders", DynamoDbTableDefinition.DefaultVersionAttributeName);

        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Constructor_RejectsReservedVersionAttributeAsSortKey()
    {
        var action = () => new DynamoDbTableDefinition(
            "orders", "pk", DynamoDbTableDefinition.DefaultVersionAttributeName);

        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Constructor_RejectsMissingRequiredNames()
    {
        var action = () => new DynamoDbTableDefinition(" ", "pk");

        action.Should().Throw<ArgumentException>()
            .WithParameterName("tableName");
    }
}
