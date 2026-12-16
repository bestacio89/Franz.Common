using Franz.Common.Mediator.Dispatchers;
using Franz.Common.Messaging.AzureCosmosDB.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Testcontainers.CosmosDb;
using Xunit;

namespace Franz.Common.Messaging.AzureCosmosDB.Tests;

public sealed class CosmosMessagingFixture : IAsyncLifetime
{
  private readonly CosmosDbContainer _container =
    new CosmosDbBuilder("mcr.microsoft.com/cosmosdb/linux/azure-cosmos-emulator@sha256:9a4f69121f20c1d6502db84625c71ebb441ab61b01880a7b2d3d8031c6dac429")
      .Build();

  private string _endpoint = default!;

  public async Task InitializeAsync()
  {
    await _container.StartAsync();

    var port = _container.GetMappedPublicPort(8081);
    _endpoint = $"https://localhost:{port}/";

    AppContext.SetSwitch(
      "System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport",
      true);
  }

  public async Task<CosmosMessagingTestScope> CreateIsolatedDatabaseAsync()
  {
    var databaseName = $"FranzMessagingTest_{Guid.NewGuid():N}";
    var configuration = new ConfigurationManager
    {
      ["Cosmos:Enabled"] = "true",
      ["Cosmos:AccountEndpoint"] = _endpoint,
      ["Cosmos:AccountKey"] = CosmosDbBuilder.DefaultAccountKey,
      ["Cosmos:DatabaseName"] = databaseName,
      ["Cosmos:ApplicationName"] = $"Franz.Messaging.Tests.{databaseName}"
    };

    var services = new ServiceCollection();
    services.AddLogging();
    services.AddSingleton(Substitute.For<IDispatcher>());
    services.AddFranzCosmosMessaging(configuration);

    var provider = services.BuildServiceProvider();

    try
    {
      await using var scope = provider.CreateAsyncScope();
      var context = scope.ServiceProvider.GetRequiredService<CosmosMessagingDbContext>();
      await context.Database.EnsureCreatedAsync();

      return new CosmosMessagingTestScope(provider);
    }
    catch
    {
      if (provider is IAsyncDisposable asyncDisposable)
        await asyncDisposable.DisposeAsync();
      else
        provider.Dispose();

      throw;
    }
  }

  public async Task DisposeAsync()
  {
    await _container.DisposeAsync();
  }
}
