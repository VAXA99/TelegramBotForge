namespace TelegramBotForge.Controllers;

/// <summary>The outcomes for which incoming user messages should be deleted.</summary>
[Flags]
public enum DeleteInputOn
{
    Never = 0,
    Success = 1,
    ValidationFailure = 2,
    Always = Success | ValidationFailure
}

/// <summary>Deletes user input after the response. Method settings override controller settings. Failures are logged.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class DeleteInputAttribute : Attribute
{
    public DeleteInputAttribute(DeleteInputOn on = DeleteInputOn.Success)
    {
        if ((on & ~DeleteInputOn.Always) != 0)
            throw new ArgumentOutOfRangeException(nameof(on));
        On = on;
    }

    public DeleteInputOn On { get; }
}
