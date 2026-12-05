using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TelegramBotForge.Controllers;
using TelegramBotForge.Hosting;
using TelegramBotForge.Middleware;
using TelegramBotForge.Results;
using TelegramBotForge.State;
using TelegramBotForge.Testing;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Tests;

public sealed class ViewDataProbe
{
    public ConcurrentBag<(string Stage, BotContext Context, ViewData Data)> Entries { get; } = [];
    public ConcurrentBag<ViewDataLifetime> Lifetimes { get; } = [];
    public ViewDataFirstView? CapturedView { get; set; }
    public CancellationTokenSource? Cancellation { get; set; }
    public bool Parallel { get; set; }
    private int _arrivals;
    private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task Meet(CancellationToken ct)
    {
        if (!Parallel) return;
        if (Interlocked.Increment(ref _arrivals) == 2) _both.TrySetResult();
        await _both.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
    }
}

public sealed class ViewDataLifetime(ViewDataProbe probe) : IAsyncDisposable
{
    public bool Disposed { get; private set; }
    public ValueTask DisposeAsync()
    {
        Disposed = true;
        probe.Lifetimes.Add(this);
        return ValueTask.CompletedTask;
    }
}

public sealed class ViewDataMiddleware(ViewData data, ViewDataProbe probe, ViewDataLifetime lifetime) : IBotMiddleware
{
    public Task<IBotResult?> InvokeAsync(BotContext context, BotNext next, CancellationToken ct)
    {
        Assert.False(data.TryGet<string>("screen", out _));
        Assert.False(lifetime.Disposed);
        Assert.False(data.TryGet<object>("items", out _));
        Assert.False(data.TryGet<object>("state", out _));
        context.Items["items"] = "not copied";
        Assert.False(data.TryGet<object>("items", out _));
        data.Set("middleware", context.Update.Id);
        probe.Entries.Add(("middleware", context, data));
        return next(context, ct);
    }
}

public sealed class ViewDataFirstView(ViewDataProbe probe) : View
{
    public BotContext CurrentContext => Context;
    public ViewData CurrentData => ViewData;

    public Message Menu()
    {
        probe.Entries.Add(("first", Context, ViewData));
        return Message().Paragraph(ViewData.Get<string>("screen")).ValidationErrors(Context.Validation);
    }

    public Message Other()
    {
        probe.Entries.Add(("other", Context, ViewData));
        return Message().Paragraph(ViewData.Get<string>("screen"));
    }
}

public sealed class ViewDataSecondView(ViewDataProbe probe) : View
{
    public Message Menu()
    {
        probe.Entries.Add(("second", Context, ViewData));
        return Message().Paragraph(ViewData.Get<string>("screen"));
    }
}

public sealed class ViewDataController(ViewDataFirstView first, ViewDataSecondView second, ViewDataProbe probe, ViewDataLifetime lifetime) : BotController
{
    [Command("view_data"), Callback("view_data:{mode}")]
    public async Task<IBotResult> Open(CancellationToken ct, string mode = "reply")
    {
        Assert.Equal(Context.Update.Id, ViewData.Get<int>("middleware"));
        Assert.Same(ViewData, Context.Services.GetRequiredService<ViewData>());
        Assert.Same(Context, first.CurrentContext);
        Assert.Same(ViewData, first.CurrentData);
        Assert.False(ViewData.TryGet<string>("mode", out _));
        Assert.False(ViewData.TryGet<string>("state", out _));
        Assert.False(ViewData.TryGet<string>("text", out _));
        ViewData.Set("screen", "Screen " + Context.Update.Id);
        probe.Entries.Add(("controller", Context, ViewData));
        probe.CapturedView = first;
        await probe.Meet(ct);
        await Task.Yield();
        Assert.Equal("Screen " + Context.Update.Id, ViewData.Get<string>("screen"));
        if (mode == "throw") throw new InvalidOperationException("action failed");
        if (mode == "cancel")
        {
            probe.Cancellation!.Cancel();
            ct.ThrowIfCancellationRequested();
        }
        _ = first.Other();
        _ = second.Menu();
        var before = first.Menu();
        Context.SetValidationResult([("prepared.error", Array.Empty<object?>())]);
        var message = first.Menu();
        Assert.DoesNotContain("prepared.error", MessageEvaluation.Evaluate(before).Message.Text);
        Assert.Contains("prepared.error", MessageEvaluation.Evaluate(message).Message.Text);
        return (mode == "edit" ? Edit(message) : Reply(message)).OnDelivered(async (_, _) =>
        {
            await Task.Yield();
            Assert.False(lifetime.Disposed);
            Assert.Same(ViewData, first.CurrentData);
            probe.Entries.Add(("delivered", Context, ViewData));
        }).Finally(async () =>
        {
            await Task.Yield();
            Assert.False(lifetime.Disposed);
            Assert.Same(ViewData, Context.Services.GetRequiredService<ViewData>());
            _ = first.Other();
            probe.Entries.Add(("finally", Context, ViewData));
        });
    }
}

