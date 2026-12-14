# Franz.Common.Http.Headers

> ASP.NET Core adapters for the transport-agnostic header context contract and required-header action constraints.

## Overview

ASP.NET Core adapters for the transport-agnostic header context contract and required-header action constraints.

## Installation

```bash
dotnet add package Franz.Common.Http.Headers
```

## Register HTTP header context access

```csharp
using Franz.Common.Http.Headers.Extensions;

builder.Services.AddHttpHeaderContext();
```

This registers ASP.NET Core's `IHttpContextAccessor` and a scoped `IHeaderContextAccessor` implementation (`HeaderContextAccessor`) using the no-duplicate registration strategy.

The accessor adapts the current request's headers to the `IDictionary<string, string[]>` contract defined by `Franz.Common.Headers`. `ListAll()` returns an empty case-insensitive dictionary when there is no current HTTP context. It filters blank values when building the full dictionary. The raw `TryGetValue` overload returns the values for the requested key. The generic overload returns the first value as-is for `string`; for other types it delegates deserialization to `IJsonSerializer`.

## Require a header for an action

`HeaderRequiredAttribute` can be applied to a controller or action, allows multiple declarations, and takes a CLR type and header name.

```csharp
using Franz.Common.Http.Headers;

[HeaderRequired(typeof(Guid), "X-Tenant-Id")]
[HttpGet]
public IActionResult GetTenantData() => Ok();
```

Register the action-constraint capability:

```csharp
builder.Services.AddHeaderRequiredCapability();
```

The attribute is an `IActionConstraintFactory`; it resolves `HeaderRequiredActionConstraint` from DI. The package's constraint determines whether the route/action is eligible based on the declared header metadata. It is an MVC action-selection mechanism, not an authentication or authorization policy.

String and bare GUID header values are handled as raw values. Other typed values are deserialized through the application's registered `IJsonSerializer`. The serializer must include source-generated metadata for the declared header type when using `SystemTextJsonSerializer`. Malformed JSON rejects the candidate action; missing serializer metadata remains a configuration error. The public `CheckHeaderValue` helper validates strings, GUIDs, and supported primitive/date/time values without requiring JSON metadata; complex JSON values are validated by MVC through the configured serializer.

## Complex header model binding

For complex parameters decorated with ASP.NET Core's `[FromHeader]`, register `HeaderComplexModelBinderProvider` in MVC model-binder providers. The binder resolves `IJsonSerializer` from the current request's service provider and deserializes using the parameter's runtime model type. Ensure the application's serializer metadata includes each bound header model type.

## Security boundary

A present header is not proof that its value is trustworthy. Validate tenant, identity, and authorization metadata against an authenticated and trusted source. Do not let clients self-assert privileged identity or tenant values simply because the action requires a header.

## Package relationship

The transport-neutral contracts and propagation configuration are in `Franz.Common.Headers`. This package supplies the ASP.NET Core implementation and MVC integration. Serialization is used to convert non-string header values through the configured `IJsonSerializer`.

## License

MIT. See [LICENSE](../../LICENSE).
