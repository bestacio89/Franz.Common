#nullable enable

using Franz.Common.Mediator.Pipelines.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Franz.Common.Messaging.Sagas.Persistence.Cosmos;

/// <summary>
/// Coordinates one Cosmos transactional batch for the SagaStates container and one tenant
/// logical partition. A unit of work cannot provide atomicity across tenants or containers.
/// </summary>
public sealed class CosmosSagaUnitOfWork(CosmosSagaDbContext dbContext) : IUnitOfWork
{
  private const int MaximumTransactionalBatchOperations = 100;

  private readonly CosmosSagaDbContext _db = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
  private bool _active;

  internal bool IsActive => _active;

  public Task BeginAsync(CancellationToken cancellationToken = default)
  {
    if (_active)
      throw new InvalidOperationException("A Cosmos saga persistence unit is already active.");

    cancellationToken.ThrowIfCancellationRequested();
    _active = true;
    return Task.CompletedTask;
  }

  public async Task CommitAsync(CancellationToken cancellationToken = default)
  {
    if (!_active)
      throw new InvalidOperationException("No Cosmos saga persistence unit is active.");

    try
    {
      ValidateTransactionalBatch();
      await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
      _active = false;
    }
    catch
    {
      _db.ChangeTracker.Clear();
      _active = false;
      throw;
    }
  }

  public Task RollbackAsync(CancellationToken cancellationToken = default)
  {
    // Rollback is local change-tracker cleanup. It must remain available even when the
    // operation token has been cancelled; there is no remote transaction to cancel.
    _db.ChangeTracker.Clear();
    _active = false;
    return Task.CompletedTask;
  }

  private void ValidateTransactionalBatch()
  {
    var pendingEntries = _db.ChangeTracker.Entries()
        .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
        .ToArray();

    if (pendingEntries.Length > MaximumTransactionalBatchOperations)
      throw new InvalidOperationException(
          $"A Cosmos saga transactional batch cannot contain more than {MaximumTransactionalBatchOperations} operations.");

    string? transactionTenantId = null;

    foreach (var entry in pendingEntries)
    {
      var tenantProperty = entry.Metadata.FindProperty(nameof(CosmosSagaStateDocument.TenantId));
      if (tenantProperty is null)
        throw new InvalidOperationException(
            $"Cosmos saga entity '{entry.Metadata.ClrType.Name}' does not define the required TenantId partition key.");

      var tenantEntry = entry.Property(tenantProperty.Name);
      var originalTenantId = tenantEntry.OriginalValue as string;
      var currentTenantId = tenantEntry.CurrentValue as string;

      if (entry.State == EntityState.Modified &&
          !StringComparer.Ordinal.Equals(originalTenantId, currentTenantId))
        throw new InvalidOperationException(
            "A Cosmos saga document cannot change its TenantId partition key.");

      var operationTenantId = entry.State == EntityState.Added
          ? currentTenantId
          : originalTenantId;

      if (operationTenantId is null)
        throw new InvalidOperationException(
            "A Cosmos saga transactional batch requires a non-null TenantId partition key.");

      if (transactionTenantId is null)
      {
        transactionTenantId = operationTenantId;
        continue;
      }

      if (!StringComparer.Ordinal.Equals(transactionTenantId, operationTenantId))
        throw new InvalidOperationException(
            "A Cosmos saga unit of work cannot span multiple tenant partitions. " +
            "All saga, inbox, outbox, and audit changes in one commit must use the same TenantId.");
    }
  }
}
