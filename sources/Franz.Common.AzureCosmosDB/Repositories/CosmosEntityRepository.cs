using Franz.Common.AzureCosmosDB.Context;
using Franz.Common.Business.Domain;
using Franz.Common.EntityFramework.Repositories;

namespace Franz.Common.AzureCosmosDB.Repositories;

/// <summary>
/// Cosmos implementation of the common entity repository contract.
/// It intentionally does not expose relational-only bulk update/delete interfaces.
/// </summary>
public class CosmosEntityRepository<TDbContext, TEntity, TId>
    : EntityRepositoryBase<TDbContext, TEntity, TId>
    where TDbContext : CosmosDbContextBase
    where TEntity : Entity<TId>
{
    public CosmosEntityRepository(TDbContext dbContext)
        : base(dbContext)
    {
    }
}
