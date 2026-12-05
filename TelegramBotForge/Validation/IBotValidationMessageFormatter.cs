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

internal sealed class CodeValidationMessageFormatter : IBotValidationMessageFormatter
{
    public string Format(string code, IReadOnlyList<object?> arguments, CultureInfo culture) => code;
}
