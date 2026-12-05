namespace TelegramBotForge.Controllers;

/// <summary>
/// Allows the selected action only when the current update has a known private chat.
/// Runs before action filters and validation; a refusal does not try another route.
/// </summary>
/// <remarks>A method annotation replaces the controller annotation. Omitted settings use the library configuration.</remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class RequirePrivateChatAttribute : Attribute
{
    private bool? _showAlert;

    /// <summary>Gets or sets the refusal text, or null to use the configured default.</summary>
    public string? Message { get; set; }

    /// <summary>Gets or sets the callback alert mode. When not explicitly set, the configured default is used.</summary>
    public bool ShowAlert
    {
        get => _showAlert ?? true;
        set => _showAlert = value;
    }

    internal bool? ShowAlertOverride => _showAlert;
}
