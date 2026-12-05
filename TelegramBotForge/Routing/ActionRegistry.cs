using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Controllers;
using TelegramBotForge.Flows;
using TelegramBotForge.Logging;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;

namespace TelegramBotForge.Routing;

/// <summary>
/// All actions of the bot, sorted by priority. Built and checked once at startup:
/// any problem stops the bot with a message that lists every one of them.
/// </summary>
internal sealed class ActionRegistry
{
    private readonly IReadOnlyList<ActionDescriptor> _privateChatCallbacks;
    private readonly IReadOnlyList<ActionDescriptor> _interactionCallbacks;
    private readonly IReadOnlyList<ActionDescriptor> _validationAlertCallbacks;

    private ActionRegistry(IReadOnlyList<ActionDescriptor> actions, FlowRegistry flows)
    {
        Actions = actions;
        Flows = flows;
        HasAlbumActions = actions.Any(action => action.Routes.Any(route => route is AlbumAttribute));
        var protectedFlows = flows.Controllers.Values.Where(flow =>
                new[] { flow.Started, flow.Completed }.Concat(flow.Edited.Values)
                    .Concat(flow.Steps.Values.SelectMany(step => new[] { step.OnNext, step.OnBack }))
                    .Any(action => action?.PrivateChat is not null))
            .Select(flow => flow.Controller).ToHashSet();
        var validationAlertFlows = flows.Controllers.Values.Where(flow =>
                new[] { flow.Started, flow.Completed }.Concat(flow.Edited.Values)
                    .Concat(flow.Steps.Values.SelectMany(step => new[] { step.OnNext, step.OnBack }))
                    .Any(action => action?.ValidationMayAlert == true))
            .Select(flow => flow.Controller).ToHashSet();
        _privateChatCallbacks = actions.Where(action => action.PrivateChat is not null ||
            protectedFlows.Contains(action.ControllerType) && action.Routes.Any(route => route is FlowNavigationRoute)).ToArray();
        _interactionCallbacks = actions.Where(action => action.Interaction is not null).ToArray();
        _validationAlertCallbacks = actions.Where(action => action.ValidationMayAlert ||
            validationAlertFlows.Contains(action.ControllerType) && action.Routes.Any(route => route is FlowNavigationRoute)).ToArray();
    }

    internal bool ShouldDeferCallbackAnswer(Telegram.Bot.Types.Update update)
    {
        if (update.CallbackQuery is not { } query) return false;
        if (query.Data?.StartsWith(Interactions.InteractionRuntime.Prefix, StringComparison.Ordinal) == true ||
            _interactionCallbacks.Any(action => action.Routes.OfType<CallbackAttribute>().Any(callback => callback.MatchesData(query.Data)))) return true;
        if (_validationAlertCallbacks.Any(action => action.Routes.Any(route => route switch
            {
                CallbackAttribute callback => callback.MatchesData(query.Data),
                FlowNavigationRoute => query.Data?.StartsWith(FlowNavigationRoute.Prefix + Flows.Controllers[action.ControllerType].Key + ":", StringComparison.Ordinal) == true,
                _ => route.GetType().Assembly != typeof(RouteAttribute).Assembly
            }))) return true;
        if (PrivateChatRequirement.IsPrivate(update)) return false;
        return _privateChatCallbacks.Any(action => action.Routes.Any(route => route switch
        {
            CallbackAttribute callback => callback.MatchesData(query.Data),
            FlowNavigationRoute => query.Data?.StartsWith(FlowNavigationRoute.Prefix + Flows.Controllers[action.ControllerType].Key + ":", StringComparison.Ordinal) == true,
            _ => route.GetType().Assembly != typeof(RouteAttribute).Assembly
        }));
    }

    public IReadOnlyList<ActionDescriptor> Actions { get; }
    internal FlowRegistry Flows { get; }

    /// <summary>
    /// Gets a value indicating whether an action takes whole albums, so the queues collect album items.
    /// </summary>
    public bool HasAlbumActions { get; }

    /// <param name="assemblies">The assemblies with your controllers.</param>
    /// <param name="builtInControllers">Controllers of the library, such as the <c>/paysupport</c> answer.
    /// An action of yours with the same route replaces the built-in one.</param>
    /// <param name="globalFilters">Filters added with <c>AddFilter&lt;T&gt;()</c>, for every action except payment actions.</param>
    /// <param name="isService">Tells which parameter types are services, so actions can take them.</param>
    public static ActionRegistry Build(
        IEnumerable<Assembly> assemblies,
        IEnumerable<Type>? builtInControllers = null,
        IReadOnlyList<Type>? globalFilters = null,
        IServiceProviderIsService? isService = null)
    {
        globalFilters ??= [];
        var errors = new List<string>();
        var actions = new List<ActionDescriptor>();

        var controllerTypes = assemblies
            .Distinct()
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false } &&
                           type.IsSubclassOf(typeof(BotController)) &&
                           type.Assembly != typeof(BotController).Assembly)
            .OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();

        var flows = FlowRegistry.Build(assemblies, controllerTypes, globalFilters, isService, errors);

        foreach (var controllerType in controllerTypes)
        {
            var methods = controllerType
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(method => method.DeclaringType is { } declaring && declaring.IsSubclassOf(typeof(BotController)));

            foreach (var method in methods)
            {
                if (FlowRegistry.IsEvent(method))
                    continue;
                if (ActionFactory.Create(controllerType, method, globalFilters, isService, errors) is { } action)
                    actions.Add(action);
            }
        }

        // Built-in actions step aside for your own actions with the same route.
        var taken = actions.SelectMany(action => action.Routes.Select(route => RouteKey(action, route))).ToHashSet(StringComparer.Ordinal);
        foreach (var controllerType in builtInControllers ?? Enumerable.Empty<Type>())
        {
            foreach (var method in controllerType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (ActionFactory.Create(controllerType, method, globalFilters, isService, errors) is { } action &&
                    !action.Routes.Any(route => taken.Contains(RouteKey(action, route))))
                {
                    actions.Add(action);
                }
            }
        }

        FindDuplicates(actions, errors);

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "TelegramBotForge found problems in the controllers:" + Environment.NewLine +
                string.Join(Environment.NewLine, errors.Select(error => " - " + error)));
        }

        // OrderByDescending is stable: actions with the same priority keep their order.
        return new ActionRegistry(actions.OrderByDescending(action => action.Priority).ToList(), flows);
    }

    internal static ActionDescriptor? CreateFlowEvent(Type controllerType, MethodInfo method,
        IReadOnlyList<Type> filters, IServiceProviderIsService? isService, List<string> errors) =>
        ActionFactory.Create(controllerType, method, filters, isService, errors, true);

    private static void FindDuplicates(List<ActionDescriptor> actions, List<string> errors)
    {
        var duplicates = actions
            .SelectMany(action => action.Routes.Select(route => (Key: RouteKey(action, route), Action: action.DisplayName)))
            .GroupBy(entry => entry.Key, StringComparer.Ordinal)
            .Where(group => group.Count() > 1);

        foreach (var group in duplicates)
            errors.Add($"{string.Join(" and ", group.Select(entry => entry.Action))} have the same route ({group.Key}).");
    }

    private static string RouteKey(ActionDescriptor action, RouteAttribute route) =>
        route.Key + (action.States is null ? string.Empty : " in " + string.Join(", ", action.States)) + action.ConstraintKey +
        (action.Step is null ? "" : $" flow {action.ControllerType.FullName} step {action.Step.Step}");
}
