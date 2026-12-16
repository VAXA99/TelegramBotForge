using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramBotForge.Controllers;
using TelegramBotForge.Hosting;
using TelegramBotForge.Localization;
using TelegramBotForge.Media;
using TelegramBotForge.Results;
using TelegramBotForge.Routing;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;
using TelegramBotForge.Validation;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Tests;

public sealed class ConvenienceDeniedAttribute : BotFilterAttribute
{
    public override Task<IBotResult?> OnActionAsync(BotActionContext action, BotActionNext next, CancellationToken ct) =>
        Task.FromResult<IBotResult?>(new SendText("Denied"));
}

public sealed class ConvenienceNumberValidator : IInputValidator<int>
{
    public ValueTask<ValidationCheck> ValidateAsync(int value, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(value > 0 ? ValidationCheck.Success() : ValidationCheck.Failure("Positive number required"));
}

[ClearState, DeleteInput(DeleteInputOn.Always), UpdateMapping("convenience_root")]
public sealed class ConvenienceController : BotController
{
    [Command("convenience_seed"), KeepState, DeleteInput(DeleteInputOn.Never)]
    public void Seed(string? args)
    {
        State.Current = args ?? "convenience.input";
        State.Set("old", 42);
    }

    [Command("convenience_clear"), Callback("")]
    public IBotResult Clear()
    {
        Assert.True(State.IsEmpty);
        State.Set("new", 17);
        return Edit("Cleared").DeleteInput();
    }

    [State("convenience.input"), Text]
    public IBotResult Input([FromInput, ValidateWith(typeof(ConvenienceNumberValidator))] int number)
    {
        Assert.True(State.IsEmpty);
        State.Set("new", number);
        return Reply("Accepted").DeleteInput();
    }

    [State("convenience.success"), Text, DeleteInput]
    public IBotResult SuccessOnly([FromInput] int number) => Reply(number.ToString(CultureInfo.InvariantCulture));

    [State("convenience.failure"), Text, DeleteInput(DeleteInputOn.ValidationFailure)]
    public IBotResult FailureOnly([FromInput] int number) => Reply(number.ToString(CultureInfo.InvariantCulture));

    [Command("convenience_keep"), KeepState]
    public void Keep() => Assert.Equal(42, State.Get<int>("old"));

    [Command("convenience_denied"), ConvenienceDenied]
    public void Denied() => throw new InvalidOperationException("Must not invoke");

    [Command("convenience_throw")]
    public void Fail()
    {
        Assert.True(State.IsEmpty);
        State.Set("failed", true);
        throw new InvalidOperationException("Action failed");
    }
}

public sealed class ConvenienceUnannotatedController : BotController
{
    [Command("convenience_unannotated")]
    public void Keep() => Assert.Equal(42, State.Get<int>("old"));

    [Command("convenience_method_clear"), ClearState]
    public void Clear() => Assert.True(State.IsEmpty);
}

public sealed class NavigationConvenienceTests
{
    private static BotTestHost Create() => TestBot.Create(services => services.AddScoped<ConvenienceNumberValidator>());

    [Theory]
    [InlineData("/convenience_clear")]
    [InlineData("123")]
    public async Task Clears_before_action_and_keeps_new_data_and_deletes_input_once(string input)
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendText("/convenience_seed");
        bot.Telegram.ClearRequests();
        await user.SendText(input);
        var state = (await user.GetState())!;
        Assert.Null(state.Current);
        Assert.False(state.Data.ContainsKey("old"));
        Assert.Equal(input == "123" ? 123 : 17, state.Get<int>("new"));
        var deletion = Assert.Single(bot.Telegram.RequestsOf<DeleteMessageRequest>());
        Assert.Equal(bot.Telegram.Requests.Last(), deletion);
    }

