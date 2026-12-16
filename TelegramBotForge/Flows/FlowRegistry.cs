using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Routing;
using TelegramBotForge.Views;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Flows;

internal sealed class FlowRegistry
{
    internal Dictionary<Type, FlowDefinition> Controllers { get; } = [];
    internal Dictionary<Type, FlowDefinition> Enums { get; } = [];

    internal static bool IsEvent(MethodInfo method) => method.IsDefined(typeof(OnNextAttribute), true)
        || method.IsDefined(typeof(OnBackAttribute), true) || method.IsDefined(typeof(OnEditedAttribute), true)
        || method.IsDefined(typeof(OnStartedAttribute), true) || method.IsDefined(typeof(OnCompletedAttribute), true);

    internal static FlowRegistry Build(IEnumerable<Assembly> assemblies, Type[] controllers, IReadOnlyList<Type> filters,
        IServiceProviderIsService? isService, List<string> errors)
    {
        var registry = new FlowRegistry();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var controller in controllers)
        {
            var attribute = controller.GetCustomAttribute<FlowAttribute>(true);
            var methods = controller.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            var isFlow = controller.IsSubclassOf(typeof(FlowController));
            if (!isFlow || attribute is null)
            {
                if (isFlow || attribute is not null || methods.Any(method => IsEvent(method) || method.IsDefined(typeof(StepAttribute), true)))
                    errors.Add($"{controller.Name}: FlowController and [Flow] must be used together; flow annotations require both.");
                continue;
            }
            if (string.IsNullOrWhiteSpace(attribute.Id) || !ids.Add(attribute.Id))
                errors.Add($"{controller.Name}: flow identifiers must be nonempty and unique.");
            if (!attribute.Steps.IsEnum || registry.Enums.ContainsKey(attribute.Steps))
            {
                errors.Add($"{controller.Name}: flow step types must be unique enums.");
                continue;
            }
            if (ActionFactory.CompletionType(controller) is { } completion && typeof(IBotResult).IsAssignableFrom(completion))
                errors.Add($"{controller.Name}: the completion type of FlowController<TData, TResult> cannot be an IBotResult.");
            var definition = new FlowDefinition(controller, attribute);
            if (!keys.Add(definition.Key))
                errors.Add($"{controller.Name}: conflicting flow callback identifiers.");
            registry.Controllers.Add(controller, definition);
            registry.Enums.Add(attribute.Steps, definition);
            CheckStep(attribute.Start, "Start", required: true);

            foreach (var method in methods.Where(method => method.IsDefined(typeof(StepAttribute), true) || IsEvent(method)))
            {
                var name = $"{controller.Name}.{method.Name}";
                if (!method.IsPublic || method.IsStatic || method.IsGenericMethodDefinition)
                    errors.Add($"{name}: flow methods must be public, nonstatic and nongeneric.");
                var step = method.GetCustomAttribute<StepAttribute>(true);
                var onNext = method.IsDefined(typeof(OnNextAttribute), true);
                var onBack = method.IsDefined(typeof(OnBackAttribute), true);
                var edited = method.GetCustomAttribute<OnEditedAttribute>(true);
                var started = method.IsDefined(typeof(OnStartedAttribute), true);
                var completed = method.IsDefined(typeof(OnCompletedAttribute), true);
                if (new[] { onNext, onBack, edited is not null, started, completed }.Count(flag => flag) > 1)
                    errors.Add($"{name}: a method can handle only one flow lifecycle event.");
                if ((onNext || onBack) && step is null || step is not null && (started || completed || edited is not null))
                    errors.Add($"{name}: OnNext/OnBack require Step; other lifecycle handlers cannot declare Step.");
                if (step is not null && CheckStep(step.Step, name, true))
                {
                    CheckStep(step.Previous, name + ".Previous", false);
                    CheckStep(step.Next, name + ".Next", false);
                    if (method.IsDefined(typeof(StateAttribute), true))
                        errors.Add($"{name}: Step cannot be combined with State.");
                    var node = definition.Steps[step.Step.ToString()!];
                    if (step.Previous is not null)
                    {
                        if (node.Previous is not null && !Equals(node.Previous, step.Previous))
                            errors.Add($"{name}: conflicting Previous declarations.");
                        node.Previous = step.Previous;
                    }
                    if (step.Next is not null)
                    {
                        if (node.Next is not null && !Equals(node.Next, step.Next))
                            errors.Add($"{name}: conflicting Next declarations.");
                        node.Next = step.Next;
                    }
                    node.Complete |= step.Complete;
                    if (node.Next is not null && node.Complete)
                        errors.Add($"{name}: Next and Complete cannot be combined.");
                }
                if (!IsEvent(method))
                    continue;
                var action = ActionRegistry.CreateFlowEvent(controller, method, filters, isService, errors);
                if (action is null)
                    continue;
                if (started || completed)
                {
                    var expected = typeof(FlowController).GetMethod(started ? nameof(FlowController.Started) : nameof(FlowController.Completed))!;
                    if (method.GetBaseDefinition() != expected || method.ReturnType != typeof(Task<IBotResult>))
                        errors.Add($"{name}: override FlowController.{expected.Name}(BotContext, CancellationToken).");
                    if (started)
                    {
                        if (definition.Started is not null) errors.Add($"{name}: duplicate OnStarted.");
                        definition.Started = action;
                    }
                    else
                    {
                        if (definition.Completed is not null) errors.Add($"{name}: duplicate OnCompleted.");
                        definition.Completed = action;
                    }
                }
                else if (edited is not null)
                {
                    CheckStep(edited.Step, name + ".OnEdited", false);
                    var key = edited.Step?.ToString() ?? "";
                    if (!definition.Edited.TryAdd(key, action)) errors.Add($"{name}: duplicate OnEdited for '{key}'.");
                }
                else if (step is not null && definition.Steps.TryGetValue(step.Step.ToString()!, out var node))
                {
                    if (onNext)
                    {
                        if (node.OnNext is not null) errors.Add($"{name}: duplicate OnNext.");
                        node.OnNext = action;
                    }
                    if (onBack)
                    {
                        if (node.OnBack is not null) errors.Add($"{name}: duplicate OnBack.");
                        node.OnBack = action;
                    }
                }
            }
            if (definition.Completed is null || definition.Completed.Method.IsAbstract)
                errors.Add($"{controller.Name}: a concrete OnCompleted override is required.");
            foreach (var inherited in typeof(FlowController).GetMethods().Where(method => method.IsDefined(typeof(FlowNavigationAttribute))))
            {
                if (controller.GetMethods().Count(method => method.Name == inherited.Name) != 1 ||
                    controller.GetMethod(inherited.Name)?.DeclaringType != typeof(FlowController))
                    errors.Add($"{controller.Name}: inherited navigation handler {inherited.Name} cannot be hidden or overloaded.");
            }

            bool CheckStep(object? value, string location, bool required)
            {
                if (value is null && !required) return true;
                if (value is not null && value.GetType() == attribute.Steps && Enum.IsDefined(attribute.Steps, value)) return true;
                errors.Add($"{controller.Name}: {location} must be a defined {attribute.Steps.Name} value.");
                return false;
            }
        }

