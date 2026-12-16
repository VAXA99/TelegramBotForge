using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TelegramBotForge.Results;

namespace TelegramBotForge.Flows;

internal sealed record FlowPromptCleanupResult(IBotResult? Inner, MessageDelivery? Prompt) : IResultWrapper
{
    public IBotResult WithInner(IBotResult? inner) => this with { Inner = inner };

    public async Task ExecuteAsync(ResultExecution execution, CancellationToken ct)
    {
        await execution.RunAsync(Inner, ct);
        if (Prompt is null) return;
        foreach (var messageId in Prompt.AssociatedMessageIds.Prepend(Prompt.PrimaryMessageId).Distinct())
        {
            try { await MessageDeletionScheduler.DeleteAsync(execution.Context.Bot, Prompt.ChatId, messageId, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                execution.Context.Services.GetService<ILogger<FlowPromptCleanupResult>>()?.LogWarning(exception,
                    "Could not delete flow prompt {MessageId} in chat {ChatId}", messageId, Prompt.ChatId);
            }
        }
    }
}

internal sealed record FlowCompletionValue(object? Value) : IBotResult;
