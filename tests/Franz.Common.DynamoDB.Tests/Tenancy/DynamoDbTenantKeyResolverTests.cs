using System.Text;
using FluentAssertions;
using Franz.Common.DynamoDB.Keys;
using Franz.Common.DynamoDB.Tenancy;
using Franz.Common.MultiTenancy;
using Franz.Common.MultiTenancy.Models;

namespace Franz.Common.DynamoDB.Tests.Tenancy;

public sealed class DynamoDbTenantKeyResolverTests
{
    [Fact]
    public void Resolve_UsesTheValidatedTenantAndUnambiguouslyEncodesTheLogicalPartition()
    {
        var tenantId = Guid.Parse("a4d5d4b8-7f6a-4b2d-8a4c-9b2b4a1f0c33");
        var resolver = new DynamoDbTenantKeyResolver(CreateAccessor(tenantId));
        const string logicalPartition = "orders|region/eu";

        var key = resolver.Resolve(logicalPartition);

        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(logicalPartition))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        key.PartitionKey.Should().Be($"TENANT#{tenantId:D}#PARTITION#{encoded}");
    }

    [Fact]
    public void Resolve_IsDeterministicForTheSameTenantAndLogicalPartition()
    {
        var tenantId = Guid.NewGuid();
        var resolver = new DynamoDbTenantKeyResolver(CreateAccessor(tenantId));

        var first = resolver.Resolve("orders");
        var second = resolver.Resolve("orders");

        second.PartitionKey.Should().Be(first.PartitionKey);
        second.SortKey.Should().BeNull();
    }

    [Fact]
    public void Resolve_ProducesDifferentPartitionsForDifferentTenants()
    {
        var logicalPartition = "orders";
        var first = new DynamoDbTenantKeyResolver(CreateAccessor(Guid.NewGuid())).Resolve(logicalPartition);
        var second = new DynamoDbTenantKeyResolver(CreateAccessor(Guid.NewGuid())).Resolve(logicalPartition);

        first.PartitionKey.Should().NotBe(second.PartitionKey);
    }

    [Fact]
    public void Resolve_PreservesTheTypedSortKey()
    {
        var sortKey = DynamoDbKeyValue.FromBinary([1, 2, 3]);
        var resolver = new DynamoDbTenantKeyResolver(CreateAccessor(Guid.NewGuid()));

        var key = resolver.Resolve("orders", sortKey);

        key.SortKey.Should().BeSameAs(sortKey);
    }

    [Fact]
    public void Resolve_FailsClosedWhenTenantContextIsMissing()
    {
        var resolver = new DynamoDbTenantKeyResolver(new ScopedTenantExecutionContextAccessor());

        var action = () => resolver.Resolve("orders");

        action.Should().Throw<TenantIsolationException>();
    }

    [Fact]
    public void Resolve_FailsClosedWhenTenantBecomesInactiveAfterContextInitialization()
    {
        var tenant = new TenantInfo(Guid.NewGuid(), "tenant");
        var accessor = CreateAccessor(tenant);
        tenant.Status = TenantStatus.Suspended;
        var resolver = new DynamoDbTenantKeyResolver(accessor);

        var action = () => resolver.Resolve("orders");

        action.Should().Throw<TenantIsolationException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Resolve_RejectsEmptyLogicalPartitionKeys(string logicalPartition)
    {
        var resolver = new DynamoDbTenantKeyResolver(CreateAccessor(Guid.NewGuid()));

        var action = () => resolver.Resolve(logicalPartition);

        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Resolve_RejectsLogicalPartitionsThatWouldExceedThePhysicalKeyLimit()
    {
        var resolver = new DynamoDbTenantKeyResolver(CreateAccessor(Guid.NewGuid()));

        var action = () => resolver.Resolve(new string('x', 1500));

        action.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Resolve_RejectsMalformedUtf8InsteadOfReplacingInvalidCharacters()
    {
        var resolver = new DynamoDbTenantKeyResolver(CreateAccessor(Guid.NewGuid()));

        var action = () => resolver.Resolve("\uD800");

        action.Should().Throw<ArgumentException>();
    }

    private static ScopedTenantExecutionContextAccessor CreateAccessor(Guid tenantId)
    {
        var tenant = new TenantInfo(tenantId, "tenant");
        return CreateAccessor(tenant);
    }

    private static ScopedTenantExecutionContextAccessor CreateAccessor(TenantInfo tenant)
    {
        var accessor = new ScopedTenantExecutionContextAccessor();
        accessor.Initialize(new TenantExecutionContext(
            tenant,
            null,
            TenantResolutionSource.Header,
            DateTimeOffset.UtcNow));
        return accessor;
    }
}
