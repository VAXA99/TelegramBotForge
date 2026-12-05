using Microsoft.Extensions.DependencyInjection;

namespace TelegramBotForge.Results;

public static class ResultLifecycleExtensions
{
    /// <summary>
    /// Deletes processed incoming messages before or after a result. Without explicit IDs, deletes the incoming
    /// message or every message of its album. Callback messages and other bot output are never selected as input.
    /// </summary>
    /// <param name="result">The response, or null to perform only input deletion.</param>
    /// <param name="messageIds">
    /// An optional snapshot of processed input IDs. Null selects all input; an empty set deletes nothing.
    /// For a partially processed album, explicitly pass only its processed source IDs. Duplicates are removed.
    /// Membership in the current input is checked at execution before the response or any deletion.
    /// </param>
    /// <param name="when">AfterResponse by default: input is kept if the wrapped result fails or is cancelled.</param>
    /// <returns>A deferred result; creating it makes no Telegram requests.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The deletion timing is unknown.</exception>
    /// <exception cref="ArgumentException">At execution, a selected ID does not belong to the operation's input.</exception>
    public static IBotResult DeleteInput(this IBotResult? result, IEnumerable<int>? messageIds = null,
        InputDeletionTiming when = InputDeletionTiming.AfterResponse)
    {
        if (!Enum.IsDefined(when))
            throw new ArgumentOutOfRangeException(nameof(when), when, "Unknown input deletion timing.");
        return new InputDeletedResult(result, when, messageIds?.Distinct().ToArray());
    }

