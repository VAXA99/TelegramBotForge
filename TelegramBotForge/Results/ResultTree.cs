namespace TelegramBotForge.Results;

internal interface IResultWrapper : IBotResult
{
    IBotResult? Inner { get; }
    IBotResult WithInner(IBotResult? inner);
    Task ExecuteAsync(ResultExecution execution, CancellationToken ct) => execution.RunAsync(Inner, ct);
}

internal readonly record struct ResultExecution(BotContext Context,
    Func<BotContext, IBotResult, CancellationToken, Task> Execute,
    IReadOnlyList<Func<MessageDelivery, CancellationToken, Task>>? DeliveredCallbacks)
{
    internal Task RunAsync(IBotResult? result, CancellationToken ct) => result is null ? Task.CompletedTask
        : ResultLifecycleExtensions.ExecuteAsync(Context, result, Execute, ct, DeliveredCallbacks);

    internal ResultExecution WithDelivered(Func<MessageDelivery, CancellationToken, Task> callback) =>
        this with { DeliveredCallbacks = [callback, .. (DeliveredCallbacks ?? [])] };
}

internal static class ResultTree
{
    internal static IEnumerable<IBotResult> Leaves(IBotResult? result, Func<IBotResult, bool>? descend = null)
    {
        if (result is null) yield break;
        if (descend?.Invoke(result) == false) { yield return result; yield break; }
        if (result is IResultWrapper wrapper)
        {
            foreach (var leaf in Leaves(wrapper.Inner, descend)) yield return leaf;
        }
        else if (result is MultiResult sequence)
        {
            foreach (var child in sequence.Results)
                foreach (var leaf in Leaves(child, descend)) yield return leaf;
        }
        else yield return result;
    }

    internal static IBotResult MapLeaves(IBotResult result, Func<IBotResult, IBotResult> map,
        Func<IBotResult, bool>? descend = null)
    {
        if (descend?.Invoke(result) == false) return map(result);
        return result switch
        {
            IResultWrapper wrapper => wrapper.WithInner(wrapper.Inner is { } inner ? MapLeaves(inner, map, descend) : null),
            MultiResult sequence => new MultiResult(sequence.Results.Select(child => MapLeaves(child, map, descend)).ToArray()),
            _ => map(result)
        };
    }
}
