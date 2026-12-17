#nullable enable

using Franz.Common.Messaging;
using Franz.Common.Messaging.Messages;
using Franz.Common.Messaging.Storage;
using MongoDB.Driver;

namespace Franz.Common.MongoDB.Repositories;

public sealed class MongoMessageStore : IMessageStore
{
  private readonly IMongoCollection<MongoStoredMessage> _collection;
  private readonly IMongoCollection<MongoStoredMessage> _deadLetterCollection;

  public MongoMessageStore(
      IMongoDatabase database,
      string outboxCollectionName = "OutboxMessages",
      string deadLetterCollectionName = "DeadLetterMessages")
  {
    ArgumentNullException.ThrowIfNull(database);
    ArgumentException.ThrowIfNullOrWhiteSpace(outboxCollectionName);
    ArgumentException.ThrowIfNullOrWhiteSpace(deadLetterCollectionName);

    _collection = database.GetCollection<MongoStoredMessage>(outboxCollectionName);
    _deadLetterCollection = database.GetCollection<MongoStoredMessage>(deadLetterCollectionName);
  }

  internal async Task InitializeIndexesAsync(CancellationToken cancellationToken)
  {
    var indexModels = new List<CreateIndexModel<MongoStoredMessage>>
    {
      new(Builders<MongoStoredMessage>.IndexKeys.Ascending(message => message.SentOn)),
      new(Builders<MongoStoredMessage>.IndexKeys.Ascending(message => message.NextAttemptAt)),
      new(Builders<MongoStoredMessage>.IndexKeys.Ascending(message => message.LeaseExpiresAt)),
      new(Builders<MongoStoredMessage>.IndexKeys.Ascending(message => message.RetryCount)),
      new(Builders<MongoStoredMessage>.IndexKeys.Ascending(message => message.CreatedOn))
    };

    await _collection.Indexes.CreateManyAsync(indexModels, cancellationToken).ConfigureAwait(false);
  }

  public async Task SaveAsync(
      Message message,
      CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(message);

    var storedMessage = message.ToStored();
    await _collection.InsertOneAsync(
        MongoStoredMessage.FromStoredMessage(storedMessage),
        cancellationToken: cancellationToken).ConfigureAwait(false);
  }

  public async Task<IReadOnlyList<StoredMessage>> GetPendingAsync(
      CancellationToken cancellationToken = default)
  {
    var pending = await _collection
        .Find(message =>
            message.SentOn == null &&
            !message.IsDeadLetter &&
            (message.NextAttemptAt == null || message.NextAttemptAt <= DateTime.UtcNow))
        .SortBy(message => message.Id)
        .ToListAsync(cancellationToken)
        .ConfigureAwait(false);

    return pending.Select(static message => message.ToStoredMessage()).ToArray();
  }

  public async Task<IReadOnlyList<StoredMessage>> GetPendingAsync(
      int batchSize,
      CancellationToken cancellationToken = default)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

    var pending = await _collection
        .Find(message =>
            message.SentOn == null &&
            !message.IsDeadLetter &&
            (message.NextAttemptAt == null || message.NextAttemptAt <= DateTime.UtcNow))
        .SortBy(message => message.Id)
        .Limit(batchSize)
        .ToListAsync(cancellationToken)
        .ConfigureAwait(false);

    return pending.Select(static message => message.ToStoredMessage()).ToArray();
  }

  public async Task MarkAsSentAsync(
      Guid id,
      CancellationToken cancellationToken = default)
  {
    var update = Builders<MongoStoredMessage>.Update
        .Set(message => message.SentOn, DateTime.UtcNow);

    await _collection.UpdateOneAsync(
        message => message.Id == id,
        update,
        cancellationToken: cancellationToken).ConfigureAwait(false);
  }

  public async Task UpdateRetryAsync(
      StoredMessage message,
      CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(message);

    var update = Builders<MongoStoredMessage>.Update
        .Set(stored => stored.RetryCount, message.RetryCount)
        .Set(stored => stored.LastError, message.LastError)
        .Set(stored => stored.LastTriedOn, message.LastTriedOn)
        .Set(stored => stored.NextAttemptAt, message.NextAttemptAt);

    await _collection.UpdateOneAsync(
        stored => stored.Id == message.Id,
        update,
        cancellationToken: cancellationToken).ConfigureAwait(false);
  }

  public async Task MoveToDeadLetterAsync(
      StoredMessage message,
      CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(message);

    message.IsDeadLetter = true;
    var deadLetter = MongoStoredMessage.FromStoredMessage(message);

    await _deadLetterCollection.ReplaceOneAsync(
        stored => stored.Id == deadLetter.Id,
        deadLetter,
        new ReplaceOptions { IsUpsert = true },
        cancellationToken).ConfigureAwait(false);

    await _collection.DeleteOneAsync(
        stored => stored.Id == deadLetter.Id,
        cancellationToken).ConfigureAwait(false);
  }
}
