using Franz.Common.AzureCosmosDB.Context;
using Franz.Common.AzureCosmosDB.Extensions;
using Franz.Common.DependencyInjection.Extensions;
using Franz.Common.DynamoDB.Extensions;
using Franz.Common.EntityFramework;
using Franz.Common.EntityFramework.Extensions;
using Franz.Common.EntityFramework.MariaDB.Extensions;
using Franz.Common.EntityFramework.Oracle.Extensions;
using Franz.Common.EntityFramework.Postgres.Extensions;
using Franz.Common.EntityFramework.SQLServer.Extensions;
using Franz.Common.Http.EntityFramework.Transactions;
using Franz.Common.MongoDB;
using Franz.Common.MongoDB.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Franz.Common.Http.EntityFramework.Extensions;

public static class ServiceCollectionExtensions
{
  public static IServiceCollection AddRelationalDatabase<TDbContext>(
      this IServiceCollection services,
      IHostEnvironment env,
      IConfiguration config)
      where TDbContext : DbContextBase
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(config);

    var provider = config["Database:Provider"]?.Trim().ToLowerInvariant()
        ?? throw new InvalidOperationException("Missing relational provider.");

    services = provider switch
    {
      "mariadb" => services.AddMariaDatabase<TDbContext>(config),
      "postgres" => services.AddPostgresDatabase<TDbContext>(config),
      "sqlserver" => services.AddSqlServerDatabase<TDbContext>(config),
      "oracle" => services.AddOracleDatabase<TDbContext>(config),
      _ => throw new InvalidOperationException($"Unsupported relational provider '{provider}'.")
    };

    return services
        .AddDatabaseTransactionPerHttpCall()
        .AddEntityRepositories<TDbContext>()
        .AddBehaviors();
  }

  public static IServiceCollection AddDatabaseTransactionPerHttpCall(this IServiceCollection services)
  {
    ArgumentNullException.ThrowIfNull(services);

    services
        .AddNoDuplicateScoped<TransactionFilter>()
        .AddMvc()
        .AddMvcOptions(setup =>
        {
          setup.Filters.AddService<TransactionFilter>();
        });

    return services;
  }

  public static IServiceCollection AddMongoDatabase<TMongoContext>(
      this IServiceCollection services,
      IConfiguration config)
      where TMongoContext : MongoDbContext
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(config);

    var provider = config["Database:Provider"]?.Trim();
    if (!string.Equals(provider, "mongo", StringComparison.OrdinalIgnoreCase))
      throw new InvalidOperationException("MongoDbContext requires provider 'mongo'.");

    return services.AddMongoDbContext<TMongoContext>(config);
  }

  public static IServiceCollection AddCosmosDatabase<TCosmosContext>(
      this IServiceCollection services,
      IConfiguration config)
      where TCosmosContext : CosmosDbContextBase
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(config);

    var provider = config["Database:Provider"]?.Trim();
    if (!string.Equals(provider, "cosmos", StringComparison.OrdinalIgnoreCase))
      throw new InvalidOperationException("Cosmos database provider requires 'Database:Provider' = 'cosmos'.");

    services.AddFranzCosmosDbContext<TCosmosContext>(config);

    return services;
  }

  /// <summary>
  /// Registers the native DynamoDB client and tenant-aware provider services for an application
  /// whose explicitly selected persistence provider is DynamoDB.
  /// </summary>
  /// <remarks>
  /// DynamoDB is a document store and does not use an EF Core DbContext. This method deliberately
  /// does not register EF repositories, relational transaction filters, or EF behaviors.
  /// Application document serializers, table definitions, and repositories remain application-owned.
  /// </remarks>
  public static IServiceCollection AddDynamoDbDatabase(
      this IServiceCollection services,
      IConfiguration config)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(config);

    var provider = config["Database:Provider"]?.Trim();
    if (!string.Equals(provider, "dynamodb", StringComparison.OrdinalIgnoreCase))
    {
      var configuredProvider = string.IsNullOrWhiteSpace(provider) ? "<missing>" : provider;
      throw new InvalidOperationException(
          $"DynamoDB registration requires 'Database:Provider' = 'dynamodb'; configured value is '{configuredProvider}'.");
    }

    return services.AddFranzDynamoDb(config);
  }
}