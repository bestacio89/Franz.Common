namespace Franz.Common.DynamoDB.Exceptions;

/// <summary>Indicates that a conditional document mutation could not be applied.</summary>
public sealed class DynamoDbConcurrencyException : Exception
{
    public DynamoDbConcurrencyException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
