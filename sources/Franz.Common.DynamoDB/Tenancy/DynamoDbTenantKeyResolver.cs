using System.Text;
using Franz.Common.DynamoDB.Keys;
using Franz.Common.MultiTenancy;
using Franz.Common.MultiTenancy.Models;

namespace Franz.Common.DynamoDB.Tenancy;

public sealed class DynamoDbTenantKeyResolver
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly ITenantExecutionContextAccessor _tenantContextAccessor;

    public DynamoDbTenantKeyResolver(ITenantExecutionContextAccessor tenantContextAccessor)
    {
        ArgumentNullException.ThrowIfNull(tenantContextAccessor);
        _tenantContextAccessor = tenantContextAccessor;
    }

    public DynamoDbItemKey Resolve(string logicalPartitionKey, DynamoDbKeyValue? sortKey = null)
    {
        ArgumentNullException.ThrowIfNull(logicalPartitionKey);
        if (string.IsNullOrWhiteSpace(logicalPartitionKey))
            throw new ArgumentException("A logical DynamoDB partition key cannot be empty or whitespace.", nameof(logicalPartitionKey));

        var context = _tenantContextAccessor.Current;
        if (context is null || context.TenantId == Guid.Empty || context.Tenant.Status != TenantStatus.Active)
            throw new TenantIsolationException("A valid active tenant execution context is required to resolve a tenant-scoped DynamoDB key.");

        string encodedPartition;
        try
        {
            encodedPartition = Convert.ToBase64String(StrictUtf8.GetBytes(logicalPartitionKey))
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }
        catch (EncoderFallbackException exception)
        {
            throw new ArgumentException("The logical partition key contains invalid UTF-16 data.", nameof(logicalPartitionKey), exception);
        }

        var physicalPartitionKey = $"TENANT#{context.TenantId:D}#PARTITION#{encodedPartition}";
        return new DynamoDbItemKey(physicalPartitionKey, sortKey);
    }
}
