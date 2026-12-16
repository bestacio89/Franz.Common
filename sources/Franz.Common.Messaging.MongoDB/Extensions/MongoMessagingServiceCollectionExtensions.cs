#nullable enable
using Franz.Common.Messaging;
using Franz.Common.Messaging.Storage;
using Franz.Common.Messaging.Sagas.Configuration;
using Franz.Common.Messaging.Sagas.Logging;
using Franz.Common.Messaging.Sagas.Persistence;
using Franz.Common.Messaging.Sagas.Persistence.Mongo;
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

  /// <summary>
  /// Registers MongoDB Saga persistence for a service configured with
  /// <see cref="FranzSagaOptions.Persistence"/> equal to <c>Mongo</c>.
  /// Call this after <c>AddFranzSagas</c>.
  /// </summary>
  public static IServiceCollection AddFranzMongoSagaPersistence(
      this IServiceCollection services)
  {
    ArgumentNullException.ThrowIfNull(services);

    services.TryAddScoped<MongoSagaUnitOfWork>();
    services.AddScoped<Franz.Common.Mediator.Pipelines.Core.IUnitOfWork>(
        provider => provider.GetRequiredService<MongoSagaUnitOfWork>());
    services.AddScoped<ISagaRepository, MongoSagaRepository>();
    services.AddScoped<IInboxStore, MongoSagaInboxStore>();
    services.AddScoped<IMessageStore, MongoSagaMessageStore>();
    services.AddScoped<ISagaAuditStore, MongoSagaAuditStore>();

    return services;
  }
}
