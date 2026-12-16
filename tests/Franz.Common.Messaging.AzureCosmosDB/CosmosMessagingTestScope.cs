using Franz.Common.Messaging.AzureCosmosDB;
using Microsoft.Extensions.DependencyInjection;

namespace Franz.Common.Messaging.AzureCosmosDB.Tests;

public sealed class CosmosMessagingTestScope : IAsyncDisposable
{
  private int _disposed;

  public CosmosMessagingTestScope(IServiceProvider services)
  {
    Services = services ?? throw new ArgumentNullException(nameof(services));
  }

  public IServiceProvider Services { get; }

  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0)
      return;

    try
    {
      await using var scope = Services.CreateAsyncScope();
      var context = scope.ServiceProvider.GetRequiredService<CosmosMessagingDbContext>();
      await context.Database.EnsureDeletedAsync();
    }
    finally
    {
      if (Services is IAsyncDisposable asyncDisposable)
        await asyncDisposable.DisposeAsync();
      else
        (Services as IDisposable)?.Dispose();
    }
  }
}
