using System.Globalization;

namespace TelegramBotForge.Validation;

/// <summary>
/// Converts validation codes and arguments into plain localized text before a view sees the result.
/// Register an implementation in DI to replace the default, which returns the code unchanged.
/// </summary>
public interface IBotValidationMessageFormatter
{
    /// <summary>Prepares one error message using the culture of the current update.</summary>
    string Format(string code, IReadOnlyList<object?> arguments, CultureInfo culture);
}

internal sealed class CodeValidationMessageFormatter(IServiceProvider services) : IBotValidationMessageFormatter
{
    public string Format(string code, IReadOnlyList<object?> arguments, CultureInfo culture)
    {
        if (services.GetService(typeof(Localization.BotLocalizationOptions)) is not Localization.BotLocalizationOptions
            {
                ValidationMessageKey: { } template, Translate: { } translate
            })
            return code;
        var key = template.Replace("{code}", code, StringComparison.Ordinal).Replace("{0}", code, StringComparison.Ordinal);
        var text = translate(key, culture);
        if (text is null) return code;
        return arguments.Count == 0 ? text : string.Format(culture, text, arguments.ToArray());
    }
}
