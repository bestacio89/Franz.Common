using FluentAssertions;
using Franz.Common.AzureCosmosDB.Repositories;
using Franz.Common.MultiTenancy;
using Franz.Common.MultiTenancy.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Franz.Common.AzureCosmosDB.Tests;

[Collection("CosmosIntegration")]
public sealed class CosmosTenantTransactionalBatchIntegrationTests(CosmosFixture fixture)
    : IClassFixture<CosmosFixture>
{
    [Fact]
    public async Task ExecuteTransactionalBatchAsync_CommitsOperationsWithinCurrentTenantPartition()
    {
        await using var testContext = await fixture.CreateIsolatedDatabaseContextAsync();
        var tenantId = Guid.NewGuid();
        var firstId = Guid.NewGuid().ToString("N");
        var secondId = Guid.NewGuid().ToString("N");

        using var scope = testContext.CreateScope();
        var accessor = scope.ServiceProvider.GetRequiredService<ITenantExecutionContextAccessor>();
        accessor.Initialize(CreateTenantContext(tenantId));

        var repository = scope.ServiceProvider
            .GetRequiredService<CosmosTenantRepository<CosmosSdkTenantDocument>>();

        var result = await repository.ExecuteTransactionalBatchAsync(batch =>
        {
            batch.CreateItem(new CosmosSdkTenantDocument
            {
                Id = firstId,
                TenantId = tenantId,
                Label = "first"
            });
            batch.CreateItem(new CosmosSdkTenantDocument
            {
                Id = secondId,
                TenantId = tenantId,
                Label = "second"
            });
        });

        result.IsSuccessStatusCode.Should().BeTrue();
        result.RequestCharge.Should().BeGreaterThan(0);
        result.ActivityId.Should().NotBeNullOrWhiteSpace();

        var documents = await repository.ReadManyAsync([firstId, secondId]);
        documents.Should().HaveCount(2);
        documents.Should().OnlyContain(document => document.TenantId == tenantId);
    }

    [Fact]
    public async Task ExecuteTransactionalBatchAsync_RollsBackAllOperationsWhenOneOperationFails()
    {
        await using var testContext = await fixture.CreateIsolatedDatabaseContextAsync();
        var tenantId = Guid.NewGuid();
        var existingId = Guid.NewGuid().ToString("N");
        var newId = Guid.NewGuid().ToString("N");

        using var scope = testContext.CreateScope();
        var accessor = scope.ServiceProvider.GetRequiredService<ITenantExecutionContextAccessor>();
        accessor.Initialize(CreateTenantContext(tenantId));

        var repository = scope.ServiceProvider
            .GetRequiredService<CosmosTenantRepository<CosmosSdkTenantDocument>>();

        await repository.CreateAsync(new CosmosSdkTenantDocument
        {
            Id = existingId,
            TenantId = tenantId,
            Label = "already-exists"
        });

        var result = await repository.ExecuteTransactionalBatchAsync(batch =>
        {
            batch.CreateItem(new CosmosSdkTenantDocument
            {
                Id = newId,
                TenantId = tenantId,
                Label = "must-rollback"
            });
            batch.CreateItem(new CosmosSdkTenantDocument
            {
                Id = existingId,
                TenantId = tenantId,
                Label = "duplicate"
            });
        });

        result.IsSuccessStatusCode.Should().BeFalse();

        var createdByFailedBatch = await repository.ReadManyAsync([newId]);
        createdByFailedBatch.Should().BeEmpty();

        var existing = await repository.GetByIdAsync(existingId);
        existing.Label.Should().Be("already-exists");
    }

    [Fact]
    public async Task ExecuteTransactionalBatchAsync_RequiresValidatedTenantContext()
    {
        await using var testContext = await fixture.CreateIsolatedDatabaseContextAsync();
        using var scope = testContext.CreateScope();

        var repository = scope.ServiceProvider
            .GetRequiredService<CosmosTenantRepository<CosmosSdkTenantDocument>>();

        var act = () => repository.ExecuteTransactionalBatchAsync(
            batch => batch.CreateItem(new CosmosSdkTenantDocument
            {
                Id = Guid.NewGuid().ToString("N"),
                Label = "unscoped"
            }));

        await act.Should().ThrowAsync<TenantIsolationException>();
    }

    private static TenantExecutionContext CreateTenantContext(Guid tenantId)
        => new(
            new TenantInfo(tenantId, tenantId.ToString("D")),
            domainId: null,
            TenantResolutionSource.Unknown,
            DateTimeOffset.UtcNow);
}
