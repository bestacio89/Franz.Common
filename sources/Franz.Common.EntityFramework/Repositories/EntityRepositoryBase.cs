using Franz.Common.Business.Domain;
using Franz.Common.Business.Repositories;
using Franz.Common.Errors;
using Franz.Common.EntityFramework.Auditing;
using Microsoft.EntityFrameworkCore;

namespace Franz.Common.EntityFramework.Repositories;

/// <summary>
/// Provider-neutral EF Core implementation of the framework entity repository contract.
/// Provider adapters can reuse CRUD, auditing and lifecycle behavior without inheriting
/// relational-only bulk operations.
/// </summary>
public abstract class EntityRepositoryBase<TDbContext, TEntity, TId>
    : IEntityRepository<TEntity, TId>
    where TDbContext : DbContextBase
    where TEntity : Entity<TId>
{
    protected readonly TDbContext DbContext;
    protected readonly ICurrentUserService? CurrentUserService;

    protected EntityRepositoryBase(
        TDbContext dbContext,
        ICurrentUserService? currentUserService = null)
    {
        DbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        CurrentUserService = currentUserService;
    }

    public async Task<TEntity> GetByIdAsync(TId id, CancellationToken cancellationToken = default)
    {
        var entity = await DbContext.Set<TEntity>()
            .FirstOrDefaultAsync(entity => entity.Id!.Equals(id), cancellationToken)
            .ConfigureAwait(false);

        return entity ?? throw new NotFoundException(
            $"{typeof(TEntity).Name} with id '{id}' was not found.");
    }

    public async Task<IReadOnlyList<TEntity>> GetAllAsync(CancellationToken cancellationToken = default)
        => await DbContext.Set<TEntity>()
            .Where(entity => !entity.IsDeleted)
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task AddAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        await DbContext.Set<TEntity>().AddAsync(entity, cancellationToken).ConfigureAwait(false);
        await DbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task AddRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entities);
        await DbContext.Set<TEntity>().AddRangeAsync(entities, cancellationToken).ConfigureAwait(false);
        await DbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        DbContext.Set<TEntity>().Update(entity);
        await DbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entities);
        DbContext.Set<TEntity>().UpdateRange(entities);
        await DbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(TEntity entity, bool hardDelete = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (hardDelete)
        {
            DbContext.Set<TEntity>().Remove(entity);
        }
        else
        {
            entity.MarkDeleted(CurrentUserService?.UserId ?? "system");
            DbContext.Set<TEntity>().Update(entity);
        }

        await DbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteRangeAsync(
        IEnumerable<TEntity> entities,
        bool hardDelete = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var materialized = entities.ToArray();

        if (hardDelete)
        {
            DbContext.Set<TEntity>().RemoveRange(materialized);
        }
        else
        {
            var userId = CurrentUserService?.UserId ?? "system";
            foreach (var entity in materialized)
                entity.MarkDeleted(userId);

            DbContext.Set<TEntity>().UpdateRange(materialized);
        }

        await DbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
