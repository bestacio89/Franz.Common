using System.Text.Json;
using Franz.Common.Errors;
using Franz.Common.Serialization;

namespace Franz.Common.Http.Client.Delegating;

public class ExceptionDelegatingHandler : DelegatingHandler
{
  private readonly IJsonSerializer jsonSerializer;

  public ExceptionDelegatingHandler(IJsonSerializer jsonSerializer)
  {
    ArgumentNullException.ThrowIfNull(jsonSerializer);
    this.jsonSerializer = jsonSerializer;
  }

  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    var result = await base.SendAsync(request, cancellationToken);

    if (!result.IsSuccessStatusCode)
    {
      var message = await GetMessage(result, cancellationToken);
      throw new HttpClientException(message, result.StatusCode);
    }

    return result;
  }

#pragma warning disable CS8632 // The annotation for nullable reference types should only be used in code within a '#nullable' annotations context.
  private async Task<string?> GetMessage(HttpResponseMessage httpResponseMessage, CancellationToken cancellationToken)
#pragma warning restore CS8632 // The annotation for nullable reference types should only be used in code within a '#nullable' annotations context.
  {
    var json = await httpResponseMessage.Content.ReadAsStringAsync(cancellationToken);
#pragma warning disable CS8632 // The annotation for nullable reference types should only be used in code within a '#nullable' annotations context.
    string? result;
#pragma warning restore CS8632 // The annotation for nullable reference types should only be used in code within a '#nullable' annotations context.
    try
    {
      var error = jsonSerializer.Deserialize<ErrorResponse>(json);
      result = error?.Message ?? httpResponseMessage.ReasonPhrase;
    }
    catch (JsonException)
    {
      result = httpResponseMessage.ReasonPhrase;
    }

    return result;
  }
}
