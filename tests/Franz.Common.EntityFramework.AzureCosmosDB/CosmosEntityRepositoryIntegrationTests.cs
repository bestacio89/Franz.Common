using FluentAssertions;
using Franz.Common.Business.Domain.Factories;
using Franz.Common.Business.Repositories;
using Franz.Common.EntityFramework.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace Franz.Common.AzureCosmosDB.Tests;

[Collection("CosmosIntegration")]
public sealed class CosmosEntityRepositoryIntegrationTests(CosmosFixture fixture)
    : IClassFixture<CosmosFixture>
{
    [Fact]
    public async Task CommonEntityRepository_ShouldProvideCrudAndLifecycleWithoutRelationalBulkContracts()
    {
        var testContext = await fixture.CreateIsolatedDatabaseContextAsync();

        try
        {
            using var scope = testContext.CreateScope();
            var services = scope.ServiceProvider;
            var repository = services.GetRequiredService<IEntityRepository<CosmosEntity, Guid>>();
            var factory = services.GetRequiredService<IEntityFactory<Guid, CosmosEntity>>();

            services.GetService<IEntityFrameworkBulkUpdateRepository<CosmosEntity>>()
                .Should().BeNull();
            services.GetService<IEntityFrameworkBulkDeleteRepository<CosmosEntity>>()
                .Should().BeNull();

            var entity = factory.Create();
            entity.Label = $"repository-{Guid.CreateVersion7():N}";

            await repository.AddAsync(entity);

            var loaded = await repository.GetByIdAsync(entity.Id);
            loaded.Label.Should().Be(entity.Label);

            loaded.Label = "updated";
            await repository.UpdateAsync(loaded);
            (await repository.GetByIdAsync(entity.Id)).Label.Should().Be("updated");

            await repository.DeleteAsync(loaded);
            (await repository.GetAllAsync())
                .Should().NotContain(candidate => candidate.Id == entity.Id);
        }
        finally
        {
            await testContext.CleanUpAsync();
        }
    }

    [Fact]
    public async Task CommonEntityRepository_ShouldRejectStaleWritesUsingCosmosEtagConcurrency()
    {
        var testContext = await fixture.CreateIsolatedDatabaseContextAsync();

        try
        {
            Guid entityId;
            using (var seedScope = testContext.CreateScope())
            {
                var repository = seedScope.ServiceProvider
                    .GetRequiredService<IEntityRepository<CosmosEntity, Guid>>();
                var factory = seedScope.ServiceProvider
                    .GetRequiredService<IEntityFactory<Guid, CosmosEntity>>();
                var entity = factory.Create();
                entity.Label = "initial";
                entityId = entity.Id;
                await repository.AddAsync(entity);
            }

            using var writerAScope = testContext.CreateScope();
            using var writerBScope = testContext.CreateScope();

            var writerA = writerAScope.ServiceProvider
                .GetRequiredService<IEntityRepository<CosmosEntity, Guid>>();
            var writerB = writerBScope.ServiceProvider
                .GetRequiredService<IEntityRepository<CosmosEntity, Guid>>();

            var entityA = await writerA.GetByIdAsync(entityId);
            var entityB = await writerB.GetByIdAsync(entityId);

            entityA.Label = "writer-a";
            await writerA.UpdateAsync(entityA);

            entityB.Label = "writer-b";
            var staleWrite = () => writerB.UpdateAsync(entityB);
            await staleWrite.Should().ThrowAsync<DbUpdateConcurrencyException>();
        }
        finally
        {
            await testContext.CleanUpAsync();
        }
    }

    [Fact]
    public async Task CommonEntityRepository_ShouldSupportRangeOperations()
    {
        var testContext = await fixture.CreateIsolatedDatabaseContextAsync();

        try
        {
            using var scope = testContext.CreateScope();
            var repository = scope.ServiceProvider
                .GetRequiredService<IEntityRepository<CosmosEntity, Guid>>();
            var factory = scope.ServiceProvider
                .GetRequiredService<IEntityFactory<Guid, CosmosEntity>>();

            var entities = Enumerable.Range(0, 3)
                .Select(index =>
                {
                    var entity = factory.Create();
                    entity.Label = $"range-{index}-{Guid.CreateVersion7():N}";
                    return entity;
                })
                .ToArray();

            await repository.AddRangeAsync(entities);

            var added = await repository.GetAllAsync();
            foreach (var entity in entities)
                added.Should().Contain(candidate => candidate.Id == entity.Id);

            foreach (var entity in entities)
                entity.Label += "-updated";

            await repository.UpdateRangeAsync(entities);

            foreach (var entity in entities)
                (await repository.GetByIdAsync(entity.Id)).Label.Should().EndWith("-updated");

            await repository.DeleteRangeAsync(entities);

            var remaining = await repository.GetAllAsync();
            remaining.Should().NotContain(candidate =>
                entities.Any(expected => expected.Id == candidate.Id));
        }
        finally
        {
            await testContext.CleanUpAsync();
        }
    }
}
