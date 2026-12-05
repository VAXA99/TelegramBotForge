using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TelegramBotForge.Broadcasting;
using TelegramBotForge.Controllers;
using TelegramBotForge.Hosting;
using TelegramBotForge.Middleware;
using TelegramBotForge.Notifications;
using TelegramBotForge.Results;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Tests;

public sealed class OperationProbe
{
    public ConcurrentBag<OperationResource> Resources { get; } = [];
    public ConcurrentBag<(string Stage, BotContext Context, IBotOperationLifetime Lifetime)> Entries { get; } = [];
    public ConcurrentQueue<string> Events { get; } = [];
    public bool ThrowOnDispose { get; set; }
    public bool BlockDisposal { get; set; }
    public bool Parallel { get; set; }
    public string? MiddlewareFailure { get; set; }
    public CancellationTokenSource? Cancellation { get; set; }
    public TaskCompletionSource Disposing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _arrivals;
    private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public async Task Meet(CancellationToken ct)
    {
        if (!Parallel) return;
        if (Interlocked.Increment(ref _arrivals) == 2) _both.TrySetResult();
        await _both.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
    }
}

public sealed class OperationScopeGuard(OperationProbe probe) : IAsyncDisposable
{
    public bool Disposed { get; private set; }
    public ValueTask DisposeAsync()
    {
        Disposed = true;
        probe.Events.Enqueue("scope disposed");
        return ValueTask.CompletedTask;
    }
}

public sealed class OperationResource(OperationProbe probe, OperationScopeGuard guard) : IAsyncDisposable
{
    public int DisposeCount { get; private set; }
    public bool ScopeWasAlive { get; private set; }
    public void AssertAlive() { Assert.Equal(0, DisposeCount); Assert.False(guard.Disposed); }
    public async ValueTask DisposeAsync()
    {
        DisposeCount++;
        ScopeWasAlive = !guard.Disposed;
        probe.Events.Enqueue("resource disposing");
        probe.Disposing.TrySetResult();
        if (probe.BlockDisposal) await probe.Release.Task;
        if (probe.ThrowOnDispose) throw new IOException("registered-resource-disposal");
    }
}

public sealed class OperationResourceService
{
    public OperationResource Resource { get; }
    public IBotOperationLifetime Lifetime { get; }
    public OperationResourceService(IBotOperationLifetime lifetime, OperationProbe probe, OperationScopeGuard guard)
    {
        Lifetime = lifetime;
        Resource = new OperationResource(probe, guard);
        lifetime.RegisterForDispose(Resource);
        probe.Resources.Add(Resource);
    }
}

public sealed class OperationLifetimeMiddleware : IBotMiddleware
{
    private readonly OperationResourceService _resources;
    private readonly OperationProbe _probe;
    public OperationLifetimeMiddleware(OperationResourceService resources, OperationProbe probe)
    {
        _resources = resources; _probe = probe;
        if (probe.MiddlewareFailure == "constructor") throw new IOException("middleware constructor failed");
    }
    public async Task<IBotResult?> InvokeAsync(BotContext context, BotNext next, CancellationToken ct)
    {
        context.RegisterForDispose(_resources.Resource);
        _resources.Resource.AssertAlive();
        _probe.Entries.Add(("middleware", context, _resources.Lifetime));
        if (_probe.MiddlewareFailure == "invoke") throw new IOException("middleware failed");
        var result = await next(context, ct);
        return result?.Finally(() =>
        {
            _resources.Resource.AssertAlive();
            _probe.Events.Enqueue("outer finally");
        });
    }
}

public sealed class OperationLifetimeView(OperationResourceService resources) : View
{
    public Message Screen()
    {
        resources.Resource.AssertAlive();
        if (ViewData.Get<string>("mode") == "view") throw new IOException("view construction failed");
        return Message().Paragraph("Operation");
    }
}

