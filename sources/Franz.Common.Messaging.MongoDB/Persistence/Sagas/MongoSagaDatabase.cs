#nullable enable

using MongoDB.Driver;

namespace Franz.Common.Messaging.Sagas.Persistence.Mongo;

/// <summary>
/// Keeps the MongoDB messaging database scoped to this adapter instead of
/// publishing it as a global IMongoDatabase registration.
/// </summary>
internal sealed class MongoSagaDatabase
{
  public MongoSagaDatabase(IMongoDatabase database)
  {
    Database = database ?? throw new ArgumentNullException(nameof(database));
  }

  public IMongoDatabase Database { get; }
}
