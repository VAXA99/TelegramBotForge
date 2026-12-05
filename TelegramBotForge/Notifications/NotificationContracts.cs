using TelegramBotForge.Results;

namespace TelegramBotForge.Notifications;

/// <summary>Associates a notification payload type with exactly one controller.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class NotificationAttribute(Type payloadType) : Attribute
{
    public Type PayloadType { get; } = payloadType;
}

/// <summary>Selects a named notification delivery policy.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class DeliveryPolicyAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

public enum UnknownDeliveryPolicy { Retry, Hold }
/// <summary>Durable progress. A Sending attempt without a receipt has an unknown outcome.</summary>
public enum NotificationAttemptState { Preparing, Sending, Delivered }

/// <summary>Claims one available job, or waits for one. Null requests a policy-controlled polling delay.</summary>
public interface INotificationQueue<T>
{
    Task<INotificationLease<T>?> TakeAsync(CancellationToken ct);
}

/// <summary>A claimed job. Every mutation must atomically verify ownership and throw NotificationLeaseLostException if lost.</summary>
/// <remarks>Persist transitions durably before returning. Never keep a transaction open across Telegram calls.
/// Dispose releases resources, not the job successfully. Unfinished jobs must be recoverable by the adapter.</remarks>
public interface INotificationLease<T> : IAsyncDisposable
{
    string NotificationId { get; }
    T Payload { get; }
    /// <summary>The processing attempt number, starting at one; unrelated to Telegram client's internal retries.</summary>
    int AttemptCount { get; }
    NotificationAttemptState State { get; }
    MessageDelivery? Delivery { get; }
    Task MarkSendingAsync(CancellationToken ct);
    /// <summary>Idempotently saves the full confirmed delivery separately from completion.</summary>
    Task SaveDeliveryAsync(MessageDelivery delivery, CancellationToken ct);
    /// <summary>Idempotently completes delivery or a skipped job, preserving a saved receipt.</summary>
    Task CompleteAsync(CancellationToken ct);
    /// <summary>Records failure and next availability atomically. The next processing attempt starts in Preparing.</summary>
    Task RetryAsync(DateTimeOffset availableAt, DeliveryFailure failure, CancellationToken ct);
    Task HoldAsync(DeliveryFailure failure, CancellationToken ct);
    /// <summary>Records a terminal, inspectable failure; does not silently delete the job.</summary>
    Task FailAsync(DeliveryFailure failure, CancellationToken ct);
    Task RenewAsync(TimeSpan duration, CancellationToken ct);
}

/// <summary>Signals that an adapter can no longer mutate the claimed job.</summary>
public sealed class NotificationLeaseLostException(string notificationId) : InvalidOperationException(
    $"Notification '{notificationId}': lease ownership was lost.");

/// <summary>Scoped claim settings, initialized before TakeAsync and adapter construction.</summary>
public sealed class NotificationQueueContext
{
    private string? _policyName;
    private NotificationPolicy? _policy;
    public string PolicyName => _policyName ?? throw new InvalidOperationException("NotificationQueueContext is available only inside a notification attempt.");
    public NotificationPolicy Policy => _policy ?? throw new InvalidOperationException("NotificationQueueContext is available only inside a notification attempt.");
    internal void Initialize(string name, NotificationPolicy policy) { _policyName = name; _policy = policy; }
}
