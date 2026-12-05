using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramBotForge.Controllers;
using TelegramBotForge.Flows;
using TelegramBotForge.Media;
using TelegramBotForge.Results;
using TelegramBotForge.State;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;

namespace TelegramBotForge.Tests;

public enum ProfileFlowStep { Media = 1, City = 3, Age = 10 }
public enum ShortFlowStep { Only }

public sealed class FlowProbe
{
    public List<string> Events { get; } = [];
    public List<BotContext> Contexts { get; } = [];
    public bool FailNext { get; set; }
    public bool FailBack { get; set; }
    public bool FailInput { get; set; }
    public bool FailFinalizer { get; set; }
    public bool ForceCity { get; set; }
    public bool WithPhoto { get; set; }
}

[Flow("test_profile", typeof(ProfileFlowStep), Start = ProfileFlowStep.Age)]
[UpdateMapping("flow_profile:")]
[FlowRejectFilter]
public sealed class ProfileFlowController(FlowProbe probe, ProfileFlowView view) : FlowController
{
    [Command("flow_profile"), Callback("open")]
    public Task<IBotResult?> Open(BotContext context, CancellationToken ct) => Started(context, ct);

    public override Task<IBotResult?> Started(BotContext context, CancellationToken ct)
    {
        probe.Events.Add("started");
        return probe.ForceCity ? ShowStep(context, ProfileFlowStep.City, ct) : base.Started(context, ct);
    }

    [Step(ProfileFlowStep.Age, Next = ProfileFlowStep.City), Text]
    public void Age(string text, BotContext context, CancellationToken ct)
    {
        Assert.Same(Context, context);
        Assert.Equal(context.CancellationToken, ct);
        probe.Contexts.Add(context);
        if (probe.FailInput) throw new InvalidOperationException("input failed");
        State.Set("profile.age", text);
        probe.Events.Add("age input");
    }

    [Step(ProfileFlowStep.City, Previous = ProfileFlowStep.Age, Next = ProfileFlowStep.Media), Text]
    public void City(string text) => State.Set("profile.city", text);

    [Step(ProfileFlowStep.City), OnBack]
    public Task PrepareBack([FromServices] FlowProbe injected, CancellationToken ct)
    {
        Assert.Same(probe, injected);
        if (probe.FailBack) throw new InvalidOperationException("back failed");
        probe.Events.Add("back hook");
        return Task.CompletedTask;
    }

    [Step(ProfileFlowStep.Media, Previous = ProfileFlowStep.City, Complete = true), Callback("done")]
    public void Done() => probe.Events.Add("done input");

    [Step(ProfileFlowStep.Media), Media(MediaType.Photo)]
    public void AddPhoto()
    {
        probe.Events.Add("photo input");
        State.Set("profile.photoCount", State.Get<int>("profile.photoCount") + 1);
    }

    [Step(ProfileFlowStep.Media), Callback("stay")]
    public void Stay() => probe.Events.Add("stay input");

    [Step(ProfileFlowStep.Media), OnNext]
    public Task PrepareNext(CancellationToken ct)
    {
        if (probe.FailNext) throw new InvalidOperationException("next failed");
        probe.Events.Add("next hook");
        return Task.CompletedTask;
    }

    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct)
    {
        probe.Events.Add("completed");
        return Task.FromResult<IBotResult?>(Reply(view.Summary()));
    }

    [OnEdited]
    public IBotResult Edited()
    {
        probe.Events.Add("edited");
        return Reply(view.Summary());
    }

    [OnEdited(ProfileFlowStep.Media)]
    public Task<IBotResult?> MediaEdited(BotContext context, CancellationToken ct)
    {
        probe.Events.Add("media edited");
        return Task.FromResult<IBotResult?>(Reply(view.Summary()));
    }
}

public sealed class ProfileFlowView(FlowProbe probe) : View
{
    [StepScreen(ProfileFlowStep.Age)]
    public Message Age(BotContext context)
    {
        probe.Contexts.Add(context);
        return Message().Paragraph("Age").ValidationErrors(context.Validation)
            .Row(FlowButtons.Back("Back"), FlowButtons.Next("Next"));
    }

