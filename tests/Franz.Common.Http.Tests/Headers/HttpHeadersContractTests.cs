using FluentAssertions;
using Franz.Common.Headers;
using Franz.Common.Http.Headers;
using Franz.Common.Http.Headers.Extensions;
using Franz.Common.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace Franz.Common.Http.Tests.Headers;

public sealed class HttpHeadersContractTests
{
    [Fact]
    public void HeaderContextAccessor_ReturnsEmptyCaseInsensitiveDictionaryWithoutHttpContext()
    {
        var accessor = new HeaderContextAccessor(
            new HttpContextAccessor(),
            CreateSerializer());

        var headers = accessor.ListAll();

        headers.Should().BeEmpty();
        headers.ContainsKey("authorization").Should().BeFalse();
    }

    [Fact]
    public void HeaderContextAccessor_ListsNonEmptyValuesAndSupportsCaseInsensitiveLookup()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Correlation-Id"] =
            new StringValues(["correlation-1", " ", "correlation-2"]);
        var accessor = new HeaderContextAccessor(
            new HttpContextAccessor { HttpContext = context },
            CreateSerializer());

        var headers = accessor.ListAll();

        headers.Should().ContainKey("x-correlation-id");
        headers["X-Correlation-Id"].Should().Equal("correlation-1", "correlation-2");
        accessor.TryGetValue("x-CORRELATION-id", out var values).Should().BeTrue();
        values.Should().Equal("correlation-1", " ", "correlation-2");
    }

    [Fact]
    public void HeaderContextAccessor_DeserializesTypedHeaderValues()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Request-Metadata"] = """{"requestId":"req-123","attempt":2}""";
        var accessor = new HeaderContextAccessor(
            new HttpContextAccessor { HttpContext = context },
            CreateSerializer());

        accessor.TryGetValue<RequestMetadata>("X-Request-Metadata", out var metadata).Should().BeTrue();

        metadata.Should().NotBeNull();
        metadata!.RequestId.Should().Be("req-123");
        metadata.Attempt.Should().Be(2);
    }

    [Fact]
    public void HeaderRequiredActionConstraint_AcceptsValuesMatchingDeclaredTypes()
    {
        var constraint = new HeaderRequiredActionConstraint
        {
            HeaderType = typeof(int)
        };

        constraint.CheckHeaderValue("42").Should().BeTrue();
    }

    [Fact]
    public void HeaderRequiredActionConstraint_AcceptsGuidHeaderValues()
    {
        var constraint = new HeaderRequiredActionConstraint
        {
            HeaderType = typeof(Guid)
        };
        var expected = Guid.Parse("d2719b6d-7f6a-4f2c-ae52-3d9bce3f6b8a");

        constraint.CheckHeaderValue(expected.ToString()).Should().BeTrue();
    }

    [Fact]
    public void HeaderRequiredAttribute_ResolvesAndConfiguresTheRegisteredConstraint()
    {
        var services = new ServiceCollection();
        services.AddTransient<HeaderRequiredActionConstraint>();
        using var provider = services.BuildServiceProvider();
        var attribute = new HeaderRequiredAttribute(typeof(Guid), "X-Tenant");

        var constraint = attribute.CreateInstance(provider)
            .Should().BeOfType<HeaderRequiredActionConstraint>().Subject;

        constraint.HeaderType.Should().Be(typeof(Guid));
        constraint.HeaderName.Should().Be("X-Tenant");
        attribute.IsReusable.Should().BeTrue();
    }

    [Fact]
    public void AddHttpHeaderContext_RegistersContextAccessorAndHttpContextAccessor()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IJsonSerializer>(CreateSerializer());

        services.AddHttpHeaderContext();

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IHttpContextAccessor>().Should().NotBeNull();
        provider.GetRequiredService<IHeaderContextAccessor>()
            .Should().BeOfType<HeaderContextAccessor>();
    }

    [Fact]
    public void AddHeaderRequiredCapability_RegistersConstraint()
    {
        var services = new ServiceCollection();

        services.AddHeaderRequiredCapability();

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<HeaderRequiredActionConstraint>()
            .Should().NotBeNull();
    }

    private static SystemTextJsonSerializer CreateSerializer()
        => new([], HttpHeadersTestJsonContext.Default);
}
