using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Controllers;
using TelegramBotForge.Flows;
using TelegramBotForge.Logging;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;

namespace TelegramBotForge.Routing;

internal static class ActionParameterBinding
{
    internal static ActionParameterBindings Create(Type controllerType, MethodInfo method, IReadOnlyList<RouteAttribute> routes,
        bool flowEvent, IServiceProviderIsService? isService, List<string> errors)
    {
        var name = $"{controllerType.Name}.{method.Name}";
        // The placeholders of all routes together. One that only some routes have, like {page} in
        // [Command("catalog")] + [Callback("catalog:{page:int}")], must have a default value for the other routes.
        var placeholders = new HashSet<string>(routes.SelectMany(route => route.ParameterNames), StringComparer.OrdinalIgnoreCase);
        var partial = placeholders
            .Where(placeholder => routes.Any(route => !route.ParameterNames.Contains(placeholder, StringComparer.OrdinalIgnoreCase)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var parameters = method.GetParameters();
        var binders = new ParameterBinder?[parameters.Length];
        var inputs = new List<InputParameter>();
        var dataParameters = new HashSet<int>();
        var unresolved = new List<(int Index, string Error)>();
        var routeParameters = new Dictionary<string, RouteParameter>(StringComparer.OrdinalIgnoreCase);
        var bound = new List<BoundParameter>();
        var validated = new List<ValidatedParameter>();
        for (var index = 0; index < parameters.Length; index++)
        {
            var parameter = parameters[index];
            var explicitService = parameter.GetCustomAttributes(true).Any(attribute => attribute.GetType().Name == "FromServicesAttribute");
            if (parameter.IsDefined(typeof(FromValidatedAttribute), true))
            {
                if (placeholders.Contains(parameter.Name!) || explicitService || parameter.IsDefined(typeof(FromInputAttribute), true))
                    errors.Add($"{name}: parameter '{parameter.Name}' has conflicting [FromValidated] and another explicit source.");
                validated.Add(new ValidatedParameter(index, parameter));
                binders[index] = (_, _) => null;
                continue;
            }
            if (!placeholders.Contains(parameter.Name!) && !explicitService &&
                BinderContract(parameter.ParameterType) is { } contract &&
                (isService?.IsService(contract) == true ||
                 Implementations.Find(contract, controllerType.Assembly, parameter.ParameterType.Assembly) is not null))
            {
                bound.Add(new BoundParameter(index, parameter.ParameterType, contract, contract.GetMethod(nameof(IParameterBinder<object>.BindAsync))!,
                    Implementations.Find(contract, controllerType.Assembly, parameter.ParameterType.Assembly)));
                binders[index] = (_, _) => null;
                continue;
            }
            if (parameter.IsDefined(typeof(FromInputAttribute), true))
            {
                if (placeholders.Contains(parameter.Name!) || explicitService)
                    errors.Add($"{name}: parameter '{parameter.Name}' has conflicting [FromInput] and another explicit source.");
                if (!InputConversion.Supported(parameter.ParameterType))
                    errors.Add($"{name}: parameter '{parameter.Name}' has unsupported [FromInput] type {parameter.ParameterType.Name}.");
                inputs.Add(new InputParameter(index, parameter, InputConversion.AllowsNull(parameter)));
                dataParameters.Add(index);
                binders[index] = (_, _) => null;
                continue;
            }
            if (ParameterBinding.TryCreate(parameter, placeholders, out var binder, out var error, isService))
            {
                binders[index] = binder;
                if (ParameterBinding.IsDataParameter(parameter, placeholders))
                    dataParameters.Add(index);
                if (!placeholders.Contains(parameter.Name!))
                    continue;

                routeParameters[parameter.Name!] = new RouteParameter(parameter.ParameterType, parameter.HasDefaultValue ? parameter.DefaultValue : null);
                if (partial.Contains(parameter.Name!) && !parameter.HasDefaultValue)
                {
                    errors.Add($"{name}: {{{parameter.Name}}} is not in every route of the action, so '{parameter.Name}' needs a default value " +
                               $"for the routes without it, for example '{parameter.ParameterType.Name} {parameter.Name} = ...'.");
                }
            }
            else
            {
                unresolved.Add((index, error!));
            }
        }

        var candidates = unresolved.Where(item => InputConversion.Supported(parameters[item.Index].ParameterType)).ToArray();
        var existingText = parameters.Any(parameter => parameter.ParameterType == typeof(string) &&
            parameter.Name?.Equals("text", StringComparison.OrdinalIgnoreCase) == true && !placeholders.Contains(parameter.Name) &&
            !parameter.GetCustomAttributes(true).Any(attribute => attribute.GetType().Name == "FromServicesAttribute"));
        if (!flowEvent && routes.Any(route => route is TextAttribute) && candidates.Length == 1 && !existingText && inputs.Count == 0)
        {
            var candidate = candidates[0];
            var parameter = parameters[candidate.Index];
            inputs.Add(new InputParameter(candidate.Index, parameter, InputConversion.AllowsNull(parameter)));
            dataParameters.Add(candidate.Index);
            binders[candidate.Index] = (_, _) => null;
            unresolved.Remove(candidate);
        }
        else if (!flowEvent && routes.Any(route => route is TextAttribute) && candidates.Length > 0 &&
                 (candidates.Length > 1 || existingText || inputs.Count > 0))
        {
            var ambiguous = candidates.Select(candidate => parameters[candidate.Index].Name)
                .Concat(inputs.Select(input => input.Parameter.Name))
                .Concat(parameters.Where(parameter => parameter.ParameterType == typeof(string) &&
                    parameter.Name?.Equals("text", StringComparison.OrdinalIgnoreCase) == true &&
                    !placeholders.Contains(parameter.Name) &&
                    !parameter.GetCustomAttributes(true).Any(attribute => attribute.GetType().Name == "FromServicesAttribute"))
                    .Select(parameter => parameter.Name))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            errors.Add($"{name}: ambiguous text input parameters {string.Join(", ", ambiguous.Select(parameter => $"'{parameter}'"))}; mark the intended parameter with [FromInput] and specify other sources.");
        }

        foreach (var item in unresolved)
            errors.Add($"{name}: {item.Error}");

        foreach (var placeholder in placeholders.Where(placeholder => !routeParameters.ContainsKey(placeholder)))
            errors.Add($"{name}: {{{placeholder}}} has no parameter with that name.");

        var usesArgs = method.GetParameters().Any(parameter =>
            !placeholders.Contains(parameter.Name!) &&
            !parameter.IsDefined(typeof(FromInputAttribute), true) &&
            !parameter.GetCustomAttributes(true).Any(attribute => attribute.GetType().Name == "FromServicesAttribute") &&
            string.Equals(parameter.Name, "args", StringComparison.OrdinalIgnoreCase) &&
            (parameter.ParameterType == typeof(string) || parameter.ParameterType == typeof(string[])));
        if (usesArgs && !routes.Any(route => route is CommandAttribute or DeepLinkAttribute))
            errors.Add($"{name}: 'args' is what follows a command, but the action has no [Command] route.");

        var validation = ActionValidation.Create(controllerType, method, parameters, dataParameters, inputs.ToArray(), flowEvent, isService, errors,
            bound.ToArray(), validated.ToArray());
        return new ActionParameterBindings(binders.Select(binder => binder!).ToArray(), routeParameters, validation);
    }

    private static Type? BinderContract(Type type)
    {
        if (type.IsByRef || type.IsPointer || type.IsByRefLike || type.ContainsGenericParameters || type == typeof(void)) return null;
        return typeof(IParameterBinder<>).MakeGenericType(type);
    }
}

internal sealed record ActionParameterBindings(ParameterBinder[] Binders,
    IReadOnlyDictionary<string, RouteParameter> RouteParameters, ActionValidation Validation);

/// <summary>
/// An action parameter filled from a {placeholder}, with the value used when the matched route does not have it.
/// </summary>
internal readonly record struct RouteParameter(Type Type, object? DefaultValue);
