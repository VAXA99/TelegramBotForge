using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Flows;
using TelegramBotForge.Results;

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
}
