using Amazon.DynamoDBv2;
using Amazon.Extensions.NETCore.Setup;
using Franz.Common.DynamoDB.Tenancy;
using Franz.Common.MultiTenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Franz.Common.DynamoDB.Extensions;

public static class DynamoDbServiceCollectionExtensions
{
    public static IServiceCollection AddFranzDynamoDb(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddDefaultAWSOptions(configuration.GetAWSOptions());
        services.AddAWSService<IAmazonDynamoDB>();
        services.TryAddScoped<ITenantExecutionContextAccessor, ScopedTenantExecutionContextAccessor>();
        services.TryAddScoped<DynamoDbTenantKeyResolver>();

        return services;
    }
}
