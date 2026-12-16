namespace TelegramBotForge.Views;

/// <summary>Declares navigation buttons. Binding to a flow, conversation and opening happens on delivery.</summary>
public static class FlowButtons
{
    /// <summary>Moves to the explicit Previous step, or closes a separate editor without rollback.</summary>
    public static BotButton Back(string text) => Create(text, "b", null);
    /// <summary>Moves to Next or completes the current flow/editor, without invoking destination input.</summary>
    public static BotButton Next(string text) => Create(text, "n", null);
    /// <summary>Cancels the active run without rolling back business data. Managed prompts are removed.</summary>
    public static BotButton Cancel(string text) => Create(text, "c", null);
    /// <summary>Opens one step for separate editing. Its enum type identifies the flow.</summary>
    public static BotButton Edit(string text, object step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (!step.GetType().IsEnum || !Enum.IsDefined(step.GetType(), step))
            throw new ArgumentException("A flow edit target must be a defined enum value.", nameof(step));
        return Create(text, "e", step);
    }

    /// <summary>
    /// Selects a value on the current step: the step's <c>[Choice]</c> action receives it as its enum parameter.
    /// The button is bound to the opening, user, chat and step like Back and Next; its data carries only a short index.
    /// </summary>
    /// <exception cref="ArgumentException">The value is not defined in its enum.</exception>
    public static BotButton Choice<TEnum>(string text, TEnum value) where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
            throw new ArgumentException("A flow choice must be a defined enum value.", nameof(value));
        return Buttons.Callback(text) with { FlowNavigation = new FlowButton("v", null, value) };
    }

    private static BotButton Create(string text, string direction, object? step) =>
        Buttons.Callback(text) with { FlowNavigation = new FlowButton(direction, step) };
}

internal sealed record FlowButton(string Direction, object? Step, object? Choice = null);

/// <summary>Associates a DI-resolved view screen with an enum step.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class StepScreenAttribute(object step) : Attribute
{
    /// <summary>The enum step displayed by this screen.</summary>
    public object Step { get; } = step;
}
