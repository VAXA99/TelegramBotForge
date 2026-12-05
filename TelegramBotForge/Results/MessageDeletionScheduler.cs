using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using TelegramBotForge.Configurations;
using TelegramBotForge.Telemetry;

namespace TelegramBotForge.Results;

internal sealed class MessageDeletionScheduler : BackgroundService
{
    private readonly ITelegramBotClient _bot;
    private readonly TimeProvider _time;
    private readonly ILogger<MessageDeletionScheduler> _logger;
    private readonly int _capacity;
    private readonly int _messageIdCapacity;
    private readonly object _gate = new();
    private readonly LinkedList<PendingDeletion> _pending = new();
    private readonly PriorityQueue<LinkedListNode<PendingDeletion>, DateTimeOffset> _queue = new();
    private readonly Channel<bool> _changed = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite });
    private readonly Meter _metrics;
    private bool _closed;
    private long _pendingMessageIds;

    public MessageDeletionScheduler(ITelegramBotClient bot, TimeProvider time, ILogger<MessageDeletionScheduler> logger,
        IOptions<TelegramBotConfiguration>? options = null)
    {
        _bot = bot;
        _time = time;
        _logger = logger;
        var configuration = options?.Value ?? new TelegramBotConfiguration();
        _capacity = configuration.MaxPendingDeletions;
        _messageIdCapacity = configuration.MaxPendingDeletionMessageIds;
        if (_capacity < 1) throw new ArgumentOutOfRangeException(nameof(options), "MaxPendingDeletions must be positive.");
        if (_messageIdCapacity < 1) throw new ArgumentOutOfRangeException(nameof(options), "MaxPendingDeletionMessageIds must be positive.");
        _metrics = new Meter(BotTelemetry.MeterName);
        _metrics.CreateObservableGauge("telegrambot.deletions.pending", () => (long)PendingCount, "{receipt}", "Pending receipts, including active deletion.");
        _metrics.CreateObservableGauge("telegrambot.deletions.oldest.age", () => OldestAge.TotalSeconds, "s", "Age of the oldest pending deletion receipt.");
        _metrics.CreateObservableGauge("telegrambot.deletions.message_ids.pending", () => PendingMessageIds, "{id}", "Retained message IDs, including active deletion and repeated IDs.");
        _metrics.CreateObservableGauge("telegrambot.deletions.payload.bytes", () => PendingMessageIds * sizeof(int), "By", "Retained message ID payload, excluding queue and object overhead.");
    }

    internal int PendingCount { get { lock (_gate) return _pending.Count; } }
    internal long PendingMessageIds { get { lock (_gate) return _pendingMessageIds; } }

    internal TimeSpan OldestAge
    {
        get
        {
            lock (_gate)
                return _pending.First is { } first
                    ? TimeSpan.FromTicks(Math.Max(0, (_time.GetUtcNow() - first.Value.Enqueued).Ticks)) : TimeSpan.Zero;
        }
    }

    public void Schedule(MessageDelivery receipt, TimeSpan delay)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ResultLifecycleExtensions.ValidateDelay(delay);
        lock (_gate)
        {
            var messageIds = (long)receipt.AssociatedMessageIds.Count + 1;
            if (_closed || _pending.Count >= _capacity || messageIds > _messageIdCapacity - _pendingMessageIds)
            {
                BotTelemetry.DeletionEvents.Add(1, new KeyValuePair<string, object?>("outcome", "rejected"));
                throw new InvalidOperationException($"Delayed deletion was not scheduled for delivered message {receipt.PrimaryMessageId} in chat {receipt.ChatId}: " +
                    (_closed ? "the scheduler has stopped." : _pending.Count >= _capacity
                        ? $"MaxPendingDeletions ({_capacity}) was reached."
                        : $"MaxPendingDeletionMessageIds ({_messageIdCapacity}) was reached."));
            }
            var now = _time.GetUtcNow();
            var pending = _pending.AddLast(new PendingDeletion(receipt.ChatId, receipt.PrimaryMessageId,
                receipt.AssociatedMessageIds, now, now + delay));
            _queue.Enqueue(pending, pending.Value.Due);
            _pendingMessageIds += messageIds;
        }
        BotTelemetry.DeletionEvents.Add(1, new KeyValuePair<string, object?>("outcome", "scheduled"));
        _changed.Writer.TryWrite(true);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                while (_changed.Reader.TryRead(out _)) { }
                LinkedListNode<PendingDeletion>? ready = null;
                var delay = Timeout.InfiniteTimeSpan;
                lock (_gate)
                {
                    if (_queue.TryPeek(out _, out var due))
                    {
                        var remaining = due - _time.GetUtcNow();
                        if (remaining <= TimeSpan.Zero) ready = _queue.Dequeue();
                        else delay = remaining;
                    }
                }
                if (ready is not null)
                {
                    await DeletePendingAsync(ready, stoppingToken);
                    continue;
                }
                using var wake = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var incoming = _changed.Reader.WaitToReadAsync(wake.Token).AsTask();
                var timer = Task.Delay(delay, _time, wake.Token);
                try { await await Task.WhenAny(incoming, timer); }
                finally { await wake.CancelAsync(); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally { Abandon(); }
    }

    private async Task DeletePendingAsync(LinkedListNode<PendingDeletion> pending, CancellationToken ct)
    {
        var deletion = pending.Value;
        var outcome = "completed";
        BotTelemetry.DeletionDelay.Record(Math.Max(0, (_time.GetUtcNow() - pending.Value.Due).TotalSeconds));
        try
        {
            foreach (var messageId in deletion.AssociatedMessageIds.Prepend(deletion.PrimaryMessageId).Distinct())
            {
                try { await DeleteAsync(_bot, deletion.ChatId, messageId, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { outcome = "cancelled"; throw; }
                catch (Exception exception)
                {
                    outcome = "failed";
                    _logger.LogWarning(exception, "Could not delete expired message {MessageId} in chat {ChatId}", messageId, deletion.ChatId);
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                if (pending.List is not null)
                {
                    _pending.Remove(pending);
                    _pendingMessageIds -= (long)deletion.AssociatedMessageIds.Count + 1;
                    BotTelemetry.DeletionEvents.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
                }
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_gate) _closed = true;
        await base.StopAsync(cancellationToken);
        Abandon();
    }

    public override void Dispose()
    {
        base.Dispose();
        Abandon();
        _metrics.Dispose();
    }

    private void Abandon()
    {
        int count;
        lock (_gate)
        {
            _closed = true;
            count = _pending.Count;
            _queue.Clear();
            _queue.TrimExcess();
            _pending.Clear();
            _pendingMessageIds = 0;
        }
        if (count == 0) return;
        BotTelemetry.DeletionEvents.Add(count, new KeyValuePair<string, object?>("outcome", "abandoned"));
        _logger.LogWarning("Stopped delayed deletion with {PendingDeletions} unfinished receipts; in-memory schedules do not survive restart", count);
    }

    internal static async Task DeleteAsync(ITelegramBotClient bot, long chatId, int messageId, CancellationToken ct)
    {
        try { await bot.DeleteMessage(chatId, messageId, cancellationToken: ct); }
        catch (ApiRequestException exception) when (exception.ErrorCode == 400 &&
            exception.Message.Contains("message to delete not found", StringComparison.OrdinalIgnoreCase)) { }
    }

    private sealed record PendingDeletion(long ChatId, int PrimaryMessageId, IReadOnlyList<int> AssociatedMessageIds,
        DateTimeOffset Enqueued, DateTimeOffset Due);
}
