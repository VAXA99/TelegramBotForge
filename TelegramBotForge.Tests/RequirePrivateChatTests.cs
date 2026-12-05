using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramBotForge.Configurations;
using TelegramBotForge.Controllers;
using TelegramBotForge.Flows;
using TelegramBotForge.Hosting;
using TelegramBotForge.Results;
using TelegramBotForge.Routing;
using TelegramBotForge.Testing;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;
using Message = Telegram.Bot.Types.Message;
using ViewMessage = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Tests;

public sealed class PrivateChatProbe
{
    public int Controllers { get; set; }
    public int Actions { get; set; }
    public int Views { get; set; }
    public int Validators { get; set; }
    public int Hooks { get; set; }
    public bool Finalized { get; set; }
    public BotContext? Rejected { get; set; }
}

public sealed class PrivateChatValidationFilter(PrivateChatProbe probe) : IBotActionFilter
{
    public Task<IBotResult?> OnActionAsync(BotActionContext action, BotActionNext next, CancellationToken ct)
    {
        probe.Validators++;
        action.Context.SetValidationResult([]);
        return next();
    }
}

public sealed class PrivateChatView(PrivateChatProbe probe) : View
{
    public ViewMessage Open()
    {
        probe.Views++;
        return Message().Paragraph("allowed");
    }
}

public sealed class PrivateChatActionsController : BotController
{
    private readonly PrivateChatProbe _probe;
    private readonly PrivateChatView _view;

    public PrivateChatActionsController(PrivateChatProbe probe, PrivateChatView view)
    {
        _probe = probe;
        _view = view;
        probe.Controllers++;
    }

    [RequirePrivateChat, UseFilter<PrivateChatValidationFilter>]
    [Command("require_private"), Callback("require_private:open"), Regex("^require_private text$")]
    public IBotResult Open()
    {
        _probe.Actions++;
        return Reply(_view.Open());
    }

    [Callback("require_private:unprotected")]
    public IBotResult Unprotected()
    {
        _probe.Actions++;
        return Answer("ordinary answer");
    }
}

[RequirePrivateChat(Message = "controller", ShowAlert = false)]
[UpdateMapping("require_private:")]
public abstract class PrivateChatController : BotController
{
    [Callback("controller"), Command("private_controller")]
    public void First() => throw new InvalidOperationException("Must not execute");

    [Callback("second")]
    public void Second() => throw new InvalidOperationException("Must not execute");

    [RequirePrivateChat(Message = "method", ShowAlert = true), Callback("override")]
    public void Override() => throw new InvalidOperationException("Must not execute");

    [RequirePrivateChat, Callback("defaults")]
    public void Defaults() => throw new InvalidOperationException("Must not execute");

    [RequirePrivateChat(Message = "method text"), Callback("message_only")]
    public void MessageOnly() => throw new InvalidOperationException("Must not execute");

    [RequirePrivateChat(ShowAlert = true), Callback("alert_only")]
    public void AlertOnly() => throw new InvalidOperationException("Must not execute");
}

public sealed class PrivateChatInheritedController : PrivateChatController;

public enum PrivateChatFlowStep { First, Last }

[RequirePrivateChat]
[Flow("require_private_flow", typeof(PrivateChatFlowStep), Start = PrivateChatFlowStep.First)]
[UseFilter<PrivateChatValidationFilter>]
public sealed class PrivateChatFlowController(PrivateChatProbe probe) : FlowController
{
    [Command("require_private_flow")]
    public Task<IBotResult?> Open(BotContext context, CancellationToken ct) => Started(context, ct);

    [Step(PrivateChatFlowStep.First, Next = PrivateChatFlowStep.Last), Text]
    public void Input() => probe.Actions++;

    [Step(PrivateChatFlowStep.First), OnNext]
    public void BeforeNext() => probe.Hooks++;

    public override Task<IBotResult?> Started(BotContext context, CancellationToken ct)
    {
        probe.Hooks++;
        return base.Started(context, ct);
    }

    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct)
    {
        probe.Hooks++;
        return Task.FromResult<IBotResult?>(Reply("complete"));
    }
}

public sealed class PrivateChatFlowView(PrivateChatProbe probe) : View
{
    [StepScreen(PrivateChatFlowStep.First)]
    public ViewMessage First()
    {
        probe.Views++;
        return Message().Paragraph("First").Row(FlowButtons.Next("Next"), FlowButtons.Back("Back"),
            FlowButtons.Edit("Edit", PrivateChatFlowStep.Last));
    }

