using System.Text.Json.Serialization;

namespace Franz.Common.Http.Tests.Headers;

[JsonSerializable(typeof(RequestMetadata))]
internal partial class HttpHeadersTestJsonContext : JsonSerializerContext
{
}
