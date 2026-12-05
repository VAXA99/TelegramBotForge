namespace TelegramBotForge.Configurations;

/// <summary>Default refusal notification for RequirePrivateChat, bound from the RequirePrivateChat subsection.</summary>
public sealed class RequirePrivateChatOptions
{
    /// <summary>Gets or sets the default plain-text refusal message.</summary>
    public string Message { get; set; } = "Please open a private chat with the bot.";

    /// <summary>Gets or sets whether callback refusals are alerts rather than short notifications. Defaults to true.</summary>
    public bool ShowAlert { get; set; } = true;
}
