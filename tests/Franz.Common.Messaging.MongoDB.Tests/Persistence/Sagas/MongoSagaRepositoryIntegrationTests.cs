using Franz.Common.Messaging.Messages;
using Franz.Common.MongoDB.Extensions;
using FluentAssertions;
using Franz.Common.Messaging.Sagas.Abstractions;
using Franz.Common.Messaging.Sagas.Configuration;
using Franz.Common.Messaging.Sagas.Exceptions;
using Franz.Common.Messaging.Sagas.Logging;
using Franz.Common.Messaging.Sagas.Persistence;
using Franz.Common.Messaging.Sagas.Persistence.Mongo;
using Franz.Common.Messaging.Sagas.Persistence.Serializer;
using MongoDB.Driver;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Testcontainers.MongoDb;

namespace Franz.Common.Messaging.Sagas.Tests.Persistence;

public sealed class MongoSagaRepositoryIntegrationTests : IAsyncLifetime
{
  private readonly MongoDbContainer _container = new MongoDbBuilder("mongo:7.0").WithReplicaSet().Build();
  private MongoClient _client = default!;
  private IMongoDatabase _database = default!;
  private MongoSagaRepository _repository = default!;

  public async Task InitializeAsync()
  {
    await _container.StartAsync();
    _client = new MongoClient(_container.GetConnectionString());
    _database = _client.GetDatabase($"franz_saga_tests_{Guid.NewGuid():N}");
    _repository = new MongoSagaRepository(_database, new JsonSagaStateSerializer());
  }

  public Task DisposeAsync() => _container.DisposeAsync().AsTask();

  [Fact]
  public async Task InboxSagaStateAndOutbox_CommitAndRollbackAsOneTransaction()
  {
    var rollbackMessageId = Guid.CreateVersion7();
    var rollbackSaga = CreateRecord();

    await using (var rollbackUnitOfWork = new MongoSagaUnitOfWork(_database))
    {
      var inbox = new MongoSagaInboxStore(_database, rollbackUnitOfWork);
      var outbox = new MongoSagaMessageStore(_database, rollbackUnitOfWork);
      var repository = new MongoSagaRepository(
          _database, new JsonSagaStateSerializer(), rollbackUnitOfWork);

      await rollbackUnitOfWork.BeginAsync();
      (await inbox.TryRegisterAsync(rollbackMessageId)).Should().BeTrue();
      await repository.SaveAsync(rollbackSaga, expectedVersion: null);
      await outbox.SaveAsync(new Message("{}")
      {
        MessageType = typeof(MongoSagaState).AssemblyQualifiedName
      });
      await rollbackUnitOfWork.RollbackAsync();
    }

    await using (var verificationUnitOfWork = new MongoSagaUnitOfWork(_database))
    {
      var inbox = new MongoSagaInboxStore(_database, verificationUnitOfWork);
      var outbox = new MongoSagaMessageStore(_database, verificationUnitOfWork);
      var repository = new MongoSagaRepository(_database, new JsonSagaStateSerializer());

      (await inbox.HasProcessedAsync(rollbackMessageId)).Should().BeFalse();
      (await repository.LoadAsync(
          rollbackSaga.SagaId, rollbackSaga.TenantId, typeof(MongoSagaState))).Should().BeNull();
      (await outbox.GetPendingAsync()).Should().BeEmpty();
    }

    var commitMessageId = Guid.CreateVersion7();
    var commitSaga = CreateRecord();

    await using (var commitUnitOfWork = new MongoSagaUnitOfWork(_database))
    {
      var inbox = new MongoSagaInboxStore(_database, commitUnitOfWork);
      var outbox = new MongoSagaMessageStore(_database, commitUnitOfWork);
      var repository = new MongoSagaRepository(
          _database, new JsonSagaStateSerializer(), commitUnitOfWork);

      await commitUnitOfWork.BeginAsync();
      (await inbox.TryRegisterAsync(commitMessageId)).Should().BeTrue();
      await repository.SaveAsync(commitSaga, expectedVersion: null);
      await outbox.SaveAsync(new Message("{}")
      {
        MessageType = typeof(MongoSagaState).AssemblyQualifiedName
      });
      await commitUnitOfWork.CommitAsync();
    }

    await using (var verificationUnitOfWork = new MongoSagaUnitOfWork(_database))
    {
      var inbox = new MongoSagaInboxStore(_database, verificationUnitOfWork);
      var outbox = new MongoSagaMessageStore(_database, verificationUnitOfWork);
      var repository = new MongoSagaRepository(_database, new JsonSagaStateSerializer());

      (await inbox.HasProcessedAsync(commitMessageId)).Should().BeTrue();
      (await inbox.TryRegisterAsync(commitMessageId)).Should().BeFalse();
      (await repository.LoadAsync(
          commitSaga.SagaId, commitSaga.TenantId, typeof(MongoSagaState))).Should().NotBeNull();
      (await outbox.GetPendingAsync()).Should().ContainSingle();
    }
  }