public enum ViewDataStep { First }

[Flow("view_data_flow", typeof(ViewDataStep), Start = ViewDataStep.First)]
public sealed class ViewDataFlowController : FlowController
{
    [Command("view_data_flow")]
    public Task<IBotResult?> Open(CancellationToken ct)
    {
        ViewData.Set("screen", "Prepared step");
        Context.SetValidationResult([("step.error", Array.Empty<object?>())]);
        return Started(Context, ct);
    }
    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => Task.FromResult<IBotResult?>(null);
}

public sealed class ViewDataFlowView(ViewDataProbe probe) : View
{
    [StepScreen(ViewDataStep.First)]
    public Message First()
    {
        probe.Entries.Add(("step", Context, ViewData));
        Assert.Same(Context, Context.Services.GetRequiredService<BotContext>());
        Assert.Equal(ValidationStatus.Invalid, Context.Validation.Status);
        return Message().Paragraph(ViewData.Get<string>("screen")).ValidationErrors(Context.Validation);
    }
}

public sealed class ViewDataTests
{
    private static BotTestHost Create(ViewDataProbe probe) => TestBot.Create(services =>
    {
        services.AddSingleton(probe);
        services.AddScoped<ViewDataLifetime>();
    }, bot => bot.UseMiddleware<ViewDataMiddleware>());

    [Fact]
    public void Values_are_replaced_ordinal_and_retained_by_reference_with_interface_compatibility()
    {
        var data = new ViewData();
        var values = new List<int> { 1, 2 };
        data.Set("plans", values);
        Assert.Same(values, data.Get<IReadOnlyList<int>>("plans"));
        Assert.Same(values, data.Get<IEnumerable<int>>("plans"));
        Assert.True(data.TryGet<IReadOnlyCollection<int>>("plans", out var collection));
        Assert.Same(values, collection);
        values.Add(3);
        Assert.Equal(3, data.Get<IReadOnlyCollection<int>>("plans").Count);
        Assert.False(data.TryGet<List<int>>("Plans", out _));
        data.Set("plans", 42);
        Assert.Equal(42, data.Get<int>("plans"));
        Assert.False(data.TryGet<long>("plans", out _));
        Assert.False(data.TryGet<string>("plans", out _));
        var error = Assert.Throws<InvalidCastException>(() => data.Get<string>("plans"));
        Assert.Contains("plans", error.Message);
        Assert.Contains("System.String", error.Message);
        Assert.Contains("System.Int32", error.Message);
        Assert.False(data.TryGet<object>("missing", out _));
        Assert.Contains("missing", Assert.Throws<KeyNotFoundException>(() => data.Get<object>("missing")).Message);
    }

