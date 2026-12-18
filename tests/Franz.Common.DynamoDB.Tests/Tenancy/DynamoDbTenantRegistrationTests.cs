using FluentAssertions;
using Franz.Common.DynamoDB.Extensions;
using Franz.Common.DynamoDB.Tenancy;
using Franz.Common.MultiTenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Franz.Common.DynamoDB.Tests.Tenancy;

public sealed class DynamoDbTenantRegistrationTests
{
    [Fact]
    public void AddFranzDynamoDb_RegistersTenantResolverAsScoped()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddFranzDynamoDb(configuration);

        using var provider = services.BuildServiceProvider();
        using var firstScope = provider.CreateScope();
        using var secondScope = provider.CreateScope();

        var firstResolver = firstScope.ServiceProvider.GetRequiredService<DynamoDbTenantKeyResolver>();
        var firstResolverAgain = firstScope.ServiceProvider.GetRequiredService<DynamoDbTenantKeyResolver>();
        var secondResolver = secondScope.ServiceProvider.GetRequiredService<DynamoDbTenantKeyResolver>();

        firstResolverAgain.Should().BeSameAs(firstResolver);
        secondResolver.Should().NotBeSameAs(firstResolver);
        firstScope.ServiceProvider.GetRequiredService<ITenantExecutionContextAccessor>()
            .Should().BeOfType<ScopedTenantExecutionContextAccessor>();
    }

    [Fact]
    public void AddFranzDynamoDb_PreservesAnExistingTenantAccessorRegistration()
    {
        var customAccessor = new CustomTenantExecutionContextAccessor();
        var services = new ServiceCollection();
        services.AddScoped<ITenantExecutionContextAccessor>(_ => customAccessor);

        services.AddFranzDynamoDb(new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<ITenantExecutionContextAccessor>()
            .Should().BeSameAs(customAccessor);
    }

    private sealed class CustomTenantExecutionContextAccessor : ITenantExecutionContextAccessor
    {
        public Franz.Common.MultiTenancy.Models.TenantExecutionContext? Current => null;

        public void Initialize(Franz.Common.MultiTenancy.Models.TenantExecutionContext context)
            => throw new NotSupportedException();

        public void Clear()
            => throw new NotSupportedException();
    }
}
