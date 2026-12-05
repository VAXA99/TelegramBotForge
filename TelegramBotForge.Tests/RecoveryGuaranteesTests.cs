using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Payments;
using TelegramBotForge.Broadcasting;
using TelegramBotForge.Middleware;
using TelegramBotForge.Payments;
using TelegramBotForge.Results;
using TelegramBotForge.State;
using TelegramBotForge.Testing;

namespace TelegramBotForge.Tests;

public sealed class RecoveryGuaranteesTests
{
    [Theory]
    [InlineData("success", false)]
    [InlineData("failure", false)]
    [InlineData("timeout", false)]
    [InlineData("ignore-cancellation", false)]
    [InlineData("late-success", false)]
    [InlineData("blocking-callback", false)]
    [InlineData("success", true)]
    [InlineData("failure", true)]
    [InlineData("timeout", true)]
    [InlineData("ignore-cancellation", true)]
    [InlineData("late-success", true)]
    [InlineData("blocking-callback", true)]
    public async Task Payment_rollback_preserves_original_failure_and_has_an_independent_budget(string cleanup, bool cancelled)
    {
        var clock = new ManualNotificationClock();
        using var services = new ServiceCollection().AddSingleton<TimeProvider>(clock).BuildServiceProvider();
        using var cancellation = new CancellationTokenSource();
        if (cancelled) cancellation.Cancel();
        Exception original = cancelled ? new OperationCanceledException(cancellation.Token) : new IOException("payment action failed");
        var cleanupError = new IOException("payment storage failed");
        var logs = new CleanupLogger();
        var processed = new ProcessedPayments();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        processed.Cleanup = async token =>
        {
            Assert.True(token.CanBeCanceled);
            Assert.False(token.IsCancellationRequested);
            entered.TrySetResult();
            if (cleanup == "failure") throw cleanupError;
            if (cleanup == "timeout") await Task.Delay(Timeout.InfiniteTimeSpan, token);
            if (cleanup == "ignore-cancellation") { await release.Task; throw cleanupError; }
            if (cleanup == "late-success") await release.Task;
            if (cleanup == "blocking-callback") { release.Task.GetAwaiter().GetResult(); throw cleanupError; }
        };
        var middleware = new StarsMiddleware(new StarsCatalog().Product("test", "Test", "Test product", 1),
            processed, logs);
        var context = PaymentContext(services, cancellation.Token);
        var pending = middleware.InvokeAsync(context, (_, _) => Task.FromException<IBotResult?>(original), cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (cleanup is "timeout" or "ignore-cancellation" or "late-success" or "blocking-callback") clock.Advance(TimeSpan.FromSeconds(3));
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Same(original, failure);
        if (cleanup == "failure") Assert.Same(cleanupError, failure.Data["TelegramBotForge.PaymentCleanupError"]);
        if (cleanup is "timeout" or "ignore-cancellation" or "late-success" or "blocking-callback")
            Assert.True(failure.Data["TelegramBotForge.PaymentCleanupError"] is OperationCanceledException or TimeoutException);
        Assert.Equal(cleanup == "success", !processed.Contains("charge"));
        var retried = false;
        await middleware.InvokeAsync(PaymentContext(services), (_, _) =>
        {
            retried = true;
            return Task.FromResult<IBotResult?>(null);
        }, CancellationToken.None);
        Assert.Equal(cleanup == "success", retried);
        if (cleanup is "ignore-cancellation" or "blocking-callback")
        {
            release.TrySetResult();
            await NotificationTests.Eventually(() => logs.Errors.Contains(cleanupError));
            Assert.True(processed.Contains("charge"));
        }
        if (cleanup == "late-success")
        {
            release.TrySetResult();
            await NotificationTests.Eventually(() => !processed.Contains("charge"));
            Assert.Same(original, failure);
        }
        Assert.Equal(0, clock.TimerCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Payment_marker_write_failure_never_runs_the_action_even_when_the_store_committed(bool committed)
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var storeError = new IOException("payment marker write failed");
        var processed = new ProcessedPayments { AddError = storeError, CommitBeforeAddError = committed };
        var middleware = new StarsMiddleware(new StarsCatalog(), processed, NullLoggerFactory.Instance);
        var calls = 0;
        Task<IBotResult?> Handle(BotContext context, CancellationToken token)
        {
            calls++;
            return Task.FromResult<IBotResult?>(null);
        }
        var failure = await Assert.ThrowsAsync<IOException>(() => middleware.InvokeAsync(PaymentContext(services), Handle, CancellationToken.None));
        Assert.Same(storeError, failure);
        Assert.Equal(0, calls);
        Assert.Equal(committed, processed.Contains("charge"));
        processed.AddError = null;
        await middleware.InvokeAsync(PaymentContext(services), Handle, CancellationToken.None);
        Assert.Equal(committed ? 0 : 1, calls);
    }

    [Fact]
    public async Task Payment_failure_releases_the_marker_and_allows_one_successful_retry()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var processed = new ProcessedPayments();
        var middleware = new StarsMiddleware(new StarsCatalog(), processed, NullLoggerFactory.Instance);
        var calls = 0;
        Task<IBotResult?> Handle(BotContext context, CancellationToken ct)
        {
            context.HandledBy = "payment";
            if (++calls == 1) throw new IOException("temporary failure");
            return Task.FromResult<IBotResult?>(null);
        }
        await Assert.ThrowsAsync<IOException>(() => middleware.InvokeAsync(PaymentContext(services), Handle, CancellationToken.None));
        await middleware.InvokeAsync(PaymentContext(services), Handle, CancellationToken.None);
        var recreated = new StarsMiddleware(new StarsCatalog(), processed, NullLoggerFactory.Instance);
        await recreated.InvokeAsync(PaymentContext(services), Handle, CancellationToken.None);
        Assert.Equal(2, calls);
        Assert.True(processed.Contains("charge"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Payment_result_delivery_failure_keeps_the_successful_action_marker(bool afterSend)
    {
        await using var bot = TestBot.Create();
        var processed = new ProcessedPayments();
        var middleware = new StarsMiddleware(new StarsCatalog(), processed, NullLoggerFactory.Instance);
        var context = PaymentContext(bot.Services);
        var telegram = (FakeTelegramBotClient)context.Bot;
        var error = new IOException(afterSend ? "delivery observer failed" : "send failed");
        if (!afterSend) telegram.Handle<SendMessageRequest>(_ => throw error);
        var calls = 0;
        Task<IBotResult?> Handle(BotContext current, CancellationToken token)
        {
            calls++;
            current.HandledBy = "payment";
            IBotResult result = new SendText("Paid");
            if (afterSend) result = result.OnDelivered((_, _) => throw error);
            return Task.FromResult<IBotResult?>(result);
        }
        var result = await middleware.InvokeAsync(context, Handle, CancellationToken.None);
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => new TelegramResultExecutor().ExecuteAsync(context, result!, CancellationToken.None));
        if (afterSend)
            Assert.Contains(error, Assert.IsType<MessageDeliveryException>(failure).Flatten().InnerExceptions);
        else Assert.Same(error, failure);
        Assert.True(processed.Contains("charge"));
        Assert.Null(await middleware.InvokeAsync(PaymentContext(bot.Services), Handle, CancellationToken.None));
        Assert.Equal(1, calls);
        Assert.Single(telegram.RequestsOf<SendMessageRequest>());
    }

    [Theory]
    [InlineData("throw")]
    [InlineData("timeout")]
    [InlineData("ignore-cancellation")]
    [InlineData("blocking-callback")]
    public async Task Unreachable_callback_uses_independent_budget_and_never_makes_the_chat_retryable(string mode)
    {
        var clock = new ManualNotificationClock();
        var logs = new CleanupLogger();
        await using var bot = TestBot.Create(services =>
            services.AddSingleton<TimeProvider>(clock).AddSingleton<ILoggerFactory>(logs),
            configuration: new Dictionary<string, string?> { ["FinalizationTimeout"] = "00:00:03" });
        using var cancellation = new CancellationTokenSource();
        var sendError = new ApiRequestException("Forbidden: bot was blocked", 403);
        var cleanupError = new IOException("callback failed");
        bot.Telegram.Handle<SendMessageRequest>(_ =>
        {
            cancellation.Cancel();
            throw sendError;
        });
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = bot.Services.GetRequiredService<IBotBroadcaster>().SendAsync([42], new Views.BotMessage("News"), new BroadcastOptions
        {
            OnUnreachable = async (_, token) =>
            {
                Assert.True(token.CanBeCanceled);
                Assert.False(token.IsCancellationRequested);
                entered.TrySetResult();
                if (mode == "throw") throw cleanupError;
                if (mode == "timeout") await Task.Delay(Timeout.InfiniteTimeSpan, token);
                else if (mode == "blocking-callback") { release.Task.GetAwaiter().GetResult(); throw cleanupError; }
                else { await release.Task; throw cleanupError; }
            }
        }, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromSeconds(3));
        var report = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([42L], report.Unreachable);
        Assert.Empty(report.Remaining);
        Assert.Empty(report.Failed);
        Assert.Equal(0, report.Sent);
        Assert.True(report.Cancelled);
        Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
        Assert.Contains(sendError, logs.Errors);
        if (mode == "throw") Assert.Same(cleanupError, sendError.Data["TelegramBotForge.UnreachableCleanupError"]);
        else Assert.True(sendError.Data["TelegramBotForge.UnreachableCleanupError"] is OperationCanceledException or TimeoutException);
        if (mode is "ignore-cancellation" or "blocking-callback")
        {
            release.TrySetResult();
            await NotificationTests.Eventually(() => logs.Errors.Contains(cleanupError));
        }
        Assert.Equal(0, clock.TimerCount);
    }

    [Theory]
    [InlineData("load", false)]
    [InlineData("save", false)]
    [InlineData("save", true)]
    [InlineData("remove", false)]
    [InlineData("remove", true)]
    public async Task State_storage_failures_preserve_the_store_outcome_and_prevent_result_delivery(string stage, bool committed)
    {
        var storage = new FaultingStateStorage(stage, committed);
        using var services = new ServiceCollection().BuildServiceProvider();
        var context = PaymentContext(services);
        var middleware = new StateMiddleware(storage, new TelegramBotBuilder(new ServiceCollection()));
        var calls = 0;
        var failure = await Assert.ThrowsAsync<IOException>(async () =>
        {
            var result = await middleware.InvokeAsync(context, (current, _) =>
            {
                calls++;
                if (stage == "remove") current.State!.Clear();
                else current.State!.Current = "changed";
                return Task.FromResult<IBotResult?>(new SendText("must not send"));
            }, CancellationToken.None);
            await new TelegramResultExecutor().ExecuteAsync(context, result!, CancellationToken.None);
        });
        Assert.Same(storage.Error, failure);
        Assert.Equal(stage == "load" ? 0 : 1, calls);
        Assert.Equal(committed ? stage == "remove" ? null : "changed" : "previous", storage.Snapshot?.Current);
        Assert.Null(context.SaveStateAfterResult);
        Assert.Empty(((FakeTelegramBotClient)context.Bot).Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_initial_state_save_prevents_the_action_result_from_being_delivered(bool cancelled)
    {
        var storage = new FailingStateStorage();
        using var services = new ServiceCollection().BuildServiceProvider();
        var client = new FakeTelegramBotClient();
        var middleware = new StateMiddleware(storage, new TelegramBotBuilder(new ServiceCollection()));
        var context = PaymentContext(services);
        context = new BotContext(context.Update, client, services, CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        var failure = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            var result = await middleware.InvokeAsync(context, (current, _) =>
            {
                calls++;
                current.State!.Set("business-result", true);
                if (cancelled) cancellation.Cancel();
                return Task.FromResult<IBotResult?>(new SendText("must not send"));
            }, cancellation.Token);
            await new TelegramResultExecutor().ExecuteAsync(context, result!, cancellation.Token);
        });
        if (cancelled) Assert.IsAssignableFrom<OperationCanceledException>(failure);
        else Assert.Same(storage.Error, failure);
        Assert.Equal(1, calls);
        Assert.Empty(client.Requests);
        Assert.Null(context.SaveStateAfterResult);
    }

    [Fact]
    public async Task Ordinary_updates_are_not_deduplicated_and_shared_storage_survives_runtime_recreation()
    {
        var storage = new InMemoryStateStorage();
        await using (var first = TestBot.Create(services => services.AddSingleton<IStateStorage>(storage)))
        {
            var update = new Update { Id = 123, Message = new Telegram.Bot.Types.Message
                { Id = 123, Chat = new Chat { Id = 42 }, From = new User { Id = 42, FirstName = "Test" }, Text = "/signup" } };
            await first.SendUpdate(update);
            await first.SendUpdate(update);
            Assert.Equal(2, first.Telegram.RequestsOf<SendMessageRequest>().Count);
        }
        await using var second = TestBot.Create(services => services.AddSingleton<IStateStorage>(storage));
        var user = second.PrivateChat(42);
        Assert.NotNull(await user.GetState());
        Assert.Equal("How old are you?", (await user.SendText("Name")).Text);
    }

    [Fact]
    public async Task Default_stores_and_deletion_schedules_are_empty_in_a_new_container()
    {
        await using (var first = TestBot.Create())
        {
            await first.PrivateChat(42).SendText("/signup");
            Assert.True(await first.Services.GetRequiredService<IProcessedPayments>().TryAddAsync("charge", CancellationToken.None));
            first.Services.GetRequiredService<MessageDeletionScheduler>().Schedule(new MessageDelivery(42, 7, [], false), TimeSpan.FromHours(1));
        }
        await using var second = TestBot.Create();
        Assert.Null(await second.PrivateChat(42).GetState());
        Assert.True(await second.Services.GetRequiredService<IProcessedPayments>().TryAddAsync("charge", CancellationToken.None));
        Assert.Equal(0, second.Services.GetRequiredService<MessageDeletionScheduler>().PendingCount);
        Assert.Empty(second.Telegram.Requests);
    }

    private static BotContext PaymentContext(IServiceProvider services, CancellationToken ct = default) => new(new Update
    {
        Message = new Telegram.Bot.Types.Message
        {
            Chat = new Chat { Id = 42 }, From = new User { Id = 42, FirstName = "Test" },
            SuccessfulPayment = new SuccessfulPayment
            {
                Currency = "XTR", TotalAmount = 1, InvoicePayload = new StarsPayload("test", 42, "order").ToString(),
                TelegramPaymentChargeId = "charge", ProviderPaymentChargeId = ""
            }
        }
    }, new FakeTelegramBotClient(), services, ct) { FinalizationTimeout = TimeSpan.FromSeconds(3) };

    private sealed class ProcessedPayments : IProcessedPayments
    {
        private readonly ConcurrentDictionary<string, byte> _charges = new();
        public Func<CancellationToken, ValueTask>? Cleanup { get; set; }
        public Exception? AddError { get; set; }
        public bool CommitBeforeAddError { get; init; }
        public bool Contains(string charge) => _charges.ContainsKey(charge);
        public ValueTask<bool> TryAddAsync(string chargeId, CancellationToken ct)
        {
            if (AddError is not null && !CommitBeforeAddError) throw AddError;
            var added = _charges.TryAdd(chargeId, 0);
            if (AddError is not null) throw AddError;
            return ValueTask.FromResult(added);
        }
        public async ValueTask RemoveAsync(string chargeId, CancellationToken ct)
        {
            if (Cleanup is not null) await Cleanup(ct);
            _charges.TryRemove(chargeId, out _);
        }
    }

    private sealed class FaultingStateStorage(string stage, bool committed) : IStateStorage
    {
        public Exception Error { get; } = new IOException("state " + stage + " failed");
        public ChatState? Snapshot { get; private set; } = new() { Current = "previous" };
        public ValueTask<ChatState?> GetAsync(StateKey key, CancellationToken ct) => stage == "load"
            ? throw Error : ValueTask.FromResult(Snapshot?.Clone());
        public ValueTask SaveAsync(StateKey key, ChatState state, TimeSpan timeToLive, CancellationToken ct)
        {
            if (committed) Snapshot = state.Clone();
            throw Error;
        }
        public ValueTask RemoveAsync(StateKey key, CancellationToken ct)
        {
            if (committed) Snapshot = null;
            throw Error;
        }
    }

    private sealed class CleanupLogger : ILoggerFactory, ILogger
    {
        public ConcurrentQueue<Exception> Errors { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception is not null) Errors.Enqueue(exception);
        }
    }

    private sealed class FailingStateStorage : IStateStorage
    {
        public Exception Error { get; } = new IOException("state store unavailable");
        public ValueTask<ChatState?> GetAsync(StateKey key, CancellationToken ct) => ValueTask.FromResult<ChatState?>(null);
        public ValueTask SaveAsync(StateKey key, ChatState state, TimeSpan timeToLive, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            throw Error;
        }
        public ValueTask RemoveAsync(StateKey key, CancellationToken ct) => throw new NotSupportedException();
    }
}
