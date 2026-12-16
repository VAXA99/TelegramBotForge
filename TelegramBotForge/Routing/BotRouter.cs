using TelegramBotForge.Logging;
using TelegramBotForge.Results;

namespace TelegramBotForge.Routing;

/// <summary>
/// The end of the pipeline: picks the first action that matches the update and runs it.
/// </summary>
internal sealed class BotRouter
{
    private readonly ActionRegistry _registry;

    public BotRouter(ActionRegistry registry) => _registry = registry;

    public async Task<IBotResult?> RouteAsync(BotContext context, CancellationToken ct)
    {
        if (context.CallbackQuery?.Data?.StartsWith(Interactions.Confirmation.Prefix, StringComparison.Ordinal) == true)
        {
            var (replay, answer) = await Interactions.Confirmation.HandleAsync(context, ct);
            if (!replay)
            {
                UpdateTrace.Mark("confirmation");
                return answer;
            }
        }
        if (context.CallbackQuery?.Data == Controllers.AskRuntime.CancelData)
        {
            UpdateTrace.Mark("ask cancelled");
            return Controllers.AskRuntime.Cancel(context);
        }
        if (!Interactions.InteractionRuntime.Extract(context))
            return await Interactions.InteractionRuntime.RejectAsync(context);
        Interactions.ButtonConfirmation.Extract(context);
        if (context.State?.Current is { } state)
            UpdateTrace.SetState(state);

        foreach (var action in _registry.Actions)
        {
            if (context.CallbackData?.StartsWith(Flows.FlowNavigationRoute.Prefix, StringComparison.Ordinal) == true &&
                !action.Routes.Any(route => route is Flows.FlowNavigationRoute))
                continue;
            ct.ThrowIfCancellationRequested();
            if (!action.TryMatch(context, out var values))
                continue;

            UpdateTrace.Mark(action.DisplayName);
            context.HandledBy = action.DisplayName;
            try
            {
                return await action.InvokeAsync(context, values);
            }
            catch (Flows.FlowExpiredException expired)
            {
                UpdateTrace.Mark(action.DisplayName + " (flow expired)");
                return Flows.FlowExpiry.FromException(context, expired);
            }
        }

        // Text always reaches an action: the built-in unknown-command action is tried last.
        // Other updates without an action are ignored, except outdated flow buttons, which get the flow-expired answer.
        UpdateTrace.Mark("no action");
        return context.CallbackData?.StartsWith(Flows.FlowNavigationRoute.Prefix, StringComparison.Ordinal) == true
            ? Flows.FlowExpiry.FromStaleButton(context)
            : null;
    }
}
