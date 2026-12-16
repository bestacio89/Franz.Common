using System.Net;

namespace Franz.Common.AzureCosmosDB.Repositories;

/// <summary>
/// Aggregate diagnostics returned by one Cosmos transactional batch.
/// A failed batch is reported without throwing so callers can inspect its status.
/// </summary>
public sealed record CosmosTransactionalBatchResult(
    bool IsSuccessStatusCode,
    HttpStatusCode StatusCode,
    double RequestCharge,
    string? ActivityId);
