using Telegram.Bot.Requests;
using Telegram.Bot.Requests.Abstractions;
using Telegram.Bot.Types.ReplyMarkups;

namespace TelegramBotForge.Testing;

/// <summary>
/// What the bot did for one update: the Telegram requests it made, in order.
/// </summary>
public sealed class UpdateResult
{
    internal UpdateResult(IReadOnlyList<IRequest> requests) => Requests = requests;

    /// <summary>
    /// Gets every request the bot made for the update.
    /// </summary>
    public IReadOnlyList<IRequest> Requests { get; }

    /// <summary>
    /// Gets the texts the bot sent or edited, in order.
    /// </summary>
    public IReadOnlyList<string> Texts => Requests
        .Select(request => request switch
        {
            SendMessageRequest send => send.Text,
            EditMessageTextRequest edit => edit.Text ?? edit.RichMessage?.Html,
            SendRichMessageRequest rich => rich.RichMessage?.Html,
            _ => null
        })
        .Where(text => text is not null)
        .ToList()!;

    /// <summary>
    /// Gets the only text the bot sent or edited. Throws when there was none or more than one, so a test fails clearly.
    /// </summary>
    public string Text => Texts.Count == 1
        ? Texts[0]
        : throw new InvalidOperationException($"Expected one text from the bot, but it sent {Texts.Count}: " +
                                              string.Join(" | ", Texts.Select(text => $"\"{text}\"")));

    /// <summary>
    /// Gets a value indicating whether the bot did nothing.
    /// </summary>
    public bool IsEmpty => Requests.Count == 0;

    /// <summary>
    /// Gets the requests of one type, for example <c>Of&lt;SendInvoiceRequest&gt;()</c>.
    /// </summary>
    public IReadOnlyList<TRequest> Of<TRequest>() where TRequest : IRequest => Requests.OfType<TRequest>().ToList();

    /// <summary>
    /// Gets the answer to the button press, or <c>null</c> when it was not answered.
    /// </summary>
    public AnswerCallbackQueryRequest? CallbackAnswer => Of<AnswerCallbackQueryRequest>().LastOrDefault();

    /// <summary>
    /// Gets the answer to the check before payment, or <c>null</c> when there was none.
    /// </summary>
    public AnswerPreCheckoutQueryRequest? CheckoutAnswer => Of<AnswerPreCheckoutQueryRequest>().LastOrDefault();

    /// <summary>
    /// Gets the answer to the inline query, or <c>null</c> when there was none.
    /// </summary>
    public AnswerInlineQueryRequest? InlineAnswer => Of<AnswerInlineQueryRequest>().LastOrDefault();

    /// <summary>
    /// Gets the text the bot showed in answer to the button press, as a toast or an alert, or <c>null</c> when the answer had no text.
    /// </summary>
    public CallbackAlert? Alert => CallbackAnswer is { Text: { Length: > 0 } text } answer
        ? new CallbackAlert(text, answer.ShowAlert)
        : null;

    /// <summary>
    /// Gets the last message the bot sent or edited for the update, with its buttons, or <c>null</c> when there was none.
    /// </summary>
    public TestScreen? LastScreen => Requests.Select(TestScreen.From).LastOrDefault(screen => screen is not null);

    /// <summary>
    /// Gets the last invoice the bot sent for the update, or <c>null</c> when there was none.
    /// </summary>
    public SendInvoiceRequest? Invoice => Of<SendInvoiceRequest>().LastOrDefault();

    /// <inheritdoc/>
    public override string ToString() => string.Join(", ", Requests.Select(request => request.MethodName));
}

public sealed record CallbackAlert(string Text, bool ShowAlert);

public sealed class TestScreen
{
    private TestScreen(string? text, IReadOnlyList<InlineKeyboardButton> buttons, bool edited)
    {
        Text = text;
        Buttons = buttons;
        Edited = edited;
    }

    /// <summary>
    /// Gets the text, the caption or the HTML of a rich message.
    /// </summary>
    public string? Text { get; }

    /// <summary>
    /// Gets the inline buttons, row by row flattened, or none.
    /// </summary>
    public IReadOnlyList<InlineKeyboardButton> Buttons { get; }

    /// <summary>
    /// Gets the labels of the inline buttons.
    /// </summary>
    public IReadOnlyList<string> Labels => Buttons.Select(button => button.Text).ToList();

    /// <summary>
    /// Gets the callback data of the inline buttons that have it.
    /// </summary>
    public IReadOnlyList<string> Callbacks => Buttons.Select(button => button.CallbackData).OfType<string>().ToList();

    /// <summary>
    /// Gets a value indicating whether the message was edited rather than sent.
    /// </summary>
    public bool Edited { get; }

    /// <inheritdoc/>
    public override string ToString() => $"{Text} [{string.Join(", ", Labels)}]";

    internal static TestScreen? From(IRequest request)
    {
        var edited = request.MethodName.StartsWith("edit", StringComparison.OrdinalIgnoreCase);
        var sent = request.MethodName.StartsWith("send", StringComparison.OrdinalIgnoreCase);
        if (!edited && !sent || request is SendInvoiceRequest or SendChatActionRequest) return null;
        var text = request switch
        {
            SendMessageRequest send => send.Text,
            EditMessageTextRequest edit => edit.Text ?? edit.RichMessage?.Html,
            SendRichMessageRequest rich => rich.RichMessage?.Html,
            EditMessageCaptionRequest caption => caption.Caption,
            _ => request.GetType().GetProperty("Caption")?.GetValue(request) as string
        };
        var markup = request.GetType().GetProperty("ReplyMarkup")?.GetValue(request) as InlineKeyboardMarkup;
        return new TestScreen(text, markup?.InlineKeyboard.SelectMany(row => row).ToList() ?? [], edited);
    }
}
