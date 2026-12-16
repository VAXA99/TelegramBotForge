using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Flows;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

namespace TelegramBotForge.Controllers;

/// <summary>A controller with explicit enum steps, automatic screens and receipt-tracked navigation.</summary>
public abstract class FlowController : BotController
{
    /// <summary>Opens saved full-flow progress, Start, or the explicit separate-edit target.</summary>
    [OnStarted]
    public virtual Task<IBotResult?> Started(BotContext context, CancellationToken ct) =>
        context.Services.GetRequiredService<FlowRuntime>().OpenAsync(GetType(), null, ct);

    /// <summary>Returns the application's response after completing the full flow.</summary>
    [OnCompleted]
    public abstract Task<IBotResult?> Completed(BotContext context, CancellationToken ct);

    /// <summary>Chooses an initial step in a Started override. An explicit Edit target takes precedence.</summary>
    protected Task<IBotResult?> ShowStep(BotContext context, object step, CancellationToken ct) =>
        context.Services.GetRequiredService<FlowRuntime>().OpenAsync(GetType(), step, ct);

    /// <summary>The current opening of this flow: its stable <see cref="FlowInfo.OpeningId"/>.</summary>
    /// <exception cref="FlowExpiredException">No opening of this flow is active.</exception>
    protected FlowInfo Flow => new(Context.Services.GetRequiredService<FlowRuntime>().OpeningId(GetType()));

    /// <summary>Updates the original card of a managed flow, or sends a new card if the flow was opened without one.</summary>
    protected IBotResult EditOrigin(Message message) =>
        Context.Services.GetRequiredService<FlowRuntime>().EditOrigin(GetType(), message);

    /// <summary>Library navigation action; use FlowButtons.Next in views.</summary>
    [FlowNavigation("n")]
    public Task<IBotResult?> NavigateNext(BotContext context, CancellationToken ct) =>
        context.Services.GetRequiredService<FlowRuntime>().NavigateAsync(GetType(), "n", ct);

    /// <summary>Library navigation action; use FlowButtons.Back in views.</summary>
    [FlowNavigation("b")]
    public Task<IBotResult?> NavigateBack(BotContext context, CancellationToken ct) =>
        context.Services.GetRequiredService<FlowRuntime>().NavigateAsync(GetType(), "b", ct);

    /// <summary>Library navigation action; use FlowButtons.Edit in views.</summary>
    [FlowNavigation("e")]
    public Task<IBotResult?> OpenEditor(BotContext context, CancellationToken ct) =>
        context.Services.GetRequiredService<FlowRuntime>().NavigateAsync(GetType(), "e", ct);

    /// <summary>Library cancellation action; use FlowButtons.Cancel in views.</summary>
    [FlowNavigation("c")]
    public Task<IBotResult?> CancelFlow(BotContext context, CancellationToken ct) =>
        context.Services.GetRequiredService<FlowRuntime>().NavigateAsync(GetType(), "c", ct);
}

public abstract class FlowController<TData> : FlowController where TData : class
{
    /// <summary>The data of the current opening. Changes are saved automatically at the end of the update.</summary>
    /// <exception cref="FlowExpiredException">The opening has ended, was replaced or its data was lost; the user gets the flow-expired message.</exception>
    protected TData Data => Context.Services.GetRequiredService<FlowRuntime>().GetData<TData>(GetType());

    /// <summary>Opens the flow at its Start step with new data, replacing the data of any earlier opening.</summary>
    protected Task<IBotResult?> Start(TData data, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Context.Services.GetRequiredService<FlowRuntime>().OpenAsync(GetType(), null, _ => data, ct);
    }

    /// <summary>Opens the flow at <paramref name="step"/> with new data, replacing the data of any earlier opening.</summary>
    protected Task<IBotResult?> Start(TData data, object step, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(step);
        return Context.Services.GetRequiredService<FlowRuntime>().OpenAsync(GetType(), step, _ => data, ct);
    }

    /// <summary>Opens the flow at its Start step with data created from the new opening id, for example an idempotency key.</summary>
    protected Task<IBotResult?> Start(Func<Guid, TData> create, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(create);
        return Context.Services.GetRequiredService<FlowRuntime>().OpenAsync(GetType(), null, create, ct);
    }
}

public abstract class FlowController<TData, TResult> : FlowController<TData> where TData : class
{
    /// <summary>Passes the value returned by the completing step to <see cref="Completed(TResult, BotContext, CancellationToken)"/>.</summary>
    /// <exception cref="InvalidOperationException">The flow completed without a step returning <typeparamref name="TResult"/>, for example by a Next button.</exception>
    [OnCompleted]
    public sealed override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) =>
        context.Services.GetRequiredService<FlowRuntime>().TakeCompletion(GetType(), out var value)
            ? Completed((TResult)value!, context, ct)
            : throw new InvalidOperationException(
                $"{GetType().Name}: the flow completed without a value; the completing Step must return {typeof(TResult).Name}.");

    /// <summary>Returns the response after the full flow, with the value its completing step returned.</summary>
    protected abstract Task<IBotResult?> Completed(TResult result, BotContext context, CancellationToken ct);
}

public sealed record FlowInfo(Guid OpeningId);
