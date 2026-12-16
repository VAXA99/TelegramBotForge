using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Types.Enums;
using TelegramBotForge.Configurations;
using TelegramBotForge.Controllers;
using TelegramBotForge.Flows;
using TelegramBotForge.Results;
using TelegramBotForge.Routing;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Tests;

public enum TypedDeviceKind { Phone, Laptop, Tablet }

public enum TypedDeviceStep { Kind, Name }

public sealed class TypedDeviceDraft
{
    public Guid Key { get; set; }
    public TypedDeviceKind? Kind { get; set; }
    public Guid SeenAtChoice { get; set; }
}

public sealed record TypedCreatedDevice(string Name, TypedDeviceKind Kind, Guid Key);

public sealed class TypedDeviceStore
{
    public Dictionary<Guid, TypedCreatedDevice> Created { get; } = [];

    public TypedCreatedDevice Create(Guid key, string name, TypedDeviceKind kind) =>
        Created.TryGetValue(key, out var existing) ? existing : Created[key] = new TypedCreatedDevice(name, kind, key);
}

[Flow("typed-device", typeof(TypedDeviceStep), Start = TypedDeviceStep.Kind)]
[UpdateMapping("tdev:")]
public sealed class TypedDeviceController(TypedDeviceStore store) : FlowController<TypedDeviceDraft, TypedCreatedDevice>
{
    [Callback("open")]
    public Task<IBotResult?> Open(CancellationToken ct) => Start(opening => new TypedDeviceDraft { Key = opening }, ct);

    [Command("tdev_peek")]
    public IBotResult Peek() => Reply($"Kind {Data.Kind}");

    [Step(TypedDeviceStep.Kind, Next = TypedDeviceStep.Name), Choice]
    public void Select(TypedDeviceKind kind)
    {
        Data.Kind = kind;
        Data.SeenAtChoice = Flow.OpeningId;
    }

    [Step(TypedDeviceStep.Name, Previous = TypedDeviceStep.Kind, Complete = true), Text]
    public TypedCreatedDevice SetName(string text)
    {
        Assert.Equal(Data.Key, Flow.OpeningId);
        Assert.Equal(Data.SeenAtChoice, Flow.OpeningId);
        return store.Create(Flow.OpeningId, text, Data.Kind!.Value);
    }

    protected override Task<IBotResult?> Completed(TypedCreatedDevice result, BotContext context, CancellationToken ct) =>
        Task.FromResult<IBotResult?>(Reply($"Created {result.Name} ({result.Kind})"));
}

public sealed class TypedDeviceView : View
{
    [StepScreen(TypedDeviceStep.Kind)]
    public Message Kind() => Message().Paragraph("Kind?")
        .Row(FlowButtons.Choice("Phone", TypedDeviceKind.Phone), FlowButtons.Choice("Laptop", TypedDeviceKind.Laptop));

    [StepScreen(TypedDeviceStep.Name)]
    public Message Name() => Message().Paragraph("Name?").Row(FlowButtons.Back("Back"));
}

public sealed class TypedFlowTests
{
    private static BotTestHost Create(CallbackAnswerMode mode = CallbackAnswerMode.Manual, IDictionary<string, string?>? configuration = null) =>
        TestBot.Create(services => services.AddSingleton<TypedDeviceStore>(), bot => bot.AnswerModeCallbacks(mode), configuration);

    private static string DataKey(BotTestHost bot) =>
        bot.Services.GetRequiredService<ActionRegistry>().Flows.Controllers[typeof(TypedDeviceController)].DataKey;

    [Fact]
    public async Task Data_lives_for_one_opening_and_the_completing_step_result_reaches_Completed()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();

        Assert.Equal("Kind?", (await user.SendCallback("tdev:open")).LastScreen!.Text);
        Assert.Equal(["Phone", "Laptop"], user.Labels);
        Assert.True(user.Callbacks.All(data => data.Length <= 64 && data.StartsWith("tbf:f:")));
        Assert.Contains(DataKey(bot), (await user.GetState())!.Data.Keys);

        Assert.Equal("Name?", (await user.Press("Laptop")).LastScreen!.Text);
        Assert.Equal("Created Mac (Laptop)", (await user.SendText("Mac")).Text);

