using Franz.Common.DynamoDB.Keys;

namespace Franz.Common.DynamoDB.Queries;

/// <summary>Represents a validated DynamoDB sort-key condition.</summary>
public sealed class DynamoDbSortKeyCondition
{
    private DynamoDbSortKeyCondition(
        DynamoDbSortKeyOperator @operator,
        DynamoDbKeyValue lowerBound,
        DynamoDbKeyValue? upperBound)
    {
        ArgumentNullException.ThrowIfNull(lowerBound);
        if (upperBound is not null && upperBound.Kind != lowerBound.Kind)
            throw new ArgumentException("DynamoDB sort-key range bounds must use the same scalar type.", nameof(upperBound));
        if (@operator == DynamoDbSortKeyOperator.Between && upperBound is null)
            throw new ArgumentNullException(nameof(upperBound));
        if (@operator != DynamoDbSortKeyOperator.Between && upperBound is not null)
            throw new ArgumentException("Only BETWEEN accepts an upper bound.", nameof(upperBound));
        if (@operator == DynamoDbSortKeyOperator.BeginsWith && lowerBound.Kind != DynamoDbKeyValueKind.String)
            throw new ArgumentException("begins_with requires a string sort-key prefix.", nameof(lowerBound));

        Operator = @operator;
        LowerBound = lowerBound;
        UpperBound = upperBound;
    }

    public DynamoDbSortKeyOperator Operator { get; }
    public DynamoDbKeyValue LowerBound { get; }
    public DynamoDbKeyValue? UpperBound { get; }

    public static DynamoDbSortKeyCondition Equal(DynamoDbKeyValue value) => new(DynamoDbSortKeyOperator.Equal, value, null);
    public static DynamoDbSortKeyCondition LessThan(DynamoDbKeyValue value) => new(DynamoDbSortKeyOperator.LessThan, value, null);
    public static DynamoDbSortKeyCondition LessThanOrEqual(DynamoDbKeyValue value) => new(DynamoDbSortKeyOperator.LessThanOrEqual, value, null);
    public static DynamoDbSortKeyCondition GreaterThan(DynamoDbKeyValue value) => new(DynamoDbSortKeyOperator.GreaterThan, value, null);
    public static DynamoDbSortKeyCondition GreaterThanOrEqual(DynamoDbKeyValue value) => new(DynamoDbSortKeyOperator.GreaterThanOrEqual, value, null);
    public static DynamoDbSortKeyCondition Between(DynamoDbKeyValue lowerBound, DynamoDbKeyValue upperBound)
        => new(DynamoDbSortKeyOperator.Between, lowerBound, upperBound);
    public static DynamoDbSortKeyCondition BeginsWith(string prefix)
        => new(DynamoDbSortKeyOperator.BeginsWith, DynamoDbKeyValue.FromString(prefix), null);
}
