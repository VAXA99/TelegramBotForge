using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Telegram.Bot.Requests;
using Telegram.Bot.Requests.Abstractions;
using TelegramBotForge.Broadcasting;
using TelegramBotForge.Configurations;
using TelegramBotForge.Hosting;
using TelegramBotForge.Results;
using TelegramBotForge.Telemetry;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;
using Xunit.Abstractions;

namespace TelegramBotForge.Tests;

[CollectionDefinition("Deletion scheduler", DisableParallelization = true)]
public sealed class DeletionSchedulerCollection { }

[Collection("Deletion scheduler")]
public sealed class DeletionSchedulerTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Concurrent_producers_observe_one_capacity_and_every_accepted_receipt_is_processed()
    {
        var client = new CountingDeletionClient();
        using var scheduler = Create(client, TimeProvider.System, 128);
        var accepted = 0;
        var rejected = 0;
        Parallel.For(0, 10_000, index =>
        {
            try { scheduler.Schedule(new MessageDelivery(42, index, [], false), TimeSpan.Zero); Interlocked.Increment(ref accepted); }
            catch (InvalidOperationException) { Interlocked.Increment(ref rejected); }
        });
        Assert.Equal(128, accepted);
        Assert.Equal(9_872, rejected);
        Assert.Equal(128, scheduler.PendingCount);
        await scheduler.StartAsync(CancellationToken.None);
        await NotificationTests.Eventually(() => scheduler.PendingCount == 0);
        await scheduler.StopAsync(CancellationToken.None);
        Assert.Equal(accepted, client.Attempts);
    }

    [Fact]
    public async Task Active_deletion_counts_toward_capacity_and_shutdown_releases_pending_receipts()
    {
        var client = new CountingDeletionClient();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.BeforeDelete = async token => { entered.TrySetResult(); await Task.Delay(Timeout.InfiniteTimeSpan, token); };
        using var scheduler = Create(client, TimeProvider.System, 1);
        scheduler.Schedule(new MessageDelivery(42, 1, [], false), TimeSpan.Zero);
        await scheduler.StartAsync(CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, scheduler.PendingCount);
        Assert.Contains("MaxPendingDeletions", Assert.Throws<InvalidOperationException>(() =>
            scheduler.Schedule(new MessageDelivery(42, 2, [], false), TimeSpan.Zero)).Message);
        await scheduler.StopAsync(CancellationToken.None);
        Assert.Equal(0, scheduler.PendingCount);
        Assert.Equal(0, scheduler.PendingMessageIds);
        Assert.Equal(TimeSpan.Zero, scheduler.OldestAge);
        Assert.Contains("stopped", Assert.Throws<InvalidOperationException>(() =>
            scheduler.Schedule(new MessageDelivery(42, 3, [], false), TimeSpan.Zero)).Message);
    }

    [Fact]
    public async Task Message_id_capacity_bounds_large_receipts_and_is_released_after_processing()
    {
        var client = new CountingDeletionClient();
        using var scheduler = Create(client, TimeProvider.System, 10, 3);
        scheduler.Schedule(new MessageDelivery(42, 1, [2, 3], false), TimeSpan.Zero);
        Assert.Equal(1, scheduler.PendingCount);
        Assert.Equal(3, scheduler.PendingMessageIds);
        Assert.Contains("MaxPendingDeletionMessageIds", Assert.Throws<InvalidOperationException>(() =>
            scheduler.Schedule(new MessageDelivery(42, 4, [], false), TimeSpan.Zero)).Message);
        await scheduler.StartAsync(CancellationToken.None);
        await NotificationTests.Eventually(() => scheduler.PendingCount == 0);
        Assert.Equal(0, scheduler.PendingMessageIds);
        scheduler.Schedule(new MessageDelivery(42, 4, [5, 6], false), TimeSpan.Zero);
        await NotificationTests.Eventually(() => scheduler.PendingCount == 0);
        Assert.Equal(6, client.Attempts);
        Assert.Equal(0, scheduler.PendingMessageIds);
        Assert.Throws<InvalidOperationException>(() => scheduler.Schedule(new MessageDelivery(42, 7, [8, 9, 10], false), TimeSpan.Zero));
        Assert.Equal(0, scheduler.PendingCount);
        await scheduler.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_failed_deletion_does_not_block_other_message_ids_or_later_receipts()
    {
        var client = new CountingDeletionClient();
        var requests = 0;
        client.BeforeDelete = _ => ++requests == 1 ? throw new IOException("delete failed") : Task.CompletedTask;
        using var scheduler = Create(client, TimeProvider.System, 10);
        scheduler.Schedule(new MessageDelivery(42, 1, [1, 2, 2], false), TimeSpan.Zero);
        scheduler.Schedule(new MessageDelivery(42, 3, [], false), TimeSpan.Zero);
        await scheduler.StartAsync(CancellationToken.None);
        await NotificationTests.Eventually(() => scheduler.PendingCount == 0);
        await scheduler.StopAsync(CancellationToken.None);
        Assert.Equal(3, client.Attempts);
        Assert.Equal(0, scheduler.PendingMessageIds);
    }

    [Fact]
    public async Task Earlier_deadlines_wake_the_worker_and_oldest_age_includes_all_pending_receipts()
    {
        var clock = new ManualNotificationClock();
        var client = new CountingDeletionClient();
        using var scheduler = Create(client, clock, 10);
        scheduler.Schedule(new MessageDelivery(42, 1, [], false), TimeSpan.FromHours(2));
        await scheduler.StartAsync(CancellationToken.None);
        await NotificationTests.Eventually(() => clock.TimerCount == 1);
        clock.Advance(TimeSpan.FromMinutes(30));
        scheduler.Schedule(new MessageDelivery(42, 2, [], false), TimeSpan.Zero);
        await NotificationTests.Eventually(() => client.Attempts == 1 && scheduler.PendingCount == 1);
        Assert.Equal(TimeSpan.FromMinutes(30), scheduler.OldestAge);
        clock.Advance(TimeSpan.FromHours(2));
        await NotificationTests.Eventually(() => scheduler.PendingCount == 0);
        Assert.Equal(2, client.Attempts);
        Assert.Equal(TimeSpan.Zero, scheduler.OldestAge);
        await scheduler.StopAsync(CancellationToken.None);
        Assert.Equal(0, clock.TimerCount);
    }

    [Fact]
    public async Task Capacity_failure_preserves_confirmed_delivery_and_broadcast_never_resends_it()
    {
        await using var bot = TestBot.Create(configuration: new Dictionary<string, string?> { ["MaxPendingDeletions"] = "1" });
        var scheduler = bot.Services.GetRequiredService<MessageDeletionScheduler>();
        scheduler.Schedule(new MessageDelivery(42, 999, [], false), TimeSpan.FromHours(1));
        var observed = 0;
        var finalized = 0;
        var observerError = new IOException("delivery observer failed");
        var screen = Message.Create<FactoryView>(nameof(FactoryView.Home)).Paragraph("Delivered")
            .DeleteAfter(TimeSpan.FromHours(1))
            .OnDelivered((_, _) => { observed++; throw observerError; }).Finally(() => finalized++);
        var error = await Assert.ThrowsAsync<MessageDeliveryException>(() => bot.Services.GetRequiredService<IBotMessageSender>().SendAsync(42, screen));
        Assert.Equal(Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>()).ChatId.Identifier, error.Delivery.ChatId);
        Assert.True(error.Delivery.PrimaryMessageId > 0);
        Assert.Contains(error.Flatten().InnerExceptions, failure => failure.Message.Contains("MaxPendingDeletions"));
        Assert.Contains(observerError, error.Flatten().InnerExceptions);
        var report = await bot.Services.GetRequiredService<IBotBroadcaster>().SendAsync([43], screen);
        Assert.Equal(1, report.Sent);
        Assert.Empty(report.Remaining);
        Assert.Single(report.PostDeliveryErrors);
        Assert.Equal(2, bot.Telegram.RequestsOf<SendMessageRequest>().Count);
        Assert.Equal(2, observed);
        Assert.Equal(2, finalized);
        Assert.Equal(1, scheduler.PendingCount);
    }

    [Fact]
    public async Task Legacy_result_capacity_failure_retains_receipt_and_runs_delivery_observers_and_finalizers()
    {
        await using var bot = TestBot.Create(configuration: new Dictionary<string, string?> { ["MaxPendingDeletions"] = "1" });
        bot.Services.GetRequiredService<MessageDeletionScheduler>()
            .Schedule(new MessageDelivery(42, 999, [], false), TimeSpan.FromHours(1));
        var context = new BotContext(new Telegram.Bot.Types.Update
        {
            Message = new Telegram.Bot.Types.Message { Chat = new Telegram.Bot.Types.Chat { Id = 42 } }
        }, bot.Telegram, bot.Services, CancellationToken.None);
        MessageDelivery? observed = null;
        var finalized = 0;
        var result = new SendText("Already delivered").DeleteAfter(TimeSpan.FromHours(1))
            .OnDelivered((receipt, _) => { observed = receipt; return Task.CompletedTask; })
            .Finally(() => finalized++);
        var failure = await Assert.ThrowsAsync<MessageDeliveryException>(() =>
            new TelegramResultExecutor().ExecuteAsync(context, result, CancellationToken.None));
        Assert.Same(failure.Delivery, observed);
        Assert.Same(observed, Assert.Single(context.Deliveries));
        Assert.Equal(1, finalized);
        Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
    }

    [Fact]
    public void Pending_metrics_are_scoped_to_live_scheduler_instances_and_shutdown_is_observable()
    {
        var gauges = new List<(Instrument Instrument, double Value)>();
        var memory = new List<long>();
        var abandoned = 0L;
        var trackNewSchedulers = false;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, target) =>
        {
            if (instrument.Meter.Name == BotTelemetry.MeterName &&
                (trackNewSchedulers && instrument.Name.StartsWith("telegrambot.deletions") ||
                    instrument.Name == "telegrambot.deletions" || instrument.Name.StartsWith("telegrambot.memory")))
                target.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            if (instrument.Name.StartsWith("telegrambot.deletions") && instrument.Name != "telegrambot.deletions") gauges.Add((instrument, value));
            if (instrument.Name.StartsWith("telegrambot.memory")) memory.Add(value);
            if (instrument.Name == "telegrambot.deletions" && tags.ToArray().Any(tag => tag.Value?.ToString() == "abandoned"))
                abandoned += value;
        });
        listener.SetMeasurementEventCallback<double>((instrument, value, _, _) => gauges.Add((instrument, value)));
        listener.Start();
        trackNewSchedulers = true;
        var clock = new ManualNotificationClock();
        using var first = Create(new CountingDeletionClient(), clock, 10);
        using var second = Create(new CountingDeletionClient(), clock, 10);
        first.Schedule(new MessageDelivery(42, 1, [], false), TimeSpan.FromHours(1));
        second.Schedule(new MessageDelivery(43, 2, [], false), TimeSpan.FromHours(1));
        second.Schedule(new MessageDelivery(43, 3, [], false), TimeSpan.FromHours(1));
        clock.Advance(TimeSpan.FromSeconds(7));
        listener.RecordObservableInstruments();
        Assert.Equal(new[] { 1d, 2d }, gauges.Where(entry => entry.Instrument.Name == "telegrambot.deletions.pending").Select(entry => entry.Value).Order());
        Assert.All(gauges.Where(entry => entry.Instrument.Name == "telegrambot.deletions.oldest.age"), entry => Assert.Equal(7d, entry.Value));
        Assert.Equal(new[] { 1d, 2d }, gauges.Where(entry => entry.Instrument.Name == "telegrambot.deletions.message_ids.pending").Select(entry => entry.Value).Order());
        Assert.Equal(new[] { 4d, 8d }, gauges.Where(entry => entry.Instrument.Name == "telegrambot.deletions.payload.bytes").Select(entry => entry.Value).Order());
        Assert.Equal(2, memory.Count);
        Assert.All(memory, value => Assert.True(value > 0));
        first.Dispose();
        gauges.Clear();
        listener.RecordObservableInstruments();
        Assert.Equal(2d, Assert.Single(gauges, entry => entry.Instrument.Name == "telegrambot.deletions.pending").Value);
        Assert.Equal(1, abandoned);
        second.Dispose();
        Assert.Equal(3, abandoned);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void Capacity_configuration_is_validated(string capacity)
    {
        Assert.Contains("MaxPendingDeletions", Assert.Throws<OptionsValidationException>(() => TestBot.Create(
            configuration: new Dictionary<string, string?> { ["MaxPendingDeletions"] = capacity })).Message);
        Assert.Contains("MaxPendingDeletionMessageIds", Assert.Throws<OptionsValidationException>(() => TestBot.Create(
            configuration: new Dictionary<string, string?> { ["MaxPendingDeletionMessageIds"] = capacity })).Message);
    }

    [Fact]
    [Trait("Category", "Stress")]
    public async Task Sustained_concurrent_load_remains_bounded_and_drains_every_accepted_receipt()
    {
        var seconds = int.TryParse(Environment.GetEnvironmentVariable("TBF_DELETION_STRESS_SECONDS"), out var configured)
            ? Math.Clamp(configured, 1, 3600) : 1;
        var outstanding = new ConcurrentDictionary<int, byte>();
        var client = new CountingDeletionClient { Outstanding = outstanding };
        var deleteMilliseconds = int.TryParse(Environment.GetEnvironmentVariable("TBF_DELETION_STRESS_DELETE_MS"), out var delay)
            ? Math.Clamp(delay, 0, 100) : 0;
        if (deleteMilliseconds > 0) client.BeforeDelete = token => Task.Delay(deleteMilliseconds, token);
        using var scheduler = Create(client, TimeProvider.System, 1024);
        var delayGate = new object();
        var delayCount = 0L;
        var delayTotal = 0d;
        var delayMax = 0d;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, target) =>
        {
            if (instrument.Meter.Name == BotTelemetry.MeterName && instrument.Name == "telegrambot.deletions.delay")
                target.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((_, value, _, _) =>
        {
            lock (delayGate) { delayCount++; delayTotal += value; delayMax = Math.Max(delayMax, value); }
        });
        listener.Start();
        await scheduler.StartAsync(CancellationToken.None);
        var retainedBefore = GC.GetTotalMemory(true);
        var allocatedBefore = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        var accepted = 0L;
        var rejected = 0L;
        var sequence = 0;
        var peak = 0;
        var managedPeak = retainedBefore;
        var workingSetPeak = Environment.WorkingSet;
        var nextSample = TimeSpan.Zero;
        while (watch.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            Parallel.For(0, 1024, new ParallelOptions { MaxDegreeOfParallelism = 4 }, iteration =>
            {
                var messageId = Interlocked.Increment(ref sequence);
                Assert.True(outstanding.TryAdd(messageId, 0));
                try
                {
                    scheduler.Schedule(new MessageDelivery(42, messageId, [], false), TimeSpan.Zero);
                    Interlocked.Increment(ref accepted);
                }
                catch (InvalidOperationException)
                {
                    outstanding.TryRemove(messageId, out _);
                    Interlocked.Increment(ref rejected);
                }
                var count = scheduler.PendingCount;
                int observed;
                do { observed = Volatile.Read(ref peak); }
                while (count > observed && Interlocked.CompareExchange(ref peak, count, observed) != observed);
            });
            if (watch.Elapsed >= nextSample)
            {
                managedPeak = Math.Max(managedPeak, GC.GetTotalMemory(false));
                workingSetPeak = Math.Max(workingSetPeak, Environment.WorkingSet);
                output.WriteLine($"sampleSeconds={watch.Elapsed.TotalSeconds:F2}; pending={scheduler.PendingCount}; managedBytes={GC.GetTotalMemory(false)}; workingSetBytes={Environment.WorkingSet}");
                nextSample = watch.Elapsed + TimeSpan.FromSeconds(5);
            }
        }
        using var drainTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30 + deleteMilliseconds * 2));
        while (scheduler.PendingCount != 0) await Task.Delay(10, drainTimeout.Token);
        await scheduler.StopAsync(CancellationToken.None);
        Assert.True(accepted > 0);
        Assert.InRange(peak, 1, 1024);
        Assert.Equal(accepted, client.Attempts);
        Assert.Equal(0, client.UnexpectedReceipts);
        Assert.Empty(outstanding);
        Assert.Equal(0, scheduler.PendingCount);
        Assert.Equal(0, scheduler.PendingMessageIds);
        Assert.Equal(accepted, delayCount);
        output.WriteLine($"Elapsed={watch.Elapsed.TotalSeconds:F2}s; loadSeconds={seconds}; deleteDelayMs={deleteMilliseconds}; accepted={accepted}; rejected={rejected}; peak={peak}; pendingAfter={scheduler.PendingCount}; " +
            $"delayMeanMs={delayTotal / delayCount * 1000:F3}; delayMaxMs={delayMax * 1000:F3}; managedPeakBytes={managedPeak}; workingSetPeakBytes={workingSetPeak}; " +
            $"allocatedBytes={GC.GetTotalAllocatedBytes(true) - allocatedBefore}; retainedByteDelta={GC.GetTotalMemory(true) - retainedBefore}");
    }

    [Fact]
    [Trait("Category", "Stress")]
    public void Default_capacity_has_bounded_retention_during_repeated_far_future_overload()
    {
        var configuration = new TelegramBotConfiguration();
        using var scheduler = Create(new CountingDeletionClient(), TimeProvider.System,
            configuration.MaxPendingDeletions, configuration.MaxPendingDeletionMessageIds);
        var before = GC.GetTotalMemory(true);
        for (var index = 0; index < configuration.MaxPendingDeletions; index++)
            scheduler.Schedule(new MessageDelivery(42, index, [index + 1, index + 2], false), TimeSpan.FromHours(1));
        var retainedAtCapacity = GC.GetTotalMemory(true) - before;
        for (var index = 0; index < 10_000; index++)
            Assert.Throws<InvalidOperationException>(() => scheduler.Schedule(new MessageDelivery(43, index, [], false), TimeSpan.FromHours(1)));
        Assert.Equal(configuration.MaxPendingDeletions, scheduler.PendingCount);
        Assert.Equal(3L * configuration.MaxPendingDeletions, scheduler.PendingMessageIds);
        var retainedAfterOverflow = GC.GetTotalMemory(true) - before;
        scheduler.Dispose();
        Assert.Equal(0, scheduler.PendingMessageIds);
        output.WriteLine($"capacity={configuration.MaxPendingDeletions}; idsPerReceipt=3; rejected=10000; retainedAtCapacityBytes={retainedAtCapacity}; " +
            $"retainedAfterOverflowBytes={retainedAfterOverflow}; retainedAfterDisposeBytes={GC.GetTotalMemory(true) - before}");
    }

    private static MessageDeletionScheduler Create(CountingDeletionClient client, TimeProvider clock, int capacity, int messageIds = 1_000_000) =>
        new(client, clock, NullLogger<MessageDeletionScheduler>.Instance,
            Options.Create(new TelegramBotConfiguration { MaxPendingDeletions = capacity, MaxPendingDeletionMessageIds = messageIds }));

    private sealed class CountingDeletionClient() : DelegatingBotClient(new FakeTelegramBotClient())
    {
        private long _attempts;
        private int _unexpected;
        public long Attempts => Interlocked.Read(ref _attempts);
        public int UnexpectedReceipts => Volatile.Read(ref _unexpected);
        public ConcurrentDictionary<int, byte>? Outstanding { get; init; }
        public Func<CancellationToken, Task>? BeforeDelete { get; set; }
        public override async Task<TResponse> SendRequest<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
        {
            if (request is not DeleteMessageRequest deletion) return await Inner.SendRequest(request, cancellationToken);
            Interlocked.Increment(ref _attempts);
            if (BeforeDelete is not null) await BeforeDelete(cancellationToken);
            if (Outstanding is { } outstanding && !outstanding.TryRemove(deletion.MessageId, out _))
                Interlocked.Increment(ref _unexpected);
            return (TResponse)(object)true;
        }
    }
}
