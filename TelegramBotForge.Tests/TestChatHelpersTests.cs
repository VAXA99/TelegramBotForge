using TelegramBotForge.Configurations;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Routing;
using TelegramBotForge.Testing;

namespace TelegramBotForge.Tests;

public sealed class TestChatHelpersController : BotController
{
    [Callback("helpers:alert")]
    public IBotResult Alert() => Answer("Too late", alert: true);

    [Callback("helpers:toast")]
    public IBotResult Toast() => Answer("Saved");

    [Callback("helpers:silent")]
    public IBotResult Silent() => Answer();
}

public sealed class TestChatHelpersTests
{
    [Fact]
    public async Task Buttons_labels_and_callbacks_of_the_newest_message()
    {
        await using var bot = TestBot.Create();
        var user = bot.PrivateChat();
        Assert.Empty(user.Buttons);

        await user.SendText("/menu");

        Assert.Equal(["Catalog"], user.Labels);
        Assert.Equal(["catalog:1"], user.Callbacks);
        Assert.Equal("Catalog", Assert.Single(user.Buttons).Text);
    }

    [Fact]
    public async Task Press_by_label_and_by_typed_route()
    {
        await using var bot = TestBot.Create();
        var user = bot.PrivateChat();
        await user.SendText("/menu");

        Assert.Equal("Page 1", (await user.Press(CallbackLink.Create("catalog:{page:int}", 1))).Text);
        await user.SendText("/menu");
        Assert.Equal("Page 1", (await user.Press("Catalog")).Text);
    }

    [Fact]
    public async Task Press_by_route_requires_a_visible_button_and_names_what_is_there()
    {
        await using var bot = TestBot.Create();
        var user = bot.PrivateChat();
        await user.SendText("/menu");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => user.Press(CallbackLink.Create("catalog:{page:int}", 2)));
        Assert.Contains("catalog:2", error.Message);
        Assert.Contains("catalog:1", error.Message);

        Assert.Equal("Page 2", (await user.SendCallback(CallbackLink.Create("catalog:{page:int}", 2))).Text);
    }

    [Fact]
    public async Task Alert_reports_text_and_kind_of_the_callback_answer()
    {
        await using var bot = TestBot.Create(bot: b => b.AnswerModeCallbacks(CallbackAnswerMode.Manual));
        var user = bot.PrivateChat();

        Assert.Equal(new CallbackAlert("Too late", true), (await user.SendCallback("helpers:alert")).Alert);
        Assert.Equal(new CallbackAlert("Saved", false), (await user.SendCallback("helpers:toast")).Alert);
        Assert.Null((await user.SendCallback("helpers:silent")).Alert);
    }

    [Fact]
    public async Task Last_screen_has_text_buttons_and_whether_it_was_edited()
    {
        await using var bot = TestBot.Create();
        var user = bot.PrivateChat();

        var menu = (await user.SendText("/menu")).LastScreen!;
        Assert.Equal("Main menu", menu.Text);
        Assert.Equal(["Catalog"], menu.Labels);
        Assert.Equal(["catalog:1"], menu.Callbacks);
        Assert.False(menu.Edited);

        var page = (await user.Press("Catalog")).LastScreen!;
        Assert.Equal("Page 1", page.Text);
        Assert.True(page.Edited);
        Assert.Empty(page.Buttons);

        Assert.Null((await user.SendCallback("helpers:silent")).LastScreen);
    }

    [Fact]
    public async Task Invoice_is_the_last_invoice_sent_for_the_update()
    {
        await using var bot = TestBot.Create();
        var user = bot.PrivateChat();

        Assert.Null((await user.SendText("/menu")).Invoice);
        var invoice = (await user.SendCallback("buy")).Invoice;
        Assert.NotNull(invoice);
        Assert.Equal("XTR", invoice.Currency);
    }
}
