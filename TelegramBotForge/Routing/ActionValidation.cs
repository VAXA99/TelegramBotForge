using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Controllers;
using TelegramBotForge.Flows;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Routing;

internal sealed record InputParameter(int Index, ParameterInfo Parameter, bool AllowsNull);

internal sealed record ValidatorBinding(int Index, int Order, Type Validator, MethodInfo Method);

internal sealed class ActionValidation
{
    private readonly InputParameter[] _inputs;
    private readonly ValidatorBinding[] _validators;
    private readonly ValidationFeedback _feedback;
    private readonly FlowScreen? _screen;

    private ActionValidation(InputParameter[] inputs, ValidatorBinding[] validators, ValidationFeedback feedback, FlowScreen? screen)
    {
        _inputs = inputs;
        _validators = validators;
        _feedback = feedback;
        _screen = screen;
    }

    internal bool MayAlert => _feedback == ValidationFeedback.Alert && (_inputs.Length != 0 || _validators.Length != 0);
    internal bool HasChecks => _inputs.Length != 0 || _validators.Length != 0;

    internal static ActionValidation Create(Type controller, MethodInfo method, ParameterInfo[] parameters,
        IReadOnlySet<int> dataParameters, InputParameter[] inputs, bool flowEvent,
        IServiceProviderIsService? services, List<string> errors)
    {
        var name = $"{controller.Name}.{method.Name}";
        var validators = new List<ValidatorBinding>();
        foreach (var attribute in method.GetCustomAttributes<ValidateWithAttribute>(true))
            Add(attribute, null);
        for (var index = 0; index < parameters.Length; index++)
            foreach (var attribute in parameters[index].GetCustomAttributes<ValidateWithAttribute>(true))
                Add(attribute, index);

        foreach (var duplicate in validators.GroupBy(binding => binding.Order).Where(group => group.Count() > 1))
        {
            var bindings = string.Join(", ", duplicate.Select(binding =>
                $"[ValidateWith({binding.Validator.Name})] on parameter '{parameters[binding.Index].Name}'"));
            errors.Add($"{name}: [ValidateWith] validators must have distinct Order values; {duplicate.Key} is repeated for {bindings}.");
        }

        var feedback = ValidationFeedback.Message;
        FlowScreen? screen = null;
        if (method.GetCustomAttribute<OnValidationFailureAttribute>(true) is { } setting)
        {
            feedback = setting.Feedback;
            if (!Enum.IsDefined(feedback))
                errors.Add($"{name}: [OnValidationFailure] has an unknown feedback value.");
            if (feedback == ValidationFeedback.CurrentScreen &&
                (flowEvent || method.GetCustomAttribute<StepAttribute>(true) is null || !typeof(FlowController).IsAssignableFrom(controller)))
                errors.Add($"{name}: [OnValidationFailure(CurrentScreen)] requires a Flow Step input action.");
            if (setting.View is { } view)
            {
                var candidates = view.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                    .Where(candidate => candidate.Name == setting.Method).ToArray();
                if (!view.IsClass || !(typeof(View).IsAssignableFrom(view) || view.IsDefined(typeof(ViewAttribute), true)) ||
                    view.IsAbstract || view.ContainsGenericParameters ||
                    candidates.Length != 1 || !ValidScreen(candidates.FirstOrDefault()) ||
                    services is not null && !services.IsService(view))
                    errors.Add($"{name}: [OnValidationFailure] requires a registered View and one public screen '{view.Name}.{setting.Method}' returning Message, Task<Message> or ValueTask<Message> with optional BotContext and CancellationToken.");
                else
                    screen = new FlowScreen(view, candidates[0]);
            }
        }
        return new ActionValidation(inputs, validators.OrderBy(binding => binding.Order).ToArray(), feedback, screen);

        void Add(ValidateWithAttribute attribute, int? explicitIndex)
        {
            var validator = attribute.ValidatorType;
            var parameter = explicitIndex is { } position ? $" parameter '{parameters[position].Name}'" : "";
            var available = explicitIndex is null && dataParameters.Count > 0
                ? " Available data parameters: " + string.Join(", ", dataParameters.Order().Select(index => $"'{parameters[index].Name}' ({parameters[index].ParameterType.Name})")) + "."
                : "";
            var interfaces = validator.GetInterfaces().Where(type => type.IsGenericType &&
                type.GetGenericTypeDefinition() == typeof(IInputValidator<>)).ToArray();
            if (!validator.IsClass || validator.IsAbstract || validator.ContainsGenericParameters || interfaces.Length == 0)
            {
                errors.Add($"{name}:{parameter} [ValidateWith({validator.Name})] requires a concrete IInputValidator<T>.{available}");
                return;
            }
            var compatible = dataParameters.Where(index => explicitIndex is null || index == explicitIndex)
                .SelectMany(index => interfaces.Where(type => type.GenericTypeArguments[0].IsAssignableFrom(parameters[index].ParameterType))
                    .Select(type => (Index: index, Interface: type))).ToArray();
            if (compatible.Length != 1)
            {
                var candidates = compatible.Length > 1
                    ? " Matching parameters: " + string.Join(", ", compatible.Select(match => $"'{parameters[match.Index].Name}'").Distinct()) + "."
                    : available;
                errors.Add($"{name}:{parameter} [ValidateWith({validator.Name})] must match exactly one input parameter and validator interface; for ambiguity annotate the parameter explicitly.{candidates}");
                return;
            }
            var match = compatible[0];
            validators.Add(new ValidatorBinding(match.Index, attribute.Order, validator,
                match.Interface.GetMethod(nameof(IInputValidator<object>.ValidateAsync))!));
        }
    }