public sealed class OperationLifetimeController(OperationResourceService resources, OperationLifetimeView view,
    OperationProbe probe) : BotController
{
    [Command("operation_lifetime")]
    public Task<IBotResult?> Run(string? args, CancellationToken ct) => Handle(args ?? "success", ct);

    private async Task<IBotResult?> Handle(string mode, CancellationToken ct)
    {
        Context.RegisterForDispose(resources.Resource);
        Assert.Same(resources.Lifetime, Context.Services.GetRequiredService<IBotOperationLifetime>());
        probe.Entries.Add(("controller", Context, resources.Lifetime));
        resources.Resource.AssertAlive();
        await probe.Meet(ct);
        if (mode == "action") throw new IOException("before result");
        if (mode == "cancel") { probe.Cancellation!.Cancel(); ct.ThrowIfCancellationRequested(); }
        if (mode == "none") return null;
        ViewData.Set("mode", mode);
        var result = Reply(view.Screen()).OnDelivered(async (_, _) =>
        {
            resources.Resource.AssertAlive();
            probe.Events.Enqueue("delivered");
            if (mode == "nested-send")
            {
                await Context.Services.GetRequiredService<IBotMessageSender>().SendAsync(444,
                    Message.Create<FactoryView>(nameof(FactoryView.Home)).Paragraph("Nested"));
                resources.Resource.AssertAlive();
            }
            if (mode == "delivered") throw new IOException("delivery observer failed");
        }).Finally(() =>
        {
            resources.Resource.AssertAlive();
            probe.Events.Enqueue("finally");
            if (mode == "finally") throw new IOException("result finalizer failed");
        });
        if (mode == "nested") result = new MultiResult(new MultiResult(result), Reply(view.Screen()).Finally(() =>
        {
            resources.Resource.AssertAlive();
            probe.Events.Enqueue("nested finally");
        }));
        return result;
    }
}

public sealed class OperationCheckingExecutor(OperationResourceService resources, OperationProbe probe) : IBotResultExecutor
{
    public async Task ExecuteAsync(BotContext context, IBotResult result, CancellationToken ct)
    {
        resources.Resource.AssertAlive();
        probe.Entries.Add(("executor", context, resources.Lifetime));
        probe.Events.Enqueue("execute");
        await new TelegramResultExecutor().ExecuteAsync(context, result, ct);
    }
}

public sealed class OperationNotificationQueue(OperationResourceService resources, NotificationTestQueue inner)
    : INotificationQueue<TestNotification>
{
    public async Task<INotificationLease<TestNotification>?> TakeAsync(CancellationToken ct)
    {
        resources.Resource.AssertAlive();
        var lease = await inner.TakeAsync(ct);
        if (lease is TestNotificationLease claimed)
        {
            var check = claimed.CheckScope;
            claimed.CheckScope = () => { check?.Invoke(); resources.Resource.AssertAlive(); };
        }
        return lease;
    }
}

public sealed class OperationLifetimeTests
{
    private static void AddServices(IServiceCollection services, OperationProbe probe)
    {
        services.AddSingleton(probe);
        services.AddScoped<OperationScopeGuard>();
        services.AddScoped<OperationResourceService>();
        services.AddScoped<IBotResultExecutor, OperationCheckingExecutor>();
    }
    private static BotTestHost Create(OperationProbe probe) => TestBot.Create(services => AddServices(services, probe),
        builder => builder.UseMiddleware<OperationLifetimeMiddleware>());
    private static BotOperationLifetime Registry()
    {
        var lifetime = new BotOperationLifetime();
        lifetime.Begin();
        return lifetime;
    }

