using System.Globalization;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

namespace TelegramBotForge.Controllers;

[AttributeUsage(AttributeTargets.Method)]
public sealed class AnswerAttribute : RouteAttribute
{
    /// <summary>Receives the text the user sends after <c>Ask(prompt, nameof(Method), values)</c>. The names are the values passed to Ask.</summary>
    /// <param name="parameters">The names of the values given to Ask, such as "id".</param>
    public AnswerAttribute(params string[] parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        Parameters = parameters;
    }

    /// <summary>Gets the names of the values given to Ask.</summary>
    public IReadOnlyList<string> Parameters { get; }

    /// <inheritdoc/>
    public override int Priority => 900;

    /// <inheritdoc/>
    public override string Key => "answer";

    /// <inheritdoc/>
    public override bool TryMatch(BotContext context, IDictionary<string, string> values) => false;
}

internal sealed record AskSession(string Token, string Action, Dictionary<string, string> Values, int? PromptId);

internal sealed class AnswerRoute(string action, IReadOnlyList<string> parameters) : RouteAttribute
{
    internal string Action { get; } = action;

    public override int Priority => 900;
    public override string Key => "answer " + Action;
    public override IReadOnlyList<string> ParameterNames => parameters;

    public override bool TryMatch(BotContext context, IDictionary<string, string> values)
    {
        if (context.Text is not { } text || text.StartsWith('/') || context.State?.Current != AskRuntime.State(Action) ||
            context.State.Get<AskSession>(AskRuntime.SessionKey) is not { } session || session.Action != Action)
            return false;
        foreach (var name in parameters)
        {
            if (!session.Values.TryGetValue(name, out var value)) return false;
            values[name] = value;
        }
        context.Asked = session;
        return true;
    }
}

internal static class AskRuntime
{
    internal const string SessionKey = "TelegramBotForge.Ask";
    internal const string CancelData = "tbf:a:c";

    internal static string State(string action) => "TelegramBotForge.Ask:" + action;

    internal static string ActionOf(Type controller, string method) => controller.FullName + "." + method;

    internal static IBotResult Start(BotContext context, Type controller, Message prompt, string answer, object? values, bool cancel)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(answer);
        var method = controller.GetMethod(answer, BindingFlags.Public | BindingFlags.Instance);
        if (method?.GetCustomAttribute<AnswerAttribute>(true) is not { } attribute)
            throw new InvalidOperationException($"Ask needs a public method {controller.Name}.{answer} marked with [Answer].");
        if (context.State is not { } state)
            throw new InvalidOperationException("Ask needs a chat and a user: this update has no conversation state.");

        var given = Values(values);
        var missing = attribute.Parameters.Where(name => !given.ContainsKey(name)).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException($"Ask for {controller.Name}.{answer} needs the values {string.Join(", ", missing)}.");

        var action = ActionOf(controller, answer);
        var session = new AskSession(Guid.NewGuid().ToString("N"), action, given, null);
        state.Current = State(action);
        state.Set(SessionKey, session);
        var delivered = context.Deliveries.Count;
        context.BeforeStateSave.Add(() =>
        {
            // After delivery, the prompt is remembered so it can be removed with the answer or Cancel.
            if (context.Deliveries.Count <= delivered || state.Get<AskSession>(SessionKey) is not { PromptId: null } current || current.Token != session.Token) return;
            state.Set(SessionKey, current with { PromptId = context.Deliveries[^1].PrimaryMessageId });
        });
        if (cancel)
        {
            var defaults = context.Services.GetRequiredService<ViewDefaults>();
            prompt = prompt.Row(Buttons.Callback(defaults.CancelText, CancelData));
        }
        return new DeliverMessage(prompt);
    }

    // After a valid answer: the question is closed and its prompt removed, unless the answer asked again.
    internal static IBotResult? Finish(BotContext context, IBotResult? result)
    {
        if (context.Asked is not { } asked || context.State is not { } state) return result;
        context.Asked = null;
        if (state.Get<AskSession>(SessionKey) is not { } current || current.Token != asked.Token) return result;
        state.Remove(SessionKey);
        if (state.Current == State(asked.Action)) state.Current = null;
        if (asked.PromptId is not { } prompt) return result;
        return result is null ? new DeleteMessage(prompt) : result.Then(new DeleteMessage(prompt));
    }

    internal static IBotResult? Cancel(BotContext context)
    {
        if (context.State is { } state && state.Get<AskSession>(SessionKey) is { } session)
        {
            state.Remove(SessionKey);
            if (state.Current == State(session.Action)) state.Current = null;
        }
        return context.CallbackQuery?.Message is not null ? new DeleteMessage() : null;
    }

    private static Dictionary<string, string> Values(object? values)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (values is null) return result;
        foreach (var property in values.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var value = property.GetValue(values);
            result[property.Name] = value switch
            {
                null => "",
                Enum enumValue => enumValue.ToString(),
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? ""
            };
        }
        return result;
    }
}
