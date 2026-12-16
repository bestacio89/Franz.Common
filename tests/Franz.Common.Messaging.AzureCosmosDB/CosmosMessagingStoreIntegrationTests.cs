using FluentAssertions;
using Franz.Common.Messaging.AzureCosmosDB;
using Franz.Common.Messaging.Messages;
using Franz.Common.Messaging.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Franz.Common.Messaging.AzureCosmosDB.Tests;

public sealed class CosmosMessagingStoreIntegrationTests(CosmosMessagingFixture fixture)
  : IClassFixture<CosmosMessagingFixture>
{
  [Fact]
  public async Task Inbox_store_registers_a_message_once_across_independent_scopes()
  {
    await using var isolated = await fixture.CreateIsolatedDatabaseAsync();
    var messageId = Guid.CreateVersion7();

    await using (var firstScope = isolated.Services.CreateAsyncScope())
    {
      var store = firstScope.ServiceProvider.GetRequiredService<IInboxStore>();
      (await store.TryRegisterAsync(messageId)).Should().BeTrue();
    }

    await using (var duplicateScope = isolated.Services.CreateAsyncScope())
    {
      var store = duplicateScope.ServiceProvider.GetRequiredService<IInboxStore>();
      (await store.TryRegisterAsync(messageId)).Should().BeFalse();
    }

    await using (var verificationScope = isolated.Services.CreateAsyncScope())
    {
      var store = verificationScope.ServiceProvider.GetRequiredService<IInboxStore>();
      (await store.HasProcessedAsync(messageId)).Should().BeTrue();
    }
  }

  [Fact]
  public async Task Outbox_store_persists_claims_and_completes_messages_under_the_lease_owner()
  {
    await using var isolated = await fixture.CreateIsolatedDatabaseAsync();
    var message = new Message("cosmos-outbox-payload");
    message.SetProperty("source", "integration-test");
    message.SetProperty("attempt", 7);
    message.SetProperty("isReplay", true);
    message.SetProperty("metadata", new Dictionary<string, string>
    {
      ["origin"] = "cosmos",
      ["purpose"] = "round-trip"
    });

    var owner = Guid.CreateVersion7();

    await using var scope = isolated.Services.CreateAsyncScope();
    var store = scope.ServiceProvider.GetRequiredService<IMessageStore>();

    await store.SaveAsync(message);

    var pending = await store.GetPendingAsync();
    var persisted = pending.Should().ContainSingle(stored => stored.Id == message.Id).Which;
    var restored = persisted.ToMessage();

    restored.GetProperty<string>("source").Should().Be("integration-test");
    restored.GetProperty<int>("attempt").Should().Be(7);
    restored.GetProperty<bool>("isReplay").Should().BeTrue();
    restored.GetProperty<Dictionary<string, string>>("metadata")
      .Should().BeEquivalentTo(new Dictionary<string, string>
      {
        ["origin"] = "cosmos",
        ["purpose"] = "round-trip"
      });

    var claimed = await store.ClaimPendingAsync(
      owner,
      TimeSpan.FromMinutes(1),
      batchSize: 10);

    claimed.Should().ContainSingle(stored =>
      stored.Id == message.Id && stored.LeaseOwnerId == owner);

    await store.MarkAsSentAsync(message.Id, owner);

    var remaining = await store.GetPendingAsync();
    remaining.Should().BeEmpty();
  }
}