    [Fact]
    public async Task Sync_async_and_dual_resources_are_disposed_once_in_reverse_registration_order()
    {
        var order = new List<string>();
        var lifetime = Registry();
        var first = new SyncResource(() => order.Add("A"));
        var second = new AsyncResource(() => { order.Add("B"); return ValueTask.CompletedTask; });
        var last = new DualResource(() => order.Add("C"));
        lifetime.RegisterForDispose(first);
        lifetime.RegisterForDispose(second);
        lifetime.RegisterForDispose(last);
        lifetime.RegisterForDispose(first);
        Assert.Empty(await lifetime.CompleteAsync());
        Assert.Empty(await lifetime.CompleteAsync());
        Assert.Equal(new[] { "C", "B", "A" }, order);
        Assert.Equal(1, first.Calls);
        Assert.Equal(1, second.Calls);
        Assert.Equal(1, last.AsyncCalls);
        Assert.Equal(0, last.SyncCalls);
    }

    [Fact]
    public async Task Registration_validates_type_and_uses_reference_identity_even_for_equal_objects()
    {
        var lifetime = Registry();
        Assert.Throws<ArgumentNullException>(() => lifetime.RegisterForDispose(null!));
        Assert.Contains("IDisposable", Assert.Throws<ArgumentException>(() => lifetime.RegisterForDispose(new object())).Message);
        var first = new EqualResource();
        var second = new EqualResource();
        lifetime.RegisterForDispose(first);
        lifetime.RegisterForDispose(second);
        await lifetime.CompleteAsync();
        Assert.Equal(1, first.Calls);
        Assert.Equal(1, second.Calls);
    }

    [Fact]
    public async Task Concurrent_completion_waits_for_async_disposal_and_late_registration_keeps_caller_ownership()
    {
        var lifetime = Registry();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resource = new AsyncResource(async () => { started.SetResult(); await release.Task; });
        lifetime.RegisterForDispose(resource);
        var first = lifetime.CompleteAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = lifetime.CompleteAsync();
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        var late = new SyncResource(() => { });
        Assert.Contains("started", Assert.Throws<InvalidOperationException>(() => lifetime.RegisterForDispose(late)).Message);
        Assert.Equal(0, late.Calls);
        release.SetResult();
        Assert.Same(await first, await second);
        Assert.Equal(1, resource.Calls);
        Assert.Contains("started", Assert.Throws<InvalidOperationException>(() => lifetime.RegisterForDispose(late)).Message);
        late.Dispose();
        Assert.Equal(1, late.Calls);
    }

    [Fact]
    public async Task All_disposal_errors_are_collected_and_other_resources_still_run()
    {
        var lifetime = Registry();
        var remaining = new SyncResource(() => { });
        var first = new IOException("first cleanup");
        var last = new OperationCanceledException("cancelled cleanup");
        lifetime.RegisterForDispose(remaining);
        lifetime.RegisterForDispose(new SyncResource(() => throw first));
        lifetime.RegisterForDispose(new AsyncResource(() => throw last));
        var errors = await lifetime.CompleteAsync();
        Assert.Equal(new Exception[] { last, first }, errors);
        Assert.Equal(1, remaining.Calls);
        Assert.Same(errors, await lifetime.CompleteAsync());
    }

    [Fact]
    public async Task Original_processing_exception_remains_primary_and_cleanup_is_diagnostic()
    {
        await using var bot = TestBot.Create();
        await using var operation = await BotOperation.OpenAsync(bot.Services.GetRequiredService<IServiceScopeFactory>(),
            BotOperationMode.BackgroundDelivery, CancellationToken.None);
        var original = new IOException("primary processing failure");
        var first = new IOException("cleanup one");
        var second = new IOException("cleanup two");
        var observed = await Assert.ThrowsAsync<IOException>(() => operation.RunAsync<bool>(context =>
        {
            context.RegisterForDispose(new SyncResource(() => throw first));
            context.RegisterForDispose(new AsyncResource(() => throw second));
            return Task.FromException<bool>(original);
        }));
        Assert.Same(original, observed);
        var errors = Assert.IsType<AggregateException>(observed.Data["TelegramBotForge.DisposalErrors"]);
        Assert.Equal(new[] { second, first }, errors.InnerExceptions);
    }

