using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Franz.Common.Messaging.AzureCosmosDB.Mapping;

/// <summary>
/// Persists the extensible message property bag as a JSON scalar because the
/// Cosmos EF provider cannot map IDictionary<string, object> as a document
/// primitive or entity. Deserialization intentionally yields JsonElement values
/// for JSON-backed object properties; Message.GetProperty<T> supports that shape.
/// </summary>
internal static class CosmosStoredMessagePropertiesMapping
{
  private static readonly JsonSerializerOptions SerializerOptions = new()
  {
    PropertyNameCaseInsensitive = true
  };

  public static ValueConverter<IDictionary<string, object>, string> Converter { get; } = new(
    properties => Serialize(properties),
    json => Deserialize(json));

  public static ValueComparer<IDictionary<string, object>> Comparer { get; } = new(
    (left, right) => string.Equals(Serialize(left), Serialize(right), StringComparison.Ordinal),
    properties => StringComparer.Ordinal.GetHashCode(Serialize(properties)),
    properties => Deserialize(Serialize(properties)));

  private static string Serialize(IDictionary<string, object>? properties)
    => JsonSerializer.Serialize(
      properties ?? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase),
      SerializerOptions);

  private static IDictionary<string, object> Deserialize(string? json)
    => JsonSerializer.Deserialize<Dictionary<string, object>>(
         string.IsNullOrWhiteSpace(json) ? "{}" : json,
         SerializerOptions)
       ?? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
}
