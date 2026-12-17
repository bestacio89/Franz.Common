namespace Franz.Common.MongoDB.Exceptions;

/// <summary>
/// Indicates that an aggregate stream changed after the caller loaded or created
/// the aggregate. The append was rejected and no events from that append committed.
/// </summary>
public sealed class MongoAggregateConcurrencyException : Exception
{
    public MongoAggregateConcurrencyException(
        Guid aggregateId,
        long expectedVersion,
        long? actualVersion,
        Exception? innerException = null)
        : base(
            actualVersion is null
                ? $"Aggregate '{aggregateId}' could not be appended because another writer committed a conflicting stream version. Expected version '{expectedVersion}'."
                : $"Aggregate '{aggregateId}' has stream version '{actualVersion}', but the append expected '{expectedVersion}'.",
            innerException)
    {
        AggregateId = aggregateId;
        ExpectedVersion = expectedVersion;
        ActualVersion = actualVersion;
    }

    public Guid AggregateId { get; }

    public long ExpectedVersion { get; }

    public long? ActualVersion { get; }
}
