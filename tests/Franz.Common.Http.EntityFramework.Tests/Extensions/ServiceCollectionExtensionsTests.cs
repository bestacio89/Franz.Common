using Amazon.DynamoDBv2;
using FluentAssertions;
using Franz.Common.DynamoDB.Tenancy;
using Franz.Common.EntityFramework.Extensions;
using Franz.Common.Http.EntityFramework.Extensions;
using Franz.Common.Http.EntityFramework.Transactions;
using Franz.Common.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Franz.Common.Http.EntityFramework.Tests.Extensions;

public sealed class ServiceCollectionExtensionsTests
{
  [Fact]
  public void AddDynamoDbDatabase_RegistersNativeClientAndTenantServices()
  {
    var services = new ServiceCollection();
    var configuration = CreateConfiguration(("Database:Provider", "dynamodb"));

    var returnedServices = services.AddDynamoDbDatabase(configuration);

    returnedServices.Should().BeSameAs(services);
    var dynamoClient = services.Single(descriptor => descriptor.ServiceType == typeof(IAmazonDynamoDB));
    dynamoClient.Lifetime.Should().Be(ServiceLifetime.Singleton);

    services.Should().Contain(descriptor =>
      descriptor.ServiceType == typeof(ITenantExecutionContextAccessor)
      && descriptor.Lifetime == ServiceLifetime.Scoped);
    services.Should().Contain(descriptor =>
      descriptor.ServiceType == typeof(DynamoDbTenantKeyResolver)
      && descriptor.Lifetime == ServiceLifetime.Scoped);

    services.Should().NotContain(descriptor => descriptor.ServiceType == typeof(TransactionFilter));
    services.Should().NotContain(descriptor => descriptor.ServiceType == typeof(DbContextOptions));
    services.Should().NotContain(descriptor =>
      descriptor.ServiceType.IsGenericType
      && descriptor.ServiceType.GetGenericTypeDefinition() == typeof(DbContextOptions<>));
  }

  [Theory]
  [InlineData("postgres")]
  [InlineData("mongo")]
  [InlineData("cosmos")]
  [InlineData("mariadb")]
  [InlineData("sqlserver")]
  public void AddDynamoDbDatabase_RejectsAnotherExplicitProvider(string provider)
  {
    var services = new ServiceCollection();
    var configuration = CreateConfiguration(("Database:Provider", provider));

    var action = () => services.AddDynamoDbDatabase(configuration);

    action.Should()
      .Throw<InvalidOperationException>()
      .WithMessage($"DynamoDB registration requires 'Database:Provider' = 'dynamodb'; configured value is '{provider}'.");
    services.Should().NotContain(descriptor => descriptor.ServiceType == typeof(IAmazonDynamoDB));
  }

  [Fact]
  public void AddDynamoDbDatabase_RejectsMissingProvider()
  {
    var services = new ServiceCollection();
    var configuration = CreateConfiguration();

    var action = () => services.AddDynamoDbDatabase(configuration);

    action.Should()
      .Throw<InvalidOperationException>()
      .WithMessage("DynamoDB registration requires 'Database:Provider' = 'dynamodb'; configured value is '<missing>'.");
    services.Should().BeEmpty();
  }

  [Fact]
  public void AddDynamoDbDatabase_ProviderMatchingIsCaseInsensitiveAndIgnoresSurroundingWhitespace()
  {
    var services = new ServiceCollection();
    var configuration = CreateConfiguration(("Database:Provider", "  DynamoDB  "));

    var action = () => services.AddDynamoDbDatabase(configuration);

    action.Should().NotThrow();
    services.Should().Contain(descriptor => descriptor.ServiceType == typeof(IAmazonDynamoDB));
  }

  [Fact]
  public void RegisterDatabaseForContext_RejectsDynamoDbBecauseItHasNoContext()
  {
    var services = new ServiceCollection();
    var configuration = CreateConfiguration(("Database:Provider", "dynamodb"));

    var action = () => MultiDatabaseServiceCollectionExtensions.RegisterDatabaseForContext<object>(
      services,
      configuration.GetSection("Database"));

    action.Should()
      .Throw<InvalidOperationException>()
      .WithMessage("*DynamoDB does not use a database context*AddDynamoDbDatabase*");
    services.Should().BeEmpty();
  }

  [Fact]
  public void AddDynamoDbDatabase_RejectsNullServices()
  {
    var configuration = CreateConfiguration(("Database:Provider", "dynamodb"));

    var action = () => ServiceCollectionExtensions.AddDynamoDbDatabase(null!, configuration);

    action.Should().Throw<ArgumentNullException>().WithParameterName("services");
  }

  [Fact]
  public void AddDynamoDbDatabase_RejectsNullConfiguration()
  {
    var action = () => new ServiceCollection().AddDynamoDbDatabase(null!);

    action.Should().Throw<ArgumentNullException>().WithParameterName("config");
  }

  private static IConfiguration CreateConfiguration(params (string Key, string Value)[] values)
  {
    var configuration = new ConfigurationManager();
    foreach (var (key, value) in values)
      configuration[key] = value;

    return configuration;
  }
}