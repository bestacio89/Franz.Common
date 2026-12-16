using Franz.Common.Messaging.Storage;
using Franz.Common.Business.Domain;
using Franz.Common.Business.Events;
using Franz.Common.Mediator.Messages;
using Franz.Common.MultiTenancy;
using Franz.Common.MongoDB.Configuration;
using Franz.Common.MongoDB.Repositories.Contracts;
using Franz.Common.MongoDB.Repositories.Implementations;
using Franz.Common.MongoDB.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace Franz.Common.MongoDB.Extensions;

/// <summary>
/// Provides extension methods for registering MongoDB contexts in the DI container.
/// </summary>
public static class MongoServiceCollectionExtensions
{
  /// <summary>
  /// Registers a MongoDB context of type <typeparamref name="TContext"/> and binds
  /// its base-context options from the <c>MongoDb</c> configuration section.
  /// </summary>
  /// <typeparam name="TContext">The MongoDB context type derived from <see cref="MongoDbContext"/>.</typeparam>
  /// <param name="services">The service collection.</param>
  /// <param name="configuration">The application configuration containing the <c>MongoDb</c> section.</param>
  /// <returns>The modified service collection.</returns>
  /// <exception cref="InvalidOperationException">
  /// Thrown if the connection string or database name is missing.
  /// </exception>
  public static IServiceCollection AddMongoDbContext<TContext>(
      this IServiceCollection services,
      IConfiguration configuration)
      where TContext : MongoDbContext
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(configuration);

    var mongoDbSection = configuration.GetSection("MongoDb");
    var connectionString = mongoDbSection["ConnectionString"];
    var databaseName = mongoDbSection["DatabaseName"];
    var collectionName = mongoDbSection["Collection"];

    if (string.IsNullOrWhiteSpace(connectionString))
    {
      throw new InvalidOperationException(
          "MongoDB connection string is not configured. Please set 'MongoDb:ConnectionString' in configuration.");
    }

    if (string.IsNullOrWhiteSpace(databaseName))
    {
      throw new InvalidOperationException(
          "MongoDB database name is not configured. Please set 'MongoDb:DatabaseName' in configuration.");
    }

    // MongoClient is thread-safe and intended to be shared for the application lifetime.
    services.AddSingleton<IMongoClient>(_ => new MongoClient(connectionString));

    // Keep database lifetime scoped while sharing the singleton client.
    services.AddScoped<IMongoDatabase>(sp =>
        sp.GetRequiredService<IMongoClient>().GetDatabase(databaseName));

    // MongoDbContext consumes IOptions<MongoDBConfig>; map DatabaseName explicitly
    // because the public configuration key differs from the options property name.
    services.Configure<MongoDBConfig>(options =>
    {
      options.ConnectionString = connectionString;
      options.Database = databaseName;
      options.Collection = collectionName;
    });

    services.AddScoped<TContext>();

    return services;
  }

  /// <summary>Registers a tenant-scoped native MongoDB repository.</summary>
  public static IServiceCollection AddMongoTenantRepository<TEntity>(
      this IServiceCollection services,
      string collectionName)
      where TEntity : class, IMongoTenantEntity
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentException.ThrowIfNullOrWhiteSpace(collectionName);

    services.AddScoped<MongoTenantRepository<TEntity>>(sp =>
      new MongoTenantRepository<TEntity>(
        sp.GetRequiredService<IMongoDatabase>(),
        sp.GetRequiredService<ITenantExecutionContextAccessor>(),
        collectionName));

    return services;
  }

  /// <summary>
  /// Registers the tenant-aware MongoDB event-store repository.
  /// A validated tenant execution accessor is mandatory for this registration.
  /// </summary>
  public static IServiceCollection AddMongoTenantAggregateRepository<TAggregate, TEvent>(
      this IServiceCollection services)
      where TAggregate : AggregateRoot<TEvent>
      where TEvent : IDomainEvent, IEvent
  {
    ArgumentNullException.ThrowIfNull(services);

    services.AddScoped<MongoAggregateRepository<TAggregate, TEvent>>(sp =>
      new MongoAggregateRepository<TAggregate, TEvent>(
        sp.GetRequiredService<IMongoDatabase>(),
        sp.GetRequiredService<Franz.Common.Mediator.Dispatchers.IDispatcher>(),
        sp.GetRequiredService<ITenantExecutionContextAccessor>()));

    return services;
  }

  public static IServiceCollection AddMongoMessageStore(
    this IServiceCollection services,
    string connectionString,
    string dbName,
    string outboxCollectionName = "OutboxMessages",
    string deadLetterCollectionName = "DeadLetterMessages")
  {
    var client = new MongoClient(connectionString);
    var database = client.GetDatabase(dbName);

    // Infrastructure primitives
    services.AddSingleton<IMongoClient>(client);
    services.AddSingleton<IMongoDatabase>(database);

    // Messaging persistence
    services.AddSingleton<IMessageStore>(
      new MongoMessageStore(database, outboxCollectionName, deadLetterCollectionName));

    services.AddSingleton<IInboxStore, MongoInboxStore>();

    return services;
  }

}
