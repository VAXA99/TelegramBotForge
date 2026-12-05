using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Routing;
using TelegramBotForge.State;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Flows;

internal sealed class FlowRuntime(BotContext context, ActionRegistry actions)
{
    internal const string ActiveKey = "tbf.flow.active";
    private readonly Dictionary<Message, (FlowDefinition Flow, FlowSession Session)> _screens = [];
    private (FlowDefinition Flow, object Step, MessageDelivery Receipt)? _editor;
    private ChatState State => context.State ?? throw new InvalidOperationException("Flows require an update with a chat and user.");

    internal static bool IsCurrent(BotContext context, Type controller, object step)
    {
        var registry = context.Services.GetRequiredService<ActionRegistry>();
        if (!registry.Flows.Controllers.TryGetValue(controller, out var definition) ||
            context.State?.Get<string>(ActiveKey) != definition.Attribute.Id) return false;
        var session = context.State.Get<FlowSession>(definition.StateKey);
        return session is { Delivery: not null } && session.Step == step.ToString();
    }

    internal async Task<IBotResult?> OpenAsync(Type controller, object? selectedStep, CancellationToken ct)
    {
        var flow = actions.Flows.Controllers[controller];
        var saved = State.Get<FlowSession>(flow.StateKey);
        var edit = _editor is { } editor && editor.Flow == flow ? editor : ((FlowDefinition Flow, object Step, MessageDelivery Receipt)?)null;
        var step = edit?.Step ?? selectedStep ?? (saved?.ResumeStep is { } resume && flow.Steps.TryGetValue(resume, out var node)
            ? node.Value : flow.Attribute.Start!);
        if (step.GetType() != flow.Attribute.Steps || !Enum.IsDefined(flow.Attribute.Steps, step))
            throw new ArgumentException("The opening step must belong to the flow enum.", nameof(selectedStep));
        var session = new FlowSession(step.ToString(), edit is null ? step.ToString() : saved?.ResumeStep,
            edit is not null, NewToken(), saved?.Delivery);
        return await RenderAsync(flow, session, edit?.Receipt ?? saved?.Delivery, ct);
    }

    internal async Task<IBotResult?> AfterInputAsync(Type controller, StepAttribute step, IBotResult? result)
    {
        if (context.Validation.Status == ValidationStatus.Invalid || step.Next is null && !step.Complete ||
            !IsCurrent(context, controller, step.Step)) return result;
        return Combine(result, await MoveAsync(actions.Flows.Controllers[controller], "n", context.CancellationToken));
    }

    internal async Task<IBotResult?> NavigateAsync(Type controller, string direction, CancellationToken ct)
    {
        var flow = actions.Flows.Controllers[controller];
        if (!TryBinding(context, flow, direction, out var binding, out var operation)) return null;
        if (context.Validation.Status == ValidationStatus.Invalid) return null;
        if (direction != "e") return await MoveAsync(flow, direction, ct);
        var index = int.Parse(operation.AsSpan(2), CultureInfo.InvariantCulture);
        var step = flow.Steps.Values.ElementAt(index).Value;
        _editor = (flow, step, binding.Delivery);
        try
        {
            var started = await flow.Started!.InvokeEventAsync(context);
            return started.Result;
        }
        finally { _editor = null; }
    }

    private async Task<IBotResult?> MoveAsync(FlowDefinition flow, string direction, CancellationToken ct)
    {
        var session = State.Get<FlowSession>(flow.StateKey);
        if (State.Get<string>(ActiveKey) != flow.Attribute.Id || session?.Step is not { } current ||
            !flow.Steps.TryGetValue(current, out var node)) return null;
        var target = direction == "b" ? node.Previous : node.Next;
        if (!session.Editing && target is null && (direction == "b" || !node.Complete)) return null;
        var hook = direction == "b" ? node.OnBack : node.OnNext;
        IBotResult? before = null;
        if (hook is not null)
        {
            var invocation = await hook.InvokeEventAsync(context);
            before = invocation.Result;
            if (!invocation.Invoked || context.Validation.Status == ValidationStatus.Invalid) return before;
        }
        if (session.Editing || direction == "n" && node.Complete)
            return Combine(before, await CloseAsync(flow, session));
        var next = session with { Step = target!.ToString(), ResumeStep = target.ToString(), Opening = NewToken() };
        return Combine(before, await RenderAsync(flow, next, session.Delivery, ct));
    }

    private async Task<IBotResult?> CloseAsync(FlowDefinition flow, FlowSession session)
    {
        var handler = flow.Completed!;
        if (session.Editing)
            handler = flow.Edited.GetValueOrDefault(session.Step!) ?? flow.Edited.GetValueOrDefault("") ?? handler;
        var invocation = await handler.InvokeEventAsync(context);
        if (!invocation.Invoked || context.Validation.Status == ValidationStatus.Invalid) return invocation.Result;
        State.Set(flow.StateKey, session with
        {
            Step = session.Editing ? session.ResumeStep : null,
            ResumeStep = session.Editing ? session.ResumeStep : null,
            Editing = false,
            Opening = NewToken(),
            Delivery = null
        });
        if (State.Get<string>(ActiveKey) == flow.Attribute.Id) State.Remove(ActiveKey);
        State.Remove(flow.ButtonsKey);
        return invocation.Result;
    }

