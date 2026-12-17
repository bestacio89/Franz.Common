using System.Collections.Concurrent;
using FluentAssertions;
using Franz.Common.Mediator;
using Franz.Common.Messaging;
using Franz.Common.Messaging.Sagas.Configuration;
using Franz.Common.MongoDB.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;
using Testcontainers.MongoDb;

namespace Franz.Common.Messaging.MongoDB.Tests.Infrastructure;

public sealed class MongoMessagingInitializationHostedServiceIntegrationTests : IAsyncLifetime
{
  private readonly MongoDbContainer _container = new MongoDbBuilder("mongo:7.0").Build();

  public Task InitializeAsync() => _container.StartAsync();

  public Task DisposeAsync() => _container.DisposeAsync().AsTask();

  [Fact]
  public void StoreConstructors_DoNotIssueMongoCommands()
  {
    var commands = new ConcurrentQueue<string>();
    var settings = MongoClientSettings.FromConnectionString(_container.GetConnectionString());
    settings.ClusterConfigurator = cluster =>
        cluster.Subscribe<CommandStartedEvent>(
            command => commands.Enqueue(command.CommandName));

    var client = new MongoClient(settings);
    var database = client.GetDatabase($"franz_constructor_tests_{Guid.NewGuid():N}");

    _ = new Franz.Common.MongoDB.Repositories.MongoMessageStore(database);
    _ = new Franz.Common.MongoDB.Repositories.MongoInboxStore(database);

    commands.Should().BeEmpty();
  }

  [Fact]
  public async Task GeneralMessagingHostStartup_ProvisionsOutboxAndInboxIndexes()
  {
    var databaseName = $"franz_general_lifecycle_{Guid.NewGuid():N}";
    var database = new MongoClient(_container.GetConnectionString()).GetDatabase(databaseName);

    using var host = Host.CreateDefaultBuilder()
        .ConfigureServices(services =>
            services.AddMongoMessageStore(_container.GetConnectionString(), databaseName))
        .Build();

    await host.StartAsync();

    var outboxIndexes = await ReadIndexesAsync(database, "OutboxMessages");
    var inboxIndexes = await ReadIndexesAsync(database, "ProcessedMessages");

    outboxIndexes.Select(index => index["name"].AsString)
        .Should()
        .Contain(
            "SentOn_1",
            "NextAttemptAt_1",
            "LeaseExpiresAt_1",
            "RetryCount_1",
            "CreatedOn_1");

    var uniqueInboxIndex = inboxIndexes.Should()
        .ContainSingle(index => index["name"].AsString == "MessageId_1")
        .Which;
    uniqueInboxIndex["unique"].AsBoolean.Should().BeTrue();

    await host.StopAsync();
  }

  [Fact]
  public async Task SagaMessagingHostStartup_ProvisionsSagaOutboxAndAuditIndexes()
  {
    var databaseName = $"franz_saga_lifecycle_{Guid.NewGuid():N}";
    var database = new MongoClient(_container.GetConnectionString()).GetDatabase(databaseName);

    using var host = Host.CreateDefaultBuilder()
        .ConfigureServices(services =>
        {
          services.AddSingleton<IMongoDatabase>(database);
          services.AddSingleton<IMessagingPublisher, TestMessagingPublisher>();
          services.AddFranzSagas(options => options.Persistence = "Mongo");
          services.AddFranzMongoSagaPersistence();
        })
        .Build();

    await host.StartAsync();

    var outboxIndexes = await ReadIndexesAsync(database, "sagaOutbox");

    // Saga inbox intentionally relies on MongoDB's implicit _id index.
    // Create the collection explicitly so that its server-managed index can be inspected.
    await database.CreateCollectionAsync("sagaInbox");
    var inboxIndexes = await ReadIndexesAsync(database, "sagaInbox");
    var auditIndexes = await ReadIndexesAsync(database, "sagaAudit");

    outboxIndexes.Select(index => index["name"].AsString)
        .Should()
        .Contain(
            "SentOn_1",
            "NextAttemptAt_1",
            "LeaseExpiresAt_1");

    inboxIndexes.Select(index => index["name"].AsString)
        .Should()
        .ContainSingle()
        .Which.Should()
        .Be("_id_");

    // AuditId is mapped to MongoDB's _id field via [BsonId].
    // Assert the compound key contract rather than the driver's generated index name.
    var expectedAuditIndexKey = new BsonDocument
    {
      { "TimestampUtc", 1 },
      { "_id", 1 }
    };

    auditIndexes.Should()
        .ContainSingle(index => index["key"].AsBsonDocument.Equals(expectedAuditIndexKey));

    await host.StopAsync();
  }

  private static async Task<List<BsonDocument>> ReadIndexesAsync(
      IMongoDatabase database,
      string collectionName)
  {
    var collection = database.GetCollection<BsonDocument>(collectionName);
    using var cursor = await collection.Indexes.ListAsync();
    return await cursor.ToListAsync();
  }

  private sealed class TestMessagingPublisher : IMessagingPublisher
  {
    public ValueTask Publish<TIntegrationEvent>(
        TIntegrationEvent integrationEvent,
        CancellationToken ct = default)
        where TIntegrationEvent : IIntegrationEvent
        => ValueTask.CompletedTask;
  }
}
