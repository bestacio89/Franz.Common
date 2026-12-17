using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using System.Text.Json;

namespace Franz.Common.MongoDB.Events;

/// <summary>
/// MongoDB event envelope. StreamVersion is assigned by the event-store repository
/// and is mandatory for every migrated or newly appended event.
/// </summary>
public sealed class StoredEvent
{
    [BsonId]
    public ObjectId Id { get; set; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid EventId { get; set; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid AggregateId { get; set; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonIgnoreIfNull]
    public Guid? TenantId { get; set; }

    public string AggregateType { get; set; } = string.Empty;

    public string EventType { get; set; } = string.Empty;

    public DateTimeOffset OccurredOn { get; set; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid CorrelationId { get; set; } = Guid.Empty;

    [BsonIgnoreIfNull]
    public long? StreamVersion { get; set; }

    public string Payload { get; set; } = string.Empty;

    public object DeserializePayload(Type targetType)
        => JsonSerializer.Deserialize(Payload, targetType)
           ?? throw new InvalidOperationException(
               $"Failed to deserialize event {EventId} of type {EventType}");
}
