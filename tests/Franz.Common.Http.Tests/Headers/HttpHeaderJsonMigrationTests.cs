using System.Reflection;
using FluentAssertions;
using Franz.Common.Http.Headers;
using Franz.Common.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Franz.Common.Http.Tests.Headers;

public sealed class HttpHeaderJsonMigrationTests
{
    [Fact]
    public void ComplexModelBinder_DeserializesHeaderUsingConfiguredSerializer()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IJsonSerializer>(CreateSerializer());
        using var provider = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = provider
        };
        httpContext.Request.Headers["requestMetadata"] =
            """{"requestId":"req-456","attempt":3}""";

        var parameter = typeof(HttpHeaderJsonMigrationTests)
            .GetMethod(nameof(BindRequestMetadata), BindingFlags.NonPublic | BindingFlags.Static)!
            .GetParameters()[0];
        var metadata = new EmptyModelMetadataProvider().GetMetadataForParameter(parameter);
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        var bindingContext = DefaultModelBindingContext.CreateBindingContext(
            actionContext,
            new CompositeValueProvider(),
            metadata,
            new BindingInfo(),
            "requestMetadata");

        var binder = new ComplexModelBinder();

        binder.BindModelAsync(bindingContext);

        bindingContext.Result.IsModelSet.Should().BeTrue();
        var result = bindingContext.Result.Model.Should().BeOfType<RequestMetadata>().Subject;
        result.RequestId.Should().Be("req-456");
        result.Attempt.Should().Be(3);
    }

    [Fact]
    public void HeaderRequiredActionConstraint_AcceptsPrimitiveValuesWithoutJsonMetadata()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IJsonSerializer>(CreateSerializer());
        using var provider = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = provider
        };
        httpContext.Request.Headers["X-Attempt"] = "42";

        var constraint = new HeaderRequiredActionConstraint
        {
            HeaderType = typeof(int),
            HeaderName = "X-Attempt"
        };

        constraint.Accept(new ActionConstraintContext
        {
            RouteContext = new RouteContext(httpContext)
        }).Should().BeTrue();
    }

    [Fact]
    public void HeaderRequiredActionConstraint_AcceptsTypedJsonUsingConfiguredSerializer()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IJsonSerializer>(CreateSerializer());
        using var provider = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = provider
        };
        httpContext.Request.Headers["X-Request-Metadata"] =
            """{"requestId":"req-789","attempt":4}""";

        var constraint = new HeaderRequiredActionConstraint
        {
            HeaderType = typeof(RequestMetadata),
            HeaderName = "X-Request-Metadata"
        };

        constraint.Accept(new ActionConstraintContext
        {
            RouteContext = new RouteContext(httpContext)
        }).Should().BeTrue();
    }

    [Fact]
    public void HeaderRequiredActionConstraint_RejectsMalformedJson()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IJsonSerializer>(CreateSerializer());
        using var provider = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = provider
        };
        httpContext.Request.Headers["X-Request-Metadata"] = "{";

        var constraint = new HeaderRequiredActionConstraint
        {
            HeaderType = typeof(RequestMetadata),
            HeaderName = "X-Request-Metadata"
        };

        constraint.Accept(new ActionConstraintContext
        {
            RouteContext = new RouteContext(httpContext)
        }).Should().BeFalse();
    }

    [Fact]
    public void HeaderRequiredActionConstraint_DoesNotHideMissingSourceGeneratedMetadata()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IJsonSerializer>(CreateSerializer());
        using var provider = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = provider
        };
        httpContext.Request.Headers["X-Uri"] = """{"host":"example.test"}""";

        var constraint = new HeaderRequiredActionConstraint
        {
            HeaderType = typeof(Uri),
            HeaderName = "X-Uri"
        };

        var act = () => constraint.Accept(new ActionConstraintContext
        {
            RouteContext = new RouteContext(httpContext)
        });

        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void HeaderRequiredActionConstraint_CheckHeaderValue_DoesNotPretendToValidateComplexJsonWithoutMetadata()
    {
        var constraint = new HeaderRequiredActionConstraint
        {
            HeaderType = typeof(RequestMetadata)
        };

        constraint.CheckHeaderValue("""{"requestId":"req-1","attempt":1}""")
            .Should().BeFalse();
    }

    private static void BindRequestMetadata(RequestMetadata requestMetadata)
    {
    }

    private static SystemTextJsonSerializer CreateSerializer()
        => new([], HttpHeadersTestJsonContext.Default);
}
