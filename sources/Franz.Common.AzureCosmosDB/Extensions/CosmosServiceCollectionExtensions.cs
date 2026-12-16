#nullable enable
using Franz.Common.AzureCosmosDB.Context;
using Franz.Common.AzureCosmosDB.Messaging;
using Franz.Common.AzureCosmosDB.Options;
using Franz.Common.AzureCosmosDB.Repositories;
using Franz.Common.Business.Domain;
using Franz.Common.Business.Domain.Factories;
using Franz.Common.Business.Events;
using Franz.Common.Business.Domain.IdGenerators;
using Franz.Common.Business.Repositories;
using Franz.Common.DependencyInjection.Extensions;
using Franz.Common.Messaging.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Franz.Common.MultiTenancy;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;

namespace Franz.Common.AzureCosmosDB.Extensions;

public static class CosmosServiceCollectionExtensions
{
  private const string DefaultSection = "Cosmos";
  private static readonly Func<HttpClient> DefaultCosmosHttpClientFactory =
      static () => CreateCosmosHttpClient(allowInvalidCertificates: false);
  private static readonly Func<HttpClient> TestCosmosHttpClientFactory =
      static () => CreateCosmosHttpClient(allowInvalidCertificates: true);

  private static HttpClient CreateCosmosHttpClient(bool allowInvalidCertificates)
  {
    var handler = new HttpClientHandler();
    if (allowInvalidCertificates)
    {
      handler.ServerCertificateCustomValidationCallback =
          HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
    }

    return new HttpClient(handler);
  }


  /// <summary>
  /// Uses System.Text.Json with web defaults so native Cosmos documents follow
  /// the required lower-camel property contract (including id and tenantId).
  /// </summary>
  private sealed class TenantDocumentCosmosSerializer(JsonSerializerOptions options) : CosmosSerializer
  {
    public override T FromStream<T>(Stream stream)
    {
      ArgumentNullException.ThrowIfNull(stream);

      using (stream)
      {
        if (stream.CanSeek && stream.Length == 0)
          return default!;

        return JsonSerializer.Deserialize<T>(stream, options)!;
      }
    }

    public override Stream ToStream<T>(T input)
    {
      var stream = new MemoryStream();
      JsonSerializer.Serialize(stream, input, options);
      stream.Position = 0;
      return stream;
    }
  }

  public static IServiceCollection AddFranzCosmosDbContext<TContext>(
      this IServiceCollection services,
      IConfiguration configuration,
      bool validateOnStart = true)
      where TContext : CosmosDbContextBase
  {
    ArgumentNullException.ThrowIfNull(configuration);

    services.ConfigureCosmosOptions(configuration, validateOnStart);

    services.AddDbContext<TContext>((sp, options) =>
    {
      var cosmos = sp.GetRequiredService<IOptions<CosmosOptions>>().Value;

      if (!cosmos.Enabled)
        return;

      options.UseCosmos(
          cosmos.AccountEndpoint,
          cosmos.AccountKey,
          cosmos.DatabaseName,
          cosmosBuilder => ConfigureCosmosProvider(cosmosBuilder, cosmos)
      );
    });

    return services;
  }

  /// <summary>
  /// Registers the native Cosmos SDK client and a tenant-partition-scoped repository.
  /// The target container must be provisioned with /tenantId as its partition-key path.
  /// Native documents use the Cosmos-required lower-camel JSON contract (id, tenantId).
  /// </summary>
  public static IServiceCollection AddCosmosTenantRepository<TDocument>(
      this IServiceCollection services,
      string containerName)
      where TDocument : class, ICosmosTenantDocument
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentException.ThrowIfNullOrWhiteSpace(containerName);

    services.TryAddSingleton<CosmosClient>(sp =>
    {
      var options = sp.GetRequiredService<IOptions<CosmosOptions>>().Value;
      if (!options.Enabled)
        throw new InvalidOperationException("Cosmos DB is disabled in the current configuration.");

      return new CosmosClient(
        options.AccountEndpoint,
        options.AccountKey,
        new CosmosClientOptions
        {
          ConnectionMode = ConnectionMode.Gateway,
          AllowBulkExecution = options.EnableBulkExecution,
          Serializer = new TenantDocumentCosmosSerializer(
            new JsonSerializerOptions(JsonSerializerDefaults.Web)),
          HttpClientFactory = () =>
          {
            var handler = new HttpClientHandler();
            if (options.ApplicationName?.Contains("Tests", StringComparison.OrdinalIgnoreCase) == true)
            {
              handler.ServerCertificateCustomValidationCallback =
                HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
            }

            var httpClient = new HttpClient(handler);
            if (!string.IsNullOrWhiteSpace(options.ApplicationName))
              httpClient.DefaultRequestHeaders.Add("User-Agent", options.ApplicationName);

            return httpClient;
          }
        });
    });

    services.AddScoped<CosmosTenantRepository<TDocument>>(sp =>
    {
      var options = sp.GetRequiredService<IOptions<CosmosOptions>>().Value;
      var client = sp.GetRequiredService<CosmosClient>();
      var container = client.GetContainer(options.DatabaseName, containerName);
      var accessor = sp.GetRequiredService<ITenantExecutionContextAccessor>();

      return new CosmosTenantRepository<TDocument>(container, accessor);
    });