    [StepScreen(ProfileFlowStep.City)]
    public async Task<Message> City(BotContext context, CancellationToken ct)
    {
        await Task.Yield();
        probe.Contexts.Add(context);
        ct.ThrowIfCancellationRequested();
        return Message().Paragraph("City").Row(FlowButtons.Back("Back"), FlowButtons.Next("Next"));
    }

    [StepScreen(ProfileFlowStep.Media)]
    public ValueTask<Message> Media(CancellationToken ct)
    {
        var message = Message().Paragraph("Media").Row(FlowButtons.Back("Back"), FlowButtons.Next("Next"));
        if (probe.WithPhoto) message = message.Photo(MediaFile.FromFileId(MediaType.Photo, "flow-photo"));
        if (probe.FailFinalizer) message = message.Finally((Action)(() => throw new InvalidOperationException("finalizer failed")));
        return ValueTask.FromResult(message);
    }

    public Message Summary() => Message().Paragraph("Profile").Component(body => body.Details("Edit", details =>
        details.Row(FlowButtons.Edit("Edit age", ProfileFlowStep.Age), FlowButtons.Edit("Edit media", ProfileFlowStep.Media),
            FlowButtons.Edit("Edit short", ShortFlowStep.Only))));
}

[Flow("test_short", typeof(ShortFlowStep), Start = ShortFlowStep.Only)]
public sealed class ShortFlowController(FlowProbe probe) : FlowController
{
    [Command("flow_short")]
    public Task<IBotResult?> Open(BotContext context, CancellationToken ct) => Started(context, ct);
    [Step(ShortFlowStep.Only, Complete = true), Text]
    public void Input() => probe.Events.Add("short input");
    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct)
    {
        probe.Events.Add("short completed");
        return Task.FromResult<IBotResult?>(Reply("Short complete"));
    }
}

[View]
public sealed class ShortFlowView
{
    [StepScreen(ShortFlowStep.Only)]
    public Message Only() => Message.Create<ShortFlowView>().Paragraph("Only")
        .Row(FlowButtons.Back("Back"), FlowButtons.Next("Next"));
}

[UpdateMapping("flow_plain:")]
public sealed class FlowPlainController(ProfileFlowView view) : BotController
{
    [Command("flow_summary")]
    public IBotResult Summary() => Reply(view.Summary());
    [Command("flow_plain"), Callback("privacy")]
    public IBotResult Privacy() => Reply("Privacy");
    [Callback("gender:{gender}")]
    public IBotResult Gender(string gender) => Reply(gender);
}

public sealed class FlowRejectFilter : BotFilterAttribute
{
    public override Task<IBotResult?> OnActionAsync(BotActionContext action, BotActionNext next, CancellationToken ct)
    {
        if (action.Context.Text == "blocked")
        {
            action.Context.SetValidationResult([("rejected", Array.Empty<object?>())]);
            return next();
        }
        if (action.Context.Text != "reject") return next();
        action.Context.SetValidationResult([("rejected", Array.Empty<object?>())]);
        return action.Context.Services.GetRequiredService<FlowRuntime>().CurrentScreenAsync(typeof(ProfileFlowController), ct);
    }
}

public sealed class FlowTests
{
    private static BotTestHost Create(FlowProbe? probe = null) => TestBot.Create(services => services.AddSingleton(probe ?? new FlowProbe()));
    private static FlowDefinition Definition(BotTestHost bot) => bot.Services.GetRequiredService<Routing.ActionRegistry>().Flows.Controllers[typeof(ProfileFlowController)];
    private static async Task<FlowSession?> Session(BotTestHost bot, TestChat user) => (await user.GetState())?.Get<FlowSession>(Definition(bot).StateKey);
    private static string Button(TestChat user, string text) => ((InlineKeyboardMarkup)user.LastMessage!.ReplyMarkup!).InlineKeyboard
        .SelectMany(row => row).Single(button => button.Text == text).CallbackData!;

    [Fact]
    public async Task Starts_at_Start_resumes_saved_step_and_reuses_the_operation_context()
    {
        var probe = new FlowProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        Assert.Equal("Age", (await user.SendText("/flow_profile")).Text);
        Assert.Empty((await user.PressButton("Back")).Texts);
        Assert.Equal("City", (await user.SendText("25")).Text);
        Assert.Same(probe.Contexts[^1], probe.Contexts[^2]);
        Assert.Equal("City", (await user.SendCallback("flow_profile:open")).Text);
        Assert.Equal(2, probe.Events.Count(entry => entry == "started"));
        Assert.Equal("City", (await Session(bot, user))!.Step);
        Assert.Equal("25", (await user.GetState())!.Get<string>("profile.age"));
    }

