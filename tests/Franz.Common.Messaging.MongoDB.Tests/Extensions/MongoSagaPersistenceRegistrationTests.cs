using FluentAssertions;
using Franz.Common.Mediator.Pipelines.Core;
using Franz.Common.Messaging.Sagas.Configuration;
using Franz.Common.Messaging.Sagas.Logging;
using Franz.Common.Messaging.Sagas.Persistence;
using Franz.Common.Messaging.Storage;
using Franz.Common.MongoDB.Extensions;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace Franz.Common.Messaging.MongoDB.Tests;

public sealed class MongoSagaPersistenceRegistrationTests
{
  [Fact]
  public void AddMongoMessageStore_DoesNotRegisterGlobalMongoClientOrDatabase()
  {
    var services = new ServiceCollection();

    services.AddMongoMessageStore("mongodb://localhost:27017", "messaging");

    services.Should().NotContain(descriptor => descriptor.ServiceType == typeof(IMongoClient));
    services.Should().NotContain(descriptor => descriptor.ServiceType == typeof(IMongoDatabase));
    services.Should().ContainSingle(descriptor => descriptor.ServiceType == typeof(IMessageStore));
    services.Should().ContainSingle(descriptor => descriptor.ServiceType == typeof(IInboxStore));
  }
  [Fact]
  public void AddFranzMongoSagaPersistence_RegistersAllSagaStoresAsScopedServices()
  {
    var services = new ServiceCollection();
    services.AddFranzSagas(options => options.Persistence = "Mongo");
    services.AddFranzMongoSagaPersistence();

    services.Should().ContainSingle(descriptor => descriptor.ServiceType == typeof(ISagaRepository));
    services.Should().ContainSingle(descriptor => descriptor.ServiceType == typeof(IUnitOfWork));
    services.Should().ContainSingle(descriptor => descriptor.ServiceType == typeof(IInboxStore));
    services.Should().ContainSingle(descriptor => descriptor.ServiceType == typeof(IMessageStore));
    services.Should().ContainSingle(descriptor => descriptor.ServiceType == typeof(ISagaAuditStore));

    services.Where(descriptor =>
            descriptor.ServiceType == typeof(ISagaRepository) ||
            descriptor.ServiceType == typeof(IUnitOfWork) ||
            descriptor.ServiceType == typeof(IInboxStore) ||
            descriptor.ServiceType == typeof(IMessageStore) ||
            descriptor.ServiceType == typeof(ISagaAuditStore))
        .Should().OnlyContain(descriptor => descriptor.Lifetime == ServiceLifetime.Scoped);
  }
}
