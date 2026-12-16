using Franz.Common.EntityFramework;
using Franz.Common.EntityFramework.Extensions;
using Franz.Common.EntityFramework.MariaDB.Extensions;
using Franz.Common.EntityFramework.Postgres.Extensions;
using Franz.Common.EntityFramework.SQLServer.Extensions;
using Franz.Common.MongoDB;
using Franz.Common.MongoDB.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Franz.Common.Messaging.EntityFramework.Extensions;

public static class ServiceCollectionExtensions
{
  /// <summary>
  /// Registers the <typeparamref name="TDbContext"/> with a relational or Mongo database provider.
  /// Cosmos contexts use the provider-owned AddCosmosInfrastructure<TContext> entry point.
  /// </summary>
  public static IServiceCollection AddDatabase<TDbContext>(
      this IServiceCollection services,
      IHostEnvironment hostEnvironment,
      IConfiguration configuration)
      where TDbContext : DbContextBase
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(configuration);

    var provider = configuration["Database:Provider"]?.ToLowerInvariant();

    services = provider switch
    {
      "mariadb" => services.AddMariaDatabase<TDbContext>(configuration),
      "postgres" => services.AddPostgresDatabase<TDbContext>(configuration),
      "sqlserver" => services.AddSqlServerDatabase<TDbContext>(configuration),
      "mongo" => services.AddMongoDbContext<MongoDbContext>(configuration),
      "cosmos" => throw new InvalidOperationException(
          "Use AddCosmosInfrastructure<TContext> from Franz.Common.AzureCosmosDB.Extensions for Cosmos contexts."),
      _ => throw new InvalidOperationException(
          $"Unsupported DB provider '{provider}'. Use one of: MariaDb, Postgres, SqlServer, Mongo.")
    };

    if (IsRelational(provider))
    {
      services
          .AddEntityRepositories<TDbContext>()
          .AddBehaviors();
    }

    return services;
  }

  private static bool IsRelational(string? provider)
      => provider is "mariadb" or "oracle" or "postgres" or "sqlserver";
}