    [Fact]
    public async Task Next_and_Back_navigate_without_invoking_destination_input()
    {
        var probe = new FlowProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendText("/flow_profile");
        Assert.Equal("City", (await user.PressButton("Next")).Text);
        Assert.Equal("Age", (await user.PressButton("Back")).Text);
        Assert.Equal(new[] { "started", "back hook" }, probe.Events);
        await user.PressButton("Next");
        await user.PressButton("Next");
        Assert.Equal("Media", (await Session(bot, user))!.Step);
        Assert.Equal("City", (await user.PressButton("Back")).Text);
    }

    [Fact]
    public async Task Input_without_Next_does_not_inherit_automatic_navigation_from_another_handler()
    {
        var probe = new FlowProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendText("/flow_profile");
        await user.PressButton("Next");
        await user.PressButton("Next");
        Assert.True((await user.SendPhoto()).IsEmpty);
        Assert.Empty((await user.SendCallback("flow_profile:stay")).Texts);
        Assert.Equal("Media", (await Session(bot, user))!.Step);
        var next = Button(user, "Next");
        await user.SendCallback("flow_profile:done");
        Assert.Equal(1, probe.Events.Count(entry => entry == "next hook"));
        Assert.Equal(1, probe.Events.Count(entry => entry == "completed"));
        Assert.Empty((await user.SendCallback(next)).Texts);
        Assert.Equal(1, probe.Events.Count(entry => entry == "completed"));
        Assert.Null((await user.GetState())!.Get<string>(FlowRuntime.ActiveKey));
    }

    [Theory]
    [InlineData("input")]
    [InlineData("back")]
    [InlineData("next")]
    public async Task Exceptions_in_input_or_navigation_hooks_leave_the_saved_step_unchanged(string failure)
    {
        var probe = new FlowProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendText("/flow_profile");
        if (failure != "input") await user.PressButton("Next");
        if (failure == "next") await user.PressButton("Next");
        var previous = await Session(bot, user);
        probe.FailInput = failure == "input";
        probe.FailBack = failure == "back";
        probe.FailNext = failure == "next";
        if (failure == "input") await user.SendText("25");
        else await user.PressButton(failure == "back" ? "Back" : "Next");
        Assert.Equal(previous!.Step, (await Session(bot, user))!.Step);
        Assert.DoesNotContain("completed", probe.Events);
    }

    [Theory]
    [InlineData("Edit age", "Age", "edited")]
    [InlineData("Edit media", "Media", "media edited")]
    [InlineData("Edit short", "Only", "short completed")]
    public async Task Edit_opens_without_an_active_flow_and_selects_exactly_one_closing_handler(string button, string screen, string completed)
    {
        var probe = new FlowProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendText("/flow_summary");
        Assert.Equal(screen, (await user.PressButton(button)).Text);
        await user.PressButton("Next");
        Assert.Equal(1, probe.Events.Count(entry => entry == completed));
        Assert.Equal(1, probe.Events.Count(entry => entry is "edited" or "media edited" or "completed" or "short completed"));
        Assert.Null((await user.GetState())!.Get<string>(FlowRuntime.ActiveKey));
    }

