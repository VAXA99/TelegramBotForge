using Telegram.Bot.Exceptions;

namespace TelegramBotForge.Results;

public enum DeliveryFailureKind { UnreachableRecipient, InvalidRequest, Transient, RateLimited, UnknownDelivery, PostDelivery }

/// <summary>A diagnostic outcome. Partial IDs evidence accepted individual requests, never a full MessageDelivery.</summary>
public sealed record DeliveryFailure(DeliveryFailureKind Kind, string Message, TimeSpan? RetryAfter = null)
{
    public bool PartialDelivery { get; init; }
    public IReadOnlyList<int> ConfirmedMessageIds { get; init; } = [];
}

/// <summary>Shared delivery classification for notifications and broadcasts.</summary>
public static class DeliveryErrors
{
    public static DeliveryFailure Classify(Exception exception, bool requestStarted = false)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is MessageDeliveryException)
            return new(DeliveryFailureKind.PostDelivery, exception.Message);
        if (exception is AggregateException aggregate)
        {
            var failures = aggregate.Flatten().InnerExceptions.Select(error => Classify(error, requestStarted)).ToArray();
            var selected = failures.FirstOrDefault(failure => failure.Kind == DeliveryFailureKind.UnknownDelivery)
                ?? failures.FirstOrDefault(failure => failure.Kind == DeliveryFailureKind.RateLimited)
                ?? failures.FirstOrDefault() ?? new DeliveryFailure(requestStarted ? DeliveryFailureKind.UnknownDelivery : DeliveryFailureKind.Transient, exception.Message);
            return selected with { Message = exception.Message, RetryAfter = failures.Select(failure => failure.RetryAfter).Max() };
        }
        if (exception is ApiRequestException api)
        {
            if (api.ErrorCode == 429)
                return new(DeliveryFailureKind.RateLimited, api.Message,
                    api.Parameters?.RetryAfter is { } seconds ? TimeSpan.FromSeconds(Math.Max(0, seconds)) : null);
            if (api.ErrorCode == 403 || api.ErrorCode == 400 &&
                (api.Message.Contains("chat not found", StringComparison.OrdinalIgnoreCase) ||
                 api.Message.Contains("deactivated", StringComparison.OrdinalIgnoreCase) ||
                 api.Message.Contains("PEER_ID_INVALID", StringComparison.OrdinalIgnoreCase)))
                return new(DeliveryFailureKind.UnreachableRecipient, api.Message);
            if (api.ErrorCode is >= 400 and < 500)
                return new(DeliveryFailureKind.InvalidRequest, api.Message);
        }
        var kind = requestStarted ? DeliveryFailureKind.UnknownDelivery
            : exception is ArgumentException or InvalidOperationException or NotSupportedException
                ? DeliveryFailureKind.InvalidRequest : DeliveryFailureKind.Transient;
        return new(kind, exception.Message);
    }
}
