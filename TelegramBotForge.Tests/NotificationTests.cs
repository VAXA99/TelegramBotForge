using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using TelegramBotForge.Hosting;
using TelegramBotForge.Media;
using TelegramBotForge.Middleware;
using TelegramBotForge.Notifications;
using TelegramBotForge.Results;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Tests;

public sealed record TestNotification(string Name, string Mode = "sync");

public sealed class NotificationProbe
{
    public ConcurrentQueue<TestNotificationLease> Jobs { get; } = [];
    public ConcurrentQueue<string> Events { get; } = [];
    public ConcurrentBag<(BotContext Context, ViewData Data)> Contexts { get; } = [];
    public ConcurrentBag<NotificationScopedService> Scopes { get; } = [];
    public TaskCompletionSource Preparing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Screens;
    public int Handlers;
    public int Claims;
    public bool WaitOnEmpty { get; set; }
    public TaskCompletionSource WaitingForJob { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public sealed class NotificationScopedService(NotificationProbe probe) : IAsyncDisposable
{
    public bool Disposed { get; private set; }
    public ValueTask DisposeAsync()
    {
        Disposed = true;
        probe.Scopes.Add(this);
        probe.Events.Enqueue("scope disposed");
        return ValueTask.CompletedTask;
    }
}

public sealed class NotificationTestQueue(NotificationProbe probe, NotificationQueueContext settings,
    NotificationScopedService lifetime) : INotificationQueue<TestNotification>, IAsyncDisposable
{
    private bool _disposed;
    public async Task<INotificationLease<TestNotification>?> TakeAsync(CancellationToken ct)
    {
        Assert.Equal("test", settings.PolicyName);
        Assert.True(settings.Policy.LeaseDuration > TimeSpan.Zero);
        Assert.False(lifetime.Disposed);
        Interlocked.Increment(ref probe.Claims);
        if (!probe.Jobs.TryDequeue(out var lease))
        {
            if (probe.WaitOnEmpty)
            {
                probe.WaitingForJob.TrySetResult();
                await probe.Continue.Task.WaitAsync(ct);
            }
            return null;
        }
        lease.CheckScope = () => { Assert.False(_disposed); Assert.False(lifetime.Disposed); };
        return lease;
    }
    public ValueTask DisposeAsync()
    {
        _disposed = true;
        probe.Events.Enqueue("queue disposed");
        return ValueTask.CompletedTask;
    }
}

[Notification(typeof(TestNotification)), DeliveryPolicy("test")]
public sealed class NotificationTestController(NotificationProbe probe, NotificationTestView view,
    NotificationScopedService lifetime) : NotificationController
{
    public async Task<IBotResult?> Handle(TestNotification notification, CancellationToken ct)
    {
        Interlocked.Increment(ref probe.Handlers);
        Assert.False(lifetime.Disposed);
        Assert.Null(Context.Message);
        Assert.Null(Context.From);
        Assert.Null(Context.UserId);
        Assert.Null(Context.State);
        Assert.Same(Context, Context.Services.GetRequiredService<BotContext>());
        Assert.False(ViewData.TryGet<TestNotification>("notification", out _));
        probe.Contexts.Add((Context, ViewData));
        probe.Events.Enqueue("handle " + notification.Name);
        if (notification.Mode == "prepare.wait")
        {
            probe.Preparing.TrySetResult();
            await probe.Continue.Task.WaitAsync(ct);
        }
        if (notification.Mode == "prepare.throw") throw new IOException("preparation temporarily unavailable");
        if (notification.Mode == "skip") return null;
        ViewData.Set("notification", notification);
        await Task.Yield();
        var result = notification.Mode switch
        {
            "task" => Notify(42, view.TaskScreen),
            "value" => Notify(42, view.ValueScreen),
            _ => Notify(42, view.Screen)
        };
        Assert.DoesNotContain("screen " + notification.Name, probe.Events);
        probe.Events.Enqueue("prepared " + notification.Name);
        if (notification.Mode == "double") return result.Then(Notify(43, view.Screen));
        if (notification.Mode == "multi") return result.Then(result);
        if (notification.Mode == "discard") return null;
        if (notification.Mode == "delete-input") result = result.DeleteInput();
        return result.OnDelivered((_, _) =>
        {
            probe.Events.Enqueue("result delivered");
            return Task.CompletedTask;
        }).Finally(() =>
        {
            Assert.False(lifetime.Disposed);
            Assert.Same(ViewData, Context.Services.GetRequiredService<ViewData>());
            probe.Events.Enqueue("result finally");
            if (notification.Mode == "finalizer.throw") throw new IOException("optional finalizer failed");
        });
    }
}

public sealed class NotificationTestView(NotificationProbe probe, NotificationScopedService lifetime) : View
{
    public Message Screen() => Build(Message());
    public async Task<Message> TaskScreen() { await Task.Yield(); return Build(Message()); }
    public async ValueTask<Message> ValueScreen() { await Task.Yield(); return Build(Message()); }

    private Message Build(Message message)
    {
        Interlocked.Increment(ref probe.Screens);
        var notification = ViewData.Get<TestNotification>("notification");
        Assert.False(lifetime.Disposed);
        Assert.Null(Context.From);
        Assert.Null(Context.Message);
        Assert.Null(Context.Chat);
        Assert.Equal(42, Context.ChatId);
        probe.Contexts.Add((Context, ViewData));
        probe.Events.Enqueue("screen " + notification.Name);
        if (notification.Mode == "screen.throw") throw new ArgumentException("bad screen");
        if (notification.Mode == "partial") message = message.Photo(MediaFile.FromFileId(MediaType.Photo, "photo-id"));
        return message.Heading(notification.Name).OnDelivered((_, _) =>
        {
            probe.Events.Enqueue("message delivered");
            if (notification.Mode == "callback.throw") throw new IOException("optional callback failed");
            return Task.CompletedTask;
        }).Finally(() =>
        {
            Assert.False(lifetime.Disposed);
            probe.Events.Enqueue("message finally");
        });
    }
}

public sealed class NotificationForbiddenMiddleware : IBotMiddleware
{
    public Task<IBotResult?> InvokeAsync(BotContext context, BotNext next, CancellationToken ct) =>
        throw new InvalidOperationException("Incoming-update middleware must not run for notifications.");
}

public sealed class TestNotificationLease(TestNotification payload, NotificationProbe probe) : INotificationLease<TestNotification>
{
    public string NotificationId => Payload.Name;
    public TestNotification Payload { get; } = payload;
    public int AttemptCount { get; init; } = 1;
    public NotificationAttemptState State { get; set; }
    public MessageDelivery? Delivery { get; set; }
    public string? Outcome { get; private set; }
    public DeliveryFailure? Failure { get; private set; }
    public DateTimeOffset? RetryAt { get; private set; }
    public bool Disposed { get; private set; }
    public bool Lost { get; set; }
    public bool LoseOnRenew { get; set; }
    public bool LoseOnSave { get; set; }
    public bool StallRenew { get; set; }
    public int SaveFailures { get; set; }
    public int CompleteFailures { get; set; }
    public int SaveCalls { get; private set; }
    public int Renewals { get; private set; }
    public Action? CheckScope { get; set; }
    public TaskCompletionSource SaveAttempted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Renewed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private void Check(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        CheckScope?.Invoke();
        Assert.False(Disposed);
        if (Lost) throw new NotificationLeaseLostException(NotificationId);
    }
    public Task MarkSendingAsync(CancellationToken ct)
    {
        Check(ct); State = NotificationAttemptState.Sending;
        probe.Events.Enqueue("sending");
        return Task.CompletedTask;
    }
    public Task SaveDeliveryAsync(MessageDelivery delivery, CancellationToken ct)
    {
        Check(ct); SaveCalls++;
        SaveAttempted.TrySetResult();
        if (LoseOnSave) { Lost = true; throw new NotificationLeaseLostException(NotificationId); }
        if (SaveFailures-- > 0) throw new IOException("receipt store temporarily unavailable");
        Delivery = delivery; State = NotificationAttemptState.Delivered;
        probe.Events.Enqueue("saved");
        return Task.CompletedTask;
    }
    public Task CompleteAsync(CancellationToken ct)
    {
        Check(ct);
        if (CompleteFailures-- > 0) throw new IOException("completion store temporarily unavailable");
        Outcome = "complete"; probe.Events.Enqueue("complete");
        return Task.CompletedTask;
    }
    public Task RetryAsync(DateTimeOffset availableAt, DeliveryFailure failure, CancellationToken ct)
    {
        Check(ct); Outcome = "retry"; Failure = failure; RetryAt = availableAt;
        return Task.CompletedTask;
    }
    public Task HoldAsync(DeliveryFailure failure, CancellationToken ct)
    {
        Check(ct); Outcome = "hold"; Failure = failure;
        return Task.CompletedTask;
    }
    public Task FailAsync(DeliveryFailure failure, CancellationToken ct)
    {
        Check(ct); Outcome = "failed"; Failure = failure;
        return Task.CompletedTask;
    }
    public async Task RenewAsync(TimeSpan duration, CancellationToken ct)
    {
        Check(ct); Renewals++; Renewed.TrySetResult();
        if (LoseOnRenew) { Lost = true; throw new NotificationLeaseLostException(NotificationId); }
        if (StallRenew) await probe.Continue.Task.WaitAsync(ct);
    }
    public ValueTask DisposeAsync()
    {
        CheckScope?.Invoke(); Disposed = true;
        probe.Events.Enqueue("lease disposed");
        return ValueTask.CompletedTask;
    }
}

public sealed class NotificationTests
{
    private static BotTestHost Create(NotificationProbe probe, ManualNotificationClock? clock = null,
        Action<NotificationPolicy>? policy = null, bool forbidMiddleware = false) => TestBot.Create(services =>
        {
            services.AddSingleton(probe);
            services.AddScoped<NotificationScopedService>();
            services.AddScoped<INotificationQueue<TestNotification>, NotificationTestQueue>();
            if (clock is not null) services.AddSingleton<TimeProvider>(clock);
        }, builder =>
        {
            builder.Notifications(options => options.Policy("test", configured => policy?.Invoke(configured)));
            if (forbidMiddleware) builder.UseMiddleware<NotificationForbiddenMiddleware>();
        });

    private static Task<bool> Run(BotTestHost bot, CancellationToken ct = default) =>
        Assert.Single(bot.Services.GetRequiredService<NotificationRegistry>().Handlers).RunOnceAsync(bot.Services, ct);

    private static TestNotificationLease Add(NotificationProbe probe, string mode = "sync", int attempt = 1)
    {
        var lease = new TestNotificationLease(new TestNotification("job-" + Guid.NewGuid().ToString("N"), mode), probe) { AttemptCount = attempt };
        probe.Jobs.Enqueue(lease);
        return lease;
    }

    [Theory]
    [InlineData("sync")]
    [InlineData("task")]
    [InlineData("value")]
    [InlineData("delete-input")]
    public async Task Deferred_screens_share_context_and_data_and_use_the_existing_result_lifecycle(string mode)
    {
        var probe = new NotificationProbe();
        var lease = Add(probe, mode);
        await using var bot = Create(probe, forbidMiddleware: true);
        Assert.True(await Run(bot));
        Assert.Equal("complete", lease.Outcome);
        Assert.NotNull(lease.Delivery);
        Assert.Equal(42, Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>()).ChatId.Identifier);
        Assert.Equal(1, probe.Screens);
        var entries = probe.Contexts.ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Same(entries[0].Context, entries[1].Context);
        Assert.Same(entries[0].Data, entries[1].Data);
        var events = probe.Events.ToArray();
        Assert.True(Array.IndexOf(events, "prepared " + lease.NotificationId) < Array.IndexOf(events, "screen " + lease.NotificationId));
        Assert.True(Array.IndexOf(events, "sending") < Array.IndexOf(events, "saved"));
        Assert.True(Array.IndexOf(events, "saved") < Array.IndexOf(events, "message delivered"));
        Assert.True(Array.IndexOf(events, "result finally") < Array.IndexOf(events, "lease disposed"));
        Assert.True(Array.IndexOf(events, "lease disposed") < Array.IndexOf(events, "queue disposed"));
        Assert.True(Assert.Single(probe.Scopes).Disposed);
    }

    [Fact]
    public async Task Null_skips_without_rendering_or_starting_delivery()
    {
        var probe = new NotificationProbe();
        var lease = Add(probe, "skip");
        await using var bot = Create(probe);
        await Run(bot);
        Assert.Equal("complete", lease.Outcome);
        Assert.Equal(NotificationAttemptState.Preparing, lease.State);
        Assert.Equal(0, probe.Screens);
        Assert.Empty(bot.Telegram.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Jobs_have_distinct_empty_data_and_scopes(bool parallel)
    {
        var probe = new NotificationProbe();
        var first = Add(probe);
        var second = Add(probe);
        await using var bot = Create(probe);
        if (parallel) await Task.WhenAll(Run(bot), Run(bot));
        else { await Run(bot); await Run(bot); }
        Assert.Equal("complete", first.Outcome);
        Assert.Equal("complete", second.Outcome);
        Assert.Equal(2, probe.Contexts.Select(entry => entry.Context).Distinct().Count());
        Assert.Equal(2, probe.Contexts.Select(entry => entry.Data).Distinct().Count());
        Assert.All(probe.Scopes, scoped => Assert.True(scoped.Disposed));
    }

    [Theory]
    [InlineData("double")]
    [InlineData("multi")]
    [InlineData("discard")]
    public async Task Multiple_or_discarded_Notify_results_fail_before_any_send(string mode)
    {
        var probe = new NotificationProbe();
        var lease = Add(probe, mode);
        await using var bot = Create(probe);
        await Run(bot);
        Assert.Equal("failed", lease.Outcome);
        Assert.Equal(DeliveryFailureKind.InvalidRequest, lease.Failure!.Kind);
        Assert.Contains("Notify", lease.Failure.Message);
        Assert.Empty(bot.Telegram.Requests);
    }

    [Theory]
    [InlineData("prepare.throw", "retry")]
    [InlineData("screen.throw", "failed")]
    public async Task Failure_before_sending_does_not_become_unknown(string mode, string outcome)
    {
        var clock = new ManualNotificationClock();
        var probe = new NotificationProbe();
        var lease = Add(probe, mode);
        await using var bot = Create(probe, clock);
        await Run(bot);
        Assert.Equal(outcome, lease.Outcome);
        Assert.NotEqual(DeliveryFailureKind.UnknownDelivery, lease.Failure!.Kind);
        Assert.Equal(NotificationAttemptState.Preparing, lease.State);
        if (outcome == "retry") Assert.Equal(clock.GetUtcNow() + TimeSpan.FromSeconds(5), lease.RetryAt);
        Assert.Empty(bot.Telegram.Requests);
    }

    [Theory]
    [InlineData(1, "retry")]
    [InlineData(5, "failed")]
    public async Task Rate_limits_honor_RetryAfter_and_attempt_limit(int attempt, string outcome)
    {
        var clock = new ManualNotificationClock();
        var probe = new NotificationProbe();
        var lease = Add(probe, attempt: attempt);
        await using var bot = Create(probe, clock);
        bot.Telegram.Handle<SendMessageRequest>(_ => throw new ApiRequestException("Too Many Requests", 429, new ResponseParameters { RetryAfter = 7200 }));
        await Run(bot);
        Assert.Equal(outcome, lease.Outcome);
        Assert.Equal(DeliveryFailureKind.RateLimited, lease.Failure!.Kind);
        if (outcome == "retry") Assert.Equal(clock.GetUtcNow().AddHours(2), lease.RetryAt);
        else Assert.Contains("5/5", lease.Failure.Message);
    }

    [Theory]
    [InlineData(UnknownDeliveryPolicy.Retry, "retry")]
    [InlineData(UnknownDeliveryPolicy.Hold, "hold")]
    public async Task Unconfirmed_transport_failures_use_the_selected_unknown_policy(UnknownDeliveryPolicy policy, string outcome)
    {
        var probe = new NotificationProbe();
        var lease = Add(probe);
        await using var bot = Create(probe, policy: configured => configured.UnknownDelivery = policy);
        bot.Telegram.Handle<SendMessageRequest>(_ => throw new HttpRequestException("connection lost after request"));
        await Run(bot);
        Assert.Equal(outcome, lease.Outcome);
        Assert.Equal(DeliveryFailureKind.UnknownDelivery, lease.Failure!.Kind);
        Assert.Null(lease.Delivery);
    }

    [Theory]
    [InlineData(UnknownDeliveryPolicy.Retry, "retry")]
    [InlineData(UnknownDeliveryPolicy.Hold, "hold")]
    public async Task Recovered_Sending_without_receipt_never_reinvokes_handler(UnknownDeliveryPolicy policy, string outcome)
    {
        var probe = new NotificationProbe();
        var lease = Add(probe);
        lease.State = NotificationAttemptState.Sending;
        await using var bot = Create(probe, policy: configured => configured.UnknownDelivery = policy);
        await Run(bot);
        Assert.Equal(outcome, lease.Outcome);
        Assert.Equal(0, probe.Handlers);
        Assert.Empty(bot.Telegram.Requests);
    }

    [Theory]
    [InlineData(UnknownDeliveryPolicy.Retry, "retry")]
    [InlineData(UnknownDeliveryPolicy.Hold, "hold")]
    public async Task Cancellation_during_a_started_request_persists_the_unknown_outcome(UnknownDeliveryPolicy policy, string outcome)
    {
        var probe = new NotificationProbe();
        var lease = Add(probe);
        await using var bot = Create(probe, policy: configured => configured.UnknownDelivery = policy);
        using var cancellation = new CancellationTokenSource();
        bot.Telegram.Handle<SendMessageRequest>(_ =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });
        await Run(bot, cancellation.Token);
        Assert.Equal(outcome, lease.Outcome);
        Assert.Equal(DeliveryFailureKind.UnknownDelivery, lease.Failure!.Kind);
        Assert.True(lease.Disposed);
    }

    [Fact]
    public async Task Exhausted_preparation_is_retained_as_a_terminal_failure_without_invoking_the_handler()
    {
        var probe = new NotificationProbe();
        var lease = Add(probe, attempt: 6);
        await using var bot = Create(probe);
        await Run(bot);
        Assert.Equal("failed", lease.Outcome);
        Assert.Contains("MaxAttempts", lease.Failure!.Message);
        Assert.Equal(0, probe.Handlers);
        Assert.Empty(bot.Telegram.Requests);
    }

    [Theory]
    [InlineData(400, "Bad Request: can't parse entities", DeliveryFailureKind.InvalidRequest)]
    [InlineData(403, "Forbidden: bot was blocked", DeliveryFailureKind.UnreachableRecipient)]
    public async Task Permanent_rejections_are_retained_without_scheduling_retries(int status, string message, DeliveryFailureKind expected)
    {
        var probe = new NotificationProbe();
        var lease = Add(probe);
        await using var bot = Create(probe);
        bot.Telegram.Handle<SendMessageRequest>(_ => throw new ApiRequestException(message, status));
        await Run(bot);
        Assert.Equal("failed", lease.Outcome);
        Assert.Equal(expected, lease.Failure!.Kind);
        Assert.Null(lease.Delivery);
        Assert.Null(lease.RetryAt);
    }

    [Fact]
    public async Task Recovered_confirmed_delivery_only_retries_completion_even_after_max_attempts()
    {
        var clock = new ManualNotificationClock();
        var probe = new NotificationProbe();
        var lease = Add(probe, attempt: 50);
        lease.State = NotificationAttemptState.Delivered;
        lease.Delivery = new MessageDelivery(42, 17, [12, 13], false);
        lease.CompleteFailures = 1;
        await using var bot = Create(probe, clock);
        var processing = Run(bot);
        await Eventually(() => clock.TimerCount >= 3);
        clock.Advance(TimeSpan.FromSeconds(1));
        await processing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("complete", lease.Outcome);
        Assert.Equal(17, lease.Delivery.PrimaryMessageId);
        Assert.Equal(0, probe.Handlers);
        Assert.Empty(bot.Telegram.Requests);
    }

    [Fact]
    public async Task Receipt_persistence_is_retried_before_optional_callbacks_without_resending()
    {
        var clock = new ManualNotificationClock();
        var probe = new NotificationProbe();
        var lease = Add(probe);
        lease.SaveFailures = 1;
        await using var bot = Create(probe, clock);
        var processing = Run(bot);
        await lease.SaveAttempted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.DoesNotContain("message delivered", probe.Events);
        await Eventually(() => clock.TimerCount >= 3);
        clock.Advance(TimeSpan.FromSeconds(1));
        await processing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, lease.SaveCalls);
        Assert.Equal("complete", lease.Outcome);
        Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
        Assert.Contains("message delivered", probe.Events);
    }

    [Theory]
    [InlineData("callback.throw")]
    [InlineData("finalizer.throw")]
    public async Task Optional_post_delivery_errors_complete_the_job_without_resend(string mode)
    {
        var probe = new NotificationProbe();
        var lease = Add(probe, mode);
        await using var bot = Create(probe);
        await Run(bot);
        Assert.Equal("complete", lease.Outcome);
        Assert.NotNull(lease.Delivery);
        Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
        Assert.Contains("result finally", probe.Events);
    }

    [Fact]
    public async Task Partial_multi_request_message_is_unknown_and_not_a_complete_delivery()
    {
        var probe = new NotificationProbe();
        var lease = Add(probe, "partial");
        await using var bot = Create(probe);
        bot.Telegram.Handle<SendMessageRequest>(_ => throw new ApiRequestException("invalid text", 400));
        await Run(bot);
        Assert.Single(bot.Telegram.RequestsOf<SendPhotoRequest>());
        Assert.Equal("hold", lease.Outcome);
        Assert.True(lease.Failure!.PartialDelivery);
        Assert.Single(lease.Failure.ConfirmedMessageIds);
        Assert.Equal(DeliveryFailureKind.UnknownDelivery, lease.Failure.Kind);
        Assert.Null(lease.Delivery);
    }

    [Fact]
    public async Task Lease_is_renewed_during_preparation_and_loss_cancels_before_sending()
    {
        var clock = new ManualNotificationClock();
        var probe = new NotificationProbe();
        var lease = Add(probe, "prepare.wait");
        lease.LoseOnRenew = true;
        await using var bot = Create(probe, clock);
        var processing = Run(bot);
        await probe.Preparing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromMinutes(1));
        await processing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, lease.Renewals);
        Assert.Null(lease.Outcome);
        Assert.True(lease.Disposed);
        Assert.True(Assert.Single(probe.Scopes).Disposed);
        Assert.Empty(bot.Telegram.Requests);
    }

    [Fact]
    public async Task Successful_renewal_keeps_the_same_attempt_and_data_alive()
    {
        var clock = new ManualNotificationClock();
        var probe = new NotificationProbe();
        var lease = Add(probe, "prepare.wait");
        await using var bot = Create(probe, clock);
        var processing = Run(bot);
        await probe.Preparing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromMinutes(1));
        await lease.Renewed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        probe.Continue.TrySetResult();
        await processing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("complete", lease.Outcome);
        Assert.Equal(1, lease.Renewals);
    }

    [Fact]
    public async Task Cancellation_disposes_the_attempt_and_keeps_unsent_preparation_recoverable()
    {
        var probe = new NotificationProbe();
        var lease = Add(probe, "prepare.wait");
        await using var bot = Create(probe);
        using var cancellation = new CancellationTokenSource();
        var processing = Run(bot, cancellation.Token);
        await probe.Preparing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await processing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(lease.Disposed);
        Assert.Null(lease.Outcome);
        Assert.True(Assert.Single(probe.Scopes).Disposed);
        Assert.Empty(bot.Telegram.Requests);
    }

    [Fact]
    public async Task Shutdown_does_not_cancel_receipt_persistence_or_completion_immediately()
    {
        var probe = new NotificationProbe();
        var lease = Add(probe);
        await using var bot = Create(probe);
        using var cancellation = new CancellationTokenSource();
        bot.Telegram.Handle<SendMessageRequest>(_ =>
        {
            cancellation.Cancel();
            return new Telegram.Bot.Types.Message { Id = 99, Chat = new Chat { Id = 42 } };
        });
        await Run(bot, cancellation.Token);
        Assert.Equal("complete", lease.Outcome);
        Assert.Equal(99, lease.Delivery!.PrimaryMessageId);
    }

    [Fact]
    public async Task Losing_lease_while_saving_never_schedules_another_send()
    {
        var probe = new NotificationProbe();
        var lease = Add(probe);
        lease.LoseOnSave = true;
        await using var bot = Create(probe);
        await Run(bot);
        Assert.Equal(NotificationAttemptState.Sending, lease.State);
        Assert.Null(lease.Outcome);
        Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
    }

    [Fact]
    public async Task Receipt_persistence_has_a_bounded_budget_and_leaves_Sending_for_recovery_if_storage_never_recovers()
    {
        var clock = new ManualNotificationClock();
        var probe = new NotificationProbe();
        var lease = Add(probe);
        lease.SaveFailures = int.MaxValue;
        await using var bot = Create(probe, clock, configured => configured.CompletionTimeout = TimeSpan.FromSeconds(3));
        var processing = Run(bot);
        await Eventually(() => lease.SaveCalls == 1 && clock.TimerCount >= 3);
        clock.Advance(TimeSpan.FromSeconds(3));
        await Eventually(() => lease.SaveCalls >= 2 && clock.TimerCount >= 3);
        clock.Advance(TimeSpan.FromSeconds(3));
        var failure = await Assert.ThrowsAsync<MessageDeliveryException>(() => processing.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains(failure.Flatten().InnerExceptions, exception => exception is OperationCanceledException);
        Assert.Equal(NotificationAttemptState.Sending, lease.State);
        Assert.Null(lease.Outcome);
        Assert.True(lease.Disposed);
        Assert.True(Assert.Single(probe.Scopes).Disposed);
        Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
        Assert.DoesNotContain("message delivered", probe.Events);
    }

    [Fact]
    public async Task Renewal_timeout_stops_preparation_when_ownership_cannot_be_assured()
    {
        var clock = new ManualNotificationClock();
        var probe = new NotificationProbe();
        var lease = Add(probe, "prepare.wait");
        lease.StallRenew = true;
        await using var bot = Create(probe, clock);
        var processing = Run(bot);
        await probe.Preparing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromMinutes(1));
        await lease.Renewed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromSeconds(10));
        await processing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(lease.Outcome);
        Assert.True(lease.Disposed);
        Assert.Empty(bot.Telegram.Requests);
    }

    [Fact]
    public async Task Waiting_adapters_are_not_polled_and_are_cancelled_and_disposed_at_shutdown()
    {
        var clock = new ManualNotificationClock();
        var probe = new NotificationProbe { WaitOnEmpty = true };
        await using var bot = Create(probe, clock);
        var worker = Assert.Single(bot.Services.GetServices<IHostedService>().OfType<NotificationWorker>());
        await worker.StartAsync(CancellationToken.None);
        await probe.WaitingForJob.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, probe.Claims);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await worker.StopAsync(timeout.Token);
        Assert.True(Assert.Single(probe.Scopes).Disposed);
        Assert.Contains("queue disposed", probe.Events);
    }

    [Fact]
    public async Task Hosted_worker_survives_a_failed_job_and_polls_only_after_null()
    {
        var clock = new ManualNotificationClock();
        var probe = new NotificationProbe();
        var failed = Add(probe, "screen.throw");
        var good = Add(probe);
        await using var bot = Create(probe, clock, configured => configured.BatchSize = 1);
        var worker = Assert.Single(bot.Services.GetServices<IHostedService>().OfType<NotificationWorker>());
        await worker.StartAsync(CancellationToken.None);
        await Eventually(() => good.Outcome == "complete" && probe.Claims == 3);
        Assert.Equal("failed", failed.Outcome);
        var next = Add(probe);
        Assert.Equal(3, probe.Claims);
        clock.Advance(TimeSpan.FromSeconds(2));
        await Eventually(() => next.Outcome == "complete");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await worker.StopAsync(timeout.Token);
    }

    [Theory]
    [InlineData(400, "Bad Request: can't parse entities", DeliveryFailureKind.InvalidRequest)]
    [InlineData(400, "Bad Request: chat not found", DeliveryFailureKind.UnreachableRecipient)]
    [InlineData(403, "Forbidden: bot was blocked", DeliveryFailureKind.UnreachableRecipient)]
    [InlineData(429, "Too Many Requests", DeliveryFailureKind.RateLimited)]
    [InlineData(500, "Internal Server Error", DeliveryFailureKind.Transient)]
    public void Error_classification_is_shared_with_broadcasts(int status, string message, DeliveryFailureKind expected)
    {
        var error = new ApiRequestException(message, status);
        Assert.Equal(expected, DeliveryErrors.Classify(error).Kind);
        Assert.Equal(expected == DeliveryFailureKind.UnreachableRecipient, Broadcasting.TelegramBotBroadcaster.IsUnreachable(error));
    }

    [Fact]
    public void Retry_calculation_saturates_without_overflow_and_does_not_cap_Telegram_deadlines()
    {
        var policy = new NotificationPolicy { InitialRetryDelay = TimeSpan.FromTicks(long.MaxValue / 2), MaxRetryDelay = TimeSpan.MaxValue };
        policy.Validate("large");
        Assert.Equal(TimeSpan.MaxValue, policy.RetryDelay(int.MaxValue, null));
        Assert.Equal(TimeSpan.MaxValue, new NotificationPolicy().RetryDelay(1, TimeSpan.MaxValue));
    }

    [Theory]
    [InlineData("poll")]
    [InlineData("batch")]
    [InlineData("attempts")]
    [InlineData("retry")]
    [InlineData("lease")]
    [InlineData("renewal")]
    [InlineData("completion")]
    [InlineData("unknown")]
    public void Invalid_policies_are_rejected_at_startup(string setting)
    {
        var probe = new NotificationProbe();
        Assert.Throws<InvalidOperationException>(() => Create(probe, policy: policy =>
        {
            switch (setting)
            {
                case "poll": policy.PollInterval = TimeSpan.Zero; break;
                case "batch": policy.BatchSize = 0; break;
                case "attempts": policy.MaxAttempts = 0; break;
                case "retry": policy.MaxRetryDelay = TimeSpan.FromTicks(1); break;
                case "lease": policy.LeaseDuration = TimeSpan.FromSeconds(1); break;
                case "renewal": policy.LeaseRenewalTimeout = policy.LeaseDuration; break;
                case "completion": policy.PersistenceRetryDelay = policy.CompletionTimeout; break;
                case "unknown": policy.UnknownDelivery = (UnknownDeliveryPolicy)99; break;
            }
        }));
    }

    [Theory]
    [InlineData("missing-queue")]
    [InlineData("missing-policy")]
    [InlineData("duplicate")]
    [InlineData("signature")]
    public void Handler_discovery_validates_registration_and_signature_once(string problem)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Notifications" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule("Controllers");
        Define("HandlerOne", problem == "signature");
        if (problem == "duplicate") Define("HandlerTwo", false);
        var options = new NotificationOptions();
        if (problem != "missing-policy") options.Policy("test", _ => { });
        var error = Assert.Throws<InvalidOperationException>(() => NotificationRegistry.Build([assembly], options,
            new NotificationServiceCheck(problem != "missing-queue")));
        Assert.Contains(problem switch
        {
            "missing-queue" => "INotificationQueue", "missing-policy" => "policy", "duplicate" => "more than one", _ => "Handle"
        }, error.Message);

        void Define(string name, bool invalid)
        {
            var type = module.DefineType(name, TypeAttributes.Public, typeof(NotificationRegistryBase));
            type.DefineDefaultConstructor(MethodAttributes.Public);
            type.SetCustomAttribute(new CustomAttributeBuilder(typeof(NotificationAttribute).GetConstructor([typeof(Type)])!, [typeof(TestNotification)]));
            type.SetCustomAttribute(new CustomAttributeBuilder(typeof(DeliveryPolicyAttribute).GetConstructor([typeof(string)])!, ["test"]));
            if (invalid)
            {
                var method = type.DefineMethod("Handle", MethodAttributes.Public, typeof(void), Type.EmptyTypes);
                method.GetILGenerator().Emit(OpCodes.Ret);
            }
            type.CreateType();
        }
    }

    [Fact]
    public void A_registered_queue_without_a_handler_is_rejected()
    {
        var error = Assert.Throws<InvalidOperationException>(() => NotificationRegistry.Build([], new NotificationOptions(),
            new NotificationServiceCheck(true), [typeof(TestNotification)]));
        Assert.Contains("exactly one notification handler", error.Message);
    }

    private sealed class NotificationServiceCheck(bool registered) : IServiceProviderIsService
    {
        public bool IsService(Type serviceType) => registered;
    }

    internal static async Task Eventually(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition()) await Task.Delay(1, timeout.Token);
    }
}

