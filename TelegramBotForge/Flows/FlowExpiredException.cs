namespace TelegramBotForge.Flows;

public sealed class FlowExpiredException : Exception
{
    /// <summary>Initializes a new instance with the standard message.</summary>
    public FlowExpiredException() : base("The flow has ended or was replaced; open it again.")
    {
    }

    /// <summary>Initializes a new instance with a message for the logs.</summary>
    public FlowExpiredException(string message) : base(message)
    {
    }

    internal static FlowExpiredException For(string flowId) =>
        new($"Flow '{flowId}' has ended or was replaced; open it again.") { FlowId = flowId };

    internal string? FlowId { get; private init; }
}