    [Theory]
    [InlineData("/convenience_keep")]
    [InlineData("/convenience_unannotated")]
    [InlineData("/convenience_denied")]
    [InlineData("/convenience_throw")]
    [InlineData("invalid")]
    [InlineData("0")]
    public async Task Keeps_saved_state_on_opt_out_access_rejection_validation_failure_or_action_exception(string input)
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendText("/convenience_seed");
        bot.Telegram.ClearRequests();
        await user.SendText(input);
        var state = (await user.GetState())!;
        Assert.Equal("convenience.input", state.Current);
        Assert.Equal(42, state.Get<int>("old"));
        Assert.False(state.Data.ContainsKey("failed"));
        if (input is "/convenience_denied" or "/convenience_throw" or "/convenience_unannotated")
            Assert.Empty(bot.Telegram.RequestsOf<DeleteMessageRequest>());
        if (input is "invalid" or "0")
        {
            Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>());
            Assert.IsType<DeleteMessageRequest>(bot.Telegram.Requests.Last());
        }
    }

    [Theory]
    [InlineData("convenience.success", "123", true)]
    [InlineData("convenience.success", "bad", false)]
    [InlineData("convenience.failure", "123", false)]
    [InlineData("convenience.failure", "bad", true)]
    public async Task Method_deletion_rule_overrides_controller_and_selects_outcome(string state, string input, bool deleted)
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendText("/convenience_seed " + state);
        bot.Telegram.ClearRequests();
        await user.SendText(input);
        Assert.Equal(deleted ? 1 : 0, bot.Telegram.RequestsOf<DeleteMessageRequest>().Count);
    }

    [Fact]
    public async Task Method_annotation_clears_state_without_a_response()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendText("/convenience_seed");
        await user.SendText("/convenience_method_clear");
        Assert.Null(await user.GetState());
    }

    [Fact]
    public async Task Root_callback_edits_card_without_deleting_it()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendText("/menu");
        var card = user.LastMessage!;
        bot.Telegram.ClearRequests();
        Assert.Equal("Cleared", (await user.SendCallback("convenience_root", card)).Text);
        Assert.Equal(card.Id, Assert.Single(bot.Telegram.RequestsOf<EditMessageTextRequest>()).MessageId);
        Assert.Empty(bot.Telegram.RequestsOf<DeleteMessageRequest>());
    }

    [Fact]
    public async Task Deletion_failure_does_not_fail_business_action_even_with_explicit_DeleteInput()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        bot.Telegram.Handle<DeleteMessageRequest>(_ => throw new ApiRequestException("Forbidden", 403));
        Assert.Equal("Cleared", (await user.SendText("/convenience_clear")).Text);
        Assert.Equal(17, (await user.GetState())!.Get<int>("new"));
        Assert.Single(bot.Telegram.RequestsOf<DeleteMessageRequest>());
    }

    [Theory]
    [InlineData("text")]
    [InlineData("rich")]
    [InlineData("media")]
    [InlineData("structured")]
    [InlineData("structured-rich")]
    [InlineData("structured-media")]
    public async Task Edit_sends_without_target_edits_callback_and_replaces_unavailable_message(string kind)
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var bot = new FakeTelegramBotClient();
        var context = new BotContext(new Update
        {
            Message = new Telegram.Bot.Types.Message { Chat = new Chat { Id = 42 } }
        }, bot, services, CancellationToken.None);
        var executor = new TelegramResultExecutor();
        IBotResult Screen() => kind switch
        {
            "rich" => new EditText("<p>Screen</p>", Rich: true),
            "media" => new EditMedia(MediaFile.FromFileId(MediaType.Photo, "photo"), "Screen"),
            "structured" => new DeliverMessage(new Message("test", false, _ => { }).Paragraph("Screen"), Edit: true),
            "structured-rich" => new DeliverMessage(new Message("test", true, _ => { }).Paragraph("Screen"), Edit: true),
            "structured-media" => new DeliverMessage(new Message("test", false, _ => { }).Paragraph("Screen")
                .Photo(MediaFile.FromFileId(MediaType.Photo, "photo")), Edit: true),
            _ => new EditText("Screen")
        };
        await executor.ExecuteAsync(context, Screen(), default);
        var card = bot.MessagesIn(42).Last();
        Assert.NotEmpty(context.Deliveries);
        context.Update.Message = null;
        context.Update.CallbackQuery = new CallbackQuery { Id = "callback", Message = card };
        bot.ClearRequests();
        await executor.ExecuteAsync(context, Screen(), default);
        if (kind != "structured-media")
            Assert.Single(bot.Requests, request => request is EditMessageTextRequest or EditMessageMediaRequest);
        bot.Handle<EditMessageTextRequest>(_ => throw new ApiRequestException("Bad Request: message to edit not found", 400));
        bot.Handle<EditMessageMediaRequest>(_ => throw new ApiRequestException("Bad Request: message to edit not found", 400));
        bot.ClearRequests();
        await executor.ExecuteAsync(context, Screen(), default);
        Assert.Contains(bot.Requests, request => request is SendMessageRequest or SendRichMessageRequest or SendPhotoRequest);
        context.Update.CallbackQuery.Message = null;
        context.Update.CallbackQuery.From = new User { Id = 42, FirstName = "User" };
        bot.ClearRequests();
        await executor.ExecuteAsync(context, Screen(), default);
        Assert.DoesNotContain(bot.Requests, request => request is EditMessageTextRequest or EditMessageMediaRequest);
    }

    [Fact]
    public void Menu_order_is_stable_in_every_scope_and_language_and_routing_priority_is_unchanged()
    {
        var commands = new List<BotCommandRegistrar.MenuCommand>
        {
            new("later", "Later", true, true, true, 20),
            new("first", "First", true, true, true, 10),
            new("tie", "Tie", true, true, true, 10),
            new("private", "Private", true, false, false, 30),
            new("groups", "Groups", false, true, false, 30)
        };
        var localization = new BotLocalizationOptions
        {
            SupportedCultures = ["en", "ru", "ka"], TranslateCommand = (key, culture) => culture.Name + key
        };
        localization.Validate();
        var plan = BotCommandRegistrar.Plan(commands, localization);
        Assert.Equal(12, plan.Set.Count);
        Assert.All(plan.Set, menu => Assert.Equal(new[] { "first", "tie", "later" }, menu.Commands.Take(3).Select(command => command.Command)));
        Assert.Equal(100, new CommandAttribute("test") { Order = -10 }.Priority);
        var legacy = commands.Select(command => command with { Order = 0 }).ToArray();
        Assert.Equal(new[] { "later", "first", "tie" }, BotCommandRegistrar.Plan(legacy, null).Set[0].Commands.Select(command => command.Command));
    }

    [Fact]
    public void Icon_wraps_entire_Label_independent_of_call_order_and_inline_After_is_explicitly_rejected()
    {
        var button = Buttons.Callback("old").Label(Text.Concat("A", Text.Emoji("2", "E"), "B"));
        var first = button.Icon("1", "I", EmojiPosition.After);
        var second = Buttons.Callback("old").Icon("1", "I", EmojiPosition.After).Label(Text.Concat("A", Text.Emoji("2", "E"), "B"));
        Assert.Equal(MessageBuilder.ToRichButton(first), MessageBuilder.ToRichButton(second));
        Assert.Contains("B <tg-emoji emoji-id=\"1\">I</tg-emoji>", MessageBuilder.ToRichButton(first));
        Assert.Contains("<tg-emoji emoji-id=\"1\">I</tg-emoji> A", MessageBuilder.ToRichButton(button.Icon("1", "I")));
        Assert.Throws<InvalidOperationException>(() => MessageEvaluation.Evaluate(new Message("test", false, _ => { }).Paragraph("Test").Row(first)));
        var plain = MessageEvaluation.Evaluate(new Message("test", false, _ => { }).Paragraph("Test")
            .Row(button.Icon("1", "I"))).Message;
        var inline = Assert.Single(Assert.IsType<InlineKeyboardMarkup>(plain.Keyboard).InlineKeyboard.Single());
        Assert.Equal("AEB", inline.Text);
        Assert.Equal("1", inline.IconCustomEmojiId);
    }

    [Theory]
    [InlineData("en", 1, "one")]
    [InlineData("en", 2, "other")]
    [InlineData("ru", 1, "one")]
    [InlineData("ru", 11, "many")]
    [InlineData("ru", 21, "one")]
    [InlineData("ru", 22, "few")]
    [InlineData("ru", 14, "many")]
    [InlineData("ru", 0, "many")]
    [InlineData("ka", 1, "one")]
    [InlineData("ka", 2, "other")]
    public void Cardinal_rules_cover_supported_languages(string culture, int count, string expected) =>
        Assert.Equal(expected, CardinalPluralRules.Select(count, CultureInfo.GetCultureInfo(culture)));

    [Fact]
    public void Formatting_uses_update_culture_and_missing_forms_fall_back_without_interpreting_html()
    {
        var culture = CultureInfo.GetCultureInfo("ru-RU");
        var context = new BotContext(new Update(), null!, null!, default) { Culture = culture };
        var resources = new Dictionary<string, string> { ["devices.other"] = "{0:N1} devices", ["raw"] = "<b>{0}</b>" };
        var options = new BotLocalizationOptions { Translate = (key, _) => resources.GetValueOrDefault(key) };
        var strings = new BotStrings(context, options);
        Assert.Equal(string.Format(culture, "{0:N1} devices", 22m), strings.Plural("devices", 22));
        Assert.Equal("missing", strings.Plural("missing", 1));
        Assert.Equal("<b><tag></b>", strings.Format("raw", "<tag>"));
        Assert.Equal("other", CardinalPluralRules.Select(1.0m, culture));
        Assert.Equal("other", CardinalPluralRules.Select(1.0m, CultureInfo.GetCultureInfo("en")));
        options.PluralRule = (_, _) => "custom";
        resources["devices.custom"] = "special {0}";
        Assert.Equal("special 3", strings.Plural("devices", 3));
        resources.Remove("devices.other");
        resources["days"] = "{0} days";
        Assert.Equal("3 days", strings.Plural("days", 3));
    }
}
