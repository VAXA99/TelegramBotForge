using TelegramBotForge.Validation;

namespace TelegramBotForge.Controllers;

/// <summary>Binds a parameter to the current incoming message text.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class FromInputAttribute : Attribute;

/// <summary>Applies a scoped typed validator to an action or parameter.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Parameter, AllowMultiple = true, Inherited = true)]
public sealed class ValidateWithAttribute(Type validatorType) : Attribute
{
    public Type ValidatorType { get; } = validatorType ?? throw new ArgumentNullException(nameof(validatorType));
    public int Order { get; set; }
}

/// <summary>Selects feedback when input conversion or validation fails.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class OnValidationFailureAttribute : Attribute
{
    public OnValidationFailureAttribute(ValidationFeedback feedback) => Feedback = feedback;
    public OnValidationFailureAttribute(Type view, string method)
    {
        View = view ?? throw new ArgumentNullException(nameof(view));
        Method = method ?? throw new ArgumentNullException(nameof(method));
    }

    public ValidationFeedback Feedback { get; } = ValidationFeedback.Message;

    /// <summary>Gets or sets whether the invalid message of the user is deleted after the error is shown.</summary>
    public bool DeleteInput { get; set; }
    public Type? View { get; }
    public string? Method { get; }
}
