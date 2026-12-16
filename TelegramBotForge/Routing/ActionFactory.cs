using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Controllers;
using TelegramBotForge.Flows;
using TelegramBotForge.Logging;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;

namespace TelegramBotForge.Routing;

internal static class ActionFactory
{
    internal static ActionDescriptor? Create(
        Type controllerType, MethodInfo method, IReadOnlyList<Type> globalFilters, IServiceProviderIsService? isService, List<string> errors,
        bool flowEvent = false)
    {
        var name = $"{controllerType.Name}.{method.Name}";
        List<RouteAttribute> routes;
        StateAttribute? state;
        BotConstraintAttribute[] constraints;
        List<FilterSource> filters;

        try
        {
            routes = method.GetCustomAttributes<RouteAttribute>(inherit: true).ToList();
            var mapping = controllerType.GetCustomAttribute<UpdateMappingAttribute>(true);
            if (mapping is not null) ArgumentNullException.ThrowIfNull(mapping.Prefix);
            routes = routes.Select(route => route is CallbackAttribute callback
                ? new CallbackAttribute(RouteSyntax.Combine(mapping?.Prefix ?? "", callback.Template)) : route).ToList();
            var flow = controllerType.GetCustomAttribute<FlowAttribute>(true);
            var interaction = method.GetCustomAttribute<Interactions.RequireInteractionAttribute>(true)
                ?? controllerType.GetCustomAttribute<Interactions.RequireInteractionAttribute>(true);
            if (interaction is not null && (routes.Any(route => route is not CallbackAttribute) || flow is not null || flowEvent))
                throw new InvalidOperationException("RequireInteraction supports ordinary callback actions only; commands, other events and Flow cannot be combined with it.");
            routes = routes.Select(route => route is FlowNavigationAttribute navigation && flow is not null
                ? new FlowNavigationRoute(flow.Id, navigation.Direction) : route).ToList();
            routes = routes.Select(route => route is AnswerAttribute answer
                ? new AnswerRoute(AskRuntime.ActionOf(controllerType, method.Name), answer.Parameters) : route).ToList();
            if (routes.Any(route => route is ChoiceAttribute))
                routes = routes.Select(route => route is ChoiceAttribute ? ChoiceRoute(controllerType, method, flow) : route).ToList();
            state = method.GetCustomAttribute<StateAttribute>(inherit: true);
            constraints =
            [
                .. controllerType.GetCustomAttributes<BotConstraintAttribute>(inherit: true),
                .. method.GetCustomAttributes<BotConstraintAttribute>(inherit: true)
            ];
            filters = [];
        }

        catch (Exception ex)
        {
            // Attribute constructors throw for invalid commands, templates or states.
            errors.Add($"{name}: {(ex is TargetInvocationException { InnerException: { } inner } ? inner.Message : ex.Message)}");
            return null;
        }

        if (flowEvent)
        {
            if (routes.Count != 0)
                errors.Add($"{name}: lifecycle and navigation hooks cannot have input routes.");
            routes = [AnyMessageRoute.Instance];
        }

        if (method.IsDefined(typeof(StepAttribute), true) && !flowEvent && routes.Count == 0)
            errors.Add($"{name}: a Step input handler requires an event route.");

        if (routes.Count == 0 && state is null)
            return null;

        // [State] alone: any message in that state.
        if (routes.Count == 0)
            routes.Add(AnyMessageRoute.Instance);

        var errorCount = errors.Count;

        if (method.IsGenericMethodDefinition)
            errors.Add($"{name}: an action cannot be a generic method.");

        var binding = ActionParameterBinding.Create(controllerType, method, routes, flowEvent, isService, errors);

        var isPayment = routes.Any(route => route is Payments.PaidAttribute or Payments.PreCheckoutAttribute);
        if (!isPayment)
            filters.AddRange(globalFilters.Select(FilterSource.FromType));
        filters.AddRange(FilterSource.From(controllerType));
        filters.AddRange(FilterSource.From(method));

        var completion = CompletionType(controllerType);
        var completes = method.GetCustomAttribute<StepAttribute>(true) is { Complete: true } && !flowEvent;
        string? returnError = null;
        var adapter = completion is not null && completes && ResultAdapter.Returns(method, completion)
            ? ResultAdapter.Completion(method)
            : ResultAdapter.TryCreate(method, out returnError);
        if (adapter is null && completion is not null && completes)
            returnError = $"returns {method.ReturnType.Name}. A completing Step of this flow returns {completion.Name}, Task<{completion.Name}>, ValueTask<{completion.Name}>, IBotResult, Task<IBotResult>, Task or void.";
        if (adapter is null)
            errors.Add($"{name}: {returnError}");

        if (errors.Count > errorCount || adapter is null)
            return null;

        return new ActionDescriptor(controllerType, method, routes, state?.States, binding.Binders, binding.RouteParameters, adapter,
            binding.Validation, constraints, filters.ToArray(), flowEvent);
    }

    internal static Type? CompletionType(Type controllerType)
    {
        for (var type = controllerType; type is not null; type = type.BaseType)
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(FlowController<,>))
                return type.GenericTypeArguments[1];
        return null;
    }

    private static FlowChoiceRoute ChoiceRoute(Type controllerType, MethodInfo method, FlowAttribute? flow)
    {
        var step = method.GetCustomAttribute<StepAttribute>(true);
        if (flow is null || step is null)
            throw new InvalidOperationException("[Choice] requires a Step of a FlowController.");
        var choices = method.GetParameters().Where(parameter => parameter.ParameterType.IsEnum).ToArray();
        if (choices.Length != 1)
            throw new InvalidOperationException("[Choice] requires exactly one enum parameter for the chosen value.");
        return new FlowChoiceRoute(flow.Id, step.Step.ToString()!, choices[0].Name!, choices[0].ParameterType);
    }

}
