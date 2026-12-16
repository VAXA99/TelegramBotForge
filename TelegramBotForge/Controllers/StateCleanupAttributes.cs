namespace TelegramBotForge.Controllers;

/// <summary>Clears conversation state and data after access checks and validation, immediately before the action.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ClearStateAttribute : Attribute;

/// <summary>Preserves state for an action in a controller annotated with ClearState.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class KeepStateAttribute : Attribute;
