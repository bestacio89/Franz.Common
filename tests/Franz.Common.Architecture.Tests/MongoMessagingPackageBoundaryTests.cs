using Franz.Common.Messaging.Sagas.Configuration;
using Franz.Common.MongoDB;

namespace Franz.Common.Architecture.Tests.Policies;

public sealed class MongoMessagingPackageBoundaryTests
{
  [Fact]
  public void MongoMessagingAdapter_DoesNotReferenceMongoDomainProvider()
  {
    var references = typeof(Franz.Common.MongoDB.Extensions.MongoMessagingServiceCollectionExtensions)
        .Assembly.GetReferencedAssemblies();

    Assert.DoesNotContain(references, reference => reference.Name == "Franz.Common.MongoDB");
  }
  [Fact]
  public void MongoDbProvider_DoesNotReferenceMessagingAssembly()
  {
    var references = typeof(MongoDbContext).Assembly.GetReferencedAssemblies();

    Assert.DoesNotContain(references, reference => reference.Name == "Franz.Common.Messaging");
  }

  [Fact]
  public void SagaCore_DoesNotReferenceMongoDriver()
  {
    var references = typeof(FranzSagaServiceCollectionExtensions).Assembly.GetReferencedAssemblies();

    Assert.DoesNotContain(references, reference => reference.Name == "MongoDB.Driver");
  }
}
