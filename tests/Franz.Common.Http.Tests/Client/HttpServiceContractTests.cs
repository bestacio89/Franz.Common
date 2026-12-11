using System.Net;
using FluentAssertions;
using Franz.Common.Http.Client;
using Microsoft.Extensions.Http;

namespace Franz.Common.Http.Tests.Client;

public sealed class HttpServiceContractTests
{
    [Fact]
    public async Task GetRequestAsync_SendsRequestAndReturnsResponseBody()
    {
        HttpMethod? observedMethod = null;
        Uri? observedUri = null;
        var handler = new TrackingHttpMessageHandler((request, _) =>
        {
            observedMethod = request.Method;
            observedUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("response-body")
            });
        });
        using var service = CreateService(handler);

        var response = await service.GetAsync("/resource", CancellationToken.None);

        response.Should().Be("response-body");
        observedMethod.Should().Be(HttpMethod.Get);
        observedUri.Should().Be(new Uri("https://service.example.test/resource"));
    }

    [Fact]
    public async Task GetRequestAsync_ForwardsCancellationToTheUnderlyingHandler()
    {
        var requestStarted = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new TrackingHttpMessageHandler(async (_, cancellationToken) =>
        {
            requestStarted.TrySetResult(cancellationToken);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("The cancelled request must not complete.");
        });
        using var service = CreateService(handler);
        using var cancellation = new CancellationTokenSource();

        var pendingRequest = service.GetAsync("/resource", cancellation.Token);
        var observedToken = await requestStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        observedToken.Should().Be(cancellation.Token);
        cancellation.Cancel();

        var act = async () => await pendingRequest;

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public void Dispose_DisposesTheHttpClientAndItsHandler()
    {
        var handler = new TrackingHttpMessageHandler(
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var service = CreateService(handler);

        service.Dispose();

        handler.IsDisposed.Should().BeTrue();
    }

    private static TestHttpService CreateService(TrackingHttpMessageHandler handler)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://service.example.test/")
        };

        return new TestHttpService(new FixedHttpClientFactory(client));
    }

    private sealed class TestHttpService(IHttpClientFactory httpClientFactory)
        : HttpService(httpClientFactory, [])
    {
        public Task<string> GetAsync(string request, CancellationToken cancellationToken)
            => GetRequestAsync<string>(request, cancellationToken);
    }

    private sealed class FixedHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class TrackingHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        public bool IsDisposed { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => send(request, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
