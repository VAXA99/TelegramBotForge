using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Controllers;
using TelegramBotForge.Flows;
using TelegramBotForge.Logging;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;

namespace TelegramBotForge.Routing;

/// <summary>
/// One action: a controller method with route attributes, prepared at startup.
/// At runtime nothing is discovered with reflection anymore; the method is only invoked.
/// </summary>
internal sealed class ActionDescriptor
{
    private static readonly IReadOnlyDictionary<string, object?> NoValues = new Dictionary<string, object?>();

    private readonly ObjectFactory _controllerFactory;
    private readonly ParameterBinder[] _binders;
    private readonly Func<object?, Task<IBotResult?>> _adaptResult;
    private readonly IReadOnlyDictionary<string, RouteParameter> _routeParameters;
    private readonly HashSet<string>? _states;
    private readonly BotConstraintAttribute[] _constraints;
    private readonly FilterSource[] _filters;
    private readonly ActionValidation _validation;

    public ActionDescriptor(
        Type controllerType,
        MethodInfo method,
        IReadOnlyList<RouteAttribute> routes,
        IReadOnlyList<string>? states,
        ParameterBinder[] binders,
        IReadOnlyDictionary<string, RouteParameter> routeParameters,
        Func<object?, Task<IBotResult?>> adaptResult,
        ActionValidation validation, BotConstraintAttribute[]? constraints = null,
        FilterSource[]? filters = null, bool flowEvent = false)
    {
        ControllerType = controllerType;
        Method = method;
        Step = method.GetCustomAttribute<StepAttribute>(true);
        IsFlowEvent = flowEvent;
        PrivateChat = method.GetCustomAttribute<RequirePrivateChatAttribute>(true)
            ?? controllerType.GetCustomAttribute<RequirePrivateChatAttribute>(true);
        Interaction = method.GetCustomAttribute<Interactions.RequireInteractionAttribute>(true)
            ?? controllerType.GetCustomAttribute<Interactions.RequireInteractionAttribute>(true);
        PreservesTemporaryInput = method.IsDefined(typeof(Input.PreserveTemporaryInputAttribute), true) ||
            controllerType.IsDefined(typeof(Input.PreserveTemporaryInputAttribute), true);
        Routes = routes;
        States = states;
        _constraints = constraints ?? [];
        _filters = filters ?? [];
        _validation = validation;
        ConstraintKey = _constraints.Length == 0
            ? string.Empty
            : " when " + string.Join(", ", _constraints.Select(constraint => constraint.Key).Order(StringComparer.Ordinal));
        _states = states is null ? null : new HashSet<string>(states, StringComparer.Ordinal);
        _binders = binders;
        _routeParameters = routeParameters;
        _adaptResult = adaptResult;
        _controllerFactory = ActivatorUtilities.CreateFactory(controllerType, Type.EmptyTypes);

        // Actions bound to a state beat general ones; commands (100) still beat state actions (50-60), so /cancel always works.
        Priority = routes.Max(route => route.Priority) + (states is null && Step is null ? 0 : 50);
    }

    public Type ControllerType { get; }

    public MethodInfo Method { get; }
    internal StepAttribute? Step { get; }
    internal bool IsFlowEvent { get; }
    internal RequirePrivateChatAttribute? PrivateChat { get; }
    internal Interactions.RequireInteractionAttribute? Interaction { get; }
    internal bool ValidationMayAlert => _validation.MayAlert;
    private bool PreservesTemporaryInput { get; }

    public IReadOnlyList<RouteAttribute> Routes { get; }

    public IReadOnlyList<string>? States { get; }

    public int Priority { get; }

    public IReadOnlyList<BotConstraintAttribute> Constraints => _constraints;

    /// <summary>
    /// The conditions of the action as text, so two actions with the same route but different conditions are not duplicates.
    /// </summary>
    public string ConstraintKey { get; }

    public string DisplayName => $"{ControllerType.Name}.{Method.Name}";

    public bool TryMatch(BotContext context, out IReadOnlyDictionary<string, object?> values)
    {
        values = NoValues;

        if (Step is not null && !FlowRuntime.IsCurrent(context, ControllerType, Step.Step))
            return false;

        if (_states is not null && (context.State?.Current is not { } current || !_states.Contains(current)))
            return false;

        foreach (var constraint in _constraints)
        {
            if (!constraint.IsMatch(context))
                return false;
        }

        foreach (var route in Routes)
        {
            var raw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (route.TryMatch(context, raw) && TryConvert(raw, out values))
                return true;
        }

        return false;
    }

