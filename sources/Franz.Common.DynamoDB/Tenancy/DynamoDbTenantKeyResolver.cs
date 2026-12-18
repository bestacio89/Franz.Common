using Franz.Common.DynamoDB.Keys;
using Franz.Common.MultiTenancy;

namespace Franz.Common.DynamoDB.Tenancy;

public sealed class DynamoDbTenantKeyResolver
{
    public DynamoDbTenantKeyResolver(ITenantExecutionContextAccessor tenantContextAccessor)
    {
        ArgumentNullException.ThrowIfNull(tenantContextAccessor);
        _tenantContextAccessor = tenantContextAccessor;
    }

    private readonly ITenantExecutionContextAccessor _tenantContextAccessor;

    public DynamoDbItemKey Resolve(string logicalPartitionKey, DynamoDbKeyValue? sortKey = null)
        => throw new NotImplementedException("DDB-02 tenant-aware key resolution is not implemented.");
}
