namespace TelegramBotForge;

public readonly struct Budgeted<T>
{
    internal Budgeted(T? value, bool timedOut)
    {
        Value = value;
        TimedOut = timedOut;
    }

    /// <summary>Gets the result of the work, or default when its budget ran out.</summary>
    public T? Value { get; }

    /// <summary>Gets whether the work ran out of its own budget. Cancellation from above is still thrown.</summary>
    public bool TimedOut { get; }
}

public static class BudgetExtensions
{
    /// <summary>
    /// Runs work with its own time limit. When the limit runs out, returns <c>TimedOut</c> instead of throwing;
    /// when the update itself is cancelled, throws as usual.
    /// </summary>
    /// <example><code>var plans = await ct.WithBudget(TimeSpan.FromSeconds(2), token => service.GetPlansAsync(token));</code></example>
    public static async Task<Budgeted<T>> WithBudget<T>(this CancellationToken ct, TimeSpan budget, Func<CancellationToken, Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (budget <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(budget), budget, "The budget must be positive.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(budget);
        try
        {
            return new Budgeted<T>(await work(limit.Token), false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return new Budgeted<T>(default, true);
        }
    }

    /// <summary>Runs work with its own time limit; returns false when the limit ran out instead of throwing.</summary>
    public static async Task<bool> WithBudget(this CancellationToken ct, TimeSpan budget, Func<CancellationToken, Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var result = await ct.WithBudget(budget, async token =>
        {
            await work(token);
            return true;
        });
        return !result.TimedOut;
    }
}