    internal Task<IBotResult?> CurrentScreenAsync(Type controller, CancellationToken ct)
    {
        var flow = actions.Flows.Controllers[controller];
        var session = State.Get<FlowSession>(flow.StateKey);
        return session?.Step is null ? Task.FromResult<IBotResult?>(null)
            : RenderAsync(flow, session with { Opening = NewToken() }, session.Delivery, ct);
    }

    private async Task<IBotResult?> RenderAsync(FlowDefinition flow, FlowSession session, MessageDelivery? previous, CancellationToken ct)
    {
        var message = await flow.Steps[session.Step!].Screen!.InvokeAsync(context, ct);
        _screens.Add(message, (flow, session));
        return new DeliverMessage(message, Edit: previous is not null, Previous: previous).OnDelivered((receipt, _) =>
        {
            State.Set(flow.StateKey, session with { Delivery = receipt });
            State.Set(ActiveKey, flow.Attribute.Id);
            return Task.CompletedTask;
        });
    }

    internal static bool Matches(BotContext context, string id, string direction)
    {
        if (context.State is null || context.CallbackData?.StartsWith(FlowNavigationRoute.Prefix, StringComparison.Ordinal) != true)
            return false;
        var flow = context.Services.GetRequiredService<ActionRegistry>().Flows.Controllers.Values.FirstOrDefault(flow => flow.Attribute.Id == id);
        return flow is not null && TryBinding(context, flow, direction, out _, out _);
    }

    private static bool TryBinding(BotContext context, FlowDefinition flow, string direction, out FlowBinding binding, out string operation)
    {
        binding = null!;
        operation = "";
        var parts = context.CallbackData?.Split(':');
        if (parts is not { Length: 5 } || parts[0] != "tbf" || parts[1] != "f" || parts[2] != flow.Key ||
            !parts[4].StartsWith(direction, StringComparison.Ordinal)) return false;
        var saved = context.State?.Get<FlowBinding>(flow.ButtonsKey);
        if (saved is null || saved.Token != parts[3] || !saved.Operations.Contains(parts[4]) ||
            saved.UserId != context.UserId || saved.Delivery.ChatId != context.ChatId ||
            saved.Delivery.PrimaryMessageId != context.CallbackQuery?.Message?.Id) return false;
        var session = context.State!.Get<FlowSession>(flow.StateKey);
        if (session?.Opening != saved.Opening) return false;
        if (direction != "e" && (context.State.Get<string>(ActiveKey) != flow.Attribute.Id || session?.Step is null || session.Delivery is null)) return false;
        if (direction == "e" && (!parts[4].StartsWith("e.", StringComparison.Ordinal) ||
            !int.TryParse(parts[4].AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= flow.Steps.Count)) return false;
        binding = saved;
        operation = parts[4];
        return true;
    }

    internal static FlowBoundMessage Bind(BotContext context, Message message)
    {
        if (!message.HasFlowButtons) return new FlowBoundMessage(message, _ => { });
        return context.Services.GetRequiredService<FlowRuntime>().BindButtons(message);
    }

    private FlowBoundMessage BindButtons(Message message)
    {
        var bindings = new Dictionary<FlowDefinition, (string Token, string? Opening, List<string> Operations)>();
        var mapped = message.MapButtons(button =>
        {
            if (button.FlowNavigation is not { } navigation) return button;
            FlowDefinition flow;
            string operation;
            if (navigation.Step is { } target)
            {
                if (!actions.Flows.Enums.TryGetValue(target.GetType(), out flow!))
                    throw new InvalidOperationException($"No flow owns the enum {target.GetType().Name}.");
                operation = "e." + flow.Steps.Keys.ToList().IndexOf(target.ToString()!).ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                flow = _screens.TryGetValue(message, out var screen) ? screen.Flow : actions.Flows.Controllers.Values
                    .FirstOrDefault(candidate => candidate.Attribute.Id == State.Get<string>(ActiveKey))
                    ?? throw new InvalidOperationException("Back and Next buttons require an active flow screen.");
                operation = navigation.Direction;
            }
            if (!bindings.TryGetValue(flow, out var binding))
            {
                var opening = _screens.TryGetValue(message, out var screen) && screen.Flow == flow ? screen.Session.Opening
                    : State.Get<FlowSession>(flow.StateKey)?.Opening;
                binding = (NewToken(), opening, []);
                bindings.Add(flow, binding);
            }
            binding.Operations.Add(operation);
            return button.BindFlow($"{FlowNavigationRoute.Prefix}{flow.Key}:{binding.Token}:{operation}");
        });
        return new FlowBoundMessage(mapped, receipt =>
        {
            foreach (var (flow, binding) in bindings)
                State.Set(flow.ButtonsKey, new FlowBinding(binding.Token, binding.Opening, context.UserId!.Value,
                    receipt, binding.Operations.Distinct().ToArray()));
        });
    }

    private static string NewToken() => Guid.NewGuid().ToString("N");
    private static IBotResult? Combine(IBotResult? first, IBotResult? second) =>
        first is null ? second : second is null ? first : first.Then(second);
}

internal sealed record FlowSession(string? Step, string? ResumeStep, bool Editing, string Opening, MessageDelivery? Delivery);
internal sealed record FlowBinding(string Token, string? Opening, long UserId, MessageDelivery Delivery, IReadOnlyList<string> Operations);
internal sealed record FlowBoundMessage(Message Message, Action<MessageDelivery> Commit);
