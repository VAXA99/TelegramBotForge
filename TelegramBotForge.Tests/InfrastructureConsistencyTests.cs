using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Requests;
using Telegram.Bot.Requests.Abstractions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramBotForge.Configurations;
using TelegramBotForge.Controllers;
using TelegramBotForge.Hosting;
using TelegramBotForge.Input;
using TelegramBotForge.Interactions;
using TelegramBotForge.Logging;
using TelegramBotForge.Results;
using TelegramBotForge.State;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Tests;

public sealed class ConsistencyView : View
{
    public BotContext CurrentContext => Context;
    public ViewData PreparedData => ViewData;
    public Message Screen() => Message().Paragraph(ViewData.Get<string>("name"))
        .Pagination(2, 3, page => "consistency:" + page);
}

public sealed class ConsistencyScope : IAsyncDisposable
{
    public bool Disposed { get; private set; }
    public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
}

public sealed class InfrastructureConsistencyTests
{
    private static Message Content() => Message.Create<ConsistencyView>(nameof(ConsistencyView.Screen)).Paragraph("content");

    [Fact]
    public void Result_tree_preserves_transparent_wrappers_and_visits_all_leaves_once()
    {
        var original = new TestWrapper(new SendText("one").OnDelivered((_, _) => Task.CompletedTask)
            .Finally(() => { }).DeleteInput().DeleteAfter(TimeSpan.FromSeconds(1))).Then(new SendText("two"));
        var visited = new List<string>();
        var changed = ResultTree.MapLeaves(original, leaf =>
        {
            var text = Assert.IsType<SendText>(leaf);
            visited.Add(text.Text);
            return text with { Text = "changed " + text.Text };
        });
        Assert.Equal(new[] { "one", "two" }, visited);
        Assert.Equal(new[] { "one", "two" }, ResultTree.Leaves(original).Cast<SendText>().Select(text => text.Text));
        Assert.Equal(new[] { "changed one", "changed two" }, ResultTree.Leaves(changed).Cast<SendText>().Select(text => text.Text));
        Assert.IsType<TestWrapper>(Assert.IsType<MultiResult>(changed).Results[0]);
        Assert.Equal("SendText + SendText", UpdateDescriber.DescribeResult(original));
        Assert.Equal("no answer", UpdateDescriber.DescribeResult(((IBotResult?)null).DeleteInput()));
        Assert.Throws<InvalidOperationException>(() => original.AsInteraction(CardInteraction.Discovery));
        Assert.Throws<InvalidOperationException>(() => ((IBotResult?)null).DeleteInput().AsInteraction(CardInteraction.Discovery));
    }

