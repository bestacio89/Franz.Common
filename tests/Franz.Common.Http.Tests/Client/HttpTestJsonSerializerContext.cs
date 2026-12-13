using System.Text.Json.Serialization;
using Franz.Common.Errors;

namespace Franz.Common.Http.Tests.Client;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(HttpServiceContractTests.RequestPayload))]
[JsonSerializable(typeof(HttpServiceContractTests.ResponsePayload))]
internal partial class HttpTestJsonSerializerContext : JsonSerializerContext
{
}
