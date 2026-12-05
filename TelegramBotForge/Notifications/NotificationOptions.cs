namespace TelegramBotForge.Notifications;

public sealed class NotificationOptions
{
    private readonly Dictionary<string, NotificationPolicy> _policies = new(StringComparer.Ordinal);
    public void Policy(string name, Action<NotificationPolicy> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        if (!_policies.TryGetValue(name, out var policy)) _policies.Add(name, policy = new());
        configure(policy);
    }

    internal IReadOnlyDictionary<string, NotificationPolicy> Snapshot()
    {
        foreach (var (name, policy) in _policies) policy.Validate(name);
        return _policies.ToDictionary(entry => entry.Key, entry => entry.Value.Copy(), StringComparer.Ordinal);
    }
}

/// <summary>Polling, recovery and bounded finalization settings.</summary>
public sealed class NotificationPolicy
{
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);
    public int BatchSize { get; set; } = 10;
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan LeaseRenewalInterval { get; set; } = TimeSpan.FromMinutes(1);
    public TimeSpan LeaseRenewalTimeout { get; set; } = TimeSpan.FromSeconds(10);
    public int MaxAttempts { get; set; } = 5;
    public TimeSpan InitialRetryDelay { get; set; } = TimeSpan.FromSeconds(5);
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromHours(1);
    public UnknownDeliveryPolicy UnknownDelivery { get; set; } = UnknownDeliveryPolicy.Hold;
    /// <summary>Independent, bounded budget for saving a receipt or final outcome, even during shutdown.</summary>
    public TimeSpan CompletionTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan PersistenceRetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    internal NotificationPolicy Copy() => (NotificationPolicy)MemberwiseClone();
    internal void Validate(string name)
    {
        var intervals = new[] { PollInterval, LeaseDuration, LeaseRenewalInterval, LeaseRenewalTimeout,
            CompletionTimeout, PersistenceRetryDelay };
        if (intervals.Any(interval => interval <= TimeSpan.Zero || interval.TotalMilliseconds > uint.MaxValue - 1) ||
            BatchSize < 1 || MaxAttempts < 1 || InitialRetryDelay <= TimeSpan.Zero || MaxRetryDelay < InitialRetryDelay ||
            LeaseRenewalInterval >= LeaseDuration || LeaseRenewalTimeout >= LeaseDuration - LeaseRenewalInterval ||
            PersistenceRetryDelay >= CompletionTimeout || !Enum.IsDefined(UnknownDelivery))
            throw new InvalidOperationException($"Notification policy '{name}' has invalid intervals, batch/attempt limits, retry bounds or lease renewal settings. Intervals must fit .NET timers; renewal interval + timeout must be less than LeaseDuration, and PersistenceRetryDelay less than CompletionTimeout.");
    }

    internal TimeSpan RetryDelay(int attempt, TimeSpan? retryAfter)
    {
        var ticks = InitialRetryDelay.Ticks;
        for (var index = 1; index < attempt && ticks < MaxRetryDelay.Ticks; index++)
            ticks = ticks > MaxRetryDelay.Ticks / 2 ? MaxRetryDelay.Ticks : Math.Min(ticks * 2, MaxRetryDelay.Ticks);
        return TimeSpan.FromTicks(Math.Max(ticks, retryAfter?.Ticks ?? 0));
    }
}
