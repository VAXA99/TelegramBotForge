using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot;
using TelegramBotForge.Hosting;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Results;

/// <summary>Delivers structured messages outside update processing, with one DI scope per operation.</summary>
/// <remarks>MessageDeliveryException carries a confirmed receipt when post-delivery processing fails. Do not resend it.</remarks>
public interface IBotMessageSender
{
    Task<MessageDelivery> SendAsync(long chatId, Message message, CancellationToken ct = default);
    Task<MessageDelivery> EditAsync(long chatId, int messageId, Message message, CancellationToken ct = default);
    Task<MessageDelivery> EditAsync(MessageDelivery previous, Message message, CancellationToken ct = default);
    /// <summary>Builds the message inside the delivery scope, with initialized Context, ViewData and operation lifetime. Does not run incoming middleware.</summary>
    Task<MessageDelivery> SendAsync(long chatId, Func<BotContext, CancellationToken, Task<Message>> screen, CancellationToken ct = default);
    Task<MessageDelivery> EditAsync(long chatId, int messageId, Func<BotContext, CancellationToken, Task<Message>> screen, CancellationToken ct = default);
    Task<MessageDelivery> EditAsync(MessageDelivery previous, Func<BotContext, CancellationToken, Task<Message>> screen, CancellationToken ct = default);
}

internal sealed class TelegramBotMessageSender(ITelegramBotClient bot, IServiceScopeFactory scopes) : IBotMessageSender
{
    public Task<MessageDelivery> SendAsync(long chatId, Message message, CancellationToken ct = default) =>
        ExecuteAsync(chatId, (_, _) => Task.FromResult(new DeliverMessage(message ?? throw new ArgumentNullException(nameof(message)))), ct);

    public Task<MessageDelivery> EditAsync(long chatId, int messageId, Message message, CancellationToken ct = default) =>
        ExecuteAsync(chatId, (_, _) => Task.FromResult(new DeliverMessage(message ?? throw new ArgumentNullException(nameof(message)), Edit: true, MessageId: messageId)), ct);

    public Task<MessageDelivery> EditAsync(MessageDelivery previous, Message message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(previous);
        return ExecuteAsync(previous.ChatId, (_, _) => Task.FromResult(new DeliverMessage(message ?? throw new ArgumentNullException(nameof(message)), Edit: true, Previous: previous)), ct);
    }

    public Task<MessageDelivery> SendAsync(long chatId, Func<BotContext, CancellationToken, Task<Message>> screen, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return ExecuteAsync(chatId, async (context, token) => new DeliverMessage(await screen(context, token)), ct);
    }

    public Task<MessageDelivery> EditAsync(long chatId, int messageId, Func<BotContext, CancellationToken, Task<Message>> screen, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return ExecuteAsync(chatId, async (context, token) => new DeliverMessage(await screen(context, token), Edit: true, MessageId: messageId), ct);
    }

    public Task<MessageDelivery> EditAsync(MessageDelivery previous, Func<BotContext, CancellationToken, Task<Message>> screen, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(screen);
        return ExecuteAsync(previous.ChatId, async (context, token) => new DeliverMessage(await screen(context, token), Edit: true, Previous: previous), ct);
    }

    private async Task<MessageDelivery> ExecuteAsync(long chatId, Func<BotContext, CancellationToken, Task<DeliverMessage>> screen, CancellationToken ct)
    {
        await using var operation = await BotOperation.OpenAsync(scopes, BotOperationMode.BackgroundDelivery, ct, bot: bot, chatId: chatId);
        return await operation.RunAsync(async context =>
        {
            var result = await screen(context, ct);
            ArgumentNullException.ThrowIfNull(result.Content);
            var executor = context.Services.GetRequiredService<IBotResultExecutor>();
            await ResultLifecycleExtensions.ExecuteAsync(context, result, executor.ExecuteAsync, ct);
            return context.Deliveries.Single();
        });
    }
}