    [Theory]
    [InlineData("success")]
    [InlineData("none")]
    [InlineData("action")]
    [InlineData("view")]
    [InlineData("delivered")]
    [InlineData("finally")]
    [InlineData("nested")]
    [InlineData("cancel")]
    public async Task Update_roots_dispose_after_the_entire_result_lifecycle_in_every_outcome(string mode)
    {
        using var cancellation = new CancellationTokenSource();
        var probe = new OperationProbe { Cancellation = cancellation };
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendText("/operation_lifetime " + mode, cancellation.Token);
        var resource = Assert.Single(probe.Resources);
        Assert.Equal(1, resource.DisposeCount);
        Assert.True(resource.ScopeWasAlive);
        var events = probe.Events.ToArray();
        Assert.True(Array.IndexOf(events, "resource disposing") < Array.IndexOf(events, "scope disposed"));
        if (mode is "success" or "delivered" or "finally" or "nested")
        {
            Assert.True(Array.IndexOf(events, "delivered") < Array.IndexOf(events, "resource disposing"));
            Assert.True(Array.IndexOf(events, "outer finally") < Array.IndexOf(events, "resource disposing"));
        }
        if (mode == "nested")
        {
            Assert.True(Array.IndexOf(events, "nested finally") < Array.IndexOf(events, "resource disposing"));
            Assert.Equal(2, bot.Telegram.RequestsOf<SendMessageRequest>().Count);
        }
        var expected = probe.Entries.First().Lifetime;
        Assert.All(probe.Entries, entry => Assert.Same(expected, entry.Lifetime));
        Assert.Throws<InvalidOperationException>(() => expected.RegisterForDispose(new SyncResource(() => { })));
        Assert.Null(await user.GetState());
    }

    [Theory]
    [InlineData("constructor")]
    [InlineData("invoke")]
    public async Task Resources_registered_before_a_middleware_failure_are_owned_by_the_root(string stage)
    {
        var probe = new OperationProbe { MiddlewareFailure = stage };
        await using var bot = Create(probe);
        await bot.PrivateChat().SendText("/operation_lifetime");
        Assert.Equal(1, Assert.Single(probe.Resources).DisposeCount);
        Assert.DoesNotContain(probe.Entries, entry => entry.Stage == "controller");
    }

    [Fact]
    public async Task Delivery_failure_and_cleanup_failure_do_not_trigger_an_extra_fallback_send()
    {
        var probe = new OperationProbe { ThrowOnDispose = true };
        await using var bot = Create(probe);
        bot.Telegram.Handle<SendMessageRequest>(_ => throw new ApiRequestException("delivery failed", 500));
        await bot.PrivateChat().SendText("/operation_lifetime");
        Assert.Equal(1, Assert.Single(probe.Resources).DisposeCount);
        Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
    }

    [Fact]
    public async Task Confirmed_update_receipt_survives_cleanup_failure_without_another_message()
    {
        var probe = new OperationProbe { ThrowOnDispose = true };
        await using var bot = Create(probe);
        await bot.PrivateChat().SendText("/operation_lifetime");
        var context = probe.Entries.First().Context;
        var receipt = Assert.Single(context.Deliveries);
        Assert.True(receipt.PrimaryMessageId > 0);
        Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
        Assert.Equal(1, Assert.Single(probe.Resources).DisposeCount);
    }