public abstract class NotificationRegistryBase : NotificationController
{
    public Task<IBotResult?> Handle(TestNotification notification, CancellationToken ct) => Task.FromResult<IBotResult?>(null);
}

public sealed class ManualNotificationClock : TimeProvider
{
    private readonly object _gate = new();
    private DateTimeOffset _now = new(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);
    private readonly List<ManualTimer> _timers = [];
    public override DateTimeOffset GetUtcNow() { lock (_gate) return _now; }
    public int TimerCount { get { lock (_gate) return _timers.Count(timer => timer.Due is not null); } }
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        lock (_gate) _timers.Add(timer);
        timer.Change(dueTime, period);
        return timer;
    }
    public void Advance(TimeSpan elapsed)
    {
        ManualTimer[] due;
        lock (_gate)
        {
            _now += elapsed;
            due = _timers.Where(timer => timer.Due <= _now).ToArray();
            foreach (var timer in due) timer.Due = timer.Period == Timeout.InfiniteTimeSpan ? null : _now + timer.Period;
        }
        foreach (var timer in due) timer.Fire();
    }
    private sealed class ManualTimer(ManualNotificationClock clock, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset? Due { get; set; }
        public TimeSpan Period { get; private set; }
        private bool _disposed;
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (clock._gate)
            {
                if (_disposed) return false;
                Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock._now + dueTime;
                Period = period;
                return true;
            }
        }
        public void Fire() { lock (clock._gate) { if (_disposed) return; } callback(state); }
        public void Dispose() { lock (clock._gate) { _disposed = true; Due = null; clock._timers.Remove(this); } }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
