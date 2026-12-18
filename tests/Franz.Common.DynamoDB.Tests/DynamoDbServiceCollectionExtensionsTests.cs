using FluentAssertions;
using Franz.Common.DynamoDB.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Franz.Common.DynamoDB.Tests;

public sealed class DynamoDbServiceCollectionExtensionsTests
{
    [Fact]
    public void AddFranzDynamoDb_ThrowsWhenServicesIsNull()
    {
        var configuration = new ConfigurationBuilder().Build();

        var action = () => DynamoDbServiceCollectionExtensions.AddFranzDynamoDb(
            null!,
            configuration);

        action.Should().Throw<ArgumentNullException>()
            .WithParameterName("services");
    }

    [Fact]
    public void AddFranzDynamoDb_ThrowsWhenConfigurationIsNull()
    {
        var services = new ServiceCollection();

        var action = () => services.AddFranzDynamoDb(null!);

        action.Should().Throw<ArgumentNullException>()
            .WithParameterName("configuration");
    }

    [Fact]
    public void AddFranzDynamoDb_ReturnsTheOriginalServiceCollection()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        var result = services.AddFranzDynamoDb(configuration);

        result.Should().BeSameAs(services);
    }

    [Fact]
    public void AddFranzDynamoDb_RegistersDynamoDbClientDescriptor()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AWS:Region"] = "us-east-1"
            })
            .Build();

        services.AddFranzDynamoDb(configuration);

        services.Should().Contain(
            descriptor => descriptor.ServiceType == typeof(Amazon.DynamoDBv2.IAmazonDynamoDB));
    }
}