        foreach (var view in assemblies.Distinct().SelectMany(assembly => assembly.GetTypes()).Where(type =>
                     type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false } &&
                     (typeof(View).IsAssignableFrom(type) || type.IsDefined(typeof(ViewAttribute), true))))
        {
            foreach (var method in view.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            {
                if (method.GetCustomAttribute<StepScreenAttribute>(true) is not { } screen) continue;
                var name = $"{view.Name}.{method.Name}";
                if (!registry.Enums.TryGetValue(screen.Step.GetType(), out var flow) ||
                    !Enum.IsDefined(screen.Step.GetType(), screen.Step))
                {
                    errors.Add($"{name}: StepScreen must target a defined step of a registered flow.");
                    continue;
                }
                if (!method.IsPublic || method.IsStatic || method.IsGenericMethodDefinition ||
                    method.GetParameters().Any(parameter => parameter.ParameterType != typeof(BotContext) && parameter.ParameterType != typeof(CancellationToken)) ||
                    method.GetParameters().GroupBy(parameter => parameter.ParameterType).Any(group => group.Count() > 1) ||
                    method.ReturnType != typeof(Message) && method.ReturnType != typeof(Task<Message>) && method.ReturnType != typeof(ValueTask<Message>))
                    errors.Add($"{name}: StepScreen returns Message, Task<Message> or ValueTask<Message> and accepts only BotContext and CancellationToken.");
                var node = flow.Steps[screen.Step.ToString()!];
                if (node.Screen is not null) errors.Add($"{name}: ambiguous StepScreen for {screen.Step}.");
                node.Screen = new FlowScreen(view, method);
            }
        }
        foreach (var flow in registry.Controllers.Values)
            foreach (var node in flow.Steps.Values.Where(node => node.Screen is null))
                errors.Add($"{flow.Controller.Name}: missing StepScreen for {node.Value}.");
        return registry;
    }
}

