namespace TelegramBotForge.Validation;

/// <summary>Checks a typed input value in the current operation.</summary>
public interface IInputValidator<in T>
{
    ValueTask<ValidationCheck> ValidateAsync(T value, BotContext context, CancellationToken ct);
}

/// <summary>An unformatted validation failure.</summary>
public sealed class ValidationFailure
{
    public ValidationFailure(string code, params object?[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(arguments);
        Code = code;
        Arguments = Array.AsReadOnly(arguments.ToArray());
    }

    public string Code { get; }
    public IReadOnlyList<object?> Arguments { get; }
}

/// <summary>An immutable result of a validator before localization.</summary>
public sealed class ValidationCheck
{
    private ValidationCheck(IEnumerable<ValidationFailure> errors) => Errors = Array.AsReadOnly(errors.ToArray());

    public bool IsSuccess => Errors.Count == 0;
    public IReadOnlyList<ValidationFailure> Errors { get; }

    /// <summary>Gets the value found by the check, passed to a [FromValidated] parameter or returned by a parameter binder.</summary>
    public object? Value { get; private init; }

    /// <summary>Gets whether the check returned a value with <see cref="Success{T}(T)"/>.</summary>
    public bool HasValue { get; private init; }

    public static ValidationCheck Success() => new([]);

    /// <summary>A success that hands the found object (a plan, a device) to the action, so it is not read twice.</summary>
    public static ValidationCheck Success<T>(T value) => new([]) { Value = value, HasValue = true };
    public static ValidationCheck Failure(string code, params object?[] arguments) => new([new ValidationFailure(code, arguments)]);
    public static ValidationCheck Failure(IEnumerable<ValidationFailure> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var snapshot = errors.ToArray();
        if (snapshot.Length == 0 || snapshot.Any(error => error is null))
            throw new ArgumentException("At least one non-null validation failure is required.", nameof(errors));
        return new ValidationCheck(snapshot);
    }
}

/// <summary>How an invalid input is reported.</summary>
public enum ValidationFeedback
{
    Message,
    Alert,
    CurrentScreen
}

/// <summary>Stable codes for input conversion failures.</summary>
public static class InputValidationCodes
{
    public const string Required = "Validation.Required";
    public const string InvalidFormat = "Validation.InvalidFormat";
}

[AttributeUsage(AttributeTargets.Parameter)]
public sealed class FromValidatedAttribute : Attribute;
