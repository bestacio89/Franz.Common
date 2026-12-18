using Amazon.DynamoDBv2.Model;
using FluentAssertions;
using Franz.Common.DynamoDB.Documents;
using Franz.Common.DynamoDB.Exceptions;
using Franz.Common.DynamoDB.Keys;
using Franz.Common.DynamoDB.Queries;
using Franz.Common.DynamoDB.Repositories;
using Franz.Common.DynamoDB.Tenancy;

namespace Franz.Common.DynamoDB.Tests.Documents;

public sealed class DynamoDbQueryPaginationContractTests
{
    [Fact]
    public void QueryRequest_RequiresLogicalPartitionAndValidPageSize()
    {
        var valid = new DynamoDbQueryRequest("orders", pageSize: 25);

        valid.LogicalPartitionKey.Should().Be("orders");
        valid.PageSize.Should().Be(25);

        FluentActions.Invoking(() => new DynamoDbQueryRequest(" ", pageSize: 1))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new DynamoDbQueryRequest("orders", pageSize: 0))
            .Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => new DynamoDbQueryRequest("orders", pageSize: 1001))
            .Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void SortKeyConditions_RepresentSupportedDynamoDbOperatorsWithoutExpressionConcatenation()
    {
        DynamoDbSortKeyCondition.Equal(DynamoDbKeyValue.FromString("ORDER#1"))
            .Operator.Should().Be(DynamoDbSortKeyOperator.Equal);
        DynamoDbSortKeyCondition.BeginsWith("ORDER#")
            .Operator.Should().Be(DynamoDbSortKeyOperator.BeginsWith);
        DynamoDbSortKeyCondition.Between(
            DynamoDbKeyValue.FromString("ORDER#1"),
            DynamoDbKeyValue.FromString("ORDER#9"))
            .Operator.Should().Be(DynamoDbSortKeyOperator.Between);
    }

    [Fact]
    public void ContinuationTokenKeyProvider_ExposesCurrentAndHistoricalKeyLookup()
    {
        typeof(IDynamoDbContinuationTokenKeyProvider).GetProperty(nameof(IDynamoDbContinuationTokenKeyProvider.CurrentKeyId))
            .Should().NotBeNull();
        typeof(IDynamoDbContinuationTokenKeyProvider).GetMethod(nameof(IDynamoDbContinuationTokenKeyProvider.GetKeyAsync))
            .Should().NotBeNull();
    }

    [Fact]
    public void QueryPage_ExposesItemsAndOpaqueContinuationToken()
    {
        typeof(DynamoDbQueryPage<>).GetProperty(nameof(DynamoDbQueryPage<object>.Items))
            .Should().NotBeNull();
        typeof(DynamoDbQueryPage<>).GetProperty(nameof(DynamoDbQueryPage<object>.ContinuationToken))
            .Should().NotBeNull();
    }
}