internal sealed class FlowDefinition(Type controller, FlowAttribute attribute)
{
    internal Type Controller { get; } = controller;
    internal FlowAttribute Attribute { get; } = attribute;
    internal string Key { get; } = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(attribute.Id ?? "")))[..12];
    internal Dictionary<string, FlowStep> Steps { get; } = Enum.GetValues(attribute.Steps).Cast<object>().Distinct()
        .ToDictionary(value => value.ToString()!, value => new FlowStep(value));
    internal ActionDescriptor? Started { get; set; }
    internal ActionDescriptor? Completed { get; set; }
    internal Dictionary<string, ActionDescriptor> Edited { get; } = [];
    internal string StateKey => "tbf.flow." + Key;
    internal string ButtonsKey => StateKey + ".buttons";
    internal string DataKey => StateKey + ".data";
}

internal sealed class FlowStep(object value)
{
    internal object Value { get; } = value;
    internal object? Previous { get; set; }
    internal object? Next { get; set; }
    internal bool Complete { get; set; }
    internal ActionDescriptor? OnNext { get; set; }
    internal ActionDescriptor? OnBack { get; set; }
    internal FlowScreen? Screen { get; set; }
}

internal sealed record FlowScreen(Type View, MethodInfo Method)
{
    internal async Task<Message> InvokeAsync(BotContext context, CancellationToken ct)
    {
        var view = context.Services.GetRequiredService(View);
        var args = Method.GetParameters().Select(parameter => parameter.ParameterType == typeof(BotContext) ? (object)context : ct).ToArray();
        var result = Method.Invoke(view, BindingFlags.DoNotWrapExceptions, null, args, null);
        return result switch
        {
            Message message => message,
            Task<Message> task => await task,
            ValueTask<Message> task => await task,
            _ => throw new InvalidOperationException($"{View.Name}.{Method.Name} returned no screen.")
        };
    }
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class FlowNavigationAttribute(string direction) : RouteAttribute
{
    internal string Direction { get; } = direction;
    public override int Priority => 1000;
    public override string Key => "flow navigation " + Direction;
    public override bool TryMatch(BotContext context, IDictionary<string, string> values) => false;
}

internal class FlowNavigationRoute(string flowId, string direction) : RouteAttribute
{
    internal const string Prefix = "tbf:f:";
    internal string FlowId { get; } = flowId;
    public override int Priority => 1000;
    internal string Direction { get; } = direction;
    public override string Key => $"flow {FlowId} navigation {Direction}";
    public override bool TryMatch(BotContext context, IDictionary<string, string> values) =>
        FlowRuntime.Matches(context, FlowId, Direction);
}

internal sealed class FlowChoiceRoute(string flowId, string step, string parameter, Type choices) : FlowNavigationRoute(flowId, "v")
{
    internal Type Choices { get; } = choices;
    public override string Key => $"flow {FlowId} choice {step}";
    public override IReadOnlyList<string> ParameterNames => [parameter];
    public override bool TryMatch(BotContext context, IDictionary<string, string> values)
    {
        if (!FlowRuntime.MatchesChoice(context, FlowId, out var index)) return false;
        var all = Enum.GetValues(Choices);
        if (index >= all.Length) return false;
        values[parameter] = all.GetValue(index)!.ToString()!;
        return true;
    }
}
