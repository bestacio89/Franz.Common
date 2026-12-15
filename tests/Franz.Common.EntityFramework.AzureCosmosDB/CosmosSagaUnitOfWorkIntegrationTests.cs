using FluentAssertions;
using Franz.Common.AzureCosmosDB.Options;
using Franz.Common.Mediator.Context;
using Franz.Common.Mediator.Dispatchers;
using Franz.Common.Messaging.Sagas.Abstractions;
using Franz.Common.Messaging.Sagas.Persistence;
using Franz.Common.Messaging.Sagas.Persistence.Cosmos;
using Franz.Common.Messaging.Sagas.Persistence.Serializer;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NSubstitute;
using Testcontainers.CosmosDb;
using Xunit;

namespace Franz.Common.AzureCosmosDB.Tests;

[Collection("CosmosIntegration")]
public sealed class CosmosSagaUnitOfWorkIntegrationTests : IClassFixture<CosmosFixture>
{
  private readonly CosmosFixture _fixture;

  public CosmosSagaUnitOfWorkIntegrationTests(CosmosFixture fixture)
      => _fixture = fixture;

  [Fact]
  public async Task CommitAsync_RejectsMixedTenantPartitionsBeforePersistingAndCanBeReused()
  {
    var databaseName = $"SagaUnitOfWorkPartitions_{Guid.CreateVersion7():N}";
    await using (var schemaContext = CreateContext(databaseName))
      await schemaContext.Database.EnsureCreatedAsync();

    using var tenantScope = MediatorContext.BeginScope(
        MediatorExecutionContext.Empty.WithTenant("tenant-b"));

    var sagaId = Guid.CreateVersion7();
    var messageId = Guid.CreateVersion7();

    await using var context = CreateContext(databaseName);
    var unitOfWork = new CosmosSagaUnitOfWork(context);
    var repository = new CosmosSagaRepository(
        context, new JsonSagaStateSerializer(), unitOfWork);
    var inbox = new CosmosSagaInboxStore(context, unitOfWork);

    await unitOfWork.BeginAsync();
    await repository.SaveAsync(CreateRecord(sagaId, "tenant-a"), expectedVersion: null);
    (await inbox.TryRegisterAsync(messageId)).Should().BeTrue();

    var commit = () => unitOfWork.CommitAsync();
    await commit.Should().ThrowAsync<InvalidOperationException>()
        .WithMessage("*multiple tenant partitions*");

    await unitOfWork.BeginAsync();
    await repository.SaveAsync(CreateRecord(sagaId, "tenant-a"), expectedVersion: null);
    await unitOfWork.CommitAsync();

    await using var verificationContext = CreateContext(databaseName);
    var verificationRepository = new CosmosSagaRepository(
        verificationContext, new JsonSagaStateSerializer());
    var verificationInbox = new CosmosSagaInboxStore(
        verificationContext, new CosmosSagaUnitOfWork(verificationContext));

    (await verificationRepository.LoadAsync(sagaId, "tenant-a", typeof(CosmosSagaState)))
        .Should().NotBeNull();
    (await verificationInbox.HasProcessedAsync(messageId)).Should().BeFalse();
  }

  [Fact]
  public async Task CommitAsync_RejectsTenantPartitionKeyMutation()
  {
    var databaseName = $"SagaUnitOfWorkPartitionMutation_{Guid.CreateVersion7():N}";
    await using (var schemaContext = CreateContext(databaseName))
      await schemaContext.Database.EnsureCreatedAsync();

    var sagaId = Guid.CreateVersion7();

    await using (var seedContext = CreateContext(databaseName))
    {
      var repository = new CosmosSagaRepository(seedContext, new JsonSagaStateSerializer());
      await repository.SaveAsync(CreateRecord(sagaId, "tenant-a"), expectedVersion: null);
    }

    await using (var context = CreateContext(databaseName))
    {
      var document = await context.SagaStates.SingleAsync(
          entity => entity.Id == sagaId && entity.TenantId == "tenant-a");
      document.TenantId = "tenant-b";

      var unitOfWork = new CosmosSagaUnitOfWork(context);
      await unitOfWork.BeginAsync();

      var commit = () => unitOfWork.CommitAsync();
      await commit.Should().ThrowAsync<InvalidOperationException>()
          .WithMessage("*is part of a key and so cannot be modified*");
    }

    await using var verificationContext = CreateContext(databaseName);
    (await verificationContext.SagaStates.AnyAsync(
        entity => entity.Id == sagaId && entity.TenantId == "tenant-a")).Should().BeTrue();
    (await verificationContext.SagaStates.AnyAsync(
        entity => entity.Id == sagaId && entity.TenantId == "tenant-b")).Should().BeFalse();
  }

