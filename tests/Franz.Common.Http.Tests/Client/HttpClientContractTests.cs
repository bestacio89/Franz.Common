using System.Net;
using System.Net.Http.Headers;
using FluentAssertions;
using Franz.Common.Headers;
using Franz.Common.Http.Client;
using Franz.Common.Http.Client.Delegating;
using Franz.Common.Http.Headers;
using Franz.Common.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Franz.Common.Http.Tests.Client;

public sealed class HttpClientContractTests
{
    [Fact]
    public async Task ExceptionDelegatingHandler_MapsStructuredErrorResponse()
    {
        using var handler = new ExceptionDelegatingHandler(new SystemTextJsonSerializer([], HttpTestJsonSerializerContext.Default))
        {
            InnerHandler = new StubHttpMessageHandler(
                (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"message":"The request is invalid."}""")
                }))
        };
        using var client = new HttpClient(handler);

        var act = () => client.GetAsync("https://service.example.test/resource");

        var exception = await act.Should()
            .ThrowAsync<HttpClientException>();

        exception.Which.HttpStatusCode.Should().Be(HttpStatusCode.BadRequest);
        exception.Which.Message.Should().Be("The request is invalid.");
    }

    [Fact]
    public async Task ExceptionDelegatingHandler_UsesReasonPhraseForNonJsonErrorResponse()
    {
        using var handler = new ExceptionDelegatingHandler(new SystemTextJsonSerializer([], HttpTestJsonSerializerContext.Default))
        {
            InnerHandler = new StubHttpMessageHandler(
                (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)
                {
                    ReasonPhrase = "Upstream unavailable",
                    Content = new StringContent("not-json")
                }))
        };
        using var client = new HttpClient(handler);

        var act = () => client.GetAsync("https://service.example.test/resource");

        var exception = await act.Should()
            .ThrowAsync<HttpClientException>();

        exception.Which.HttpStatusCode.Should().Be(HttpStatusCode.BadGateway);
        exception.Which.Message.Should().Be("Upstream unavailable");
    }

    [Fact]
    public async Task ExceptionDelegatingHandler_UsesReasonPhraseWhenErrorMessageIsNull()
    {
        using var handler = new ExceptionDelegatingHandler(new SystemTextJsonSerializer([], HttpTestJsonSerializerContext.Default))
        {
            InnerHandler = new StubHttpMessageHandler(
                (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    ReasonPhrase = "Bad request",
                    Content = new StringContent("""{"message":null}""")
                }))
        };
        using var client = new HttpClient(handler);

        var act = () => client.GetAsync("https://service.example.test/resource");

        var exception = await act.Should()
            .ThrowAsync<HttpClientException>();

        exception.Which.Message.Should().Be("Bad request");
    }

    [Fact]
    public async Task ExceptionDelegatingHandler_PassesSuccessfulResponsesThrough()
    {
        using var handler = new ExceptionDelegatingHandler(new SystemTextJsonSerializer([], HttpTestJsonSerializerContext.Default))
        {
            InnerHandler = new StubHttpMessageHandler(
                (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted)))
        };
        using var client = new HttpClient(handler);

        using var response = await client.GetAsync("https://service.example.test/resource");

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task RequestBuilderDelegatingHandler_PropagatesAuthorizationAndConfiguredHeaders()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers["Authorization"] = "Bearer incoming-token";
        httpContext.Request.Headers["X-Correlation-Id"] = new StringValues(["correlation-1", "correlation-2"]);
        httpContext.Request.Headers["X-Tenant"] = "tenant-42";

        var accessor = new HeaderContextAccessor(
            new HttpContextAccessor { HttpContext = httpContext },
            new SystemTextJsonSerializer([], HttpTestJsonSerializerContext.Default));
        var propagationOptions = new HeaderPropagationOptions();
        propagationOptions.Headers.Add("X-Correlation-Id");
        var propagationRegister = new HeaderPropagationRegister(
            [new HeaderPropagationSetting("X-Tenant")]);

        var requestBuilder = new RequestBuilderDelegatingHandler(
        [
            new AuthorizationRequestBuilder(accessor),
            new HeaderPropagationRequestBuilder(accessor, propagationRegister, propagationOptions)
        ])
        {
            InnerHandler = new StubHttpMessageHandler((request, _) =>
            {
                request.Headers.Authorization!.Scheme.Should().Be("Bearer");
                request.Headers.Authorization.Parameter.Should().Be("incoming-token");
                request.Headers.GetValues("X-Correlation-Id")
                    .Should().Equal("correlation-1", "correlation-2");
                request.Headers.GetValues("X-Tenant").Should().ContainSingle().Which
                    .Should().Be("tenant-42");

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            })
        };
        using var client = new HttpClient(requestBuilder);

        using var response = await client.GetAsync("https://service.example.test/resource");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public void AuthorizationRequestBuilder_DoesNotReplaceAnExplicitRequestAuthorization()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers["Authorization"] = "Bearer propagated-token";
        var accessor = new HeaderContextAccessor(
            new HttpContextAccessor { HttpContext = httpContext },
            new SystemTextJsonSerializer([], HttpTestJsonSerializerContext.Default));
        var builder = new AuthorizationRequestBuilder(accessor);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://service.example.test/resource");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", "explicit-credentials");

        builder.CanBuild(request).Should().BeFalse();
        builder.Build(request);

        request.Headers.Authorization!.Scheme.Should().Be("Basic");
        request.Headers.Authorization.Parameter.Should().Be("explicit-credentials");
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }
}
