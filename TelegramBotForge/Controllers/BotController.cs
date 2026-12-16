using Telegram.Bot.Types.ReplyMarkups;
using TelegramBotForge.Media;
using TelegramBotForge.Results;
using TelegramBotForge.State;
using TelegramBotForge.Views;
using Microsoft.Extensions.DependencyInjection;

namespace TelegramBotForge.Controllers;

/// <summary>
/// The base class of controllers. A controller groups related actions: public methods with a route attribute
/// such as <see cref="CommandAttribute"/> or <see cref="CallbackAttribute"/>.
/// A new controller is created for every update, so services can come through the constructor.
/// </summary>
/// <example>
/// <code>
/// public class ShopController(IProductService products, ProductCardView card) : BotController
/// {
///     [Callback("product:{id:int}")]
///     public async Task&lt;IBotResult&gt; Open(int id)
///     {
///         var product = await products.GetAsync(id);
///         if (product is null) return Answer("Product not found.");
///         ViewData.Set("product", product);
///         return Edit(card.Product());
///     }
/// }
/// </code>
/// </example>
public abstract class BotController
{
    /// <summary>
    /// Gets the context of the update being processed.
    /// </summary>
    public BotContext Context
    {
        get => _context ?? throw new InvalidOperationException("This controller has not been initialized for a bot update.");
        internal set => _context = value;
    }
    private BotContext? _context;

    /// <summary>Gets the prepared screen data shared with middleware and all Views of this update.</summary>
    protected ViewData ViewData => Context.Services.GetRequiredService<ViewData>();

    /// <summary>
    /// Asks the user for one text: sends <paramref name="prompt"/> with a Cancel button and routes the next text
    /// to the <c>[Answer]</c> method named <paramref name="answer"/>. A valid answer removes the prompt and the user's message.
    /// </summary>
    /// <param name="prompt">The question.</param>
    /// <param name="answer">The method that receives the text, such as <c>nameof(SetName)</c>.</param>
    /// <param name="values">Values for the answer, such as <c>new { id }</c>; their names are listed in <c>[Answer("id")]</c>.</param>
    /// <param name="cancel">Whether the prompt gets a Cancel button.</param>
    protected IBotResult Ask(Message prompt, string answer, object? values = null, bool cancel = true) =>
        Controllers.AskRuntime.Start(Context, GetType(), prompt, answer, values, cancel);

    /// <summary>Gets the translations and formatters (dates, sizes, plurals) in the update's language.</summary>
    protected Localization.BotStrings Strings => Localization.BotStrings.For(Context);

    /// <summary>
    /// Gets the conversation state of the user in this chat.
    /// </summary>
    /// <exception cref="InvalidOperationException">The update has no chat or user, so it has no state.</exception>
    protected ChatState State => Context.State
        ?? throw new InvalidOperationException("This update has no chat and user, so it has no conversation state.");

    /// <summary>
    /// Sends a new message.
    /// </summary>
    protected static IBotResult Reply(string text, ReplyMarkup? keyboard = null) => new SendText(text, keyboard);

    /// <summary>
    /// Sends a rendered view as a new message, with its media if it has one.
    /// </summary>
    protected static IBotResult Reply(BotMessage message) =>
        message.Media is null ? SendText.From(message) : SendMedia.From(message);

    /// <summary>Sends an annotated message description.</summary>
    protected static IBotResult Reply(Message message) => new DeliverMessage(message);

    /// <summary>
    /// Sends a photo, video, document or other media, for example <c>ReplyMedia(MediaFile.From(media), "Got it")</c>.
    /// </summary>
    protected static IBotResult ReplyMedia(MediaFile media, string? caption = null, ReplyMarkup? keyboard = null) =>
        new SendMedia(media, caption, keyboard);

    /// <summary>
    /// Edits the message whose button was pressed, or sends a new message when there is none.
    /// </summary>
    protected static IBotResult Edit(string text, InlineKeyboardMarkup? keyboard = null) => new EditText(text, keyboard);

