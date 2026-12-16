using TelegramBotForge.Validation;

namespace TelegramBotForge.Routing;

public interface IParameterBinder<T>
{
    /// <summary>Finds the value of a T parameter, usually from a route value, or refuses with a validation code.</summary>
    /// <param name="context">The current update.</param>
    /// <param name="route">The converted route values of the action, such as <c>route["id"]</c>.</param>
    /// <param name="ct">The update's cancellation token.</param>
    /// <returns><c>ValidationCheck.Success(value)</c> or <c>ValidationCheck.Failure(code)</c>.</returns>
    ValueTask<ValidationCheck> BindAsync(BotContext context, IReadOnlyDictionary<string, object?> route, CancellationToken ct);
}