    [StepScreen(PrivateChatFlowStep.Last)]
    public ViewMessage Last()
    {
        probe.Views++;
        return Message().Paragraph("Last");
    }
}

public sealed class LocalizedPrivateChatRejection(BotContext current, PrivateChatProbe probe) : IPrivateChatRejectionHandler
{
    public Task<IBotResult?> CreateResultAsync(BotContext context, RequirePrivateChatOptions options, CancellationToken ct)
    {
        Assert.Same(current, context);
        Assert.Equal(context.CancellationToken, ct);
        Assert.Equal(ValidationStatus.NotRun, context.Validation.Status);
        probe.Rejected = context;
        IBotResult result = new AnswerCallback($"{context.Culture?.Name}|{options.Message}", options.ShowAlert)
            .Then(new AnswerCallback("must not answer twice"))
            .Finally(() => probe.Finalized = true);
        return Task.FromResult<IBotResult?>(result);
    }
}

public sealed class RequirePrivateChatTests
{
    private const string DefaultMessage = "Please open a private chat with the bot.";

    private static BotTestHost Create(PrivateChatProbe? probe = null, CallbackAnswerMode mode = CallbackAnswerMode.Immediate,
        IDictionary<string, string?>? configuration = null, Action<IServiceCollection>? services = null, bool localized = false) =>
        TestBot.Create(collection =>
        {
            collection.AddSingleton(probe ?? new PrivateChatProbe());
            services?.Invoke(collection);
        }, builder =>
        {
                builder.AnswerModeCallbacks(mode);
            if (localized) builder.UseLocalization();
        }, configuration);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Private_message_and_callback_execute_validation_action_and_view(bool callback)
    {
        var probe = new PrivateChatProbe();
        await using var bot = Create(probe);
        var update = callback ? Callback(ChatType.Private) : Input(ChatType.Private);
        var result = await bot.SendUpdate(update);
        Assert.Equal("allowed", result.Text);
        Assert.Equal(1, probe.Controllers);
        Assert.Equal(1, probe.Validators);
        Assert.Equal(1, probe.Actions);
        Assert.Equal(1, probe.Views);
    }

    [Theory]
    [InlineData(ChatType.Private, true)]
    [InlineData(ChatType.Group, false)]
    public async Task Plain_text_input_is_subject_to_the_same_private_chat_check(ChatType type, bool allowed)
    {
        var probe = new PrivateChatProbe();
        await using var bot = Create(probe);
        var update = Input(type);
        update.Message!.Text = "require_private text";
        var result = await bot.SendUpdate(update);
        Assert.Equal(allowed ? "allowed" : DefaultMessage, result.Text);
        Assert.Equal(allowed ? 1 : 0, probe.Actions);
        Assert.Equal(allowed ? 1 : 0, probe.Validators);
    }

