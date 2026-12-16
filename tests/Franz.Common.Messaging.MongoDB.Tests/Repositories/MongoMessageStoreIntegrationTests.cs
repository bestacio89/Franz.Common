using FluentAssertions;
using Franz.Common.Messaging;
using Franz.Common.Messaging.Messages;
using Franz.Common.MongoDB.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;
using Testcontainers.MongoDb;

namespace Franz.Common.Messaging.MongoDB.Tests.Repositories;

public sealed class MongoMessageStoreIntegrationTests : IAsyncLifetime
{
  private readonly MongoDbContainer _container = new MongoDbBuilder("mongo:7.0").Build();
  private MongoMessageStore _store = default!;
  private IMongoDatabase _database = default!;

  public async Task InitializeAsync()
  {
    await _container.StartAsync();
    var client = new MongoClient(_container.GetConnectionString());
    _database = client.GetDatabase($"franz_outbox_tests_{Guid.NewGuid():N}");
    _store = new MongoMessageStore(_database);
  }

  public Task DisposeAsync() => _container.DisposeAsync().AsTask();

  [Fact]
  public async Task SaveAndMarkAsSent_TransitionsMessageOutOfPendingSet()
  {
    var message = new Message("{}") { MessageType = "outbox-contract" };
    await _store.SaveAsync(message);

    (await _store.GetPendingAsync()).Should().ContainSingle().Which.Id.Should().Be(message.Id);

    await _store.MarkAsSentAsync(message.Id);

    (await _store.GetPendingAsync()).Should().BeEmpty();
  }

  [Fact]
  public async Task MoveToDeadLetter_StoresDeadLetterAndRemovesPendingMessage()
  {
    var message = new Message("{}") { MessageType = "dead-letter-contract" };
    await _store.SaveAsync(message);

    await _store.MoveToDeadLetterAsync(new StoredMessage
    {
      Id = message.Id,
      Body = "{}",
      MessageType = message.MessageType,
      CreatedOn = DateTime.UtcNow
    });

    (await _store.GetPendingAsync()).Should().BeEmpty();
    var deadLetters = await _database.GetCollection<BsonDocument>("DeadLetterMessages")
        .Find(Builders<BsonDocument>.Filter.Empty)
        .ToListAsync();

    deadLetters.Should().ContainSingle();
    deadLetters[0]["_id"].AsBsonBinaryData
        .ToGuid(GuidRepresentation.Standard)
        .Should()
        .Be(message.Id);
  }
}
