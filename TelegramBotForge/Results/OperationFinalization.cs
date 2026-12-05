using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TelegramBotForge.Hosting;

namespace TelegramBotForge.Results;

internal static class OperationFinalization
{
    internal static async Task RunAsync(BotContext context, string stage, Func<CancellationToken, Task> complete)
    {
        var previous = context.FinalizationSource;
        using var owned = previous is null
            ? new CancellationTokenSource(context.FinalizationTimeout ?? TimeSpan.FromSeconds(30),
                context.Services.GetService<TimeProvider>() ?? TimeProvider.System) : null;
        var source = previous ?? owned!;
        context.FinalizationSource = source;
        try
        {
            await CompleteAsync(source, context.Services.GetService<ILogger<BotOperation>>(), stage,
                context.Deliveries.Count, complete);
        }
        finally { context.FinalizationSource = previous; }
    }

    internal static Task RunCleanupAsync(BotContext context, ILogger logger, string stage, Func<CancellationToken, Task> cleanup) =>
        RunCleanupAsync(context.FinalizationTimeout ?? TimeSpan.FromSeconds(30),
            context.Services.GetService<TimeProvider>() ?? TimeProvider.System, logger, stage, cleanup);

    internal static async Task RunCleanupAsync(TimeSpan timeout, TimeProvider clock, ILogger logger, string stage,
        Func<CancellationToken, Task> cleanup)
    {
        var source = new CancellationTokenSource(timeout, clock);
        Task? pending = null;
        var observeCompletion = false;
        try
        {
            var expired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var deadline = clock.CreateTimer(static state => ((TaskCompletionSource)state!).TrySetResult(),
                expired, timeout, Timeout.InfiniteTimeSpan);
            var token = source.Token;
            pending = Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                return cleanup(token);
            }, CancellationToken.None);
            if (await Task.WhenAny(pending, expired.Task) != pending) throw new TimeoutException();
            await pending;
        }
        catch (Exception exception) when (pending is not null &&
            (exception is TimeoutException || exception is OperationCanceledException && source.IsCancellationRequested))
        {
            observeCompletion = true;
            _ = ObserveCleanupAsync(pending, source, logger, stage);
            throw;
        }
        finally { if (!observeCompletion) source.Dispose(); }
    }

    private static async Task ObserveCleanupAsync(Task pending, CancellationTokenSource source, ILogger logger, string stage)
    {
        try { await pending; }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogError(exception, "Cleanup failed after its caller stopped waiting at {Stage}", stage);
        }
        finally { source.Dispose(); }
    }

    private static async Task CompleteAsync(CancellationTokenSource source, ILogger? logger, string stage,
        int deliveries, Func<CancellationToken, Task> complete)
    {
        try
        {
            await complete(source.Token);
            if (source.IsCancellationRequested)
                logger?.LogWarning("Bot operation finalization exceeded its cooperative budget at {Stage}; confirmedDeliveries={Deliveries}",
                    stage, deliveries);
        }
        catch (Exception exception)
        {
            logger?.LogWarning(exception, "Bot operation finalization failed at {Stage}; budgetExpired={BudgetExpired}, confirmedDeliveries={Deliveries}",
                stage, source.IsCancellationRequested, deliveries);
            throw;
        }
    }
}