  [Fact]
  public async Task Repository_PreservesTenantScopedIdentityAndImmutableCreationMetadata()
  {
    var sagaId = Guid.NewGuid();
    var tenantA = CreateRecord(sagaId, "tenant-a", "tenant-a");
    var tenantB = CreateRecord(sagaId, "tenant-b", "tenant-b");

    var createdA = await _repository.SaveAsync(tenantA, expectedVersion: null);
    await _repository.SaveAsync(tenantB, expectedVersion: null);

    var updatedA = await _repository.SaveAsync(
        tenantA with
        {
          CreatedAt = tenantA.CreatedAt.AddDays(30),
          State = new MongoSagaState { Value = "tenant-a-updated" }
        },
        createdA.Version);

    updatedA.CreatedAt.Should().Be(tenantA.CreatedAt);
    updatedA.Version.Should().Be(2);

    var restartedRepository = new MongoSagaRepository(
        _database, new JsonSagaStateSerializer());
    var loadedA = await restartedRepository.LoadAsync(sagaId, "tenant-a", typeof(MongoSagaState));
    var loadedB = await restartedRepository.LoadAsync(sagaId, "tenant-b", typeof(MongoSagaState));
    var unscoped = await restartedRepository.LoadAsync(sagaId, null, typeof(MongoSagaState));

    loadedA.Should().NotBeNull();
    loadedA!.CreatedAt.Should().Be(tenantA.CreatedAt);
    loadedA.Version.Should().Be(2);
    ((MongoSagaState)loadedA.State).Value.Should().Be("tenant-a-updated");
    ((MongoSagaState)loadedB!.State).Value.Should().Be("tenant-b");
    unscoped.Should().BeNull();
  }

  [Fact]
  public async Task Repository_AllowsOnlyOneConcurrentUpdateForAnExpectedVersion()
  {
    var record = CreateRecord();
    var created = await _repository.SaveAsync(record, expectedVersion: null);

    async Task<bool> TryUpdateAsync(string value)
    {
      try
      {
        await _repository.SaveAsync(
            record with { State = new MongoSagaState { Value = value } },
            created.Version);
        return true;
      }
      catch (SagaConcurrencyException)
      {
        return false;
      }
    }

    var outcomes = await Task.WhenAll(
        TryUpdateAsync("writer-a"),
        TryUpdateAsync("writer-b"));

    outcomes.Count(x => x).Should().Be(1);
    var persisted = await _repository.LoadAsync(
        record.SagaId, record.TenantId, typeof(MongoSagaState));
    persisted!.Version.Should().Be(2);
    new[] { "writer-a", "writer-b" }
        .Should().Contain(((MongoSagaState)persisted.State).Value);
  }

  [Fact]
  public async Task Repository_DeletesOnlyTheRequestedTenantAtTheExpectedVersion()
  {
    var sagaId = Guid.NewGuid();
    var tenantA = CreateRecord(sagaId, "tenant-a", "tenant-a");
    var tenantB = CreateRecord(sagaId, "tenant-b", "tenant-b");
    var createdA = await _repository.SaveAsync(tenantA, expectedVersion: null);
    await _repository.SaveAsync(tenantB, expectedVersion: null);

    var staleDelete = () => _repository.DeleteAsync(sagaId, "tenant-a", createdA.Version + 1);
    await staleDelete.Should().ThrowAsync<SagaConcurrencyException>();

    await _repository.DeleteAsync(sagaId, "tenant-a", createdA.Version);

    (await _repository.LoadAsync(sagaId, "tenant-a", typeof(MongoSagaState))).Should().BeNull();
    (await _repository.LoadAsync(sagaId, "tenant-b", typeof(MongoSagaState))).Should().NotBeNull();
  }

