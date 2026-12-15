using Franz.Common.AzureCosmosDB.Context;
using Franz.Common.Business.Domain;
using Franz.Common.Business.Events;
using Franz.Common.EntityFramework.Repositories;
using Franz.Common.Mediator.Dispatchers;
using Microsoft.EntityFrameworkCore;

namespace Franz.Common.AzureCosmosDB.Repositories;

/// <summary>
/// Cosmos aggregate repository using the common aggregate orchestration contract.
/// Aggregate state is loaded by its framework Guid identity; persistence and event
/// dispatch are delegated to the shared aggregate repository lifecycle.
/// </summary>
public class CosmosAggregateRepository<TDbContext, TAggregateRoot, TEvent, TId>
    : AggregateRepository<TDbContext, TAggregateRoot, TEvent, TId>
    where TDbContext : CosmosDbContextBase
    where TAggregateRoot : AggregateRoot<TEvent>
    where TEvent : class, IDomainEvent
{
    public CosmosAggregateRepository(TDbContext dbContext, IDispatcher dispatcher)
        : base(dbContext, dispatcher)
    {
        if (typeof(TId) != typeof(Guid))
        {
            throw new NotSupportedException(
                $"Cosmos aggregate '{typeof(TAggregateRoot).Name}' uses Guid identity; " +
                $"the repository key type '{typeof(TId).Name}' is not supported.");
        }
    }

    protected override async Task<TAggregateRoot?> LoadAggregateAsync(
        TId id,
        CancellationToken cancellationToken)
        => await DbContext.Set<TAggregateRoot>()
            .FindAsync(new object?[] { id }, cancellationToken)
            .ConfigureAwait(false);
}