        var created = Assert.Single(bot.Services.GetRequiredService<TypedDeviceStore>().Created.Values);
        Assert.NotEqual(Guid.Empty, created.Key);
        Assert.DoesNotContain(DataKey(bot), (await user.GetState())?.Data.Keys ?? []);
    }

    [Fact]
    public async Task A_new_opening_gets_new_data_and_a_new_opening_id()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendCallback("tdev:open");
        await user.Press("Phone");
        await user.SendCallback("tdev:open");
        await user.Press("Laptop");
        await user.SendText("Second");

        Assert.Equal(TypedDeviceKind.Laptop, Assert.Single(bot.Services.GetRequiredService<TypedDeviceStore>().Created.Values).Kind);
    }

    [Fact]
    public async Task Button_of_an_old_opening_gets_one_alert_and_does_nothing()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendCallback("tdev:open");
        var oldLaptop = user.Callbacks[1];
        await user.SendCallback("tdev:open");

        var stale = await user.SendCallback(oldLaptop);

        Assert.Equal(new CallbackAlert("This screen is out of date. Please open it again.", true), stale.Alert);
        Assert.Single(stale.Requests);
        Assert.Equal("Kind?", user.LastMessage!.Text);
    }

    [Fact]
    public async Task Choice_of_another_step_is_outdated()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendCallback("tdev:open");
        var kindScreen = user.LastMessage!;
        var phone = user.Callbacks[0];
        await user.Press("Phone");

        var stale = await user.SendCallback(phone, kindScreen);

        Assert.True(stale.Alert!.ShowAlert);
        Assert.Equal("Name?", user.LastMessage!.Text);
    }

    [Fact]
    public async Task Immediate_answers_keep_outdated_buttons_silent()
    {
        await using var bot = Create(CallbackAnswerMode.Immediate);
        var user = bot.PrivateChat();
        await user.SendCallback("tdev:open");
        var old = user.Callbacks[0];
        await user.SendCallback("tdev:open");

        var stale = await user.SendCallback(old);

        Assert.Empty(stale.Texts);
        Assert.Null(stale.Alert);
    }

    [Fact]
    public async Task Reading_data_of_an_ended_opening_answers_with_the_configured_text()
    {
        await using var bot = Create(configuration: new Dictionary<string, string?> { ["FlowExpiredMessage"] = "Gone, start again" });
        var user = bot.PrivateChat();

        Assert.Equal("Gone, start again", (await user.SendText("/tdev_peek")).Text);

        await user.SendCallback("tdev:open");
        await user.Press("Phone");
        Assert.Equal("Kind Phone", (await user.SendText("/tdev_peek")).Text);
    }

    [Fact]
    public async Task Flow_expired_text_comes_from_system_messages()
    {
        await using var bot = TestBot.Create(services => services.AddSingleton<TypedDeviceStore>(),
            b => b.SystemMessages<TypedDeviceStore>(messages => messages.FlowExpired(_ => "Custom expired")));

        Assert.Equal("Custom expired", (await bot.PrivateChat().SendText("/tdev_peek")).Text);
    }

    private enum BadStep { Only }

    private sealed record BadResult : IBotResult;

    [Flow("bad-result", typeof(BadStep), Start = BadStep.Only)]
    private sealed class BotResultCompletion<T> : FlowController<object, BadResult>
    {
        protected override Task<IBotResult?> Completed(BadResult result, BotContext context, CancellationToken ct) =>
            Task.FromResult<IBotResult?>(result);
    }

    private sealed class ChoiceWithoutStep<T> : BotController
    {
        [Choice]
        public void Pick(TypedDeviceKind kind) { }
    }

    [Flow("bad-choice", typeof(BadStep), Start = BadStep.Only)]
    private sealed class ChoiceWithoutEnum<T> : FlowController
    {
        public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => Task.FromResult<IBotResult?>(null);

        [Step(BadStep.Only), Choice]
        public void Pick(int value) { }
    }

    [Flow("bad-completion", typeof(BadStep), Start = BadStep.Only)]
    private sealed class WrongCompletion<T> : FlowController<object, TypedCreatedDevice>
    {
        protected override Task<IBotResult?> Completed(TypedCreatedDevice result, BotContext context, CancellationToken ct) =>
            Task.FromResult<IBotResult?>(null);

        [Step(BadStep.Only, Complete = true), Text]
        public string Finish(string text) => text;
    }

    [Fact]
    public void Startup_reports_invalid_choices_and_completion_types()
    {
        var errors = new List<string>();
        FlowRegistry.Build([], [typeof(BotResultCompletion<int>)], [], null, errors);
        Assert.Contains(errors, error => error.Contains("cannot be an IBotResult"));

        errors.Clear();
        ActionFactory.Create(typeof(ChoiceWithoutStep<int>), typeof(ChoiceWithoutStep<int>).GetMethod("Pick")!, [], null, errors);
        Assert.Contains(errors, error => error.Contains("[Choice] requires a Step"));

        errors.Clear();
        ActionFactory.Create(typeof(ChoiceWithoutEnum<int>), typeof(ChoiceWithoutEnum<int>).GetMethod("Pick")!, [], null, errors);
        Assert.Contains(errors, error => error.Contains("exactly one enum parameter"));

        errors.Clear();
        ActionFactory.Create(typeof(WrongCompletion<int>), typeof(WrongCompletion<int>).GetMethod("Finish")!, [], null, errors);
        Assert.Contains(errors, error => error.Contains("A completing Step of this flow returns TypedCreatedDevice"));
    }
}