    [Fact]
    public async Task Explicit_Edit_target_wins_over_saved_progress_and_Started_selection()
    {
        var probe = new FlowProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendText("/flow_profile");
        await user.PressButton("Next");
        await user.PressButton("Next");
        await user.SendText("/flow_summary");
        probe.ForceCity = true;
        Assert.Equal("Age", (await user.PressButton("Edit age")).Text);
        Assert.True((await Session(bot, user))!.Editing);
        Assert.StartsWith("Profile", (await user.SendText("31")).Text);
        Assert.Equal("31", (await user.GetState())!.Get<string>("profile.age"));
        Assert.Equal("Media", (await Session(bot, user))!.ResumeStep);
        probe.ForceCity = false;
        Assert.Equal("Media", (await user.SendText("/flow_profile")).Text);
        Assert.Equal(3, probe.Events.Count(entry => entry == "started"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Separate_media_edit_stays_for_photo_and_Back_or_Next_closes_without_following_Next(bool back)
    {
        var probe = new FlowProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendText("/flow_summary");
        await user.PressButton("Edit media");
        Assert.True((await user.SendPhoto()).IsEmpty);
        Assert.True((await Session(bot, user))!.Editing);
        await user.PressButton(back ? "Back" : "Next");
        Assert.Equal(new[] { "started", "photo input", back ? "media edited" : "next hook", "media edited" }.Distinct(), probe.Events);
        Assert.DoesNotContain("completed", probe.Events);
        Assert.False((await Session(bot, user))!.Editing);
        Assert.Equal(1, (await user.GetState())!.Get<int>("profile.photoCount"));
    }

    [Fact]
    public async Task Button_scope_rejects_other_users_chats_old_screens_and_old_openings()
    {
        await using var bot = Create();
        var user = bot.PrivateChat(userId: 801);
        await user.SendText("/flow_profile");
        var message = user.LastMessage!;
        var old = Button(user, "Next");
        Assert.Empty((await bot.PrivateChat(userId: 802).SendCallback(old, message)).Texts);
        Assert.Empty((await bot.GroupChat(chatId: -90, userId: 801).SendCallback(old)).Texts);
        await user.SendText("/flow_profile");
        Assert.Empty((await user.SendCallback(old, message)).Texts);
        var current = Button(user, "Next");
        await user.SendCallback(current);
        Assert.Empty((await user.SendCallback(current)).Texts);
        Assert.Equal("City", (await Session(bot, user))!.Step);
    }

    [Fact]
    public async Task UpdateMapping_prefixes_callbacks_and_keeps_commands_unchanged()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        Assert.Equal("Privacy", (await user.SendText("/flow_plain")).Text);
        Assert.Equal("Privacy", (await user.SendCallback("flow_plain:privacy")).Text);
        Assert.Equal("woman", (await user.SendCallback("flow_plain:gender:woman")).Text);
        Assert.Empty((await user.SendCallback("privacy")).Texts);
        Assert.Empty((await user.SendCallback("flow_profile:gender:woman")).Texts);
    }

    [Fact]
    public async Task Failed_screen_delivery_does_not_advance_and_confirmed_delivery_survives_finalizer_failure()
    {
        var probe = new FlowProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendText("/flow_profile");
        await user.PressButton("Next");
        var button = Button(user, "Next");
        bot.Telegram.Handle<EditMessageTextRequest>(_ => throw new ApiRequestException("Bad Request: can't parse entities", 400));
        await user.SendCallback(button);
        Assert.Equal("City", (await Session(bot, user))!.Step);
        bot.Telegram.Handle<EditMessageTextRequest>(_ => null);
        probe.FailFinalizer = true;
        await user.SendCallback(button);
        var delivered = (await Session(bot, user))!;
        Assert.Equal("Media", delivered.Step);
        Assert.Equal(user.LastMessage!.Id, delivered.Delivery!.PrimaryMessageId);
        Assert.Empty((await user.SendCallback(button)).Texts);
    }

    [Fact]
    public async Task Receipts_track_replacement_and_all_associated_media_without_clearing_application_state()
    {
        var probe = new FlowProbe { WithPhoto = true };
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendText("/flow_profile");
        await user.SendText("27");
        var oldId = user.LastMessage!.Id;
        bot.Telegram.Handle<EditMessageTextRequest>(_ => throw new ApiRequestException("Bad Request: message to edit not found", 400));
        await user.PressButton("Next");
        var media = (await Session(bot, user))!.Delivery!;
        Assert.NotEqual(oldId, media.PrimaryMessageId);
        Assert.Single(media.AssociatedMessageIds);
        Assert.Equal(user.LastMessage!.Id, media.PrimaryMessageId);
        await user.PressButton("Back");
        Assert.Empty((await Session(bot, user))!.Delivery!.AssociatedMessageIds);
        Assert.DoesNotContain(user.Messages, message => media.AssociatedMessageIds.Contains(message.Id));
        Assert.Equal("27", (await user.GetState())!.Get<string>("profile.age"));
    }

    [Fact]
    public async Task Existing_controllers_views_and_manual_state_continue_working()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        Assert.Equal("Hello!", (await user.SendText("/start")).Text);
        await user.SendText("/signup");
        await user.SendText("Sam");
        Assert.Equal("Thanks, Sam!", (await user.SendText("30")).Text);
    }

    [Fact]
    public async Task Validation_rejection_skips_input_and_transition_and_current_screen_reads_the_same_result()
    {
        var probe = new FlowProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendText("/flow_profile");
        Assert.True((await user.SendText("blocked")).IsEmpty);
        var response = await user.SendText("reject");
        Assert.Equal("Age\n\nrejected", response.Text);
        Assert.Equal("Age", (await Session(bot, user))!.Step);
        Assert.DoesNotContain("age input", probe.Events);
        Assert.Equal(Validation.ValidationStatus.Invalid, probe.Contexts[^1].Validation.Status);
        Assert.Equal("rejected", Assert.Single(probe.Contexts[^1].Validation.Errors).Message);
    }

    [Fact]
    public async Task Failed_initial_delivery_does_not_open_a_flow()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        bot.Telegram.Handle<SendMessageRequest>(_ => throw new ApiRequestException("Bad Request", 400));
        await user.SendText("/flow_profile");
        Assert.Null(await Session(bot, user));
        Assert.Null((await user.GetState())?.Get<string>(FlowRuntime.ActiveKey));
    }

