namespace TelegramBotForge.Controllers;

/// <summary>Declares a flow and its enum of steps. Enum order does not define navigation.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class FlowAttribute(string id, Type steps) : Attribute
{
    /// <summary>The unique, stable flow identifier.</summary>
    public string Id { get; } = id;
    /// <summary>The enum containing the allowed steps.</summary>
    public Type Steps { get; } = steps;
    /// <summary>The initial step when no full-flow progress is saved.</summary>
    public object? Start { get; set; }
    /// <summary>Remembers the source card, sends separate step prompts and removes prompts on completion/cancellation. Opt-in.</summary>
    public bool ManageMessages { get; set; }
}

/// <summary>Prepends a callback prefix to all callback routes of a controller; commands are unchanged.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class UpdateMappingAttribute(string prefix) : Attribute
{
    /// <summary>The literal callback prefix.</summary>
    public string Prefix { get; } = prefix;
}

/// <summary>Restricts input to a flow step and optionally declares its navigation.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class StepAttribute(object step) : Attribute
{
    /// <summary>The enum value handled by the method.</summary>
    public object Step { get; } = step;
    /// <summary>The explicit preceding step. Back never rolls back application data.</summary>
    public object? Previous { get; set; }
    /// <summary>The next step. Only methods declaring Next or Complete automatically advance after input.</summary>
    public object? Next { get; set; }
    /// <summary>Completes the flow after successful input. Cannot be combined with Next.</summary>
    public bool Complete { get; set; }
}

[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class ChoiceAttribute : RouteAttribute
{
    /// <inheritdoc/>
    public override int Priority => 1000;

    /// <inheritdoc/>
    public override string Key => "flow choice";

    /// <inheritdoc/>
    public override bool TryMatch(BotContext context, IDictionary<string, string> values) => false;
}

/// <summary>Runs before the built-in Next transition for the accompanying Step.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class OnNextAttribute : Attribute;

/// <summary>Runs before the built-in Back transition for the accompanying Step.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class OnBackAttribute : Attribute;

/// <summary>Marks the virtual opening handler, invoked once per opening, including separate editing.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class OnStartedAttribute : Attribute;

/// <summary>Marks the required completion override on a FlowController.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class OnCompletedAttribute : Attribute;

/// <summary>Handles closing a separate editor, optionally for one specific enum step.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class OnEditedAttribute : Attribute
{
    /// <summary>Handles closing any separately edited step.</summary>
    public OnEditedAttribute() { }
    /// <summary>Handles closing this particular separately edited step.</summary>
    public OnEditedAttribute(object step) => Step = step;
    /// <summary>The targeted enum step, or null for the general handler.</summary>
    public object? Step { get; }
}
