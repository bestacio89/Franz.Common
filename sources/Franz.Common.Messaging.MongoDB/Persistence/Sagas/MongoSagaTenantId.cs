#nullable enable

namespace Franz.Common.Messaging.Sagas.Persistence.Mongo;

/// <summary>
/// Validates tenant identifiers before they participate in MongoDB Saga persistence keys.
/// Null represents the default non-tenant scope; supplied values must be non-blank.
/// </summary>
internal static class MongoSagaTenantId
{
  public static string? Normalize(string? tenantId)
  {
    if (tenantId is not null && string.IsNullOrWhiteSpace(tenantId))
      throw new ArgumentException(
          "TenantId must be null or a non-empty, non-whitespace value.",
          nameof(tenantId));

    return tenantId;
  }
}