    return services;
  }

  public static IServiceCollection AddCosmosInfrastructure<TDbContext>(
      this IServiceCollection services,
      IConfiguration configuration)
      where TDbContext : CosmosDbContextBase
  {
    ArgumentNullException.ThrowIfNull(configuration);

    services.AddFranzCosmosDbContext<TDbContext>(configuration);

    services.AddCosmosEntityRepositories<TDbContext>();

    services.AddSingleton<IIdGenerator<Guid>, GuidV7Generator>();
    services.AddTransient(typeof(IEntityFactory<,>), typeof(EntityFactory<,>));

    return services;
  }

  public static IServiceCollection AddFranzCosmosMessaging(
      this IServiceCollection services,
      IConfiguration configuration,
      bool validateOnStart = true)
  {
    ArgumentNullException.ThrowIfNull(configuration);

    services.ConfigureCosmosOptions(configuration, validateOnStart);

    services.AddDbContext<CosmosMessagingDbContext>((sp, options) =>
    {
      var cosmos = sp.GetRequiredService<IOptions<CosmosOptions>>().Value;
      if (!cosmos.Enabled) return;

      options.UseCosmos(
          cosmos.AccountEndpoint,
          cosmos.AccountKey,
          cosmos.DatabaseName,
          cosmosBuilder => ConfigureCosmosProvider(cosmosBuilder, cosmos)
      );
    });

    services.AddScoped<IMessageStore, CosmosEfMessageStore>();
    services.AddScoped<IInboxStore, CosmosEfInboxStore>();

    return services;
  }

  private static void ConfigureCosmosOptions(
      this IServiceCollection services,
      IConfiguration configuration,
      bool validateOnStart)
  {
    ArgumentNullException.ThrowIfNull(configuration);

    var builder = services
        .AddOptions<CosmosOptions>()
        .Bind(configuration.GetSection(DefaultSection))
        .ValidateDataAnnotations();

    if (validateOnStart)
    {
      builder.Validate(o =>
      {
        if (string.IsNullOrWhiteSpace(o.AccountEndpoint))
          throw new ValidationException("Missing AccountEndpoint");

        if (string.IsNullOrWhiteSpace(o.AccountKey))
          throw new ValidationException("Missing AccountKey");

        if (string.IsNullOrWhiteSpace(o.DatabaseName))
          throw new ValidationException("Missing DatabaseName");

        return true;
      });

      builder.ValidateOnStart();
    }
  }

  private static void ConfigureCosmosProvider(
      Microsoft.EntityFrameworkCore.Infrastructure.CosmosDbContextOptionsBuilder builder,
      CosmosOptions settings)
  {
    ArgumentNullException.ThrowIfNull(settings);

    // Stable delegates prevent EF Core from creating a new internal service provider
    // for every DbContextOptions instance.
    var httpClientFactory = settings.Enabled &&
        settings.ApplicationName?.Contains("Tests", StringComparison.OrdinalIgnoreCase) == true
            ? TestCosmosHttpClientFactory
            : DefaultCosmosHttpClientFactory;

    builder.HttpClientFactory(httpClientFactory);

    builder.ConnectionMode(Microsoft.Azure.Cosmos.ConnectionMode.Gateway);
    builder.LimitToEndpoint();
  }

  public static IServiceCollection AddCosmosEntityRepositories<TDbContext>(
      this IServiceCollection services)
      where TDbContext : CosmosDbContextBase
  {
    services.AddScoped<DbContext>(sp => sp.GetRequiredService<TDbContext>());

    var entityTypes = GetEfEntityTypes(typeof(TDbContext));

    foreach (var entityType in entityTypes)
    {
      var entityContract = entityType.GetInterfaces()
          .First(contract =>
              contract.IsGenericType &&
              contract.GetGenericTypeDefinition() == typeof(IEntity<>));
      var idType = entityContract.GetGenericArguments()[0];

      var serviceType =
          typeof(IEntityRepository<,>).MakeGenericType(entityType, idType);

      var implementationType =
          typeof(CosmosEntityRepository<,,>).MakeGenericType(typeof(TDbContext), entityType, idType);

      services.AddNoDuplicateScoped(serviceType, implementationType);
    }

    return services;
  }

  private static bool ImplementsEntityInterface(Type type)
  {
    return type.GetInterfaces()
        .Any(i =>
            i.IsGenericType &&
            i.GetGenericTypeDefinition() == typeof(IEntity<>));
  }

  private static bool ImplementsAggregateRoot(Type type)
  {
    return type.GetInterfaces()
        .Any(contract =>
            contract.IsGenericType &&
            contract.GetGenericTypeDefinition() == typeof(IAggregateRoot<>));
  }

  /// <summary>
  /// Registers a Cosmos aggregate repository explicitly. Aggregate roots are never
  /// included in ordinary entity repository discovery.
  /// </summary>
  public static IServiceCollection AddCosmosAggregateRepository<
      TDbContext,
      TAggregateRoot,
      TEvent,
      TId>(this IServiceCollection services)
      where TDbContext : CosmosDbContextBase
      where TAggregateRoot : AggregateRoot<TEvent>
      where TEvent : class, IDomainEvent
  {
    ArgumentNullException.ThrowIfNull(services);

    services.AddScoped<
        IAggregateRootRepository<TAggregateRoot, TEvent, TId>,
        CosmosAggregateRepository<TDbContext, TAggregateRoot, TEvent, TId>>();

    return services;
  }

  private static IEnumerable<Type> GetEfEntityTypes(Type dbContextType)
  {
    return dbContextType
      .GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Where(p => p.PropertyType.IsGenericType)
      .Where(p => p.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>))
      .Select(p => p.PropertyType.GetGenericArguments().Single())
      .Where(ImplementsEntityInterface)
      .Where(type => !ImplementsAggregateRoot(type))
      .ToList();
  }
}
