using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Localization;

namespace TelegramBotForge.Middleware;

public sealed class BotErrorOptions
{
    private readonly List<(Type Type, Func<Exception, string?> Code)> _maps = [];

    /// <summary>Turns an exception of your app into an error code, such as <c>e => e.Code</c>. Checked in the order of the calls; a null code tries the next one.</summary>
    public BotErrorOptions Map<TException>(Func<TException, string?> code) where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(code);
        _maps.Add((typeof(TException), exception => code((TException)exception)));
        return this;
    }

    /// <summary>Gets or sets the translation key of a code. "Error.{code}" by default.</summary>
    public string KeyTemplate { get; set; } = "Error.{code}";

    /// <summary>Gets or sets the code of exceptions no Map recognizes. "unexpected_error" by default.</summary>
    public string FallbackCode { get; set; } = "unexpected_error";

    /// <summary>Gets or sets the code shown when handling a successful payment fails, such as "payment_confirmation_pending". Unset: the usual code.</summary>
    public string? PaymentCode { get; set; }

    internal string? Map(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            foreach (var (type, code) in _maps)
                if (type.IsInstanceOfType(current) && code(current) is { Length: > 0 } found)
                    return found;
        }
        return null;
    }

    internal string Key(string code) => KeyTemplate.Replace("{code}", code, StringComparison.Ordinal).Replace("{0}", code, StringComparison.Ordinal);

    internal void Validate()
    {
        if (!KeyTemplate.Contains("{code}", StringComparison.Ordinal) && !KeyTemplate.Contains("{0}", StringComparison.Ordinal))
            throw new ArgumentException("KeyTemplate must contain {code}, for example \"Error.{code}\".");
        ArgumentException.ThrowIfNullOrWhiteSpace(FallbackCode);
    }
}

internal static class BotErrors
{
    internal static (string Code, bool Mapped)? Code(BotContext context, Exception exception)
    {
        if (context.Services.GetService<BotErrorOptions>() is not { } options) return null;
        if (options.PaymentCode is { } payment && context.Message?.SuccessfulPayment is not null) return (payment, true);
        return options.Map(exception) is { } code ? (code, true) : (options.FallbackCode, false);
    }

    // The translated text of the exception's code, or null without UseErrors or without a translation.
    internal static string? Text(BotContext context, Exception exception) =>
        Code(context, exception) is { } code ? Text(context, code.Code) : null;

    internal static string? Text(BotContext context, string code)
    {
        if (context.Services.GetService<BotErrorOptions>() is not { } options ||
            context.Services.GetService<BotLocalizationOptions>() is not { Translate: { } translate } localization) return null;
        // Before the language is known (for example, finding the user failed), the Telegram app language is used.
        var culture = context.Culture ?? localization.Match(context.From?.LanguageCode) ?? localization.Default;
        return translate(options.Key(code), culture) ?? translate(options.Key(options.FallbackCode), culture);
    }
}

public static class BotErrorExtensions
{
    /// <summary>
    /// Shows errors by code: an exception becomes a code (<c>Map</c>), the code a translated text (<c>Error.{code}</c>),
    /// shown as an alert after a button press, as <c>ErrorView</c> after a message and as the decline text before a payment.
    /// </summary>
    public static TelegramBotBuilder UseErrors(this TelegramBotBuilder builder, Action<BotErrorOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new BotErrorOptions();
        configure(options);
        options.Validate();
        Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.Replace(builder.Services, ServiceDescriptor.Singleton(options));
        return builder;
    }
}
