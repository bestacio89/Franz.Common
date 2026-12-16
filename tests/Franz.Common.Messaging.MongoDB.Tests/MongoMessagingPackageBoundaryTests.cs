using FluentAssertions;
using Franz.Common.Messaging.Sagas.Configuration;
using Franz.Common.MongoDB;

namespace Franz.Common.Messaging.MongoDB.Tests;

public sealed class MongoMessagingPackageBoundaryTests
{
  [Fact]
  public void MongoDbProvider_DoesNotReferenceMessagingAssembly()
  {
    var references = typeof(MongoDbContext).Assembly.GetReferencedAssemblies();

    references.Select(reference => reference.Name)
        .Should().NotContain("Franz.Common.Messaging");
  }

  [Fact]
  public void SagaCore_DoesNotReferenceMongoDriver()
  {
    var references = typeof(FranzSagaServiceCollectionExtensions).Assembly.GetReferencedAssemblies();

    references.Select(reference => reference.Name)
        .Should().NotContain("MongoDB.Driver");
  }
}
