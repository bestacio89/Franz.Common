#nullable enable
using Franz.Common.Messaging;
using Franz.Common.Messaging.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;

namespace Franz.Common.MongoDB.Extensions;

/// <summary>Registers MongoDB-backed general inbox and outbox persistence.</summary>
public static class MongoMessagingServiceCollectionExtensions
{
  public static IServiceCollection AddMongoMessageStore(
      this IServiceCollection services,
      string connectionString,
      string dbName,
      string outboxCollectionName = "OutboxMessages",
      string deadLetterCollectionName = "DeadLetterMessages")
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
    ArgumentException.ThrowIfNullOrWhiteSpace(dbName);

    var client = new MongoClient(connectionString);
    var database = client.GetDatabase(dbName);
    services.TryAddSingleton<IMongoClient>(client);
    services.TryAddSingleton<IMongoDatabase>(database);
    services.TryAddSingleton<IMessageStore>(
        _ => new MongoMessageStore(database, outboxCollectionName, deadLetterCollectionName));
    services.TryAddSingleton<IInboxStore>(_ => new MongoInboxStore(database));
    return services;
  }
}
