namespace Franz.Common.Messaging.AzureCosmosDB;

/// <summary>
/// Cosmos-specific inbox document used to enforce message idempotency.
/// </summary>
public sealed class InboxRecord
{
  public Guid MessageId { get; set; }
  public DateTime ProcessedOn { get; set; } = DateTime.UtcNow;
}
