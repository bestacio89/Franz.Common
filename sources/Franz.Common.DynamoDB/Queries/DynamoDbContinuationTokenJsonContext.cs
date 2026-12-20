using System.Text.Json.Serialization;

namespace Franz.Common.DynamoDB.Queries;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(DynamoDbContinuationTokenProtector.TokenPayload))]
[JsonSerializable(typeof(DynamoDbContinuationTokenProtector.TokenScalar))]
internal partial class DynamoDbContinuationTokenJsonContext : JsonSerializerContext
{
}