    /// <summary>Observes each confirmed receipt in result order, before enclosing result finalizers. No callback runs for undelivered output.</summary>
    public static IBotResult OnDelivered(this IBotResult result, Func<MessageDelivery, CancellationToken, Task> callback)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(callback);
        return new DeliveredResult(result, callback);
    }

    /// <summary>Runs once after execution, including failure and cancellation, with a separate bounded finalization token.</summary>
    public static IBotResult Finally(this IBotResult result, Func<CancellationToken, Task> callback)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(callback);
        return new FinishedResult(result, callback);
    }

    public static IBotResult Finally(this IBotResult result, Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return result.Finally(_ => { callback(); return Task.CompletedTask; });
    }

    public static IBotResult Finally(this IBotResult result, Func<Task> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return result.Finally(_ => callback());
    }

    /// <summary>Schedules deletion of all deliveries, even when a later callback fails. In-memory until host shutdown.</summary>
    public static IBotResult DeleteAfter(this IBotResult result, TimeSpan delay)
    {
        ArgumentNullException.ThrowIfNull(result);
        ValidateDelay(delay);
        return new ExpiringResult(result, delay);
    }

    internal static void ValidateDelay(TimeSpan delay)
    {
        if (delay < TimeSpan.Zero || delay.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(delay), "Deletion delay must be between zero and 4294967294 milliseconds.");
    }

    internal static async Task FinishAsync(Func<Task> execute, Func<CancellationToken, Task> callback, BotContext? context = null)
    {
        var firstDelivery = context?.DeliveredMessages.Count ?? 0;
        Exception? failure = null;
        try { await execute(); }
        catch (Exception exception) { failure = exception; throw; }
        finally
        {
            try
            {
                if (context is null) await callback(CancellationToken.None);
                else await OperationFinalization.RunAsync(context, "result completion", callback);
            }
            catch (Exception exception)
            {
                if (failure is MessageDeliveryException delivered)
                    throw new MessageDeliveryException(delivered.Delivery, [failure, exception]);
                if (failure is not null)
                    throw new AggregateException("Result execution and finalization failed.", failure, exception);
                if (context is not null && context.DeliveredMessages.Count > firstDelivery)
                    throw new MessageDeliveryException(context.DeliveredMessages[^1], [exception]);
                throw;
            }
        }
    }

    internal static async Task WithDeliveryAsync(BotContext context, Func<Task> execute)
    {
        var firstDelivery = context.DeliveredMessages.Count;
        try { await execute(); }
        catch (MessageDeliveryException) { throw; }
        catch (Exception exception) when (context.DeliveredMessages.Count > firstDelivery)
        {
            throw new MessageDeliveryException(context.DeliveredMessages[^1], [exception]);
        }
    }

    internal static async Task ExecuteAsync(BotContext context, IBotResult result,
        Func<BotContext, IBotResult, CancellationToken, Task> execute, CancellationToken ct,
        IReadOnlyList<Func<MessageDelivery, CancellationToken, Task>>? deliveredCallbacks = null)
    {
        switch (result)
        {
            case IResultWrapper wrapper:
                await wrapper.ExecuteAsync(new ResultExecution(context, execute, deliveredCallbacks), ct);
                break;
            case MultiResult multi:
                foreach (var nested in multi.Results)
                    await ExecuteAsync(context, nested, execute, ct, deliveredCallbacks);
                break;
            default:
                if (deliveredCallbacks is null)
                    await execute(context, result, ct);
                else
                    await NotifyDeliveredAsync(context, () => execute(context, result, ct), deliveredCallbacks, ct);
                break;
        }
    }

    private static async Task NotifyDeliveredAsync(BotContext context, Func<Task> execute,
        IReadOnlyList<Func<MessageDelivery, CancellationToken, Task>> callbacks, CancellationToken ct)
    {
        var firstDelivery = context.DeliveredMessages.Count;
        Exception? failure = null;
        try { await execute(); }
        catch (Exception exception) { failure = exception; }

        await OperationFinalization.RunAsync(context, "delivery callbacks", async token =>
        {
            foreach (var receipt in context.DeliveredMessages.Skip(firstDelivery).ToArray())
            {
                var errors = new List<Exception>();
                foreach (var callback in callbacks)
                {
                    try { await callback(receipt, token); }
                    catch (Exception exception) { errors.Add(exception); }
                }
                if (errors.Count == 0) continue;
                if (failure is not null) errors.Insert(0, failure);
                failure = new MessageDeliveryException(receipt, errors);
            }
        });
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    internal static async Task ExpireAsync(BotContext context, TimeSpan delay, Func<Task> execute)
    {
        var scheduler = context.Services.GetRequiredService<MessageDeletionScheduler>();
        var previous = context.DeliveryCommitted;
        context.DeliveryCommitted = receipt => scheduler.Schedule(receipt, delay);
        try { await execute(); }
        finally { context.DeliveryCommitted = previous; }
    }
}

internal sealed record FinishedResult(IBotResult Inner, Func<CancellationToken, Task> Callback) : IResultWrapper
{
    public IBotResult WithInner(IBotResult? inner) => this with { Inner = inner ?? throw new ArgumentNullException(nameof(inner)) };
    public Task ExecuteAsync(ResultExecution execution, CancellationToken ct) =>
        ResultLifecycleExtensions.FinishAsync(() => execution.RunAsync(Inner, ct), Callback, execution.Context);
}
internal sealed record DeliveredResult(IBotResult Inner, Func<MessageDelivery, CancellationToken, Task> Callback) : IResultWrapper
{
    public IBotResult WithInner(IBotResult? inner) => this with { Inner = inner ?? throw new ArgumentNullException(nameof(inner)) };
    public Task ExecuteAsync(ResultExecution execution, CancellationToken ct) => execution.WithDelivered(Callback).RunAsync(Inner, ct);
}
internal sealed record ExpiringResult(IBotResult Inner, TimeSpan Delay) : IResultWrapper
{
    public IBotResult WithInner(IBotResult? inner) => this with { Inner = inner ?? throw new ArgumentNullException(nameof(inner)) };
    public Task ExecuteAsync(ResultExecution execution, CancellationToken ct) =>
        ResultLifecycleExtensions.ExpireAsync(execution.Context, Delay, () => execution.RunAsync(Inner, ct));
}
