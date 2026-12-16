using System.Text;

namespace TelegramBotForge.Views;

/// <summary>
/// What a button does when it is pressed.
/// </summary>
public enum ButtonKind
{
    /// <summary>Sends its data to the bot; reaches a <c>[Callback]</c> action.</summary>
    Callback,

    /// <summary>Opens a link.</summary>
    Url,

    /// <summary>Copies a text to the user's clipboard.</summary>
    Copy
}

/// <summary>
/// The color of a button.
/// </summary>
public enum ButtonStyle
{
    Default,
    Primary,
    Success,
    Danger
}

/// <summary>Position of a custom emoji relative to a button label.</summary>
public enum EmojiPosition
{
    Before,
    After
}

/// <summary>
/// A button of a view. Create it with <c>Button</c>, <c>UrlButton</c> or <c>CopyButton</c> inside a view,
/// or with <see cref="Buttons"/> anywhere else, and change it with <see cref="Style"/>, <see cref="Icon(string, string)"/> and <see cref="Disabled"/>.
/// </summary>
public sealed record BotButton
{
    internal BotButton(ButtonKind kind, string text, string value)
    {
        Kind = kind;
        Text = text;
        Value = value;
    }

    /// <summary>
    /// Gets what the button does.
    /// </summary>
    public ButtonKind Kind { get; }

    /// <summary>
    /// Gets the label. Labels are plain text: Telegram does not format them.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Gets the callback data, the URL or the text to copy, depending on <see cref="Kind"/>.
    /// </summary>
    public string Value { get; private init; }

    internal FlowButton? FlowNavigation { get; init; }
    internal BotButton BindFlow(string data) => this with { Value = data, FlowNavigation = null };
    internal BotButton BindCallback(string data) => this with { Value = data };

    internal ButtonStyle Appearance { get; init; }

    internal string? IconId { get; init; }

    internal string? IconFallback { get; init; }
    internal EmojiPosition IconPosition { get; init; }

    internal bool IsDisabled { get; init; }

    internal Text? RichLabel { get; init; }

    /// <summary>Composes a label from plain text and custom emoji. Standard keyboards use its plain text.</summary>
    public BotButton Label(Text content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return this with { RichLabel = content };
    }

    /// <summary>
    /// Gives the button a color, for example <c>Button("Delete", "item:delete:42").Style(ButtonStyle.Danger)</c>.
    /// </summary>
    public BotButton Style(ButtonStyle style) => this with { Appearance = style };

    /// <summary>
    /// Shows a custom emoji before the label.
    /// </summary>
    /// <param name="customEmojiId">The custom emoji id.</param>
    /// <param name="fallback">A regular emoji for clients that cannot show custom emoji in rich messages.</param>
    public BotButton Icon(string customEmojiId, string fallback) => Icon(customEmojiId, fallback, EmojiPosition.Before);

    /// <summary>Shows a custom emoji declared as a <see cref="BotEmoji"/> before the label.</summary>
    public BotButton Icon(BotEmoji emoji) => Icon(emoji, EmojiPosition.Before);

    /// <summary>Shows a custom emoji declared as a <see cref="BotEmoji"/> around the label.</summary>
    public BotButton Icon(BotEmoji emoji, EmojiPosition position)
    {
        ArgumentNullException.ThrowIfNull(emoji);
        return Icon(emoji.Id, emoji.Fallback, position);
    }

    /// <summary>Adds an emoji around the complete Label or Text. After requires rich rendering; ordinary keyboards reject it.</summary>
    public BotButton Icon(string customEmojiId, string fallback, EmojiPosition position)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(customEmojiId);
        ArgumentException.ThrowIfNullOrWhiteSpace(fallback);
        if (!Enum.IsDefined(position)) throw new ArgumentOutOfRangeException(nameof(position));
        return this with { IconId = customEmojiId, IconFallback = fallback, IconPosition = position };
    }

    /// <summary>
    /// Makes the button visible but not pressable. Only rich messages (<c>[View(Rich = true)]</c>) have disabled buttons;
    /// a normal message with one fails when the view is rendered.
    /// </summary>
    public BotButton Disabled() => this with { IsDisabled = true };

    /// <summary>
    /// Asks <paramref name="question"/> with Yes/Cancel before the press runs its action, like <c>[Confirm]</c> on the action,
    /// for example <c>Buttons.Callback("Delete", "device:delete:42").Confirm("Delete the device?")</c>.
    /// The question is a localization key, or the text itself without localization; <c>[Confirm]</c> on the action takes precedence.
    /// The data keeps 15 bytes for the question's reference, so it can have at most 49 bytes.
    /// </summary>
    /// <exception cref="InvalidOperationException">The button is not an ordinary callback button with data.</exception>
    /// <exception cref="ArgumentException">The question is empty or the data is too long.</exception>
    public BotButton Confirm(string question)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        if (Kind != ButtonKind.Callback || FlowNavigation is not null || Value == Buttons.NoopData ||
            Value.StartsWith(Interactions.ButtonConfirmation.Prefix, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"Button \"{Text}\": Confirm needs a callback button with its own data, asked once; flow navigation, URL and copy buttons cannot ask.");
        return this with { Value = Interactions.ButtonConfirmation.Wrap(Text, question, Value) };
    }
}

/// <summary>
/// Creates buttons outside a view. Inside a view, use its <c>Button</c>, <c>UrlButton</c> and <c>CopyButton</c>.
/// </summary>
public static class Buttons
{
    /// <summary>Creates an ordinary callback button from a generated, validated route link.</summary>
    public static BotButton Action(string text, Routing.CallbackLink route)
    {
        ArgumentNullException.ThrowIfNull(route);
        return Callback(text, route.Data);
    }

    /// <summary>
    /// The data of buttons that only show something, such as the page counter. No action handles it,
    /// so pressing such a button only stops its loading spinner.
    /// </summary>
    public const string NoopData = "tbf:noop";

    private const int MaxCallbackDataBytes = 64;

    /// <summary>
    /// A button that sends <paramref name="data"/> to the bot. Without data, pressing it does nothing.
    /// </summary>
    /// <exception cref="ArgumentException">The data is longer than Telegram's 64 bytes.</exception>
    public static BotButton Callback(string text, string? data = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        data ??= NoopData;

        var bytes = Encoding.UTF8.GetByteCount(data);
        if (bytes is < 1 or > MaxCallbackDataBytes)
            throw new ArgumentException($"The data of button \"{text}\" is {bytes} bytes; Telegram allows 1-{MaxCallbackDataBytes}: \"{data}\".", nameof(data));

        return new BotButton(ButtonKind.Callback, text, data);
    }

    /// <summary>
    /// A button that opens a link.
    /// </summary>
    public static BotButton Url(string text, string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (!Uri.TryCreate(url, UriKind.Absolute, out _))
            throw new ArgumentException($"The link of button \"{text}\" is not an absolute URL: \"{url}\".", nameof(url));
        return new BotButton(ButtonKind.Url, text, url);
    }

    /// <summary>
    /// A button that copies <paramref name="textToCopy"/> to the user's clipboard.
    /// </summary>
    public static BotButton Copy(string text, string textToCopy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(textToCopy);
        return new BotButton(ButtonKind.Copy, text, textToCopy);
    }
}