    /// <summary>
    /// Shows a rendered view in the message whose button was pressed, or sends it as a new message when there is none
    /// or when Telegram cannot edit it that way (for example a text message into a photo).
    /// </summary>
    protected static IBotResult Edit(BotMessage message) =>
        message.Media is null ? EditText.From(message) : EditMedia.From(message);

    /// <summary>Edits the interactive message. Supply the previous receipt to manage associated media.</summary>
    protected static IBotResult Edit(Message message, MessageDelivery? previous = null) => new DeliverMessage(message, Edit: true, Previous: previous);

    /// <summary>
    /// Answers the pressed button, optionally with a notification or an alert.
    /// </summary>
    protected static IBotResult Answer(string? text = null, bool alert = false) => new AnswerCallback(text, alert);

    /// <summary>
    /// Answers an inline query with these results, for example <c>AnswerInline(items.Select(i => InlineResults.Article(...)))</c>.
    /// </summary>
    /// <param name="results">Up to 50 results.</param>
    /// <param name="cacheSeconds">How long Telegram may reuse the answer for the same query.</param>
    /// <param name="isPersonal">The results depend on the user.</param>
    /// <param name="nextOffset">The offset of the next page, or <c>null</c> when there is none.</param>
    protected static IBotResult AnswerInline(
        IEnumerable<Telegram.Bot.Types.InlineQueryResults.InlineQueryResult> results,
        int cacheSeconds = 300,
        bool isPersonal = false,
        string? nextOffset = null)
    {
        ArgumentNullException.ThrowIfNull(results);
        return new AnswerInline(results.ToList(), cacheSeconds, isPersonal, nextOffset);
    }

    /// <summary>
    /// Deletes the message whose button was pressed, or the user's message.
    /// </summary>
    protected static IBotResult Delete() => new DeleteMessage();

    /// <summary>
    /// Sends an invoice for a Stars product, for example <c>Invoice("premium_month")</c>.
    /// </summary>
    protected static IBotResult Invoice(string productCode) => new StarsInvoice(productCode);

    /// <summary>
    /// Lets the payment go ahead. For <c>[PreCheckout]</c> actions.
    /// </summary>
    protected static IBotResult AcceptCheckout() => AnswerPreCheckout.Accept;

    /// <summary>
    /// Declines the order with a reason the user sees. For <c>[PreCheckout]</c> actions.
    /// </summary>
    protected static IBotResult DeclineCheckout(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new AnswerPreCheckout(false, reason);
    }

    /// <summary>
    /// Gives the Stars of a payment back, by default to the user of the update.
    /// </summary>
    protected static IBotResult Refund(string chargeId, long? userId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chargeId);
        return new RefundStars(chargeId, userId);
    }

    /// <summary>
    /// Moves the user to <paramref name="state"/> and sends a message, typically the next question of a form.
    /// </summary>
    protected IBotResult EnterState(Enum state, string text, ReplyMarkup? keyboard = null) =>
        EnterState(state, Reply(text, keyboard));

    /// <summary>
    /// Moves the user to <paramref name="state"/> and sends a rendered view.
    /// </summary>
    protected IBotResult EnterState(Enum state, BotMessage message) => EnterState(state, Reply(message));

    /// <summary>
    /// Moves the user to <paramref name="state"/> and returns <paramref name="result"/>. The collected data is kept.
    /// </summary>
    protected IBotResult EnterState(Enum state, IBotResult result)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(result);
        State.Current = StateNames.Of(state);
        return result;
    }

    /// <summary>
    /// Ends the conversation (clears the state and its data) and sends a message.
    /// </summary>
    protected IBotResult ExitState(string text, ReplyMarkup? keyboard = null) => ExitState(Reply(text, keyboard));

    /// <summary>
    /// Ends the conversation (clears the state and its data) and returns <paramref name="result"/>.
    /// </summary>
    protected IBotResult ExitState(IBotResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        ExitState();
        return result;
    }

    /// <summary>
    /// Ends the conversation: clears the state and its data.
    /// </summary>
    protected void ExitState() => Context.State?.Clear();
}
