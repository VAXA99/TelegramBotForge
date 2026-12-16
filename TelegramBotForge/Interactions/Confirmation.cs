using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using TelegramBotForge.Configurations;
using TelegramBotForge.Controllers;
using TelegramBotForge.DeepLinks;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

namespace TelegramBotForge.Interactions;

internal sealed record PendingConfirmation(string Token, string Data, long UserId, long ChatId, string Message, DateTimeOffset Expires);

internal static class Confirmation
{
    internal const string Prefix = "tbf:c:";
    internal const string StateKey = "TelegramBotForge.Confirmation";

    internal static IBotResult? Ask(BotContext context, string question)
    {
        if (context.State is not { } state || context.UserId is not { } user || context.ChatId is not { } chat ||
            context.CallbackQuery is not { Data: { } data, Message: { } card })
            throw new InvalidOperationException("[Confirm] and Confirm on a button need a button press on a message, a known user and chat, and conversation state (UseState).");
        var token = ShortId.Encode(Guid.NewGuid());
        var time = context.Services.GetService<TimeProvider>() ?? TimeProvider.System;
        var timeout = context.Services.GetRequiredService<IOptions<TelegramBotConfiguration>>().Value.ConfirmTimeout;
        state.Set(StateKey, new PendingConfirmation(token, data, user, chat,
            JsonSerializer.Serialize(card, JsonBotAPI.Options), time.GetUtcNow() + timeout));
        var view = context.Services.GetRequiredService<ConfirmView>();
        view.Prepare(question, token);
        return ViewResults.From(view);
    }

    internal static async Task<(bool Replay, IBotResult? Result)> HandleAsync(BotContext context, CancellationToken ct)
    {
        var parts = context.CallbackQuery!.Data!.Split(':');
        var pending = context.State?.Get<PendingConfirmation>(StateKey);
        var time = context.Services.GetService<TimeProvider>() ?? TimeProvider.System;
        if (parts.Length != 4 || parts[3] is not ("y" or "n") || pending is null || pending.Token != parts[2] ||
            pending.UserId != context.UserId || pending.ChatId != context.ChatId || pending.Expires < time.GetUtcNow())
            return (false, Stale(context));

        context.State!.Remove(StateKey);
        if (parts[3] == "n")
            return (false, new DeleteMessage());

        if (context.CallbackQuery.Message is { } question)
        {
            try { await context.Bot.DeleteMessage(question.Chat.Id, question.Id, ct); }
            catch (ApiRequestException) { }
        }
        context.CallbackQuery.Data = pending.Data;
        context.CallbackQuery.Message = JsonSerializer.Deserialize<Telegram.Bot.Types.Message>(pending.Message, JsonBotAPI.Options);
        context.Confirmed = true;
        return (true, null);
    }

    private static IBotResult? Stale(BotContext context)
    {
        var text = context.Services.GetRequiredService<FlowExpiredView>().PlainText();
        return context.CallbackAnswered || string.IsNullOrWhiteSpace(text) ? null : new AnswerCallback(text, ShowAlert: true);
    }
}