    [Fact]
    public async Task Conversation_state_is_loaded_once_per_update_and_completion_preserves_other_namespaces()
    {
        var storage = new CountingFlowStorage();
        await using var bot = TestBot.Create(services =>
        {
            services.AddSingleton(new FlowProbe());
            services.AddSingleton<IStateStorage>(storage);
        });
        var user = bot.PrivateChat(userId: 999);
        var state = new ChatState("external.manual", new Dictionary<string, string>(), DateTimeOffset.UtcNow);
        state.Set("other.mechanism", "keep");
        await storage.SaveAsync(new StateKey(999, 999), state, TimeSpan.FromHours(1), CancellationToken.None);
        await user.SendText("/flow_profile");
        await user.PressButton("Next");
        await user.PressButton("Next");
        await user.PressButton("Next");
        Assert.Equal(4, storage.Reads);
        Assert.Equal("keep", (await user.GetState())!.Get<string>("other.mechanism"));
        Assert.Equal("external.manual", (await user.GetState())!.Current);
    }

    [Fact]
    public async Task Separate_chats_and_users_keep_independent_active_steps()
    {
        await using var bot = Create();
        var first = bot.GroupChat(chatId: -101, userId: 10);
        var second = bot.GroupChat(chatId: -101, userId: 11);
        var third = bot.GroupChat(chatId: -102, userId: 10);
        await first.SendText("/flow_profile");
        var firstMessage = first.LastMessage!;
        var firstNext = Button(first, "Next");
        await second.SendText("/flow_profile");
        await third.SendText("/flow_short");
        await first.SendCallback(firstNext, firstMessage);
        Assert.Equal("City", (await Session(bot, first))!.Step);
        Assert.Equal("Age", (await Session(bot, second))!.Step);
        Assert.Null(await Session(bot, third));
        Assert.Equal("test_short", (await third.GetState())!.Get<string>(FlowRuntime.ActiveKey));
    }

