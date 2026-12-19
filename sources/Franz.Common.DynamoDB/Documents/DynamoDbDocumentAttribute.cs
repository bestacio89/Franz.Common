namespace Franz.Common.DynamoDB.Documents;

/// <summary>Marks a document type for compile-time DynamoDB serializer generation.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class DynamoDbDocumentAttribute : Attribute
{
}
