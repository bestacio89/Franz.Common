using Franz.Common.Headers;
using System.Net.Http.Headers;

namespace Franz.Common.Http.Client.Delegating;

public sealed class AuthorizationRequestBuilder : IRequestBuilder
{
  private readonly IHeaderContextAccessor _headerContextAccessor;

  public AuthorizationRequestBuilder(IHeaderContextAccessor headerContextAccessor)
  {
    _headerContextAccessor = headerContextAccessor;
  }

  public bool CanBuild(HttpRequestMessage request)
  {
    if (request.Headers.Authorization is not null)
      return false;

    return _headerContextAccessor.TryGetValue(
             HeaderConstants.Authorization,
             out var values)
           && values.Length > 0
           && !string.IsNullOrWhiteSpace(values[0]);
  }

  public void Build(HttpRequestMessage request)
  {
    if (request.Headers.Authorization is not null)
      return;

    if (!_headerContextAccessor.TryGetValue(
          HeaderConstants.Authorization,
          out var values))
      return;

    var token = values.FirstOrDefault();
    if (string.IsNullOrWhiteSpace(token))
      return;

    request.Headers.Authorization =
        AuthenticationHeaderValue.Parse(token);
  }
}
