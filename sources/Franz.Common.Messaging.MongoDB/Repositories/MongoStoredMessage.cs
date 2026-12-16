#nullable enable

using Franz.Common.Messaging;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Franz.Common.MongoDB.Repositories;

/// <summary>
/// MongoDB-specific representation of the provider-neutral StoredMessage contract.
/// GUID representation metadata remains inside the MongoDB adapter.
/// </summary>
internal sealed class MongoStoredMessage
{
  [BsonId]
  [BsonGuidRepresentation(GuidRepresentation.Standard)]
  public Guid Id { get; set; } = Guid.CreateVersion7();

  public string Body { get; set; } = string.Empty;

  public IDictionary<string, string[]> Headers { get; set; } =
      new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

  public IDictionary<string, object> Properties { get; set; } =
      new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

  [BsonGuidRepresentation(GuidRepresentation.Standard)]
  public Guid? CorrelationId { get; set; }

  public string? MessageType { get; set; }

  public DateTime CreatedOn { get; set; } = DateTime.UtcNow;

  public DateTime? SentOn { get; set; }

  public int RetryCount { get; set; }

  public string? LastError { get; set; }

  public DateTime? LastTriedOn { get; set; }

  public DateTime? NextAttemptAt { get; set; }

  [BsonGuidRepresentation(GuidRepresentation.Standard)]
  public Guid? LeaseOwnerId { get; set; }

  public DateTime? LeaseExpiresAt { get; set; }

  public bool IsDeadLetter { get; set; }

  public static MongoStoredMessage FromStoredMessage(StoredMessage message)
  {
    ArgumentNullException.ThrowIfNull(message);

    return new MongoStoredMessage
    {
      Id = message.Id,
      Body = message.Body,
      Headers = new Dictionary<string, string[]>(
          message.Headers,
          StringComparer.OrdinalIgnoreCase),
      Properties = new Dictionary<string, object>(
          message.Properties,
          StringComparer.OrdinalIgnoreCase),
      CorrelationId = message.CorrelationId,
      MessageType = message.MessageType,
      CreatedOn = message.CreatedOn,
      SentOn = message.SentOn,
      RetryCount = message.RetryCount,
      LastError = message.LastError,
      LastTriedOn = message.LastTriedOn,
      NextAttemptAt = message.NextAttemptAt,
      LeaseOwnerId = message.LeaseOwnerId,
      LeaseExpiresAt = message.LeaseExpiresAt,
      IsDeadLetter = message.IsDeadLetter
    };
  }

  public StoredMessage ToStoredMessage()
  {
    return new StoredMessage
    {
      Id = Id,
      Body = Body,
      Headers = new Dictionary<string, string[]>(
          Headers,
          StringComparer.OrdinalIgnoreCase),
      Properties = new Dictionary<string, object>(
          Properties,
          StringComparer.OrdinalIgnoreCase),
      CorrelationId = CorrelationId,
      MessageType = MessageType,
      CreatedOn = CreatedOn,
      SentOn = SentOn,
      RetryCount = RetryCount,
      LastError = LastError,
      LastTriedOn = LastTriedOn,
      NextAttemptAt = NextAttemptAt,
      LeaseOwnerId = LeaseOwnerId,
      LeaseExpiresAt = LeaseExpiresAt,
      IsDeadLetter = IsDeadLetter
    };
  }
}
