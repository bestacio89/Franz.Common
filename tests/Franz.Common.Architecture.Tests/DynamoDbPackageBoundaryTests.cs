using System.Reflection;
using Franz.Common.DynamoDB.Keys;

namespace Franz.Common.Architecture.Tests.Policies;

public sealed class DynamoDbPackageBoundaryTests
{
    [Fact]
    public void DynamoDbProvider_ReferencesMultiTenancyButNoOtherPersistenceOrMessagingProvider()
    {
        var references = typeof(DynamoDbItemKey).Assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("Franz.Common.MultiTenancy", references);
        Assert.DoesNotContain("Microsoft.EntityFrameworkCore", references);
        Assert.DoesNotContain("MongoDB.Driver", references);
        Assert.DoesNotContain("Microsoft.Azure.Cosmos", references);
        Assert.DoesNotContain("Franz.Common.Messaging", references);
    }

    [Fact]
    public void BusinessCore_DoesNotReferenceDynamoDbProvider()
    {
        var businessAssembly = Assembly.Load("Franz.Common.Business");
        var references = businessAssembly.GetReferencedAssemblies();

        Assert.DoesNotContain(references, reference => reference.Name == "Franz.Common.DynamoDB");
    }
}