    private static bool ValidScreen(MethodInfo? method) => method is { IsPublic: true, IsStatic: false, IsGenericMethodDefinition: false } &&
        (method.ReturnType == typeof(Message) || method.ReturnType == typeof(Task<Message>) || method.ReturnType == typeof(ValueTask<Message>)) &&
        method.GetParameters().All(parameter => parameter.ParameterType == typeof(BotContext) || parameter.ParameterType == typeof(CancellationToken)) &&
        method.GetParameters().GroupBy(parameter => parameter.ParameterType).All(group => group.Count() == 1);

    internal async Task<(object?[] Arguments, IBotResult? Failure, bool Valid)> PrepareAsync(
        BotContext context, Type controller, ParameterBinder[] binders, IReadOnlyDictionary<string, object?> values)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var arguments = new object?[binders.Length];
        var failed = new HashSet<int>();
        var errors = new List<(string Code, IReadOnlyList<object?> Arguments)>();
        var inputByIndex = _inputs.ToDictionary(input => input.Index);
        for (var index = 0; index < binders.Length; index++)
        {
            if (!inputByIndex.TryGetValue(index, out var input))
            {
                arguments[index] = binders[index](context, values);
                continue;
            }
            if (!InputConversion.TryConvert(context.Text, input.Parameter.ParameterType, input.AllowsNull,
                    context.Culture ?? CultureInfo.CurrentCulture, out arguments[index], out var error))
            {
                failed.Add(index);
                errors.Add((error!, Array.Empty<object?>()));
            }
        }
        foreach (var validator in _validators)
        {
            if (failed.Contains(validator.Index)) continue;
            context.CancellationToken.ThrowIfCancellationRequested();
            var instance = context.Services.GetRequiredService(validator.Validator);
            var pending = (ValueTask<ValidationCheck>)validator.Method.Invoke(instance, BindingFlags.DoNotWrapExceptions,
                null, [arguments[validator.Index], context, context.CancellationToken], null)!;
            var check = await pending ?? throw new InvalidOperationException($"Validator {validator.Validator.Name} returned null.");
            errors.AddRange(check.Errors.Select(error => (error.Code, error.Arguments)));
        }
        context.CancellationToken.ThrowIfCancellationRequested();
        if (_inputs.Length == 0 && _validators.Length == 0) return (arguments, null, true);
        context.SetValidationResult(errors);
        if (errors.Count == 0) return (arguments, null, true);
        if (_screen is not null)
            return (arguments, new DeliverMessage(await _screen.InvokeAsync(context, context.CancellationToken)), false);
        if (_feedback == ValidationFeedback.CurrentScreen)
            return (arguments, await context.Services.GetRequiredService<FlowRuntime>().CurrentScreenAsync(controller, context.CancellationToken), false);
        var messages = context.Validation.Errors.Select(error => string.IsNullOrWhiteSpace(error.Message) ? error.Code : error.Message);
        if (_feedback == ValidationFeedback.Alert && context.CallbackQuery is not null)
        {
            var text = string.Concat(string.Join("\n", messages).EnumerateRunes().Take(200).Select(rune => rune.ToString()));
            return (arguments, new AnswerCallback(text, ShowAlert: true), false);
        }
        return (arguments, new SendText(string.Join("\n", messages.Select(WebUtility.HtmlEncode))), false);
    }
}
