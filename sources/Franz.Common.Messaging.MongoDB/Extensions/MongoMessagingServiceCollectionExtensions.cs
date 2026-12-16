#nullable enable
using Franz.Common.Messaging;
using Franz.Common.Messaging.Storage;
using Franz.Common.Messaging.Sagas.Configuration;
using Franz.Common.Messaging.Sagas.Logging;
using Franz.Common.Messaging.Sagas.Persistence;
using Franz.Common.Messaging.Sagas.Persistence.Mongo;
using Franz.Common.Messaging.Sagas.Persistence.Serializer;
using Franz.Common.MongoDB.Repositories;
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
    // Keep the adapter's database private. Registering IMongoDatabase globally can
    // shadow the domain provider's own database registration in the same container.
    services.Replace(ServiceDescriptor.Singleton(
        new MongoSagaDatabase(database)));
    services.AddSingleton<IMessageStore>(
        _ => new MongoMessageStore(database, outboxCollectionName, deadLetterCollectionName));
    services.AddSingleton<IInboxStore>(_ => new MongoInboxStore(database));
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

    services.TryAddScoped<MongoSagaDatabase>(
        provider => new MongoSagaDatabase(provider.GetRequiredService<IMongoDatabase>()));
    services.TryAddScoped<MongoSagaUnitOfWork>(
        provider => new MongoSagaUnitOfWork(
            provider.GetRequiredService<MongoSagaDatabase>().Database));
    services.TryAddScoped<Franz.Common.Mediator.Pipelines.Core.IUnitOfWork>(
        provider => provider.GetRequiredService<MongoSagaUnitOfWork>());
    services.TryAddScoped<ISagaRepository>(provider =>
        new MongoSagaRepository(
            provider.GetRequiredService<MongoSagaDatabase>().Database,
            provider.GetRequiredService<ISagaStateSerializer>(),
            provider.GetRequiredService<MongoSagaUnitOfWork>()));
    services.Replace(ServiceDescriptor.Scoped<IInboxStore>(provider =>
        new MongoSagaInboxStore(
            provider.GetRequiredService<MongoSagaDatabase>().Database,
            provider.GetRequiredService<MongoSagaUnitOfWork>())));
    services.Replace(ServiceDescriptor.Scoped<IMessageStore>(provider =>
        new MongoSagaMessageStore(
            provider.GetRequiredService<MongoSagaDatabase>().Database,
            provider.GetRequiredService<MongoSagaUnitOfWork>())));
    services.Replace(ServiceDescriptor.Scoped<ISagaAuditStore>(provider =>
        new MongoSagaAuditStore(
            provider.GetRequiredService<MongoSagaDatabase>().Database,
            provider.GetRequiredService<MongoSagaUnitOfWork>())));

    return services;
  }
}