  [Theory]
  [InlineData("")]
  [InlineData("   ")]
  public async Task Repository_RejectsBlankTenantIdentifiers(string tenantId)
  {
    var record = CreateRecord() with { TenantId = tenantId };

    var save = () => _repository.SaveAsync(record, expectedVersion: null);
    var load = () => _repository.LoadAsync(record.SagaId, tenantId, typeof(MongoSagaState));
    var delete = () => _repository.DeleteAsync(record.SagaId, tenantId, expectedVersion: 1);

    await save.Should().ThrowAsync<ArgumentException>().WithParameterName("tenantId");
    await load.Should().ThrowAsync<ArgumentException>().WithParameterName("tenantId");
    await delete.Should().ThrowAsync<ArgumentException>().WithParameterName("tenantId");
  }

  [Fact]
  public async Task OutboxClaims_AreExclusiveAndExpiredLeasesCanBeReclaimed()
  {
    await _database.GetCollection<global::MongoDB.Bson.BsonDocument>("sagaOutbox")
        .DeleteManyAsync(global::MongoDB.Driver.Builders<global::MongoDB.Bson.BsonDocument>.Filter.Empty);

    await using var unitOfWorkA = new MongoSagaUnitOfWork(_database);
    await using var unitOfWorkB = new MongoSagaUnitOfWork(_database);
    var storeA = new MongoSagaMessageStore(_database, unitOfWorkA);
    var storeB = new MongoSagaMessageStore(_database, unitOfWorkB);
    var message = new Message("{}") { MessageType = "lease-contract" };
    await storeA.SaveAsync(message);

    var ownerA = Guid.CreateVersion7();
    var ownerB = Guid.CreateVersion7();
    var initialClaims = await Task.WhenAll(
        storeA.ClaimPendingAsync(ownerA, TimeSpan.FromSeconds(2), 1),
        storeB.ClaimPendingAsync(ownerB, TimeSpan.FromSeconds(2), 1));

    initialClaims.Sum(claim => claim.Count).Should().Be(1);
    var originalOwner = initialClaims[0].Count == 1 ? ownerA : ownerB;

    await Task.Delay(TimeSpan.FromMilliseconds(2200));

    var recoveryOwner = Guid.CreateVersion7();
    var recovered = await storeB.ClaimPendingAsync(recoveryOwner, TimeSpan.FromMinutes(1), 1);
    recovered.Should().ContainSingle().Which.Id.Should().Be(message.Id);

    var staleCompletion = () => storeA.MarkAsSentAsync(message.Id, originalOwner);
    await staleCompletion.Should().ThrowAsync<InvalidOperationException>();

    await storeB.MarkAsSentAsync(message.Id, recoveryOwner);
    (await storeA.GetPendingAsync()).Should().BeEmpty();
  }

  [Fact]
  public async Task ScheduledOutboxMessages_AreRecoveredAfterSessionRestartAndDueTime()
  {
    await _database.GetCollection<global::MongoDB.Bson.BsonDocument>("sagaOutbox")
        .DeleteManyAsync(global::MongoDB.Driver.Builders<global::MongoDB.Bson.BsonDocument>.Filter.Empty);

    var sagaId = Guid.CreateVersion7();
    var messageId = Guid.CreateVersion7();
    var notBefore = DateTimeOffset.UtcNow.AddSeconds(2);
    var record = CreateRecord(sagaId) with
    {
      Status = SagaLifecycleStatus.RetryScheduled,
      RetryCount = 1,
      LastMessageId = messageId,
      NextAttemptAt = notBefore
    };
    var message = new Message("{}")
    {
      Id = messageId,
      MessageType = "saga-retry-contract"
    };

    await using (var unitOfWork = new MongoSagaUnitOfWork(_database))
    {
      var repository = new MongoSagaRepository(
          _database, new JsonSagaStateSerializer(), unitOfWork);
      var store = new MongoSagaMessageStore(_database, unitOfWork);

      await unitOfWork.BeginAsync();
      await repository.SaveAsync(record, expectedVersion: null);
      await store.SaveScheduledAsync(message, notBefore);
      await unitOfWork.CommitAsync();
    }

    await using (var restartedUnitOfWork = new MongoSagaUnitOfWork(_database))
    {
      var repository = new MongoSagaRepository(_database, new JsonSagaStateSerializer());
      var store = new MongoSagaMessageStore(_database, restartedUnitOfWork);

      var persisted = await repository.LoadAsync(
          sagaId, record.TenantId, typeof(MongoSagaState));
      persisted.Should().NotBeNull();
      persisted!.Status.Should().Be(SagaLifecycleStatus.RetryScheduled);
      persisted.RetryCount.Should().Be(1);
      persisted.LastMessageId.Should().Be(messageId);
      persisted.NextAttemptAt.Should().BeCloseTo(notBefore, TimeSpan.FromMilliseconds(100));

      (await store.GetPendingAsync()).Should().BeEmpty();
    }

    var remaining = notBefore - DateTimeOffset.UtcNow;
    if (remaining > TimeSpan.Zero)
      await Task.Delay(remaining + TimeSpan.FromMilliseconds(100));

    await using (var recoveredUnitOfWork = new MongoSagaUnitOfWork(_database))
    {
      var recoveredStore = new MongoSagaMessageStore(_database, recoveredUnitOfWork);
      var recovered = await recoveredStore.GetPendingAsync();
      recovered.Should().ContainSingle().Which.Id.Should().Be(messageId);
    }
  }

