using System.Globalization;
using System.Text;

namespace TelegramBotForge.Routing;

/// <summary>An immutable, validated callback link. Building a link never executes a controller.</summary>
public sealed class CallbackLink
{
    private CallbackLink(string data) => Data = data;

    /// <summary>The callback data understood by the existing router.</summary>
    public string Data { get; }

    /// <summary>
    /// Builds a link from a callback template and values in placeholder order. Normally called by generated Routes.
    /// Values use invariant formatting and must round-trip through the router without escaping or extra encoding.
    /// </summary>
    /// <exception cref="ArgumentException">The template, value type, constraint, value boundary or UTF-8 length is invalid.</exception>
    public static CallbackLink Create(string template, params object?[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var route = new RouteTemplate(template);
        if (values.Length != route.Syntax.Parameters.Count)
            throw new ArgumentException("Supply one value for each callback placeholder, in template order.", nameof(values));
        var serialized = new string[values.Length];
        var data = new StringBuilder();
        var last = 0;
        for (var index = 0; index < values.Length; index++)
        {
            var parameter = route.Syntax.Parameters[index];
            var value = values[index] ?? throw new ArgumentException($"Callback parameter '{parameter.Name}' cannot be null.", nameof(values));
            var type = value.GetType();
            if (!RouteValueRules.IsSupported(type) || !RouteValueRules.AcceptsConstraint(type.FullName ?? "", type.IsEnum, parameter.Constraint))
                throw new ArgumentException($"Callback parameter '{parameter.Name}' has an unsupported type or constraint.", nameof(values));
            serialized[index] = value switch
            {
                bool boolean => boolean ? "1" : "0",
                Enum enumeration when Enum.IsDefined(type, value) => enumeration.ToString("D"),
                Enum => throw new ArgumentException($"Callback parameter '{parameter.Name}' must be a defined enum value.", nameof(values)),
                Guid guid => guid.ToString("D"),
                double number => number.ToString("R", CultureInfo.InvariantCulture),
                float number => number.ToString("R", CultureInfo.InvariantCulture),
                IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
                string text => text,
                _ => throw new ArgumentException($"Callback parameter '{parameter.Name}' cannot be formatted.", nameof(values))
            };
            if (!ValueConverter.TryConvert(serialized[index], type, out var parsed) || !Equals(value, parsed))
                throw new ArgumentException($"Callback parameter '{parameter.Name}' cannot round-trip through the router.", nameof(values));
            data.Append(template, last, parameter.Start - last).Append(serialized[index]);
            last = parameter.Start + parameter.Length;
        }
        data.Append(template, last, template.Length - last);
        var callback = data.ToString();
        var bytes = Encoding.UTF8.GetByteCount(callback);
        if (bytes is < 1 or > RouteSyntax.MaxCallbackDataBytes)
            throw new ArgumentException($"Callback data is {bytes} UTF-8 bytes; Telegram allows 1-64.", nameof(values));
        var extracted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!route.TryMatch(callback, extracted) || route.Syntax.Parameters.Where((parameter, index) =>
                !extracted.TryGetValue(parameter.Name, out var actual) || actual != serialized[index]).Any())
            throw new ArgumentException("Callback values do not match the template or have ambiguous boundaries. Values are not escaped.", nameof(values));
        return new CallbackLink(callback);
    }

    /// <summary>Returns the validated callback data.</summary>
    public override string ToString() => Data;
}
