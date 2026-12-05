using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramBotForge.DeepLinks;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

namespace TelegramBotForge.Interactions;

/// <summary>Requires the current opening, owner, chat and message of a typed interaction group. Does not authorize business operations.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = true)]
public sealed class RequireInteractionAttribute(object group) : Attribute
{
    public object Group { get; } = InteractionGroup.Validate(group);
}

public sealed class InteractionOptions
{
    public string? Message { get; set; } = "This interaction is no longer available. Open the card again.";
    public bool ShowAlert { get; set; }
}

/// <summary>Creates the refusal result inside the current scope, without changing interaction or input state.</summary>
public interface IInteractionRejectionHandler
{
    Task<IBotResult?> CreateResultAsync(BotContext context, InteractionOptions options, CancellationToken ct);
}

internal sealed class InteractionRejectionHandler : IInteractionRejectionHandler
{
    public Task<IBotResult?> CreateResultAsync(BotContext context, InteractionOptions options, CancellationToken ct) =>
        Task.FromResult<IBotResult?>(context.CallbackQuery is not null ? new AnswerCallback(options.Message, options.ShowAlert) : null);
}

public static class InteractionExtensions
{
    /// <summary>Opens a new interaction on one structured Reply or Edit result. Activation follows confirmed delivery.</summary>
    public static IBotResult AsInteraction<TGroup>(this IBotResult result, TGroup group) where TGroup : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(result);
        var key = InteractionGroup.Key(group);
        _ = InteractionRuntime.Map(result, delivery => delivery);
        return new InteractionResult(result, key);
    }

    public static TelegramBotBuilder Interactions(this TelegramBotBuilder builder, Action<InteractionOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        builder.Services.Configure(configure);
        return builder;
    }
}

internal static class InteractionGroup
{
    internal static object Validate(object group)
    {
        return EnumIdentity.RequireDefined(group, nameof(group));
    }
    internal static string Key(object group)
    {
        return "TelegramBotForge.Interaction:" + EnumIdentity.Key(group, nameof(group));
    }
}

internal sealed record InteractionResult(IBotResult Inner, string GroupKey) : IResultWrapper
{
    public IBotResult WithInner(IBotResult? inner) => this with { Inner = inner ?? throw new ArgumentNullException(nameof(inner)) };
    public Task ExecuteAsync(ResultExecution execution, CancellationToken ct) =>
        execution.RunAsync(InteractionRuntime.Bind(execution.Context, this), ct);
}
internal sealed record InteractionBinding(string Token, long UserId, long ChatId, int MessageId);

internal static class InteractionRuntime
{
    internal const string Prefix = "tbf:i:";

    internal static bool Extract(BotContext context)
    {
        var data = context.CallbackQuery?.Data;
        if (data?.StartsWith(Prefix, StringComparison.Ordinal) != true) return true;
        if (data.Length <= Prefix.Length + 23 || data[Prefix.Length + 22] != ':') return false;
        var token = data.Substring(Prefix.Length, 22);
        var route = data[(Prefix.Length + 23)..];
        if (!ShortId.TryDecode(token, out _) || route.StartsWith(Prefix, StringComparison.Ordinal) ||
            route.StartsWith(Flows.FlowNavigationRoute.Prefix, StringComparison.Ordinal) || Encoding.UTF8.GetByteCount(data) > 64) return false;
        context.InteractionToken = token;
        context.CallbackRoute = route;
        return true;
    }

    internal static bool Allows(BotContext context, object group)
    {
        if (context.InteractionToken is not { } token || context.CallbackQuery?.Message is not { } message ||
            context.UserId is not { } user || context.ChatId is not { } chat || context.State is not { } state) return false;
        var current = state.Get<InteractionBinding>(InteractionGroup.Key(group));
        return current is not null && current.Token == token && current.UserId == user && current.ChatId == chat && current.MessageId == message.Id;
    }

    internal static Task<IBotResult?> RejectAsync(BotContext context) =>
        context.Services.GetRequiredService<IInteractionRejectionHandler>().CreateResultAsync(context,
            context.Services.GetRequiredService<IOptions<InteractionOptions>>().Value, context.CancellationToken);

    internal static IBotResult Bind(BotContext context, InteractionResult result)
    {
        if (context.UserId is not { } owner || context.ChatId is not { } chat || context.State is not { } state)
            throw new InvalidOperationException("Interaction requires a current user, chat and loaded conversation state; background/inline delivery is not supported.");
        var token = ShortId.Encode(Guid.NewGuid());
        return Map(result.Inner, delivery =>
        {
            var original = delivery.Content;
            if (original.HasFlowButtons || MessageEvaluation.Evaluate(original).Message.Keyboard is not (null or InlineKeyboardMarkup))
                throw new InvalidOperationException("Interaction supports structured inline callback cards; Flow buttons and reply keyboards cannot be combined with it.");
            var callbacks = 0;
            var bound = original.MapButtons(button =>
            {
                if (button.Kind != ButtonKind.Callback) return button;
                if (button.Value.StartsWith(Prefix, StringComparison.Ordinal) || button.Value.StartsWith(Flows.FlowNavigationRoute.Prefix, StringComparison.Ordinal))
                    throw new InvalidOperationException("Interaction callbacks cannot contain an existing Interaction or Flow binding.");
                var data = Prefix + token + ":" + button.Value;
                var bytes = Encoding.UTF8.GetByteCount(data);
                if (bytes > 64) throw new ArgumentException($"Interaction callback '{button.Text}' requires {bytes} UTF-8 bytes after binding; Telegram allows 64.");
                callbacks++;
                return button.BindCallback(data);
            });
            if (callbacks == 0) throw new InvalidOperationException("An interaction card must contain at least one callback button.");
            return delivery with
            {
                Content = bound,
                DeliveryConfirmed = receipt =>
                {
                    if (receipt.ChatId != chat) throw new InvalidOperationException("Interaction was delivered to another chat.");
                    state.Set(result.GroupKey, new InteractionBinding(token, owner, chat, receipt.PrimaryMessageId));
                    delivery.DeliveryConfirmed?.Invoke(receipt);
                }
            };
        });
    }

    internal static IBotResult Map(IBotResult result, Func<DeliverMessage, IBotResult> map)
    {
        var deliveries = 0;
        var mapped = ResultTree.MapLeaves(result, leaf =>
        {
            if (leaf is not DeliverMessage delivery) throw InvalidComposition();
            deliveries++;
            return map(delivery);
        }, node => node is not (InteractionResult or MultiResult));
        return deliveries == 1 ? mapped : throw InvalidComposition();
    }

    private static InvalidOperationException InvalidComposition() => new(
        "AsInteraction requires one structured Reply(Message) or Edit(Message), optionally wrapped in lifecycle handlers or DeleteInput. Sequences, nested interactions and other result types are not supported.");
}
