using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Extensions.NETCore.Setup;
using Amazon.Runtime;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using FluentAssertions;
using Franz.Common.DynamoDB.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Franz.Common.DynamoDB.Tests;

public sealed class DynamoDbClientRegistrationTests : IAsyncLifetime
{
    private const string ExtendDbImage =
        "docker.io/extenddb/extenddb-dev@sha256:bc698ac0eaa45b70d36620e60834c599b0eb2f0331da19cf5623d3e9a95603fd";

    private readonly IContainer _container = new ContainerBuilder(ExtendDbImage)
        .WithPortBinding(18080, true)
        .WithEnvironment("EXTENDDB__STORAGE__SQLITE__PATH", ":memory:")
        .WithWaitStrategy(
            Wait.ForUnixContainer()
                .UntilContainerIsHealthy())
        .Build();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    [Fact]
    public async Task AddFranzDynamoDb_RegistersSingletonClientConfiguredForExtendDb()
    {
        var endpoint = $"http://{_container.Hostname}:{_container.GetMappedPublicPort(18080)}";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AWS:Region"] = "us-east-1",
                ["AWS:ServiceURL"] = endpoint
            })
            .Build();

        var awsOptions = configuration.GetAWSOptions();
        awsOptions.Credentials = new BasicAWSCredentials(
            "AKIAIOSFODNN7EXAMPLE",
            "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY");

        var services = new ServiceCollection();
        services.AddFranzDynamoDb(configuration);

        services.RemoveAll<AWSOptions>();
        services.AddDefaultAWSOptions(awsOptions);

        await using var provider = services.BuildServiceProvider();
        var firstClient = provider.GetRequiredService<IAmazonDynamoDB>();
        var secondClient = provider.GetRequiredService<IAmazonDynamoDB>();

        firstClient.Should().BeSameAs(secondClient);

        var response = await firstClient.ListTablesAsync(new ListTablesRequest());

        response.TableNames.Should().BeEmpty();
    }
}
