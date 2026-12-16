using Telegram.Bot.Requests;
using TelegramBotForge.Configurations;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;

namespace TelegramBotForge.Tests;

public sealed class ConfirmCardView : View
{
    public Message Card() => Message()
        .Paragraph("Device 7")
        .Row(Buttons.Callback("Delete", "confirm:delete:7"));
}

public sealed class ConfirmController(ConfirmCardView view, Counter counter) : BotController
{
    [Command("confirm_card")]
    public IBotResult Card() => Reply(view.Card());

    [Callback("confirm:delete:{id:int}"), Confirm("Delete this device?")]
    public IBotResult Delete(int id)
    {
        counter.Actions.Add($"deleted {id}");
        return Edit($"Device {id} deleted");
    }
}

public sealed class ButtonConfirmCardView : View
{
    public Message Card() => Message()
        .Paragraph("Device 8")
        .Row(Buttons.Callback("Wipe", "kconfirm:wipe:8").Confirm("Wipe this device?"), Buttons.Callback("Wipe now", "kconfirm:wipe:9"))
        .Row(Buttons.Callback("Delete", "confirm:delete:8").Confirm("Button question"));
}

public sealed class ButtonConfirmController(ButtonConfirmCardView view, Counter counter) : BotController
{
    [Command("kconfirm_card")]
    public IBotResult Card() => Reply(view.Card());

    [Callback("kconfirm:wipe:{id:int}")]
    public IBotResult Wipe(int id)
    {
        counter.Actions.Add($"wiped {id}");
        return Edit($"Device {id} wiped");
    }
}

public sealed class ManualTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed class ConfirmTests
{
    private static BotTestHost Bot(Counter counter, ManualTime? time = null) => TestBot.Create(
        services: s =>
        {
            s.Replace(counter);
            if (time is not null) s.Replace<TimeProvider>(time);
        },
        bot: b => b.AnswerModeCallbacks(CallbackAnswerMode.Manual));

    [Fact]
    public async Task A_press_asks_first_and_runs_nothing()
    {
        var counter = new Counter();
        await using var bot = Bot(counter);
        var user = bot.PrivateChat();
        await user.SendText("/confirm_card");

        var asked = await user.Press("Delete");

        Assert.Empty(counter.Actions);
        Assert.Equal("Delete this device?", asked.LastScreen!.Text);
        Assert.Equal(["Yes", "Cancel"], asked.LastScreen.Labels);
        Assert.Empty(asked.Of<EditMessageTextRequest>());
    }

    [Fact]
    public async Task Yes_removes_the_question_and_runs_the_action_on_the_card()
    {
        var counter = new Counter();
        await using var bot = Bot(counter);
        var user = bot.PrivateChat();
        await user.SendText("/confirm_card");
        var card = user.LastMessage!;
        await user.Press("Delete");
        var question = user.LastMessage!;

        var result = await user.Press("Yes");

        Assert.Equal(["deleted 7"], counter.Actions);
        Assert.Equal(question.Id, Assert.Single(result.Of<DeleteMessageRequest>()).MessageId);
        Assert.Equal(card.Id, Assert.Single(result.Of<EditMessageTextRequest>()).MessageId);
        Assert.Equal("Device 7 deleted", result.LastScreen!.Text);
    }

    [Fact]
    public async Task Cancel_removes_the_question_and_keeps_the_card()
    {
        var counter = new Counter();
        await using var bot = Bot(counter);
        var user = bot.PrivateChat();
        await user.SendText("/confirm_card");
        await user.Press("Delete");
        var question = user.LastMessage!;

        var result = await user.Press("Cancel");

        Assert.Empty(counter.Actions);
        Assert.Equal(question.Id, Assert.Single(result.Of<DeleteMessageRequest>()).MessageId);
        Assert.Empty(result.Of<EditMessageTextRequest>());
    }

    [Fact]
    public async Task A_second_yes_does_not_run_the_action_again()
    {
        var counter = new Counter();
        await using var bot = Bot(counter);
        var user = bot.PrivateChat();
        await user.SendText("/confirm_card");
        await user.Press("Delete");
        var question = user.LastMessage!;
        var yes = user.Callbacks[0];
        await user.Press("Yes");

        var again = await user.SendCallback(yes, question);

        Assert.Equal(["deleted 7"], counter.Actions);
        Assert.Equal(new CallbackAlert("This screen is out of date. Please open it again.", true), again.Alert);
    }

