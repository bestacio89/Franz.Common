using Franz.Common.AzureCosmosDB.Extensions;
using Franz.Common.Messaging.AzureCosmosDB.Configuration;
using Franz.Common.Messaging.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Franz.Common.Messaging.AzureCosmosDB.Extensions;

public static class CosmosMessagingServiceCollectionExtensions
{
  /// <summary>
  /// Registers the Cosmos EF Core outbox and inbox stores.
  /// Persistence provider configuration remains owned by Franz.Common.AzureCosmosDB.
  /// </summary>
  public static IServiceCollection AddFranzCosmosMessaging(
      this IServiceCollection services,
      IConfiguration configuration,
      bool validateOnStart = true)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(configuration);

    services.AddFranzCosmosDbContext<CosmosMessagingDbContext>(configuration, validateOnStart);
    services.Configure<CosmosMessagingOptions>(configuration.GetSection("Cosmos:Messaging"));

    services.AddScoped<IMessageStore, CosmosEfMessageStore>();
    services.AddScoped<IInboxStore, CosmosEfInboxStore>();

    return services;
  }
}
