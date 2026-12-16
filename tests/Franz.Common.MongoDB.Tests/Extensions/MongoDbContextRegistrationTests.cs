using Franz.Common.MongoDB;
using Franz.Common.MongoDB.Configuration;
using Franz.Common.MongoDB.Extensions;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Testcontainers.MongoDb;

namespace Franz.Common.MongoDB.Tests.Extensions;

public sealed class MongoDbContextRegistrationTests : IAsyncLifetime
{
    private readonly MongoDbContainer _container = new MongoDbBuilder("mongo:7.0").Build();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    [Fact]
    public async Task AddMongoDbContext_BindsBaseContextOptionsAndRegistersUsableServices()
    {
        const string databaseName = "franz_context_registration";
        const string collectionName = "customers";

        var configuration = new ConfigurationManager
        {
            ["MongoDb:ConnectionString"] = _container.GetConnectionString(),
            ["MongoDb:DatabaseName"] = databaseName,
            ["MongoDb:Collection"] = collectionName
        };

        var services = new ServiceCollection();
        services.AddMongoDbContext<TestMongoDbContext>(configuration);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });

        var options = provider.GetRequiredService<IOptions<MongoDBConfig>>().Value;

        options.ConnectionString.Should().Be(_container.GetConnectionString());
        options.Database.Should().Be(databaseName);
        options.Collection.Should().Be(collectionName);

        var firstClient = provider.GetRequiredService<IMongoClient>();
        using var firstScope = provider.CreateScope();
        var context = firstScope.ServiceProvider.GetRequiredService<TestMongoDbContext>();
        var database = firstScope.ServiceProvider.GetRequiredService<IMongoDatabase>();

        context.GetCollection<BsonDocument>(collectionName).Should().NotBeNull();
        database.DatabaseNamespace.DatabaseName.Should().Be(databaseName);

        var ping = await database.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1));
        ping["ok"].ToDouble().Should().Be(1d);

        using var secondScope = provider.CreateScope();
        var secondClient = secondScope.ServiceProvider.GetRequiredService<IMongoClient>();
        secondClient.Should().BeSameAs(firstClient);
    }

    [Fact]
    public void AddMongoDbContext_RejectsMissingConnectionStringBeforeRegisteringServices()
    {
        var configuration = new ConfigurationManager
        {
            ["MongoDb:DatabaseName"] = "application"
        };

        var services = new ServiceCollection();

        var action = () => services.AddMongoDbContext<TestMongoDbContext>(configuration);

        action.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*MongoDb:ConnectionString*");

        services.Should().BeEmpty();
    }

    [Fact]
    public void AddMongoDbContext_RejectsMissingDatabaseNameBeforeRegisteringServices()
    {
        var configuration = new ConfigurationManager
        {
            ["MongoDb:ConnectionString"] = "mongodb://localhost:27017"
        };

        var services = new ServiceCollection();

        var action = () => services.AddMongoDbContext<TestMongoDbContext>(configuration);

        action.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*MongoDb:DatabaseName*");

        services.Should().BeEmpty();
    }

    private sealed class TestMongoDbContext(
        IMongoClient mongoClient,
        IOptions<MongoDBConfig> options)
        : MongoDbContext(mongoClient, options)
    {
    }
}