    [Fact]
    public async Task Another_member_of_the_group_cannot_confirm()
    {
        var counter = new Counter();
        await using var bot = Bot(counter);
        var owner = bot.GroupChat(userId: 501);
        var other = bot.GroupChat(userId: 502);
        await owner.SendText("/confirm_card");
        await owner.Press("Delete");

        var result = await other.Press("Yes");

        Assert.Empty(counter.Actions);
        Assert.NotNull(result.Alert);
        Assert.Empty(result.Of<DeleteMessageRequest>());
        await owner.Press("Yes");
        Assert.Equal(["deleted 7"], counter.Actions);
    }

    [Fact]
    public async Task An_old_question_expires()
    {
        var counter = new Counter();
        var time = new ManualTime();
        await using var bot = Bot(counter, time);
        var user = bot.PrivateChat();
        await user.SendText("/confirm_card");
        await user.Press("Delete");
        time.Now += TimeSpan.FromMinutes(11);

        var result = await user.Press("Yes");

        Assert.Empty(counter.Actions);
        Assert.NotNull(result.Alert);
    }

    [Fact]
    public async Task A_button_with_Confirm_asks_its_question_and_Yes_runs_the_action()
    {
        var counter = new Counter();
        await using var bot = Bot(counter);
        var user = bot.PrivateChat();
        await user.SendText("/kconfirm_card");
        var card = user.LastMessage!;

        var asked = await user.Press("Wipe");
        Assert.Empty(counter.Actions);
        Assert.Equal("Wipe this device?", asked.LastScreen!.Text);

        var result = await user.Press("Yes");
        Assert.Equal(["wiped 8"], counter.Actions);
        Assert.Equal(card.Id, Assert.Single(result.Of<EditMessageTextRequest>()).MessageId);
    }

    [Fact]
    public async Task A_button_without_Confirm_runs_the_same_action_at_once()
    {
        var counter = new Counter();
        await using var bot = Bot(counter);
        var user = bot.PrivateChat();
        await user.SendText("/kconfirm_card");

        await user.Press("Wipe now");

        Assert.Equal(["wiped 9"], counter.Actions);
    }

    [Fact]
    public async Task Confirm_on_the_action_wins_over_the_button_question()
    {
        var counter = new Counter();
        await using var bot = Bot(counter);
        var user = bot.PrivateChat();
        await user.SendText("/kconfirm_card");

        var asked = await user.Press("Delete");

        Assert.Equal("Delete this device?", asked.LastScreen!.Text);
        await user.Press("Yes");
        Assert.Equal(["deleted 8"], counter.Actions);
    }

    [Fact]
    public async Task An_unknown_question_after_a_restart_uses_the_fallback()
    {
        var counter = new Counter();
        await using var bot = Bot(counter);
        var user = bot.PrivateChat();
        await user.SendText("/kconfirm_card");

        var asked = await user.SendCallback("tbf:k:AAAAAAAA:kconfirm:wipe:5", user.LastMessage);

        Assert.Empty(counter.Actions);
        Assert.Equal("Are you sure?", asked.LastScreen!.Text);
        await user.Press("Yes");
        Assert.Equal(["wiped 5"], counter.Actions);
    }

    [Fact]
    public void Confirm_needs_a_callback_button_with_short_data()
    {
        Assert.Throws<InvalidOperationException>(() => Buttons.Url("Site", "https://example.com").Confirm("Open?"));
        Assert.Throws<InvalidOperationException>(() => Buttons.Callback("Counter").Confirm("Count?"));
        Assert.Throws<InvalidOperationException>(() => Buttons.Callback("Twice", "a").Confirm("One?").Confirm("Two?"));
        Assert.Throws<ArgumentException>(() => Buttons.Callback("Long", new string('x', 50)).Confirm("Sure?"));
        Assert.StartsWith("tbf:k:", Buttons.Callback("Short", new string('x', 49)).Confirm("Sure?").Value);
    }

    [Fact]
    public async Task The_question_is_translated_and_buttons_come_from_configuration()
    {
        var counter = new Counter();
        await using var bot = TestBot.Create(
            services: s => s.Replace(counter),
            bot: b => b.UseLocalization(options => options.Translate = (key, _) => key == "Delete this device?" ? "Удалить устройство?" : null),
            configuration: new Dictionary<string, string?> { ["ConfirmYesText"] = "Да", ["ConfirmCancelText"] = "Нет" });
        var user = bot.PrivateChat();
        await user.SendText("/confirm_card");

        var asked = await user.Press("Delete");

        Assert.Equal("Удалить устройство?", asked.LastScreen!.Text);
        Assert.Equal(["Да", "Нет"], asked.LastScreen.Labels);
    }
}
