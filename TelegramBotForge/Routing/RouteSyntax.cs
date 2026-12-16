using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TelegramBotForge.Routing;

internal sealed class RouteSyntax
{
    internal const int MaxCallbackDataBytes = 64;
    private static readonly Regex Placeholder = new(
        @"\{(?<name>[A-Za-z_][A-Za-z0-9_]*)(?::(?<constraint>[A-Za-z]+))?\}", RegexOptions.Compiled);

    internal string Pattern { get; }
    internal string Literal { get; }
    internal IReadOnlyList<RoutePlaceholder> Parameters { get; }

    internal static string Combine(string prefix, string template)
    {
        if (prefix is null) throw new ArgumentNullException(nameof(prefix));
        if (template is null) throw new ArgumentNullException(nameof(template));
        if (template.Length != 0) _ = new RouteSyntax(template);
        var combined = prefix + template;
        var syntax = new RouteSyntax(combined);
        if (Encoding.UTF8.GetByteCount(syntax.Literal) + syntax.Parameters.Count > MaxCallbackDataBytes)
            throw new ArgumentException("No parameter values can fit Telegram's 64-byte limit.");
        return combined;
    }

    internal RouteSyntax(string template, string kind = "callback")
    {
        if (template is null) throw new ArgumentNullException(nameof(template));
        if (string.IsNullOrWhiteSpace(template)) throw new ArgumentException("A route template cannot be empty or whitespace.", nameof(template));
        var parameters = new List<RoutePlaceholder>();
        var pattern = new StringBuilder("^");
        var literal = new StringBuilder();
        var last = 0;
        foreach (Match match in Placeholder.Matches(template))
        {
            var text = template.Substring(last, match.Index - last);
            literal.Append(text);
            pattern.Append(Regex.Escape(text));
            var name = match.Groups["name"].Value;
            if (parameters.Any(parameter => string.Equals(parameter.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"The {kind} template \"{template}\" uses {{{name}}} twice.");
            var constraint = match.Groups["constraint"].Success ? match.Groups["constraint"].Value : null;
            pattern.Append("(?<").Append(name).Append('>').Append(ParameterPattern(constraint, template, kind)).Append(')');
            parameters.Add(new RoutePlaceholder(name, constraint, match.Index, match.Length));
            last = match.Index + match.Length;
        }
        var rest = template.Substring(last);
        literal.Append(rest);
        pattern.Append(Regex.Escape(rest)).Append('$');
        Literal = literal.ToString();
        if (Literal.IndexOf('{') >= 0 || Literal.IndexOf('}') >= 0)
            throw new ArgumentException($"The {kind} template \"{template}\" has a malformed {{placeholder}}.");
        if (kind != "deep-link" && Encoding.UTF8.GetByteCount(Literal) > MaxCallbackDataBytes)
            throw new ArgumentException($"The {kind} template \"{template}\" is longer than Telegram's {MaxCallbackDataBytes}-byte limit.");
        Pattern = pattern.ToString();
        Parameters = parameters;
    }

    private static string ParameterPattern(string? constraint, string template, string kind) => constraint?.ToLowerInvariant() switch
    {
        null => "[^:]+",
        "int" or "long" => "-?[0-9]+",
        _ => throw new ArgumentException($"Unknown constraint :{constraint} in the {kind} template \"{template}\". Supported: int, long.")
    };
}

internal sealed class RoutePlaceholder(string name, string? constraint, int start, int length)
{
    internal string Name { get; } = name;
    internal string? Constraint { get; } = constraint;
    internal int Start { get; } = start;
    internal int Length { get; } = length;
}