    [Fact]
    public void Null_and_nullable_value_types_follow_assignment_compatibility_without_conversion()
    {
        var data = new ViewData();
        data.Set<string?>("null", null);
        Assert.Null(data.Get<string?>("null"));
        Assert.True(data.TryGet<object?>("null", out var value));
        Assert.Null(value);
        Assert.True(data.TryGet<int?>("null", out var optional));
        Assert.Null(optional);
        Assert.False(data.TryGet<int>("null", out _));
        Assert.Contains("null", Assert.Throws<InvalidCastException>(() => data.Get<int>("null")).Message);
        data.Set<int?>("number", 7);
        Assert.Equal(7, data.Get<int>("number"));
        Assert.Equal(7, data.Get<int?>("number"));
        Assert.False(data.TryGet<long?>("number", out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    public void All_operations_reject_empty_keys(string? key)
    {
        var data = new ViewData();
        Assert.ThrowsAny<ArgumentException>(() => data.Set(key!, 1));
        Assert.ThrowsAny<ArgumentException>(() => data.Get<int>(key!));
        Assert.ThrowsAny<ArgumentException>(() => data.TryGet<int>(key!, out _));
    }

    [Fact]
    public async Task Middleware_controller_and_multiple_screens_share_context_and_data_until_all_finalizers_finish()
    {
        var probe = new ViewDataProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        var result = await user.SendText("/view_data");
        Assert.Contains("prepared.error", result.Text);
        var expected = probe.Entries.First();
        Assert.All(probe.Entries, entry =>
        {
            Assert.Same(expected.Context, entry.Context);
            Assert.Same(expected.Data, entry.Data);
        });
        Assert.Contains(probe.Entries, entry => entry.Stage == "second");
        Assert.Contains(probe.Entries, entry => entry.Stage == "delivered");
        Assert.Contains(probe.Entries, entry => entry.Stage == "finally");
        Assert.True(Assert.Single(probe.Lifetimes).Disposed);
        Assert.Null(await user.GetState());
        Assert.Throws<InvalidOperationException>(() => probe.CapturedView!.CurrentContext);
    }

    [Fact]
    public async Task Reply_and_Edit_use_the_existing_delivery_pipeline()
    {
        var probe = new ViewDataProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendText("/view_data");
        var result = await user.SendCallback("view_data:edit");
        Assert.Single(result.Of<EditMessageTextRequest>());
        Assert.Empty(result.Of<SendMessageRequest>());
        Assert.Single(user.Messages);
        Assert.All(probe.Lifetimes, lifetime => Assert.True(lifetime.Disposed));
    }

    [Fact]
    public async Task StepScreen_has_initialized_properties_before_its_first_invocation()
    {
        var probe = new ViewDataProbe();
        await using var bot = Create(probe);
        var result = await bot.PrivateChat().SendText("/view_data_flow");
        Assert.Contains("Prepared step", result.Text);
        Assert.Contains("step.error", result.Text);
        var entries = probe.Entries.ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Same(entries[0].Context, entries[1].Context);
        Assert.Same(entries[0].Data, entries[1].Data);
        Assert.Contains(entries, entry => entry.Stage == "step");
    }

    [Fact]
    public async Task Prepared_data_is_neither_loaded_from_nor_written_to_existing_conversation_state()
    {
        var probe = new ViewDataProbe();
        var storage = new RecordingStateStorage();
        var state = new ChatState();
        state.Set("state", "Persisted business data");
        var key = new StateKey(701, 701);
        await storage.SaveAsync(key, state, TimeSpan.FromHours(1), CancellationToken.None);
        await using var bot = TestBot.Create(services =>
        {
            services.AddSingleton(probe);
            services.AddScoped<ViewDataLifetime>();
            services.AddSingleton<IStateStorage>(storage);
        }, builder => builder.UseMiddleware<ViewDataMiddleware>());
        var user = bot.PrivateChat(userId: key.UserId);

        var result = await user.SendText("/view_data");

        Assert.Contains("Screen ", result.Text);
        Assert.Contains(probe.Entries, entry => entry.Stage == "delivered");
        var persisted = await user.GetState();
        Assert.NotNull(persisted);
        Assert.Equal("Persisted business data", persisted.Get<string>("state"));
        Assert.Single(persisted.Data);
        Assert.Equal(1, storage.Saves);
        Assert.Equal(0, storage.Removals);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sequential_and_parallel_updates_of_one_user_have_isolated_containers(bool parallel)
    {
        var probe = new ViewDataProbe { Parallel = parallel };
        await using var bot = Create(probe);
        var dispatcher = bot.Services.GetRequiredService<UpdateDispatcher>();
        Task Dispatch(int id) => dispatcher.DispatchAsync(new Update
        {
            Id = id, Message = new Telegram.Bot.Types.Message
            {
                Id = id, Text = "/view_data", Chat = new Chat { Id = 700, Type = ChatType.Private },
                From = new User { Id = 700, FirstName = "Same user" }
            }
        }, false, CancellationToken.None);
        if (parallel) await Task.WhenAll(Dispatch(1), Dispatch(2));
        else { await Dispatch(1); await Dispatch(2); }
        var groups = probe.Entries.GroupBy(entry => entry.Context.Update.Id).ToArray();
        Assert.Equal(2, groups.Length);
        Assert.NotSame(groups[0].First().Data, groups[1].First().Data);
        Assert.NotSame(groups[0].First().Context, groups[1].First().Context);
        foreach (var group in groups)
        {
            Assert.All(group, entry => Assert.Same(group.First().Data, entry.Data));
            Assert.Equal("Screen " + group.Key, group.First().Data.Get<string>("screen"));
        }
        Assert.Equal(2, probe.Lifetimes.Count);
    }

    [Theory]
    [InlineData("throw")]
    [InlineData("cancel")]
    public async Task Operation_scope_is_disposed_on_action_failure_and_cancellation(string mode)
    {
        using var cancellation = new CancellationTokenSource();
        var probe = new ViewDataProbe { Cancellation = cancellation };
        await using var bot = Create(probe);
        await bot.PrivateChat().SendCallback("view_data:" + mode, ct: cancellation.Token);
        Assert.True(Assert.Single(probe.Lifetimes).Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Result_failure_and_cancellation_run_finalizers_before_scope_disposal(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        var probe = new ViewDataProbe();
        await using var bot = Create(probe);
        bot.Telegram.Handle<SendMessageRequest>(_ =>
        {
            if (!cancel) throw new ApiRequestException("send failed", 500);
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });
        await bot.PrivateChat().SendText("/view_data", cancellation.Token);
        Assert.Contains(probe.Entries, entry => entry.Stage == "finally");
        Assert.DoesNotContain(probe.Entries, entry => entry.Stage == "delivered");
        Assert.True(Assert.Single(probe.Lifetimes).Disposed);
    }

    [Fact]
    public void Uninitialized_properties_fail_clearly_and_singleton_registrations_are_rejected()
    {
        var view = new ViewDataFirstView(new ViewDataProbe());
        Assert.Contains("initialized", Assert.Throws<InvalidOperationException>(() => view.CurrentContext).Message);
        Assert.Contains("scoped", Assert.Throws<InvalidOperationException>(() => view.CurrentData).Message);
        var services = new ServiceCollection();
        services.AddSingleton<ViewDataFirstView>();
        Assert.Contains("singleton", Assert.Throws<InvalidOperationException>(() => ViewRegistration.ValidateLifetimes(services)).Message);
        services.Clear();
        services.AddSingleton<ViewData>();
        Assert.Contains("ViewData", Assert.Throws<InvalidOperationException>(() => ViewRegistration.ValidateLifetimes(services)).Message);
    }

    [Fact]
    public async Task ViewData_does_not_own_or_dispose_saved_objects()
    {
        var services = new ServiceCollection().AddScoped<ViewData>().BuildServiceProvider();
        var stored = new SavedObject();
        await using (var scope = services.CreateAsyncScope())
            scope.ServiceProvider.GetRequiredService<ViewData>().Set("object", stored);
        Assert.False(stored.Disposed);
        await services.DisposeAsync();
        Assert.False(stored.Disposed);
    }

    [Fact]
    public async Task Reference_values_need_no_serialization_and_are_not_disposed_asynchronously()
    {
        await using var services = new ServiceCollection().AddScoped<ViewData>().BuildServiceProvider();
        var stored = new AsyncSavedObject();
        await using (var firstScope = services.CreateAsyncScope())
        await using (var secondScope = services.CreateAsyncScope())
        {
            var first = firstScope.ServiceProvider.GetRequiredService<ViewData>();
            var second = secondScope.ServiceProvider.GetRequiredService<ViewData>();
            first.Set("object", stored);
            Assert.False(second.TryGet<AsyncSavedObject>("object", out _));
            second.Set("object", stored);
            Assert.Same(stored, first.Get<IAsyncDisposable>("object"));
            Assert.Same(stored, second.Get<AsyncSavedObject>("object"));
        }
        Assert.False(stored.Disposed);
    }

    [Fact]
    public async Task DI_resolved_view_outside_an_operation_has_no_fictitious_context()
    {
        await using var bot = Create(new ViewDataProbe());
        await using var outside = bot.Services.CreateAsyncScope();
        var view = outside.ServiceProvider.GetRequiredService<ViewDataFirstView>();
        Assert.Contains("only inside", Assert.Throws<InvalidOperationException>(() => view.CurrentContext).Message);
        Assert.Throws<InvalidOperationException>(() => view.CurrentData);
    }

    [Fact]
    public void Discovery_rejects_declared_singleton_contextual_views()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("SingletonView" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
        var type = assembly.DefineDynamicModule("Views").DefineType("InvalidSingletonView", TypeAttributes.Public, typeof(View));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        type.SetCustomAttribute(new CustomAttributeBuilder(typeof(ViewAttribute).GetConstructor(Type.EmptyTypes)!, [],
            [typeof(ViewAttribute).GetProperty(nameof(ViewAttribute.Lifetime))!], [ServiceLifetime.Singleton]));
        type.CreateType();
        Assert.Contains("singleton", Assert.Throws<InvalidOperationException>(() => ViewRegistration.AddViews(new ServiceCollection(), assembly)).Message);
    }

    private sealed class SavedObject : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class AsyncSavedObject : IAsyncDisposable
    {
        public bool Disposed { get; private set; }
        public string CannotSerialize => throw new InvalidOperationException("ViewData must not serialize its values.");
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingStateStorage : IStateStorage
    {
        private readonly InMemoryStateStorage _storage = new();
        public int Saves { get; private set; }
        public int Removals { get; private set; }
        public ValueTask<ChatState?> GetAsync(StateKey key, CancellationToken ct) => _storage.GetAsync(key, ct);
        public ValueTask SaveAsync(StateKey key, ChatState state, TimeSpan timeToLive, CancellationToken ct)
        {
            Saves++;
            return _storage.SaveAsync(key, state, timeToLive, ct);
        }
        public ValueTask RemoveAsync(StateKey key, CancellationToken ct)
        {
            Removals++;
            return _storage.RemoveAsync(key, ct);
        }
    }
}
