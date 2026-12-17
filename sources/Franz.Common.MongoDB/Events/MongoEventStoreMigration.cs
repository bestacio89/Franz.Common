using MongoDB.Bson;
using MongoDB.Driver;

namespace Franz.Common.MongoDB.Events;

/// <summary>
/// Migrates legacy event documents that predate StreamVersion. Each aggregate stream
/// is migrated in its own MongoDB transaction. Existing order is preserved by
/// OccurredOn followed by the immutable MongoDB ObjectId.
/// </summary>
public static class MongoEventStoreMigration
{
    public static async Task MigrateLegacyEventsAsync(
        IMongoDatabase database,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);

        var collection = database.GetCollection<BsonDocument>("Events");
        var missingVersionFilter = new BsonDocument(
            "StreamVersion",
            new BsonDocument("$exists", false));

        var legacyDocuments = await collection
            .Find(missingVersionFilter)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (legacyDocuments.Count == 0)
            return;

        var streams = legacyDocuments
            .Select(document => new AggregateStreamKey(
                document.TryGetValue("TenantId", out var tenantId)
                    ? tenantId
                    : BsonNull.Value,
                document["AggregateId"]))
            .Distinct()
            .ToArray();

        foreach (var stream in streams)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var streamFilter = new BsonDocument
            {
                ["TenantId"] = stream.TenantId,
                ["AggregateId"] = stream.AggregateId
            };

            using var session = await database.Client
                .StartSessionAsync(cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            session.StartTransaction();

            try
            {
                var documents = await collection
                    .Find(session, streamFilter)
                    .Sort(new BsonDocument
                    {
                        ["OccurredOn"] = 1,
                        ["_id"] = 1
                    })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (documents.Any(document => document.Contains("StreamVersion")))
                {
                    throw new InvalidOperationException(
                        "The event stream contains a partially migrated StreamVersion sequence. Manual reconciliation is required.");
                }

                for (var index = 0; index < documents.Count; index++)
                {
                    var documentId = documents[index]["_id"];
                    var update = new BsonDocument(
                        "$set",
                        new BsonDocument("StreamVersion", (long)index));

                    await collection.UpdateOneAsync(
                        session,
                        new BsonDocument("_id", documentId),
                        update,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                await session.CommitTransactionAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (session.IsInTransaction)
                {
                    try
                    {
                        await session.AbortTransactionAsync(CancellationToken.None)
                            .ConfigureAwait(false);
                    }
                    catch (MongoException)
                    {
                        // Preserve the migration failure.
                    }
                }

                throw;
            }
        }
    }

    private readonly record struct AggregateStreamKey(
        BsonValue TenantId,
        BsonValue AggregateId);
}
