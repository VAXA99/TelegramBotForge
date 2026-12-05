namespace TelegramBotForge.Views;

/// <summary>Declares navigation buttons. Binding to a flow, conversation and opening happens on delivery.</summary>
public static class FlowButtons
{
    /// <summary>Moves to the explicit Previous step, or closes a separate editor without rollback.</summary>
    public static BotButton Back(string text) => Create(text, "b", null);
    /// <summary>Moves to Next or completes the current flow/editor, without invoking destination input.</summary>
    public static BotButton Next(string text) => Create(text, "n", null);
    /// <summary>Opens one step for separate editing. Its enum type identifies the flow.</summary>
    public static BotButton Edit(string text, object step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (!step.GetType().IsEnum || !Enum.IsDefined(step.GetType(), step))
            throw new ArgumentException("A flow edit target must be a defined enum value.", nameof(step));
        return Create(text, "e", step);
    }

    private static BotButton Create(string text, string direction, object? step) =>
        Buttons.Callback(text) with { FlowNavigation = new FlowButton(direction, step) };
}

internal sealed record FlowButton(string Direction, object? Step);

/// <summary>Associates a DI-resolved view screen with an enum step.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class StepScreenAttribute(object step) : Attribute
{
    /// <summary>The enum step displayed by this screen.</summary>
    public object Step { get; } = step;
}
