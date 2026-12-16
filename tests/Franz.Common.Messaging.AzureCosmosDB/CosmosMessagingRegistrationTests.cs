using FluentAssertions;
using Franz.Common.AzureCosmosDB.Context;
using Franz.Common.Messaging.AzureCosmosDB;
using Franz.Common.Messaging.AzureCosmosDB.Configuration;
using Franz.Common.Messaging.AzureCosmosDB.Extensions;
using Franz.Common.Messaging.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Franz.Common.Messaging.AzureCosmosDB.Tests;

public sealed class CosmosMessagingRegistrationTests
{
  [Fact]
  public void AddFranzCosmosMessaging_registers_context_and_messaging_store_contracts()
  {
    var services = new ServiceCollection();

    services.AddFranzCosmosMessaging(CreateConfiguration(), validateOnStart: false);

    services.Should().Contain(descriptor =>
      descriptor.ServiceType == typeof(CosmosMessagingDbContext));
    services.Should().Contain(descriptor =>
      descriptor.ServiceType == typeof(IMessageStore)
      && descriptor.ImplementationType == typeof(CosmosEfMessageStore));
    services.Should().Contain(descriptor =>
      descriptor.ServiceType == typeof(IInboxStore)
      && descriptor.ImplementationType == typeof(CosmosEfInboxStore));
  }

  [Fact]
  public void Messaging_context_uses_the_shared_Cosmos_provider_base()
  {
    typeof(CosmosDbContextBase)
      .IsAssignableFrom(typeof(CosmosMessagingDbContext))
      .Should()
      .BeTrue();
  }

  [Fact]
  public void Messaging_options_are_bound_from_the_Cosmos_messaging_section()
  {
    var services = new ServiceCollection();
    services.AddFranzCosmosMessaging(CreateConfiguration(), validateOnStart: false);

    using var provider = services.BuildServiceProvider();
    var options = provider.GetRequiredService<IOptions<CosmosMessagingOptions>>().Value;

    options.ContainerName.Should().Be("MessagingRecords");
    options.RetentionDays.Should().Be(14);
  }

  private static IConfiguration CreateConfiguration()
  {
    return new ConfigurationBuilder()
      .AddInMemoryCollection(new Dictionary<string, string?>
      {
        ["Cosmos:Enabled"] = "false",
        ["Cosmos:AccountEndpoint"] = "https://localhost:8081/",
        ["Cosmos:AccountKey"] = "integration-test-key",
        ["Cosmos:DatabaseName"] = "messaging-tests",
        ["Cosmos:Messaging:ContainerName"] = "MessagingRecords",
        ["Cosmos:Messaging:RetentionDays"] = "14"
      })
      .Build();
  }
}
