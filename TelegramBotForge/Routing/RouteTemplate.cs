using System.Text.RegularExpressions;

namespace TelegramBotForge.Routing;

/// <summary>
/// A template of button data such as <c>buy:{productId:int}</c>, parsed once at startup.
/// </summary>
internal sealed class RouteTemplate
{
    private readonly Regex _regex;
    internal RouteSyntax Syntax { get; }

    public RouteTemplate(string template, bool deepLink = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(template);
        Template = template;

        var kind = deepLink ? "deep-link" : "callback";
        Syntax = new RouteSyntax(template, kind);
        if (deepLink && (Syntax.Literal.Any(character => !DeepLinks.DeepLinkPayload.IsCharacter(character)) || Syntax.Literal.Length + Syntax.Parameters.Count > 64))
            throw new ArgumentException($"The deep-link template \"{template}\" must fit 1-64 characters using A-Z, a-z, 0-9, _ or -.");
        _regex = new Regex(Syntax.Pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant);
        ParameterNames = Syntax.Parameters.Select(parameter => parameter.Name).ToArray();
    }

    public string Template { get; }

    public IReadOnlyList<string> ParameterNames { get; }

    public bool TryMatch(string input, IDictionary<string, string> values)
    {
        var match = _regex.Match(input);
        if (!match.Success)
            return false;

        foreach (var name in ParameterNames)
            values[name] = match.Groups[name].Value;
        return true;
    }
}
