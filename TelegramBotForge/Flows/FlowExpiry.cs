using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Types.Enums;
using TelegramBotForge.Results;
using TelegramBotForge.Routing;
using TelegramBotForge.Views;

namespace TelegramBotForge.Flows;

internal static class FlowExpiry
{
    private const int AlertLimit = 200;

    internal static IBotResult? FromException(BotContext context, FlowExpiredException exception)
    {
        var prompt = context.State is null ? null : context.Services.GetRequiredService<FlowRuntime>().Expire(exception.FlowId);
        return Answer(context, explicitly: true, prompt);
    }

    internal static IBotResult? FromStaleButton(BotContext context)
    {
        var parts = context.CallbackData?.Split(':');
        if (parts is not { Length: 5 } || parts[0] != "tbf" || parts[1] != "f") return null;
        var flow = context.Services.GetRequiredService<ActionRegistry>().Flows.Controllers.Values
            .FirstOrDefault(candidate => candidate.Key == parts[2]);
        // A leftover prompt is removed only when no run of its flow is active, for example after the state was lost.
        var prompt = flow?.Attribute.ManageMessages == true && !parts[4].StartsWith('e') &&
                     context.State?.Get<FlowSession>(flow.StateKey)?.Step is null &&
                     context.CallbackQuery?.Message is { Id: > 0 } message
            ? new MessageDelivery(message.Chat.Id, message.Id, [], message.RichMessage is not null)
            : null;
        return Answer(context, explicitly: false, prompt);
    }

    private static IBotResult? Answer(BotContext context, bool explicitly, MessageDelivery? prompt)
    {
        var text = context.Services.GetRequiredService<FlowExpiredView>().PlainText();
        if (text is { Length: > AlertLimit }) text = text[..(AlertLimit - 1)] + "…";
        IBotResult? result = context.CallbackQuery is not null && !context.CallbackAnswered
            ? new AnswerCallback(text, ShowAlert: true)
            : explicitly && !string.IsNullOrWhiteSpace(text) && context.ChatId is not null
                ? new SendText(text, ParseMode: ParseMode.None)
                : null;
        return prompt is null ? result : new FlowPromptCleanupResult(result, prompt);
    }
}