  [Fact]
  public async Task AuditStore_RollsBackWithSagaTransactionAndDeletesExpiredRecordsInBoundedBatches()
  {
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddSingleton(_database);
    services.AddFranzSagas(options =>
    {
      options.Persistence = "Mongo";
      options.EnableAuditing = true;
    });
    services.AddFranzMongoSagaPersistence();

    await using var provider = services.BuildServiceProvider();
    await using var scope = provider.CreateAsyncScope();
    var store = scope.ServiceProvider.GetRequiredService<ISagaAuditStore>();
    var unitOfWork = scope.ServiceProvider.GetRequiredService<MongoSagaUnitOfWork>();
    await store.InitializeAsync();

    await unitOfWork.BeginAsync();
    await store.WriteAsync(CreateAuditRecord(DateTimeOffset.UtcNow.AddDays(-10)));
    await unitOfWork.RollbackAsync();

    var collection = _database.GetCollection<global::MongoDB.Bson.BsonDocument>("sagaAudit");
    (await collection.CountDocumentsAsync(
        global::MongoDB.Driver.Builders<global::MongoDB.Bson.BsonDocument>.Filter.Empty)).Should().Be(0);

    await unitOfWork.BeginAsync();
    await store.WriteAsync(CreateAuditRecord(DateTimeOffset.UtcNow.AddDays(-10)));
    await store.WriteAsync(CreateAuditRecord(DateTimeOffset.UtcNow.AddDays(-20)));
    await store.WriteAsync(CreateAuditRecord(DateTimeOffset.UtcNow));
    await unitOfWork.CommitAsync();

    (await store.DeleteExpiredAsync(DateTimeOffset.UtcNow.AddDays(-1), batchSize: 1))
        .Should().Be(1);
    (await collection.CountDocumentsAsync(
        global::MongoDB.Driver.Builders<global::MongoDB.Bson.BsonDocument>.Filter.Empty)).Should().Be(2);

    (await store.DeleteExpiredAsync(DateTimeOffset.UtcNow.AddDays(-1), batchSize: 1))
        .Should().Be(1);
    (await collection.CountDocumentsAsync(
        global::MongoDB.Driver.Builders<global::MongoDB.Bson.BsonDocument>.Filter.Empty)).Should().Be(1);
  }

  private static SagaAuditRecord CreateAuditRecord(DateTimeOffset timestamp)
      => new()
      {
        SagaId = Guid.CreateVersion7(),
        SagaType = "mongo-audit-saga",
        StateType = "mongo-audit-state",
        StepType = "Start",
        IncomingMessageType = "mongo-audit-event",
        CorrelationId = Guid.CreateVersion7(),
        Status = SagaLifecycleStatus.Completed,
        Timestamp = timestamp
      };

  private static SagaPersistenceRecord CreateRecord(
      Guid? sagaId = null,
      string? tenantId = "tenant-a",
      string value = "initial")
  {
    var now = DateTimeOffset.UtcNow;
    return new SagaPersistenceRecord
    {
      SagaId = sagaId ?? Guid.NewGuid(),
      TenantId = tenantId,
      SagaType = "mongo-contract-saga",
      State = new MongoSagaState { Value = value },
      CreatedAt = now,
      UpdatedAt = now
    };
  }

  public sealed class MongoSagaState : ISagaState
  {
    public string? ConcurrencyToken { get; set; }
    public string Value { get; set; } = string.Empty;
  }
}
