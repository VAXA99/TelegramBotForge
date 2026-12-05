using Microsoft.Extensions.Logging;

namespace TelegramBotForge.Notifications;

internal sealed class NotificationLeaseSession<T> : IAsyncDisposable
{
    private readonly INotificationLease<T> _lease;
    private readonly NotificationPolicy _policy;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationTokenSource _lost = new();
    private readonly SemaphoreSlim _gate = new(1);
    private readonly CancellationTokenSource _work;
    private readonly Task _renewal;
    internal bool IsLost => _lost.IsCancellationRequested;
    internal CancellationToken WorkToken => _work.Token;

    internal NotificationLeaseSession(INotificationLease<T> lease, NotificationPolicy policy, TimeProvider clock, ILogger logger, CancellationToken ct)
    {
        _lease = lease; _policy = policy; _clock = clock; _logger = logger;
        _work = CancellationTokenSource.CreateLinkedTokenSource(ct, _lost.Token);
        _renewal = RenewAsync();
    }

    internal async Task MutateAsync(Func<CancellationToken, Task> operation, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lost.Token);
        await _gate.WaitAsync(linked.Token);
        try { await operation(linked.Token); }
        catch (NotificationLeaseLostException) { _lost.Cancel(); throw; }
        finally { _gate.Release(); }
    }

    internal async Task PersistAsync(Func<CancellationToken, Task> operation, bool terminal = false)
    {
        using var timeout = new CancellationTokenSource(_policy.CompletionTimeout, _clock);
        while (true)
        {
            try
            {
                await MutateAsync(operation, timeout.Token);
                if (terminal) _stop.Cancel();
                return;
            }
            catch (NotificationLeaseLostException) { throw; }
            catch (Exception) when (timeout.IsCancellationRequested || IsLost) { throw; }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Notification {NotificationId}: persisting outcome failed; retrying persistence without resending", _lease.NotificationId);
                await Task.Delay(_policy.PersistenceRetryDelay, _clock, timeout.Token);
            }
        }
    }

    private async Task RenewAsync()
    {
        try
        {
            while (true)
            {
                await Task.Delay(_policy.LeaseRenewalInterval, _clock, _stop.Token);
                using var timeout = new CancellationTokenSource(_policy.LeaseRenewalTimeout, _clock);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, _stop.Token);
                await MutateAsync(token => _lease.RenewAsync(_policy.LeaseDuration, token), linked.Token);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Notification {NotificationId}: lease renewal failed; stopping work because ownership is no longer assured", _lease.NotificationId);
            _lost.Cancel();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await _renewal;
        _work.Dispose(); _stop.Dispose(); _lost.Dispose(); _gate.Dispose();
    }
}
