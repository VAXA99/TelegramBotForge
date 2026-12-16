namespace TelegramBotForge.Controllers;

[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class ConfirmAttribute : Attribute
{
    /// <summary>Asks before a button press runs the action. The question is a localization key, or the text itself without localization.</summary>
    /// <param name="question">The localization key of the question, or the question text.</param>
    public ConfirmAttribute(string question)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        Question = question;
    }

    /// <summary>Gets the localization key of the question, or the question text.</summary>
    public string Question { get; }
}
