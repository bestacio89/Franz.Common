using Franz.Common.Messaging.Storage;
using Franz.Common.MongoDB.Extensions;
using Franz.Common.MongoDB.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.MongoDb;

namespace Franz.Common.Messaging.MongoDB.Tests.Repositories;

public sealed class MongoInboxStoreIntegrationTests : IAsyncLifetime
{
  private readonly MongoDbContainer _container = new MongoDbBuilder("mongo:7.0").Build();
  private IHost _host = default!;
  private IServiceScope _scope = default!;
  private MongoInboxStore _store = default!;

  public async Task InitializeAsync()
  {
    await _container.StartAsync();

    var databaseName = $"franz_inbox_tests_{Guid.NewGuid():N}";
    _host = Host.CreateDefaultBuilder()
        .ConfigureServices(services =>
            services.AddMongoMessageStore(_container.GetConnectionString(), databaseName))
        .Build();

    await _host.StartAsync();

    _scope = _host.Services.CreateScope();
    _store = (MongoInboxStore)_scope.ServiceProvider.GetRequiredService<IInboxStore>();
  }

  public async Task DisposeAsync()
  {
    _scope.Dispose();
    await _host.StopAsync();
    _host.Dispose();
    await _container.DisposeAsync();
  }

  [Fact]
  public async Task TryRegisterAsync_OnlyOneConcurrentDeliveryWins()
  {
    var messageId = Guid.CreateVersion7();

    var outcomes = await Task.WhenAll(
        Enumerable.Range(0, 16)
            .Select(_ => _store.TryRegisterAsync(messageId)));

    Assert.Single(outcomes.Where(registered => registered));
    Assert.Equal(15, outcomes.Count(registered => !registered));
    Assert.True(await _store.HasProcessedAsync(messageId));
  }

  [Fact]
  public async Task TryRegisterAsync_RejectsEmptyMessageIdentifier()
  {
    await Assert.ThrowsAsync<ArgumentException>(
        () => _store.TryRegisterAsync(Guid.Empty));
  }

  [Fact]
  public async Task TryRegisterAsync_DoesNotTreatDifferentMessagesAsDuplicates()
  {
    var firstMessageId = Guid.CreateVersion7();
    var secondMessageId = Guid.CreateVersion7();

    Assert.True(await _store.TryRegisterAsync(firstMessageId));
    Assert.True(await _store.TryRegisterAsync(secondMessageId));
  }
}