  [Fact]
  public async Task CommitAsync_RejectsMoreThanOneHundredOperationsBeforePersistence()
  {
    var databaseName = $"SagaUnitOfWorkOperationLimit_{Guid.CreateVersion7():N}";
    await using (var schemaContext = CreateContext(databaseName))
      await schemaContext.Database.EnsureCreatedAsync();

    await using var context = CreateContext(databaseName);
    var unitOfWork = new CosmosSagaUnitOfWork(context);
    var documents = Enumerable.Range(0, 101)
        .Select(_ => new CosmosSagaStateDocument(Guid.CreateVersion7())
        {
          TenantId = "tenant-a",
          SagaType = "operation-limit-test",
          StateType = typeof(CosmosSagaState).AssemblyQualifiedName!,
          Payload = "{}",
          Status = 0,
          Version = 1,
          CreatedAt = DateTimeOffset.UtcNow,
          UpdatedAt = DateTimeOffset.UtcNow
        })
        .ToArray();

    await unitOfWork.BeginAsync();
    await context.SagaStates.AddRangeAsync(documents);

    var commit = () => unitOfWork.CommitAsync();
    await commit.Should().ThrowAsync<InvalidOperationException>()
        .WithMessage("*cannot contain more than 100 operations*");

    await using var verificationContext = CreateContext(databaseName);
    (await verificationContext.SagaStates.CountAsync()).Should().Be(0);
  }

  private CosmosSagaDbContext CreateContext(string databaseName)
  {
    var endpoint = $"https://localhost:{_fixture.Container.GetMappedPublicPort(8081)}/";
    var cosmosOptions = new CosmosOptions
    {
      Enabled = true,
      AccountEndpoint = endpoint,
      AccountKey = CosmosDbBuilder.DefaultAccountKey,
      DatabaseName = databaseName,
      ApplicationName = "Franz.Tests.Sagas.UnitOfWork"
    };

    var options = new DbContextOptionsBuilder<CosmosSagaDbContext>()
        .UseCosmos(
            endpoint,
            CosmosDbBuilder.DefaultAccountKey,
            databaseName,
            builder =>
            {
              builder.HttpClientFactory(() =>
              {
                var handler = new HttpClientHandler
                {
                  ServerCertificateCustomValidationCallback =
                      HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
                };
                return new HttpClient(handler);
              });
              builder.ConnectionMode(ConnectionMode.Gateway);
              builder.LimitToEndpoint();
            })
        .Options;

    return new CosmosSagaDbContext(
        options,
        Substitute.For<IDispatcher>(),
        Microsoft.Extensions.Options.Options.Create(cosmosOptions));
  }

  private static SagaPersistenceRecord CreateRecord(Guid sagaId, string tenantId)
  {
    var now = DateTimeOffset.UtcNow;
    return new SagaPersistenceRecord
    {
      SagaId = sagaId,
      TenantId = tenantId,
      SagaType = "cosmos-unit-of-work-test",
      State = new CosmosSagaState { Value = "initial" },
      CreatedAt = now,
      UpdatedAt = now
    };
  }

  public sealed class CosmosSagaState : ISagaState
  {
    public string? ConcurrencyToken { get; set; }
    public string Value { get; set; } = string.Empty;
  }
}
