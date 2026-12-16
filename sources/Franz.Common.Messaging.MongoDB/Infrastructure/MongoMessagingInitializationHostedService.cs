#nullable enable

using Franz.Common.Messaging.Storage;
using Franz.Common.Messaging.Sagas.Logging;
using Franz.Common.Messaging.Sagas.Persistence.Mongo;
using Franz.Common.MongoDB.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Franz.Common.MongoDB.Infrastructure;

/// <summary>
/// Provisions the indexes required by the active MongoDB messaging stores before the host starts.
/// </summary>
internal sealed class MongoMessagingInitializationHostedService : IHostedLifecycleService
{
  private readonly IServiceScopeFactory _scopeFactory;

  public MongoMessagingInitializationHostedService(IServiceScopeFactory scopeFactory)
  {
    _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
  }

  public async Task StartingAsync(CancellationToken cancellationToken)
  {
    await using var scope = _scopeFactory.CreateAsyncScope();
    var services = scope.ServiceProvider;

    switch (services.GetService<IMessageStore>())
    {
      case MongoMessageStore messageStore:
        await messageStore.InitializeIndexesAsync(cancellationToken).ConfigureAwait(false);
        break;

      case MongoSagaMessageStore sagaMessageStore:
        await sagaMessageStore.InitializeIndexesAsync(cancellationToken).ConfigureAwait(false);
        break;
    }

    switch (services.GetService<IInboxStore>())
    {
      case MongoInboxStore inboxStore:
        await inboxStore.InitializeIndexesAsync(cancellationToken).ConfigureAwait(false);
        break;

      case MongoSagaInboxStore:
        // MessageId is the BSON _id field; MongoDB provisions its unique index automatically.
        break;
    }

    var auditStore = services.GetService<ISagaAuditStore>();
    if (auditStore is not null)
      await auditStore.InitializeAsync(cancellationToken).ConfigureAwait(false);
  }

  public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

  public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

  public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

  public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

  public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