    [Fact]
    public async Task Old_edit_buttons_cannot_reopen_a_newer_editor()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendText("/flow_summary");
        var oldMessage = user.LastMessage!;
        var edit = Button(user, "Edit age");
        await user.SendCallback(edit);
        await user.PressButton("Back");
        await user.PressButton("Edit media");
        Assert.Empty((await user.SendCallback(edit, oldMessage)).Texts);
        Assert.Equal("Media", (await Session(bot, user))!.Step);
    }

    private sealed class CountingFlowStorage : IStateStorage
    {
        private readonly InMemoryStateStorage _inner = new();
        public int Reads { get; private set; }
        public ValueTask<ChatState?> GetAsync(StateKey key, CancellationToken ct)
        {
            Reads++;
            return _inner.GetAsync(key, ct);
        }
        public ValueTask SaveAsync(StateKey key, ChatState state, TimeSpan timeToLive, CancellationToken ct) =>
            _inner.SaveAsync(key, state, timeToLive, ct);
        public ValueTask RemoveAsync(StateKey key, CancellationToken ct) => _inner.RemoveAsync(key, ct);
    }

    [Flow("invalid-flow", typeof(ProfileFlowStep), Start = ShortFlowStep.Only)]
    private sealed class InvalidFlow<T> : FlowController
    {
        public InvalidFlow() { }
        public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => Task.FromResult<IBotResult?>(null);
    [Step(ProfileFlowStep.Age, Next = ProfileFlowStep.City, Complete = true), Text]
        public void Input() { }
        [Step(ProfileFlowStep.Age, Previous = ProfileFlowStep.City), OnNext]
        public void Prepare() { }
        [Step(ProfileFlowStep.Age, Previous = ProfileFlowStep.Media), OnNext]
        public void PrepareAgain() { }
        [OnEdited] public void First() { }
        [OnEdited] public void Second() { }
    }

    [Fact]
    public void Startup_reports_conflicting_navigation_lifecycle_and_step_configuration()
    {
        var errors = new List<string>();
        FlowRegistry.Build([], [typeof(InvalidFlow<int>)], [], null, errors);
        var report = string.Join("\n", errors);
        Assert.Contains("Start must be a defined", report);
        Assert.Contains("Next and Complete", report);
        Assert.Contains("conflicting Previous", report);
        Assert.Contains("duplicate OnNext", report);
        Assert.Contains("duplicate OnEdited", report);
        Assert.Contains("missing StepScreen", report);
    }

    [Flow("test_profile", typeof(ShortFlowStep), Start = ShortFlowStep.Only)]
    private sealed class DuplicateIdFlow<T> : FlowController
    {
        public DuplicateIdFlow() { }
        public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => Task.FromResult<IBotResult?>(null);
    }

    [Flow("other-profile", typeof(ProfileFlowStep), Start = ProfileFlowStep.Age)]
    private sealed class DuplicateEnumFlow<T> : FlowController
    {
        public DuplicateEnumFlow() { }
        public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => Task.FromResult<IBotResult?>(null);
        public new Task<IBotResult?> NavigateNext(BotContext context, CancellationToken ct) => Task.FromResult<IBotResult?>(null);
    }

    [Fact]
    public void Startup_rejects_duplicate_ids_enums_and_hidden_library_navigation()
    {
        var errors = new List<string>();
        FlowRegistry.Build([], [typeof(ProfileFlowController), typeof(DuplicateIdFlow<int>), typeof(DuplicateEnumFlow<int>)], [], null, errors);
        Assert.Contains(errors, error => error.Contains("identifiers must be nonempty and unique"));
        Assert.Contains(errors, error => error.Contains("step types must be unique enums"));
        errors.Clear();
        FlowRegistry.Build([], [typeof(DuplicateEnumFlow<int>)], [], null, errors);
        Assert.Contains(errors, error => error.Contains("cannot be hidden or overloaded"));
    }

    [Fact]
    public void Startup_rejects_ambiguous_screens_and_unsupported_screen_signatures()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("InvalidFlowViews" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
        var view = assembly.DefineDynamicModule("Views").DefineType("InvalidFlowView", TypeAttributes.Public);
        view.SetCustomAttribute(new CustomAttributeBuilder(typeof(ViewAttribute).GetConstructor(Type.EmptyTypes)!, []));
        Screen("BadAge", ProfileFlowStep.Age, typeof(Message), [typeof(int)]);
        Screen("OtherAge", ProfileFlowStep.Age, typeof(Message), []);
        Screen("BadCity", ProfileFlowStep.City, typeof(string), []);
        view.CreateType();
        var errors = new List<string>();
        FlowRegistry.Build([assembly], [typeof(ProfileFlowController)], [], null, errors);
        Assert.Contains(errors, error => error.Contains("ambiguous StepScreen"));
        Assert.Equal(2, errors.Count(error => error.Contains("accepts only BotContext and CancellationToken")));

        void Screen(string name, ProfileFlowStep step, Type result, Type[] parameters)
        {
            var method = view.DefineMethod(name, MethodAttributes.Public, result, parameters);
            method.SetCustomAttribute(new CustomAttributeBuilder(typeof(StepScreenAttribute).GetConstructor([typeof(object)])!, [step]));
            method.GetILGenerator().Emit(OpCodes.Ldnull);
            method.GetILGenerator().Emit(OpCodes.Ret);
        }
    }
}