    [Fact]
    public async Task Update_does_not_finish_until_async_disposal_finishes()
    {
        var probe = new OperationProbe { BlockDisposal = true };
        await using var bot = Create(probe);
        var processing = bot.PrivateChat().SendText("/operation_lifetime");
        await probe.Disposing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(processing.IsCompleted);
        Assert.DoesNotContain("scope disposed", probe.Events);
        probe.Release.SetResult();
        await processing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("scope disposed", probe.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Updates_of_the_same_user_have_independent_registries(bool parallel)
    {
        var probe = new OperationProbe { Parallel = parallel };
        await using var bot = Create(probe);
        var dispatcher = bot.Services.GetRequiredService<UpdateDispatcher>();
        Task Dispatch(int id) => dispatcher.DispatchAsync(new Update
        {
            Id = id, Message = new Telegram.Bot.Types.Message
            {
                Id = id, Text = "/operation_lifetime", Chat = new Chat { Id = 712, Type = ChatType.Private },
                From = new User { Id = 712, FirstName = "Parallel" }
            }
        }, false, CancellationToken.None);
        if (parallel) await Task.WhenAll(Dispatch(1), Dispatch(2));
        else { await Dispatch(1); await Dispatch(2); }
        Assert.Equal(2, probe.Resources.Count);
        Assert.All(probe.Resources, resource => Assert.Equal(1, resource.DisposeCount));
        var groups = probe.Entries.GroupBy(entry => entry.Context.Update.Id).ToArray();
        Assert.Equal(2, groups.Length);
        Assert.NotSame(groups[0].First().Lifetime, groups[1].First().Lifetime);
        foreach (var group in groups) Assert.All(group, entry => Assert.Same(group.First().Lifetime, entry.Lifetime));
    }

    [Fact]
    public async Task Nested_background_send_does_not_complete_the_outer_update_registry()
    {
        var probe = new OperationProbe();
        await using var bot = Create(probe);
        await bot.PrivateChat().SendText("/operation_lifetime nested-send");
        Assert.Equal(2, probe.Resources.Count);
        Assert.All(probe.Resources, resource => Assert.Equal(1, resource.DisposeCount));
        Assert.Equal(2, bot.Telegram.RequestsOf<SendMessageRequest>().Count);
        Assert.Equal(2, probe.Entries.Select(entry => entry.Lifetime).Distinct().Count());
        Assert.Contains("outer finally", probe.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Background_broadcasts_report_disposal_as_post_delivery_without_retrying(bool legacy)
    {
        var probe = new OperationProbe { ThrowOnDispose = true };
        await using var bot = TestBot.Create(services => AddServices(services, probe));
        var sender = bot.Services.GetRequiredService<IBotBroadcaster>();
        var report = legacy
            ? await sender.SendAsync([222], new BotMessage("Legacy"))
            : await sender.SendAsync([222], Message.Create<FactoryView>(nameof(FactoryView.Home)).Paragraph("Structured"));
        Assert.Equal(1, report.Sent);
        Assert.Empty(report.Remaining);
        Assert.Empty(report.Failed);
        Assert.NotNull(Assert.Single(report.PostDeliveryErrors).Value.Delivery);
        Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
        Assert.Equal(1, Assert.Single(probe.Resources).DisposeCount);
    }

    [Theory]
    [InlineData("sync", "complete")]
    [InlineData("skip", "complete")]
    [InlineData("prepare.throw", "retry")]
    public async Task Notification_attempt_resources_cover_claim_preparation_result_and_outcome(string mode, string outcome)
    {
        var operations = new OperationProbe();
        var notifications = new NotificationProbe();
        var lease = new TestNotificationLease(new TestNotification("lifetime-job", mode), notifications);
        notifications.Jobs.Enqueue(lease);
        await using var bot = NotificationHost(operations, notifications);
        await Assert.Single(bot.Services.GetRequiredService<NotificationRegistry>().Handlers).RunOnceAsync(bot.Services, CancellationToken.None);
        Assert.Equal(outcome, lease.Outcome);
        Assert.True(lease.Disposed);
        Assert.Equal(1, Assert.Single(operations.Resources).DisposeCount);
        Assert.True(Assert.Single(operations.Resources).ScopeWasAlive);
    }

    [Fact]
    public async Task Notification_cleanup_failure_does_not_repeat_a_confirmed_delivery_or_requeue_a_completed_job()
    {
        var operations = new OperationProbe { ThrowOnDispose = true };
        var notifications = new NotificationProbe();
        var lease = new TestNotificationLease(new TestNotification("confirmed-job"), notifications);
        notifications.Jobs.Enqueue(lease);
        await using var bot = NotificationHost(operations, notifications);
        var processor = Assert.Single(bot.Services.GetRequiredService<NotificationRegistry>().Handlers);
        var failure = await Assert.ThrowsAsync<MessageDeliveryException>(() => processor.RunOnceAsync(bot.Services, CancellationToken.None));
        Assert.Same(lease.Delivery, failure.Delivery);
        Assert.Equal("complete", lease.Outcome);
        Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
    }

    [Fact]
    public async Task Cancelled_notification_claim_still_awaits_registered_resource_disposal()
    {
        var operations = new OperationProbe();
        var notifications = new NotificationProbe { WaitOnEmpty = true };
        await using var bot = NotificationHost(operations, notifications);
        var processor = Assert.Single(bot.Services.GetRequiredService<NotificationRegistry>().Handlers);
        using var cancellation = new CancellationTokenSource();
        var processing = processor.RunOnceAsync(bot.Services, cancellation.Token);
        await notifications.WaitingForJob.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processing);
        Assert.Equal(1, Assert.Single(operations.Resources).DisposeCount);
        Assert.True(Assert.Single(operations.Resources).ScopeWasAlive);
    }

    [Fact]
    public async Task A_confirmed_primary_failure_is_not_replaced_by_disposal_failures_even_when_cancelled()
    {
        using var cancellation = new CancellationTokenSource();
        await using var bot = TestBot.Create();
        await using var operation = await BotOperation.OpenAsync(bot.Services.GetRequiredService<IServiceScopeFactory>(),
            BotOperationMode.BackgroundDelivery, cancellation.Token);
        var receipt = new MessageDelivery(234, 567, [], false);
        var original = new MessageDeliveryException(receipt, [new IOException("original callback")]);
        var remaining = new SyncResource(() => { });
        var failure = await Assert.ThrowsAsync<MessageDeliveryException>(() => operation.RunAsync<bool>(context =>
        {
            context.RegisterForDispose(remaining);
            context.RegisterForDispose(new SyncResource(() => throw new IOException("cleanup one")));
            context.RegisterForDispose(new AsyncResource(() => throw new OperationCanceledException("cleanup two")));
            cancellation.Cancel();
            return Task.FromException<bool>(original);
        }));
        Assert.Same(original, failure);
        Assert.Same(receipt, failure.Delivery);
        Assert.Equal(1, remaining.Calls);
        Assert.Equal(2, Assert.IsType<AggregateException>(failure.Data["TelegramBotForge.DisposalErrors"]).InnerExceptions.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Opening_an_operation_activates_the_registry_even_without_executing_a_result(bool background)
    {
        var mode = background ? BotOperationMode.BackgroundDelivery : BotOperationMode.IncomingUpdate;
        var probe = new OperationProbe();
        await using var bot = Create(probe);
        await using var operation = await BotOperation.OpenAsync(bot.Services.GetRequiredService<IServiceScopeFactory>(), mode,
            CancellationToken.None, update: mode == BotOperationMode.IncomingUpdate ? new Update() : null);
        var context = operation.Context;
        var resources = context.Services.GetRequiredService<OperationResourceService>();
        var holder = context.Services.GetRequiredService<BotContextScope>();
        Assert.Same(context, holder.Required);
        Assert.Same(resources.Lifetime, context.Services.GetRequiredService<IBotOperationLifetime>());
        context.RegisterForDispose(resources.Resource);
        resources.Resource.AssertAlive();
        await operation.DisposeAsync();
        await operation.DisposeAsync();
        Assert.Equal(1, resources.Resource.DisposeCount);
        Assert.True(resources.Resource.ScopeWasAlive);
        Assert.Equal(new[] { "resource disposing", "scope disposed" }, probe.Events);
        Assert.Throws<InvalidOperationException>(() => holder.Required);
        Assert.Empty(bot.Telegram.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Operation_owns_cleanup_diagnostics_and_receipt_policy_while_always_closing_the_scope(bool background)
    {
        var mode = background ? BotOperationMode.BackgroundDelivery : BotOperationMode.IncomingUpdate;
        var probe = new OperationProbe { ThrowOnDispose = true };
        var logger = new OperationLogger();
        await using var bot = TestBot.Create(services =>
        {
            AddServices(services, probe);
            services.AddSingleton<ILogger<BotOperation>>(logger);
        });
        await using var operation = await BotOperation.OpenAsync(bot.Services.GetRequiredService<IServiceScopeFactory>(), mode,
            CancellationToken.None, update: mode == BotOperationMode.IncomingUpdate ? new Update() : null);
        var resource = operation.Context.Services.GetRequiredService<OperationResourceService>().Resource;
        var receipt = new MessageDelivery(234, 567, [], false);
        operation.Context.DeliveredMessages.Add(receipt);
        if (mode == BotOperationMode.BackgroundDelivery)
        {
            var failure = await Assert.ThrowsAsync<MessageDeliveryException>(() => operation.DisposeAsync().AsTask());
            Assert.Same(receipt, failure.Delivery);
            Assert.Contains(failure.InnerExceptions, exception => exception.Message == "registered-resource-disposal");
        }
        else await operation.DisposeAsync();
        await operation.DisposeAsync();
        Assert.Equal(1, resource.DisposeCount);
        Assert.True(resource.ScopeWasAlive);
        Assert.Contains("scope disposed", probe.Events);
        var diagnostic = Assert.IsType<AggregateException>(Assert.Single(logger.Errors));
        Assert.Equal("registered-resource-disposal", Assert.Single(diagnostic.InnerExceptions).Message);
        Assert.Same(receipt, Assert.Single(operation.Context.Deliveries));
        Assert.Empty(bot.Telegram.Requests);
    }

    private static BotTestHost NotificationHost(OperationProbe operations, NotificationProbe notifications) => TestBot.Create(services =>
    {
        AddServices(services, operations);
        services.AddSingleton(notifications);
        services.AddScoped<NotificationScopedService>();
        services.AddScoped<NotificationTestQueue>();
        services.AddScoped<INotificationQueue<TestNotification>, OperationNotificationQueue>();
    }, builder => builder.Notifications(options => options.Policy("test", _ => { })));

    private sealed class SyncResource(Action dispose) : IDisposable
    {
        public int Calls { get; private set; }
        public void Dispose() { Calls++; dispose(); }
    }
    private sealed class OperationLogger : ILogger<BotOperation>
    {
        public List<Exception> Errors { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error && exception is not null) Errors.Add(exception);
        }
    }
    private sealed class AsyncResource(Func<ValueTask> dispose) : IAsyncDisposable
    {
        public int Calls { get; private set; }
        public ValueTask DisposeAsync() { Calls++; return dispose(); }
    }
    private sealed class DualResource(Action dispose) : IDisposable, IAsyncDisposable
    {
        public int SyncCalls { get; private set; }
        public int AsyncCalls { get; private set; }
        public void Dispose() { SyncCalls++; dispose(); }
        public ValueTask DisposeAsync() { AsyncCalls++; dispose(); return ValueTask.CompletedTask; }
    }
    private sealed class EqualResource : IDisposable
    {
        public int Calls { get; private set; }
        public override bool Equals(object? obj) => obj is EqualResource;
        public override int GetHashCode() => throw new InvalidOperationException("User hash code must not be used.");
        public void Dispose() => Calls++;
    }
}
