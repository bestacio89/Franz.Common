using System.Reflection;
using FluentAssertions;
using Franz.Common.DynamoDB.Keys;

namespace Franz.Common.DynamoDB.Tests.Documents;

public sealed class DynamoDbDocumentContractTests
{
    private static readonly Assembly ProviderAssembly = typeof(DynamoDbItemKey).Assembly;

    [Fact]
    public void Provider_ExposesAnExplicitDocumentSerializerContract()
    {
        var serializer = ProviderAssembly.GetType("Franz.Common.DynamoDB.Documents.IDynamoDbDocumentSerializer`1");
        serializer.Should().NotBeNull();
        serializer!.IsInterface.Should().BeTrue();
        serializer.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => method.Name)
            .Should().Contain(new[] { "Serialize", "Deserialize" });
    }

    [Fact]
    public void Provider_ExposesAnExplicitTableDefinition()
    {
        var definition = ProviderAssembly.GetType("Franz.Common.DynamoDB.Documents.DynamoDbTableDefinition");
        definition.Should().NotBeNull();
        definition!.GetConstructor(new[] { typeof(string), typeof(string), typeof(string) })
            .Should().NotBeNull();
    }

    [Fact]
    public void Provider_ExposesVersionedDocumentEnvelope()
    {
        var document = ProviderAssembly.GetType("Franz.Common.DynamoDB.Documents.DynamoDbDocument`1");
        document.Should().NotBeNull();
        document!.GetProperty("Value").Should().NotBeNull();
        document.GetProperty("Key").Should().NotBeNull();
        document.GetProperty("Version")!.PropertyType.Should().Be(typeof(long));
    }

    [Fact]
    public void Provider_ExposesTenantResolvedDocumentRepositoryAndConcurrencyContracts()
    {
        var repository = ProviderAssembly.GetType("Franz.Common.DynamoDB.Repositories.DynamoDbDocumentRepository`1");
        var concurrency = ProviderAssembly.GetType("Franz.Common.DynamoDB.Exceptions.DynamoDbConcurrencyException");
        var duplicate = ProviderAssembly.GetType("Franz.Common.DynamoDB.Exceptions.DynamoDbDocumentAlreadyExistsException");
        repository.Should().NotBeNull();
        repository!.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => method.Name)
            .Should().Contain(new[] { "CreateAsync", "GetAsync", "ReplaceAsync", "DeleteAsync" });
        concurrency.Should().NotBeNull();
        concurrency!.IsSubclassOf(typeof(Exception)).Should().BeTrue();
        duplicate.Should().NotBeNull();
        duplicate!.IsSubclassOf(typeof(Exception)).Should().BeTrue();
    }
}
