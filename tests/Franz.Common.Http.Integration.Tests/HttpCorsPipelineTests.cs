using System.Net;
using Franz.Common.Http.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Franz.Common.Http.Integration.Tests;

public sealed class HttpCorsPipelineTests
{
    [Fact]
    public async Task CorsPreflight_UsesOnlyConfiguredOrigins()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors"] = "https://client.example.test"
            })
            .Build();

        using var server = new TestServer(new WebHostBuilder()
            .ConfigureServices(services =>
            {
                services.AddFranzHttp().AddDefaultCors(configuration);
            })
            .Configure(application =>
            {
                application.UseRouting();
                application.UseCors();
                application.Run(context =>
                {
                    context.Response.StatusCode = StatusCodes.Status204NoContent;
                    return Task.CompletedTask;
                });
            }));

        using var client = server.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/resource");
        request.Headers.Add("Origin", "https://client.example.test");
        request.Headers.Add("Access-Control-Request-Method", "GET");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(
            "https://client.example.test",
            response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task CorsPreflight_DoesNotAuthorizeUnconfiguredOrigin()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors"] = "https://client.example.test"
            })
            .Build();

        using var server = new TestServer(new WebHostBuilder()
            .ConfigureServices(services =>
            {
                services.AddFranzHttp().AddDefaultCors(configuration);
            })
            .Configure(application =>
            {
                application.UseRouting();
                application.UseCors();
                application.Run(context =>
                {
                    context.Response.StatusCode = StatusCodes.Status204NoContent;
                    return Task.CompletedTask;
                });
            }));

        using var client = server.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/resource");
        request.Headers.Add("Origin", "https://attacker.example.test");
        request.Headers.Add("Access-Control-Request-Method", "GET");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