    [Theory]
    [InlineData(ChatType.Group, false)]
    [InlineData(ChatType.Supergroup, false)]
    [InlineData(ChatType.Channel, false)]
    [InlineData(ChatType.Group, true)]
    [InlineData(ChatType.Supergroup, true)]
    [InlineData(ChatType.Channel, true)]
    [InlineData((ChatType)999, true)]
    public async Task Nonprivate_updates_are_rejected_before_validation_controller_and_view(ChatType type, bool callback)
    {
        var probe = new PrivateChatProbe();
        await using var bot = Create(probe);
        var result = await bot.SendUpdate(callback ? Callback(type) : Input(type));
        if (callback)
        {
            var answer = Assert.Single(result.Of<AnswerCallbackQueryRequest>());
            Assert.Equal(DefaultMessage, answer.Text);
            Assert.True(answer.ShowAlert);
            Assert.Empty(result.Texts);
            Assert.Single(result.Requests);
        }
        else
        {
            Assert.Equal(DefaultMessage, result.Text);
            Assert.Single(result.Of<SendMessageRequest>());
        }
        Assert.Equal(0, probe.Controllers);
        Assert.Equal(0, probe.Validators);
        Assert.Equal(0, probe.Actions);
        Assert.Equal(0, probe.Views);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Inline_or_missing_callback_chat_is_not_private(bool missingChat)
    {
        var probe = new PrivateChatProbe();
        await using var bot = Create(probe);
        var update = Callback(ChatType.Private);
        if (missingChat) update.CallbackQuery!.Message!.Chat = null!;
        else
        {
            update.CallbackQuery!.Message = null;
            update.CallbackQuery.InlineMessageId = "inline-message";
        }
        var result = await bot.SendUpdate(update);
        Assert.Equal(DefaultMessage, Assert.Single(result.Of<AnswerCallbackQueryRequest>()).Text);
        Assert.Equal(0, probe.Actions);
        Assert.Empty(result.Texts);
    }

    [Fact]
    public async Task Message_without_a_chat_finishes_silently_without_executing_the_action()
    {
        var probe = new PrivateChatProbe();
        await using var bot = Create(probe);
        var update = Input(ChatType.Private);
        update.Message!.Chat = null!;
        var result = await bot.SendUpdate(update);
        Assert.True(result.IsEmpty);
        Assert.Equal(0, probe.Actions);
    }

    [Theory]
    [InlineData("controller", "controller", false)]
    [InlineData("second", "controller", false)]
    [InlineData("override", "method", true)]
    [InlineData("defaults", "global", false)]
    [InlineData("message_only", "method text", false)]
    [InlineData("alert_only", "global", true)]
    public async Task Method_annotation_replaces_controller_settings_and_unspecified_values_use_global_defaults(string action, string text, bool alert)
    {
        await using var bot = Create(configuration: new Dictionary<string, string?>
        {
            ["RequirePrivateChat:Message"] = "global",
            ["RequirePrivateChat:ShowAlert"] = "false"
        });
        var result = await bot.SendUpdate(Callback(ChatType.Group, "require_private:" + action));
        var answer = Assert.Single(result.Of<AnswerCallbackQueryRequest>());
        Assert.Equal(text, answer.Text);
        Assert.Equal(alert, answer.ShowAlert);
    }

    [Fact]
    public async Task Controller_annotation_also_restricts_commands()
    {
        await using var bot = Create();
        Assert.Equal("controller", (await bot.GroupChat().SendText("/private_controller")).Text);
    }

    [Fact]
    public async Task Refusal_messages_are_sent_as_plain_text()
    {
        await using var bot = Create(configuration: new Dictionary<string, string?> { ["RequirePrivateChat:Message"] = "<b>private & safe</b>" });
        var result = await bot.SendUpdate(Input(ChatType.Group));
        var request = Assert.Single(result.Of<SendMessageRequest>());
        Assert.Equal("<b>private & safe</b>", request.Text);
        Assert.Equal(ParseMode.None, request.ParseMode);
    }

    [Theory]
    [InlineData(CallbackAnswerMode.Immediate)]
    [InlineData(CallbackAnswerMode.Manual)]
    public async Task Callback_gets_exactly_one_nonempty_answer_in_both_ack_modes(CallbackAnswerMode mode)
    {
        await using var bot = Create(mode: mode);
        var result = await bot.SendUpdate(Callback(ChatType.Group));
        Assert.Equal(DefaultMessage, Assert.Single(result.Of<AnswerCallbackQueryRequest>()).Text);
        Assert.Single(result.Requests);
    }

    [Theory]
    [InlineData(CallbackAnswerMode.Immediate, null)]
    [InlineData(CallbackAnswerMode.Manual, "ordinary answer")]
    public async Task Unannotated_callbacks_keep_the_existing_ack_behavior(CallbackAnswerMode mode, string? text)
    {
        var probe = new PrivateChatProbe();
        await using var bot = Create(probe, mode);
        var result = await bot.SendUpdate(Callback(ChatType.Group, "require_private:unprotected"));
        Assert.Equal(1, probe.Actions);
        Assert.Equal(text, Assert.Single(result.Of<AnswerCallbackQueryRequest>()).Text);
    }

    [Fact]
    public async Task Localized_scoped_rejection_handler_is_resolved_via_DI_and_executed_as_a_normal_result()
    {
        var probe = new PrivateChatProbe();
        await using var bot = Create(probe, localized: true, services: services =>
            services.AddScoped<IPrivateChatRejectionHandler, LocalizedPrivateChatRejection>());
        var update = Callback(ChatType.Supergroup);
        update.CallbackQuery!.From.LanguageCode = "ru";
        var result = await bot.SendUpdate(update);
        Assert.Equal("ru|" + DefaultMessage, Assert.Single(result.Of<AnswerCallbackQueryRequest>()).Text);
        Assert.True(probe.Finalized);
        Assert.Equal(ValidationStatus.NotRun, probe.Rejected!.Validation.Status);
        Assert.Empty(probe.Rejected.Validation.Errors);
        Assert.Equal(0, probe.Validators);
    }

    [Theory]
    [InlineData("input")]
    [InlineData("Next")]
    [InlineData("Back")]
    [InlineData("Edit")]
    public async Task Rejection_preserves_flow_step_mode_opening_and_delivery_without_running_hooks(string operation)
    {
        var probe = new PrivateChatProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendText("/require_private_flow");
        var before = (await user.GetState())!.Data.ToDictionary(pair => pair.Key, pair => pair.Value);
        var actions = probe.Actions;
        var hooks = probe.Hooks;
        var views = probe.Views;
        var validators = probe.Validators;
        user.Chat.Type = ChatType.Supergroup;
        UpdateResult result;
        if (operation == "input") result = await user.SendText("continue");
        else
        {
            var keyboard = (InlineKeyboardMarkup)user.LastMessage!.ReplyMarkup!;
            var data = keyboard.InlineKeyboard.SelectMany(row => row).Single(button => button.Text == operation).CallbackData!;
            user.LastMessage!.Chat.Type = ChatType.Supergroup;
            result = await user.SendCallback(data);
        }
        Assert.Equal(DefaultMessage, operation == "input" ? result.Text : Assert.Single(result.Of<AnswerCallbackQueryRequest>()).Text);
        Assert.Equal(before.OrderBy(pair => pair.Key), (await user.GetState())!.Data.OrderBy(pair => pair.Key));
        Assert.Equal(actions, probe.Actions);
        Assert.Equal(hooks, probe.Hooks);
        Assert.Equal(views, probe.Views);
        Assert.Equal(validators, probe.Validators);
    }

    [Fact]
    public async Task Opening_a_protected_flow_in_a_group_does_not_call_Started_or_create_state()
    {
        var probe = new PrivateChatProbe();
        await using var bot = Create(probe);
        var group = bot.GroupChat();
        Assert.Equal(DefaultMessage, (await group.SendText("/require_private_flow")).Text);
        Assert.Null(await group.GetState());
        Assert.Equal(0, probe.Hooks);
        Assert.Equal(0, probe.Views);
        Assert.Equal(0, probe.Validators);
    }

    [Fact]
    public async Task Production_queue_defers_the_empty_ack_for_refusal_but_not_for_an_unannotated_route()
    {
        await using var bot = Create();
        var queues = bot.Services.GetRequiredService<UpdateQueues>();
        await queues.StartAsync(CancellationToken.None);
        await queues.EnqueueAsync(Callback(ChatType.Supergroup), CancellationToken.None);
        await queues.EnqueueAsync(Callback(ChatType.Supergroup, "require_private:unprotected"), CancellationToken.None);
        await queues.StopAsync(CancellationToken.None);
        var answers = bot.Telegram.RequestsOf<AnswerCallbackQueryRequest>();
        Assert.Equal(2, answers.Count);
        Assert.Single(answers, answer => answer.Text == DefaultMessage);
        Assert.Single(answers, answer => answer.Text is null);
        Assert.Empty(bot.Telegram.RequestsOf<SendMessageRequest>());
    }

    [Fact]
    public async Task Deferred_ack_detection_uses_the_complete_callback_and_not_the_annotation_as_a_route_constraint()
    {
        await using var bot = Create();
        var registry = bot.Services.GetRequiredService<ActionRegistry>();
        var action = registry.Actions.Single(action => action.ControllerType == typeof(PrivateChatActionsController) && action.Method.Name == "Open");
        Assert.Empty(action.Constraints);
        Assert.True(registry.ShouldDeferCallbackAnswer(Callback(ChatType.Group)));
        Assert.False(registry.ShouldDeferCallbackAnswer(Callback(ChatType.Private)));
        Assert.False(registry.ShouldDeferCallbackAnswer(Callback(ChatType.Group, "different")));
    }

    private static Update Input(ChatType type) => new()
    {
        Message = new Message
        {
            Id = 1, Date = DateTime.UtcNow, Text = "/require_private",
            Chat = new Chat { Id = 54321, Type = type }, From = new User { Id = 12345, FirstName = "Test" }
        }
    };

    private static Update Callback(ChatType type, string data = "require_private:open") => new()
    {
        CallbackQuery = new CallbackQuery
        {
            Id = Guid.NewGuid().ToString("N"), Data = data, From = new User { Id = 54321, FirstName = "Test" },
            Message = new Message { Id = 1, Date = DateTime.UtcNow, Chat = new Chat { Id = 54321, Type = type } }
        }
    };
}
