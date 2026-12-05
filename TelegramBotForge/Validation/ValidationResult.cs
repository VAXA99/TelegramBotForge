namespace TelegramBotForge.Validation;

/// <summary>The outcome of validation for the current update.</summary>
public enum ValidationStatus
{
    /// <summary>Validation has not run.</summary>
    NotRun,
    /// <summary>Validation completed without errors.</summary>
    Valid,
    /// <summary>Validation completed with errors.</summary>
    Invalid
}

/// <summary>An immutable validation error with text prepared in the update's culture.</summary>
public sealed class ValidationError
{
    internal ValidationError(string code, IReadOnlyList<object?> arguments, string message)
    {
        Code = code;
        Arguments = Array.AsReadOnly(arguments.ToArray());
        Message = message;
    }

    /// <summary>The validator's error code.</summary>
    public string Code { get; }
    /// <summary>A read-only snapshot of the error's formatting arguments.</summary>
    public IReadOnlyList<object?> Arguments { get; }
    /// <summary>The prepared localized text, without markup.</summary>
    public string Message { get; }
}

/// <summary>An immutable validation snapshot belonging to one update, never to conversation state.</summary>
public sealed class ValidationResult
{
    internal ValidationResult(ValidationStatus status, IReadOnlyList<ValidationError> errors)
    {
        Status = status;
        Errors = Array.AsReadOnly(errors.ToArray());
    }

    /// <summary>Whether validation ran and succeeded.</summary>
    public ValidationStatus Status { get; }
    /// <summary>All errors in validator order; empty for NotRun and Valid.</summary>
    public IReadOnlyList<ValidationError> Errors { get; }
}
