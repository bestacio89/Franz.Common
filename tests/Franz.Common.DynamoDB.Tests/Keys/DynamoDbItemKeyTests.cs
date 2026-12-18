using FluentAssertions;
using Franz.Common.DynamoDB.Keys;

namespace Franz.Common.DynamoDB.Tests.Keys;

public sealed class DynamoDbItemKeyTests
{
    [Fact]
    public void Constructor_PreservesPartitionOnlyKey()
    {
        var key = new DynamoDbItemKey("TENANT#abc");

        key.PartitionKey.Should().Be("TENANT#abc");
        key.SortKey.Should().BeNull();
    }

    [Fact]
    public void Constructor_PreservesCompositeKeyAndTypedSortValue()
    {
        var sortKey = DynamoDbKeyValue.FromNumber("42.50");

        var key = new DynamoDbItemKey("TENANT#abc", sortKey);

        key.PartitionKey.Should().Be("TENANT#abc");
        key.SortKey.Should().BeSameAs(sortKey);
        key.SortKey!.NumberValue.Should().Be("42.50");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Constructor_RejectsEmptyPartitionKey(string partitionKey)
    {
        var action = () => new DynamoDbItemKey(partitionKey);

        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Constructor_RejectsPartitionKeysExceedingTheDynamoDbByteLimit()
    {
        var action = () => new DynamoDbItemKey(new string('p', 2049));

        action.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Constructor_RejectsInvalidUtf8PartitionKey()
    {
        var action = () => new DynamoDbItemKey("\uD800");

        action.Should().Throw<ArgumentException>();
    }
}
