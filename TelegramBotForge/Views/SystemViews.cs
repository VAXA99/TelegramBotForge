using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using TelegramBotForge.Configurations;

namespace TelegramBotForge.Views;

/// <summary>
/// The base of the messages the library itself shows: unknown command, error, rate limit, <c>/paysupport</c>
/// and declined payment. Each one shows its configured text by default.
/// To redefine one, derive from it and override <c>Content</c>; the library finds your class in your project and uses it instead.
/// A view that adds nothing sends nothing.
/// </summary>
/// <example>
/// <code>
/// public sealed class MyUnknownCommandView : UnknownCommandView
/// {
///     public override Message Content() => Message()
///         .Paragraph("🤔 I don't know that one.")
///         .Row(Buttons.Callback("📋 Menu", "menu"));
/// }
/// </code>
/// </example>
public abstract class SystemView : View
{
    private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);

    /// <summary>
    /// The built-in messages, each replaceable by deriving from it.
    /// </summary>
    internal static readonly Type[] All =
    [
        typeof(UnknownCommandView),
        typeof(ErrorView),
        typeof(RateLimitView),
        typeof(PaySupportView),
        typeof(PaymentDeclinedView),
        typeof(FlowExpiredView),
        typeof(ConfirmView)
    ];

    /// <summary>
    /// Gets the bot configuration, where the default texts come from.
    /// </summary>
    protected TelegramBotConfiguration Configuration { get; private set; } = new();

    internal void Configure(TelegramBotConfiguration configuration) => Configuration = configuration;
    private Func<string?>? _text;
    private ILogger? _logger;
    private protected bool HasConfiguredText => _text is not null;
    internal void ConfigureText(Func<string?> text, ILogger logger) { _text = text; _logger = logger; }

    private protected string? ResolveText(string? fallback, bool required = false)
    {
        if (_text is null) return fallback;
        try
        {
            var text = _text();
            return required && string.IsNullOrWhiteSpace(text) ? fallback : text;
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "System text for {ViewType} failed; using the standard response without invoking Error again", GetType().Name);
            return fallback;
        }
    }

    /// <summary>
    /// Builds the notification. Return an empty Message() description to suppress it.
    /// </summary>
    public abstract Message Content();

    internal Message? ContentOrNull()
    {
        var message = Content();
        return message.Content.Length == 0 ? null : message;
    }

    /// <summary>
    /// Renders the message as plain text, for places where Telegram allows nothing else.
    /// </summary>
    /// <exception cref="InvalidOperationException">The view has buttons or media.</exception>
    internal string? PlainText()
    {
        if (ContentOrNull() is not { } description)
            return null;
        var payload = MessageEvaluation.Evaluate(description);
        var message = payload.Message;

        if (message.Keyboard is not null || payload.Attachments.Length != 0 || message.Rich)
        {
            throw new InvalidOperationException(
                $"View {GetType().Name}: Telegram shows this message as plain text, so it cannot have buttons or media or be a rich message.");
        }

        return WebUtility.HtmlDecode(Tags.Replace(message.Text, string.Empty));
    }

    /// <summary>
    /// Adds configured text to a supplied Message unless empty.
    /// </summary>
    private protected static Message AddText(Message message, string? text) =>
        string.IsNullOrWhiteSpace(text) ? message : message.Paragraph(text);
}

/// <summary>
/// Shown when a text message matches no action. By default <c>UnknownCommandMessage</c> ("Unknown command").
/// </summary>
public class UnknownCommandView : SystemView
{
    /// <inheritdoc/>
    public override Message Content() => AddText(Message(), ResolveText(Configuration.UnknownCommandMessage));
}

/// <summary>
/// Shown when an action fails. By default <c>FallbackErrorMessage</c> ("An error occurred").
/// </summary>
public class ErrorView : SystemView
{
    private string? _text;

    /// <summary>Gets the error code chosen by <c>UseErrors</c>, or <c>null</c> without it.</summary>
    protected string? ErrorCode { get; private set; }

    internal void Show(string code, string? text)
    {
        ErrorCode = code;
        _text = text;
    }

    /// <inheritdoc/>
    public override Message Content() => AddText(Message(), _text ?? ResolveText(Configuration.FallbackErrorMessage));
}

/// <summary>
/// Shown once when a user sends too much. By default <c>RateLimit:Message</c>.
/// After a button press it appears as a short notification, so it must be plain text.
/// </summary>
public class RateLimitView : SystemView
{
    /// <inheritdoc/>
    public override Message Content() => AddText(Message(), ResolveText(Configuration.RateLimit?.Message));
}

/// <summary>
/// The answer to <c>/paysupport</c>, which Telegram requires from bots that sell with Stars. By default <c>Stars:PaySupportMessage</c>.
/// </summary>
public class PaySupportView : SystemView
{
    /// <inheritdoc/>
    public override Message Content() => AddText(Message(), ResolveText(
        string.IsNullOrWhiteSpace(Configuration.Stars?.PaySupportMessage) && HasConfiguredText
            ? "Please contact the bot's support." : Configuration.Stars?.PaySupportMessage, required: true));
}

/// <summary>
/// Shown in Telegram's payment form when an order is declined by the built-in checks or takes too long.
/// By default <c>Stars:DeclineMessage</c>. Telegram only shows plain text there.
/// </summary>
public class PaymentDeclinedView : SystemView
{
    /// <inheritdoc/>
    public override Message Content() => AddText(Message(), ResolveText(Configuration.Stars?.DeclineMessage, required: true));
}

public class FlowExpiredView : SystemView
{
    /// <inheritdoc/>
    public override Message Content() => AddText(Message(), ResolveText(Configuration.FlowExpiredMessage));
}

public class ConfirmView : SystemView
{
    private string _question = "";
    private string _token = "";

    internal void Prepare(string question, string token) { _question = question; _token = token; }

    /// <summary>Gets the question of the action, translated when localization is on.</summary>
    protected string Question => Context.Services.GetService(typeof(Localization.BotLocalizationOptions)) is Localization.BotLocalizationOptions options
        ? options.Translate?.Invoke(_question, Context.Culture ?? System.Globalization.CultureInfo.CurrentUICulture) ?? _question
        : _question;

    /// <summary>A button that runs the action.</summary>
    protected BotButton Yes(string text) => Buttons.Callback(text, Interactions.Confirmation.Prefix + _token + ":y");

    /// <summary>A button that drops the question and removes this message.</summary>
    protected BotButton Cancel(string text) => Buttons.Callback(text, Interactions.Confirmation.Prefix + _token + ":n");

    /// <inheritdoc/>
    public override Message Content() => Message()
        .Paragraph(Question)
        .Row(Yes(Configuration.ConfirmYesText), Cancel(Configuration.ConfirmCancelText));
}