    [Theory]
    [InlineData("send")]
    [InlineData("edit")]
    [InlineData("receipt")]
    public async Task Deferred_delivery_builds_contextual_views_inside_its_scope_and_preserves_resources(string mode)
    {
        await using var bot = TestBot.Create(services => services.AddScoped<ConsistencyScope>(),
            builder => builder.UseMiddleware<NotificationForbiddenMiddleware>());
        var sender = bot.Services.GetRequiredService<IBotMessageSender>();
        var target = mode == "send" ? 0 : (await bot.Telegram.SendMessage(42, "old")).Id;
        bot.Telegram.ClearRequests();
        var resource = new TestResource();
        ConsistencyScope? scoped = null;
        BotContext? current = null;
        var callbacks = new List<string>();
        async Task<Message> Screen(BotContext context, CancellationToken token)
        {
            Assert.False(token.IsCancellationRequested);
            Assert.Null(context.From);
            Assert.Null(context.Message);
            Assert.Null(context.State);
            Assert.Null(context.Chat);
            Assert.Equal(42, context.ChatId);
            Assert.Same(context, context.Services.GetRequiredService<BotContext>());
            scoped = context.Services.GetRequiredService<ConsistencyScope>();
            current = context;
            context.RegisterForDispose(resource);
            var data = context.Services.GetRequiredService<ViewData>();
            data.Set("name", "deferred");
            await Task.Yield();
            var view = context.Services.GetRequiredService<ConsistencyView>();
            Assert.Same(context, view.CurrentContext);
            Assert.Same(data, view.PreparedData);
            return view.Screen().OnDelivered((_, completion) =>
            {
                Assert.True(completion.CanBeCanceled);
                Assert.False(resource.Disposed);
                Assert.False(scoped.Disposed);
                callbacks.Add("delivered");
                return Task.CompletedTask;
            }).Finally(completion =>
            {
                Assert.True(completion.CanBeCanceled);
                Assert.False(resource.Disposed);
                Assert.False(scoped.Disposed);
                callbacks.Add("finished");
                return Task.CompletedTask;
            });
        }
        var receipt = mode switch
        {
            "edit" => await sender.EditAsync(42, target, Screen),
            "receipt" => await sender.EditAsync(new MessageDelivery(42, target, [], false), Screen),
            _ => await sender.SendAsync(42, Screen)
        };
        Assert.Equal(42, receipt.ChatId);
        Assert.Same(receipt, Assert.Single(current!.Deliveries));
        Assert.True(scoped!.Disposed);
        Assert.True(resource.Disposed);
        Assert.Equal(new[] { "delivered", "finished" }, callbacks);
        Assert.Single(bot.Telegram.Requests, request => request is SendMessageRequest or EditMessageTextRequest);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deferred_preparation_failure_and_cancellation_release_resources_without_sending(bool cancel)
    {
        await using var bot = TestBot.Create(services => services.AddScoped<ConsistencyScope>());
        using var cancellation = new CancellationTokenSource();
        var resource = new TestResource();
        ConsistencyScope? scope = null;
        var original = new IOException("preparation failed");
        var sender = bot.Services.GetRequiredService<IBotMessageSender>();
        var operation = sender.SendAsync(42, async (context, token) =>
        {
            scope = context.Services.GetRequiredService<ConsistencyScope>();
            context.RegisterForDispose(resource);
            await Task.Yield();
            if (cancel) { cancellation.Cancel(); token.ThrowIfCancellationRequested(); }
            throw original;
        }, cancellation.Token);
        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        else Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => operation));
        Assert.True(resource.Disposed);
        Assert.True(scope!.Disposed);
        Assert.Empty(bot.Telegram.Requests);
    }

    [Fact]
    public async Task Concurrent_deferred_deliveries_have_independent_contexts_data_and_lifetimes()
    {
        await using var bot = TestBot.Create();
        var sender = bot.Services.GetRequiredService<IBotMessageSender>();
        var arrived = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contexts = new System.Collections.Concurrent.ConcurrentBag<BotContext>();
        Task<MessageDelivery> Send(string name) => sender.SendAsync(42, async (context, token) =>
        {
            contexts.Add(context);
            context.Services.GetRequiredService<ViewData>().Set("name", name);
            if (Interlocked.Increment(ref arrived) == 2) both.TrySetResult();
            await both.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            return context.Services.GetRequiredService<ConsistencyView>().Screen();
        });
        await Task.WhenAll(Send("first"), Send("second"));
        Assert.Equal(2, contexts.Distinct().Count());
        Assert.Equal(2, bot.Telegram.RequestsOf<SendMessageRequest>().Count);
        Assert.Contains(bot.Telegram.RequestsOf<SendMessageRequest>(), request => request.Text == "first");
        Assert.Contains(bot.Telegram.RequestsOf<SendMessageRequest>(), request => request.Text == "second");
    }

    [Fact]
    public async Task View_defaults_are_frozen_per_container_and_pagination_configuration_does_not_accumulate()
    {
        var configured = 0;
        ViewDefaults? captured = null;
        await using var first = TestBot.Create(bot: builder => builder.ConfigureViews(defaults =>
        {
            captured = defaults;
            defaults.BackText = "first back";
            defaults.Pagination(options => { configured++; options.Previous("first prev").Next("first next"); });
        }));
        await using var second = TestBot.Create(bot: builder => builder.ConfigureViews(defaults =>
        {
            defaults.BackText = "second back";
            defaults.Pagination(options => options.Previous("second prev").Next("second next"));
        }));
        async Task Send(BotTestHost host) => await host.Services.GetRequiredService<IBotMessageSender>().SendAsync(42, (context, _) =>
        {
            context.Services.GetRequiredService<ViewData>().Set("name", "page");
            return Task.FromResult(context.Services.GetRequiredService<ConsistencyView>().Screen());
        });
        await Task.WhenAll(Send(first), Send(second));
        await Send(first);
        Assert.Equal(1, configured);
        Assert.NotSame(first.Services.GetRequiredService<ViewDefaults>(), second.Services.GetRequiredService<ViewDefaults>());
        Assert.Equal("first back", first.Services.GetRequiredService<ViewDefaults>().BackText);
        Assert.Equal("second back", second.Services.GetRequiredService<ViewDefaults>().BackText);
        Assert.Throws<InvalidOperationException>(() => captured!.BackText = "late");
        Assert.Throws<InvalidOperationException>(() => captured!.Pagination(options => options.Next("late")));
        static string[] Labels(SendMessageRequest request) => Assert.IsType<InlineKeyboardMarkup>(request.ReplyMarkup)
            .InlineKeyboard.SelectMany(row => row).Select(button => button.Text).ToArray();
        Assert.All(first.Telegram.RequestsOf<SendMessageRequest>(), request => Assert.Equal(new[] { "first prev", "2 / 3", "first next" }, Labels(request)));
        Assert.Equal(new[] { "second prev", "2 / 3", "second next" }, Labels(Assert.Single(second.Telegram.RequestsOf<SendMessageRequest>())));
        var explicitDefaults = Message.Create<ConsistencyView>(first.Services.GetRequiredService<ViewDefaults>(), nameof(ConsistencyView.Screen))
            .Paragraph("explicit").Pagination(2, 3, page => "page:" + page);
        Assert.Contains("first next", string.Join(" ", Assert.IsType<InlineKeyboardMarkup>(MessageEvaluation.Evaluate(explicitDefaults).Message.Keyboard)
            .InlineKeyboard.SelectMany(row => row).Select(button => button.Text)));
        var independent = MessageEvaluation.Evaluate(Content().Pagination(2, 3, page => "page:" + page)).Message;
        Assert.DoesNotContain("first", string.Join(" ", Assert.IsType<InlineKeyboardMarkup>(independent.Keyboard).InlineKeyboard.SelectMany(row => row).Select(button => button.Text)));
    }

    [Fact]
    public async Task Finalization_budget_is_independent_of_main_cancellation_and_nested_completion_shares_it()
    {
        var clock = new ManualNotificationClock();
        await using var bot = TestBot.Create(services => services.AddSingleton<TimeProvider>(clock),
            configuration: new Dictionary<string, string?> { ["FinalizationTimeout"] = "00:00:03" });
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await using var operation = await BotOperation.OpenAsync(bot.Services.GetRequiredService<IServiceScopeFactory>(),
            BotOperationMode.BackgroundDelivery, cancelled.Token);
        await operation.RunAsync(async context =>
        {
            await OperationFinalization.RunAsync(context, "outer", async outer =>
            {
                Assert.True(outer.CanBeCanceled);
                Assert.False(outer.IsCancellationRequested);
                clock.Advance(TimeSpan.FromSeconds(2));
                await OperationFinalization.RunAsync(context, "inner", inner =>
                {
                    Assert.Equal(outer, inner);
                    clock.Advance(TimeSpan.FromSeconds(1));
                    Assert.True(inner.IsCancellationRequested);
                    return Task.CompletedTask;
                });
            });
            await OperationFinalization.RunAsync(context, "next phase", token =>
            {
                Assert.False(token.IsCancellationRequested);
                return Task.CompletedTask;
            });
            return true;
        });
        Assert.Equal(0, clock.TimerCount);
    }

    [Fact]
    public async Task A_new_transparent_wrapper_executes_through_the_shared_result_contract()
    {
        await using var bot = TestBot.Create();
        await using var operation = await BotOperation.OpenAsync(bot.Services.GetRequiredService<IServiceScopeFactory>(),
            BotOperationMode.BackgroundDelivery, CancellationToken.None, chatId: 42);
        await operation.RunAsync(async context =>
        {
            var executor = context.Services.GetRequiredService<IBotResultExecutor>();
            var delivered = 0;
            await executor.ExecuteAsync(context, new TestWrapper(new DeliverMessage(Content()))
                .OnDelivered((_, _) => { delivered++; return Task.CompletedTask; }), CancellationToken.None);
            Assert.Equal(1, delivered);
            return true;
        });
        Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
    }

    [Fact]
    public async Task Cooperative_finalizer_times_out_using_TimeProvider_but_registered_disposal_still_finishes()
    {
        var clock = new ManualNotificationClock();
        await using var bot = TestBot.Create(services => services.AddSingleton<TimeProvider>(clock),
            configuration: new Dictionary<string, string?> { ["FinalizationTimeout"] = "00:00:03" });
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resource = new TestResource();
        var delivery = bot.Services.GetRequiredService<IBotMessageSender>().SendAsync(42, (context, _) =>
        {
            context.RegisterForDispose(resource);
            return Task.FromResult(Content().Finally(async token =>
            {
                started.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }));
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(resource.Disposed);
        clock.Advance(TimeSpan.FromSeconds(3));
        var failure = await Assert.ThrowsAsync<MessageDeliveryException>(() => delivery.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains(failure.Flatten().InnerExceptions, exception => exception is OperationCanceledException);
        Assert.True(resource.Disposed);
        Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
        Assert.Equal(0, clock.TimerCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Temporary_input_cleanup_uses_one_bounded_token_even_when_main_operation_is_cancelled(bool expire)
    {
        var clock = new ManualNotificationClock();
        await using var bot = TestBot.Create(services => services.AddSingleton<TimeProvider>(clock));
        using var cancellation = new CancellationTokenSource();
        var client = new CheckingClient(bot.Telegram);
        var update = new Update { Message = new Telegram.Bot.Types.Message
            { Id = 7, Chat = new Chat { Id = 42, Type = ChatType.Private }, From = new User { Id = 42, FirstName = "test" } } };
        await using var operation = await BotOperation.OpenAsync(bot.Services.GetRequiredService<IServiceScopeFactory>(),
            BotOperationMode.IncomingUpdate, cancellation.Token, update, client, finalizationTimeout: TimeSpan.FromSeconds(3));
        var context = operation.Context;
        context.State = new ChatState { Current = "previous" };
        var input = context.Services.GetRequiredService<ITemporaryInput>();
        var executor = context.Services.GetRequiredService<IBotResultExecutor>();
        var prompt = input.Begin("input", TemporaryInputKind.Location, _ => Content().RequestLocation("share"),
            new TemporaryInputOptions(TimeSpan.FromMinutes(1), "closed"));
        await executor.ExecuteAsync(context, prompt, cancellation.Token);
        var id = input.Current!.Id;
        client.Tokens.Clear();
        if (expire) client.Check = token => { Assert.True(token.CanBeCanceled); clock.Advance(TimeSpan.FromSeconds(3)); };
        cancellation.Cancel();
        await executor.ExecuteAsync(context, input.Cancel(id, "closed"), cancellation.Token);
        Assert.Null(input.Current);
        Assert.Equal("previous", context.State.Current);
        Assert.Equal(2, client.Tokens.Count);
        Assert.Equal(client.Tokens[0], client.Tokens[1]);
        Assert.All(client.Tokens, token => Assert.True(token.CanBeCanceled));
        Assert.Equal(expire, client.Tokens[0].IsCancellationRequested);
    }

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("-00:00:01")]
    [InlineData("60.00:00:00")]
    public void Finalization_timeout_configuration_is_validated(string timeout)
    {
        Assert.Contains("FinalizationTimeout", Assert.Throws<OptionsValidationException>(() => TestBot.Create(
            configuration: new Dictionary<string, string?> { ["FinalizationTimeout"] = timeout })).Message);
    }

    [Fact]
    public void Enum_identity_distinguishes_full_types_and_preserves_explicit_string_states()
    {
        var first = StateNames.Of(ModuleA.ProfileStep.Age);
        var second = StateNames.Of(ModuleB.ProfileStep.Age);
        Assert.NotEqual(first, second);
        Assert.Contains(typeof(ModuleA.ProfileStep).FullName!, first);
        Assert.Equal(first, Assert.Single(new StateAttribute(ModuleA.ProfileStep.Age).States));
        Assert.Equal("ProfileStep.Age", StateNames.Of("ProfileStep.Age"));
        Assert.NotEqual(first, StateNames.Of("ProfileStep.Age"));
        Assert.NotEqual(InteractionGroup.Key(ModuleA.ProfileStep.Age), InteractionGroup.Key(ModuleB.ProfileStep.Age));
        var previous = CultureInfo.CurrentCulture;
        try { CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR"); Assert.Equal(first, StateNames.Of(ModuleA.ProfileStep.Age)); }
        finally { CultureInfo.CurrentCulture = previous; }
        Assert.Throws<ArgumentException>(() => StateNames.Of((ModuleA.ProfileStep)123));
        Assert.Throws<ArgumentException>(() => StateNames.Of((FlagState)3));
        var customCulture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        customCulture.NumberFormat.NegativeSign = "custom-minus";
        try
        {
            CultureInfo.CurrentCulture = customCulture;
            Assert.EndsWith(":-1", StateNames.Of(SignedState.Negative));
            Assert.EndsWith(":18446744073709551615", StateNames.Of(UnsignedState.Maximum));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    private static class ModuleA { public enum ProfileStep { Age } }
    private static class ModuleB { public enum ProfileStep { Age } }
    [Flags] private enum FlagState { First = 1, Second = 2 }
    private enum SignedState : long { Negative = -1 }
    private enum UnsignedState : ulong { Maximum = ulong.MaxValue }
    private sealed record TestWrapper(IBotResult? Inner) : IResultWrapper
    {
        public IBotResult WithInner(IBotResult? inner) => this with { Inner = inner };
    }
    private sealed class TestResource : IAsyncDisposable
    {
        public bool Disposed { get; private set; }
        public async ValueTask DisposeAsync() { await Task.Yield(); Disposed = true; }
    }
    private sealed class CheckingClient(ITelegramBotClient inner) : DelegatingBotClient(inner)
    {
        public List<CancellationToken> Tokens { get; } = [];
        public Action<CancellationToken>? Check { get; set; }
        public override Task<TResponse> SendRequest<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
        {
            Tokens.Add(cancellationToken);
            if (request is DeleteMessageRequest) Check?.Invoke(cancellationToken);
            return base.SendRequest(request, cancellationToken);
        }
    }
}
