using Franz.Common.AzureCosmosDB.Context;
using Franz.Common.AzureCosmosDB.Options;
using Franz.Common.EntityFramework.Auditing;
using Franz.Common.Mediator.Dispatchers;
using Franz.Common.Messaging;
using Franz.Common.Messaging.AzureCosmosDB.Mapping;
using Franz.Common.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Franz.Common.Messaging.AzureCosmosDB;

/// <summary>
/// Cosmos EF Core context for the messaging outbox and inbox stores.
/// </summary>
public class CosmosMessagingDbContext : CosmosDbContextBase
{
  public CosmosMessagingDbContext(
    DbContextOptions<CosmosMessagingDbContext> options,
    IDispatcher dispatcher,
    IOptions<CosmosOptions> cosmosOptions,
    ICurrentUserService? currentUser = null,
    ITenantExecutionContextAccessor? tenantContextAccessor = null,
    IOptions<MultiTenancyOptions>? multiTenancyOptions = null)
    : base(options, dispatcher, cosmosOptions, currentUser, tenantContextAccessor, multiTenancyOptions)
  {
  }

  public DbSet<StoredMessage> OutboxMessages => Set<StoredMessage>();
  public DbSet<InboxRecord> InboxRecords => Set<InboxRecord>();

  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    base.OnModelCreating(modelBuilder);

    modelBuilder.Entity<StoredMessage>(entity =>
    {
      entity.ToContainer("OutboxMessages");
      entity.HasKey(message => message.Id);
      entity.HasPartitionKey(message => message.Id);
      entity.UseETagConcurrency();

      entity.Property(message => message.Id).ToJsonProperty("id");
      entity.Property(message => message.Body).ToJsonProperty("body");
      entity.Property(message => message.Headers).ToJsonProperty("headers");
      entity.Property(message => message.Properties)
        .HasConversion(CosmosStoredMessagePropertiesMapping.Converter)
        .Metadata.SetValueComparer(CosmosStoredMessagePropertiesMapping.Comparer);
      entity.Property(message => message.Properties).ToJsonProperty("properties");
      entity.Property(message => message.CorrelationId).ToJsonProperty("correlationId");
      entity.Property(message => message.MessageType).ToJsonProperty("messageType");
      entity.Property(message => message.CreatedOn).ToJsonProperty("createdOn");
      entity.Property(message => message.SentOn).ToJsonProperty("sentOn");
      entity.Property(message => message.RetryCount).ToJsonProperty("retryCount");
      entity.Property(message => message.LastError).ToJsonProperty("lastError");
      entity.Property(message => message.LastTriedOn).ToJsonProperty("lastTriedOn");
      entity.Property(message => message.NextAttemptAt).ToJsonProperty("nextAttemptAt");
      entity.Property(message => message.LeaseOwnerId).ToJsonProperty("leaseOwnerId");
      entity.Property(message => message.LeaseExpiresAt).ToJsonProperty("leaseExpiresAt");
      entity.Property(message => message.IsDeadLetter).ToJsonProperty("isDeadLetter");
    });

    modelBuilder.Entity<InboxRecord>(entity =>
    {
      entity.ToContainer("InboxRecords");
      entity.HasKey(record => record.MessageId);
      entity.HasPartitionKey(record => record.MessageId);
      entity.Property(record => record.MessageId).ToJsonProperty("id");
      entity.Property(record => record.ProcessedOn).ToJsonProperty("processedOn");
    });
  }
}
