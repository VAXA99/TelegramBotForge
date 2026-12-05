namespace TelegramBotForge.Results;

/// <summary>When processed incoming messages are deleted relative to the complete wrapped result.</summary>
public enum InputDeletionTiming
{
    /// <summary>Deletes input only after the entire wrapped result succeeds, including its callbacks and finalizers.</summary>
    AfterResponse,
    /// <summary>Deletes input before attempting the wrapped result. A deletion failure prevents the response.</summary>
    BeforeResponse
}

internal sealed record InputDeletedResult(IBotResult? Inner, InputDeletionTiming When, IReadOnlyList<int>? MessageIds) : IResultWrapper
{
    public IBotResult WithInner(IBotResult? inner) => this with { Inner = inner };
    public Task ExecuteAsync(ResultExecution execution, CancellationToken ct) =>
        ExecuteAsync(execution.Context, () => execution.RunAsync(Inner, ct), ct);

    internal async Task ExecuteAsync(BotContext context, Func<Task> respond, CancellationToken ct)
    {
        var (chatId, selected) = SelectInput(context);
        var firstDelivery = context.DeliveredMessages.Count;
        if (When == InputDeletionTiming.BeforeResponse)
            await DeleteAsync();

        await respond();

        if (When == InputDeletionTiming.AfterResponse)
        {
            try { await DeleteAsync(); }
            catch (Exception exception) when (context.DeliveredMessages.Count > firstDelivery)
            {
                throw new MessageDeliveryException(context.DeliveredMessages[^1], [exception]);
            }
        }

        async Task DeleteAsync()
        {
            foreach (var messageId in selected)
            {
                ct.ThrowIfCancellationRequested();
                await MessageDeletionScheduler.DeleteAsync(context.Bot, chatId, messageId, ct);
            }
        }
    }

    private (long ChatId, int[] MessageIds) SelectInput(BotContext context)
    {
        var source = context.Message;
        var incoming = source is null || source.From?.IsBot == true ? []
            : (context.AlbumMessages ?? [source])
                .Where(message => message.Chat.Id == source.Chat.Id && message.From?.IsBot != true && message.Id > 0)
                .Select(message => message.Id).Distinct().ToArray();
        var selected = MessageIds?.Distinct().ToArray() ?? incoming;
        if (selected.Any(messageId => !incoming.Contains(messageId)))
            throw new ArgumentException("Every selected message ID must belong to the incoming message or album of this operation.", "messageIds");
        return (source?.Chat.Id ?? 0, selected);
    }
}
