namespace Franz.Common.DynamoDB.Exceptions;

/// <summary>Indicates that a conditional document create targeted an existing item.</summary>
public sealed class DynamoDbDocumentAlreadyExistsException : Exception
{
    public DynamoDbDocumentAlreadyExistsException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
