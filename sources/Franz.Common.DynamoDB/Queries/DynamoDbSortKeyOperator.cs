namespace Franz.Common.DynamoDB.Queries;

/// <summary>Supported DynamoDB sort-key comparison operators.</summary>
public enum DynamoDbSortKeyOperator
{
    Equal,
    LessThan,
    LessThanOrEqual,
    GreaterThan,
    GreaterThanOrEqual,
    Between,
    BeginsWith
}
