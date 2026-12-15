using Franz.Common.Business.Domain;
using Franz.Common.EntityFramework.Auditing;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

namespace Franz.Common.EntityFramework.Repositories;

/// <summary>
/// Relational EF repository. Common CRUD behavior lives in EntityRepositoryBase;
/// this type adds provider-side set-based operations supported by relational providers.
/// </summary>
public class EntityRepository<TDbContext, TEntity, TId>
    : EntityRepositoryBase<TDbContext, TEntity, TId>,
      IEntityFrameworkBulkUpdateRepository<TEntity>,
      IEntityFrameworkBulkDeleteRepository<TEntity>
    where TDbContext : DbContextBase
    where TEntity : Entity<TId>
{
    public EntityRepository(TDbContext dbContext)
        : base(dbContext)
    {
    }

    public EntityRepository(TDbContext dbContext, ICurrentUserService? currentUserService)
        : base(dbContext, currentUserService)
    {
    }

    public Task<int> ExecuteBulkUpdateAsync(
        Expression<Func<TEntity, bool>> predicate,
        Action<BulkUpdateBuilder<TEntity>> configure,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(configure);

        var update = new BulkUpdateBuilder<TEntity>();
        configure(update);

        if (!update.HasAssignments)
            throw new InvalidOperationException("A bulk update must define at least one property assignment.");

        var modifiedAt = DateTimeOffset.UtcNow;
        var modifiedBy = CurrentUserService?.UserId ?? "system";
        update.SetFrameworkProperty(entity => entity.LastModifiedDate, modifiedAt);
        update.SetFrameworkProperty(entity => entity.LastModifiedBy, modifiedBy);
        update.AddConcurrencyVersionIncrement();

        return DbContext.Set<TEntity>()
            .Where(predicate)
            .ExecuteUpdateAsync(update.ApplyTo, cancellationToken);
    }

    public Task<int> ExecuteBulkDeleteAsync(
        Expression<Func<TEntity, bool>> predicate,
        bool hardDelete = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        var query = DbContext.Set<TEntity>().Where(predicate);
        if (hardDelete)
            return query.ExecuteDeleteAsync(cancellationToken);

        var deletedAt = DateTimeOffset.UtcNow;
        var deletedBy = CurrentUserService?.UserId ?? "system";
        var update = new BulkUpdateBuilder<TEntity>()
            .SetFrameworkProperty(entity => entity.IsDeleted, true)
            .SetFrameworkProperty(entity => entity.DateDeleted, deletedAt)
            .SetFrameworkProperty(entity => entity.DeletedBy, deletedBy)
            .SetFrameworkProperty(entity => entity.LastModifiedDate, deletedAt)
            .SetFrameworkProperty(entity => entity.LastModifiedBy, deletedBy);

        update.AddConcurrencyVersionIncrement();
        return query.ExecuteUpdateAsync(update.ApplyTo, cancellationToken);
    }
}
