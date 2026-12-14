using System.Globalization;
using System.Text.Json;
using Franz.Common.Serialization;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace Franz.Common.Http.Headers;

public class HeaderRequiredActionConstraint : IActionConstraint
{
    public int Order => int.MaxValue;

#pragma warning disable CS8632 // The annotation for nullable reference types should only be used in code within a '#nullable' annotations context.
    public Type? HeaderType { get; set; }
#pragma warning restore CS8632 // The annotation for nullable reference types should only be used in code within a '#nullable' annotations context.

    public string HeaderName { get; set; } = null!;

    public virtual bool Accept(ActionConstraintContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var httpContext = context.RouteContext.HttpContext;
        if (!httpContext.Request.Headers.TryGetValue(HeaderName, out var value) ||
            StringValues.IsNullOrEmpty(value))
        {
            return false;
        }

        if (UsesMetadataFreeConversion(HeaderType))
        {
            return CheckHeaderValue(value);
        }

        var serializer = httpContext.RequestServices.GetRequiredService<IJsonSerializer>();
        return CheckHeaderValue(value, serializer);
    }

    /// <summary>
    /// Validates header values that can be interpreted without JSON metadata.
    /// Complex JSON values are validated by the MVC action-selection path using
    /// the application's configured <see cref="IJsonSerializer"/>.
    /// </summary>
    public bool CheckHeaderValue(StringValues value)
    {
        var stringValue = value.ToString();
        if (HeaderType is null || string.IsNullOrEmpty(stringValue))
        {
            return false;
        }

        if (HeaderType == typeof(string))
        {
            return true;
        }

        if (HeaderType == typeof(Guid))
        {
            return Guid.TryParse(stringValue, out _);
        }

        var culture = CultureInfo.InvariantCulture;

        if (HeaderType == typeof(bool))
        {
            return bool.TryParse(stringValue, out _);
        }

        if (HeaderType == typeof(byte))
        {
            return byte.TryParse(stringValue, NumberStyles.Integer, culture, out _);
        }

        if (HeaderType == typeof(sbyte))
        {
            return sbyte.TryParse(stringValue, NumberStyles.Integer, culture, out _);
        }

        if (HeaderType == typeof(short))
        {
            return short.TryParse(stringValue, NumberStyles.Integer, culture, out _);
        }

        if (HeaderType == typeof(ushort))
        {
            return ushort.TryParse(stringValue, NumberStyles.Integer, culture, out _);
        }

        if (HeaderType == typeof(int))
        {
            return int.TryParse(stringValue, NumberStyles.Integer, culture, out _);
        }

        if (HeaderType == typeof(uint))
        {
            return uint.TryParse(stringValue, NumberStyles.Integer, culture, out _);
        }

        if (HeaderType == typeof(long))
        {
            return long.TryParse(stringValue, NumberStyles.Integer, culture, out _);
        }

        if (HeaderType == typeof(ulong))
        {
            return ulong.TryParse(stringValue, NumberStyles.Integer, culture, out _);
        }

        if (HeaderType == typeof(float))
        {
            return float.TryParse(stringValue, NumberStyles.Float | NumberStyles.AllowThousands, culture, out _);
        }

        if (HeaderType == typeof(double))
        {
            return double.TryParse(stringValue, NumberStyles.Float | NumberStyles.AllowThousands, culture, out _);
        }

        if (HeaderType == typeof(decimal))
        {
            return decimal.TryParse(stringValue, NumberStyles.Number, culture, out _);
        }

        if (HeaderType == typeof(DateTime))
        {
            return DateTime.TryParse(stringValue, culture, DateTimeStyles.RoundtripKind, out _);
        }

        if (HeaderType == typeof(DateTimeOffset))
        {
            return DateTimeOffset.TryParse(stringValue, culture, DateTimeStyles.None, out _);
        }

        if (HeaderType == typeof(TimeSpan))
        {
            return TimeSpan.TryParse(stringValue, culture, out _);
        }

        return false;
    }

    private static bool UsesMetadataFreeConversion(Type? headerType)
        => headerType == typeof(string)
            || headerType == typeof(Guid)
            || headerType?.IsPrimitive == true
            || headerType == typeof(decimal)
            || headerType == typeof(DateTime)
            || headerType == typeof(DateTimeOffset)
            || headerType == typeof(TimeSpan);

    private bool CheckHeaderValue(StringValues value, IJsonSerializer serializer)
    {
        var stringValue = value.ToString();
        if (HeaderType is null || string.IsNullOrEmpty(stringValue))
        {
            return false;
        }

        if (HeaderType == typeof(string))
        {
            return true;
        }

        if (HeaderType == typeof(Guid) && Guid.TryParse(stringValue, out _))
        {
            return true;
        }

        try
        {
            return serializer.Deserialize(stringValue, HeaderType) is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