    public Task<IBotResult?> InvokeAsync(BotContext context, IReadOnlyDictionary<string, object?> values) =>
        InvokeCoreAsync(context, values, null);

    internal async Task<(IBotResult? Result, bool Invoked)> InvokeEventAsync(BotContext context)
    {
        var invoked = false;
        var result = await InvokeCoreAsync(context, NoValues, () => invoked = true);
        return (result, invoked);
    }

    private Task<IBotResult?> InvokeCoreAsync(BotContext context, IReadOnlyDictionary<string, object?> values, Action? invoked)
    {
        if (PrivateChat is { } requirement && !PrivateChatRequirement.IsPrivate(context.Update))
            return PrivateChatRequirement.RejectAsync(context, requirement);
        if (Interaction is { } interaction && !Interactions.InteractionRuntime.Allows(context, interaction.Group))
            return Interactions.InteractionRuntime.RejectAsync(context);

        if (_filters.Length == 0)
            return InvokeActionAsync(context, values, invoked);

        var action = new BotActionContext(context, ControllerType, Method);
        return RunFilterAsync(0);

        async Task<IBotResult?> RunFilterAsync(int index)
        {
            if (index == _filters.Length)
                return await InvokeActionAsync(context, values, invoked);

            var filter = _filters[index];
            var calledNext = false;
            var result = await filter.Resolve(context.Services).OnActionAsync(action, () =>
            {
                calledNext = true;
                return RunFilterAsync(index + 1);
            }, context.CancellationToken);

            if (!calledNext)
                UpdateTrace.Mark("stopped by " + filter.Name);
            return result;
        }
    }

    private async Task<IBotResult?> InvokeActionAsync(BotContext context, IReadOnlyDictionary<string, object?> values, Action? invoked)
    {
        object?[]? arguments = null;
        if (_validation.HasChecks)
        {
            var prepared = await _validation.PrepareAsync(context, ControllerType, _binders, values);
            if (!prepared.Valid)
                return prepared.Failure;
            arguments = prepared.Arguments;
        }
        if (Step is not null && context.Validation.Status == Validation.ValidationStatus.Invalid)
            return null;
        var controller = (BotController)_controllerFactory(context.Services, null);
        controller.Context = context;

        try
        {
            arguments ??= _binders.Select(binder => binder(context, values)).ToArray();
            var cleanup = context.CallbackQuery is not null && !PreservesTemporaryInput
                ? context.Services.GetRequiredService<Input.TemporaryInput>().BeforeCallback() : null;
            invoked?.Invoke();
            var returned = Method.Invoke(controller, BindingFlags.DoNotWrapExceptions, null, arguments, null);
            var result = await _adaptResult(returned);
            result = Step is not null && !IsFlowEvent
                ? await context.Services.GetRequiredService<FlowRuntime>().AfterInputAsync(ControllerType, Step, result)
                : result;
            return cleanup is null ? result : result is null ? cleanup : cleanup.Then(result);
        }
        finally
        {
            if (controller is IAsyncDisposable asyncDisposable)
                await asyncDisposable.DisposeAsync();
            else if (controller is IDisposable disposable)
                disposable.Dispose();
        }
    }

    /// <summary>
    /// Converts the matched {placeholder} values. A value that does not convert means the route does not match.
    /// A placeholder the matched route does not have (a command next to <c>catalog:{page}</c>) gets the parameter's default value.
    /// </summary>
    private bool TryConvert(Dictionary<string, string> raw, out IReadOnlyDictionary<string, object?> values)
    {
        if (_routeParameters.Count == 0)
        {
            values = NoValues;
            return true;
        }

        var converted = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, parameter) in _routeParameters)
        {
            if (!raw.TryGetValue(name, out var text))
            {
                // Checked at startup: only optional parameters can be missing from a route.
                converted[name] = parameter.DefaultValue;
                continue;
            }

            if (!ValueConverter.TryConvert(text, parameter.Type, out var value))
            {
                values = NoValues;
                return false;
            }

            converted[name] = value;
        }

        values = converted;
        return true;
    }
}
