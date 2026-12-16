using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramBotForge.Controllers;
using TelegramBotForge.Flows;
using TelegramBotForge.Results;
using TelegramBotForge.Routing;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;

namespace TelegramBotForge.Tests;

public enum ManagedRenameStep { Name }

public sealed class ManagedRenameProbe
{
    public string Name { get; set; } = "Laptop";
    public int Renames { get; set; }
}

[Flow("managed_rename", typeof(ManagedRenameStep), Start = ManagedRenameStep.Name, ManageMessages = true)]
[ClearState, DeleteInput(DeleteInputOn.Always)]
public sealed class ManagedRenameController(ManagedRenameView view, ManagedRenameProbe probe) : FlowController
{
    [Command("managed_rename"), Callback("managed_rename")]
    public Task<IBotResult?> Open(BotContext context, CancellationToken ct)
    {
        State.Set("device", 42);
        return Started(context, ct);
    }

    [Step(ManagedRenameStep.Name, Complete = true), Text]
    public void Rename(string text)
    {
        Assert.Equal(42, State.Get<int>("device"));
        probe.Name = text;
        probe.Renames++;
    }

    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) =>
        Task.FromResult<IBotResult?>(EditOrigin(view.Card()));
}

public sealed class ManagedRenameView(ManagedRenameProbe probe) : View
{
    public Message Card() => Message().Paragraph(probe.Name).Row(Buttons.Callback("Rename", "managed_rename"));

    [StepScreen(ManagedRenameStep.Name)]
    public Message Prompt() => Message().Paragraph("New name?").Row(FlowButtons.Cancel("Cancel"));
}

public sealed class ManagedCardController(ManagedRenameView view) : BotController
{
    [Command("managed_card")]
    public IBotResult Open() => Edit(view.Card());
}

public sealed class ManagedFlowTests
{
    private static BotTestHost Create() => TestBot.Create(services => services.AddSingleton<ManagedRenameProbe>());

    private static FlowSession Session(BotTestHost bot, TelegramBotForge.State.ChatState state) =>
        state.Get<FlowSession>(bot.Services.GetRequiredService<ActionRegistry>().Flows.Controllers[typeof(ManagedRenameController)].StateKey)!;

    [Fact]
    public async Task Remembers_card_and_prompt_as_serializable_receipts_updates_card_and_cleans_prompt_and_input()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendText("/managed_card");
        var card = user.LastMessage!;
        await user.PressButton("Rename");
        var prompt = user.LastMessage!;
        Assert.NotEqual(card.Id, prompt.Id);
        var session = Session(bot, (await user.GetState())!);
        Assert.Equal(card.Id, session.Origin!.PrimaryMessageId);
        Assert.Equal(prompt.Id, session.Delivery!.PrimaryMessageId);
        Assert.Equal("Laptop", user.Messages.Single(message => message.Id == card.Id).Text);
        bot.Telegram.ClearRequests();
        Assert.Equal("Desktop", (await user.SendText("Desktop")).Text);
        Assert.Equal(card.Id, Assert.Single(bot.Telegram.RequestsOf<EditMessageTextRequest>()).MessageId);
        Assert.DoesNotContain(user.Messages, message => message.Id == prompt.Id);
        Assert.Equal(2, bot.Telegram.RequestsOf<DeleteMessageRequest>().Count);
        Assert.Equal(1, bot.Services.GetRequiredService<ManagedRenameProbe>().Renames);
    }

    [Fact]
    public async Task Stale_cancel_cannot_delete_prompt_of_new_run_and_current_cancel_keeps_card()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendText("/managed_card");
        var card = user.LastMessage!;
        await user.PressButton("Rename");
        var oldPrompt = user.LastMessage!;
        var oldCancel = Assert.IsType<InlineKeyboardMarkup>(oldPrompt.ReplyMarkup).InlineKeyboard.Single().Single().CallbackData!;
        await user.SendCallback("managed_rename", card);
        var newPrompt = user.LastMessage!;
        Assert.DoesNotContain(user.Messages, message => message.Id == oldPrompt.Id);
        bot.Telegram.ClearRequests();
        await user.SendCallback(oldCancel, oldPrompt);
        Assert.Empty(bot.Telegram.RequestsOf<DeleteMessageRequest>());
        Assert.Contains(user.Messages, message => message.Id == newPrompt.Id);
        await user.PressButton("Cancel");
        Assert.DoesNotContain(user.Messages, message => message.Id == newPrompt.Id);
        Assert.Contains(user.Messages, message => message.Id == card.Id);
        Assert.Null((await user.GetState())!.Get<string>(FlowRuntime.ActiveKey));
        Assert.Equal(0, bot.Services.GetRequiredService<ManagedRenameProbe>().Renames);
    }

    [Fact]
    public async Task Navigating_away_with_ClearState_cleans_only_the_abandoned_managed_prompt()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendText("/managed_card");
        var card = user.LastMessage!;
        await user.PressButton("Rename");
        var prompt = user.LastMessage!;
        await user.SendText("/convenience_clear");
        Assert.DoesNotContain(user.Messages, message => message.Id == prompt.Id);
        Assert.Contains(user.Messages, message => message.Id == card.Id);
        Assert.Equal(17, (await user.GetState())!.Get<int>("new"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_or_uneditable_card_is_replaced_and_missing_prompt_is_tolerated(bool uneditable)
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendText("/managed_card");
        var card = user.LastMessage!;
        await user.PressButton("Rename");
        if (uneditable)
            bot.Telegram.Handle<EditMessageTextRequest>(_ => throw new ApiRequestException("message can't be edited", 400));
        else
            bot.Telegram.Handle<EditMessageTextRequest>(_ => throw new ApiRequestException("message to edit not found", 400));
        bot.Telegram.Handle<DeleteMessageRequest>(_ => throw new ApiRequestException("message to delete not found", 400));
        Assert.Equal("New", (await user.SendText("New")).Texts.Last());
        Assert.NotEqual(card.Id, user.LastMessage!.Id);
        Assert.Equal(1, bot.Services.GetRequiredService<ManagedRenameProbe>().Renames);
    }

    [Fact]
    public async Task Command_opening_without_source_card_sends_new_card_on_completion()
    {
        await using var bot = Create();
        var user = bot.PrivateChat();
        await user.SendText("/managed_rename");
        Assert.Null(Session(bot, (await user.GetState())!).Origin);
        Assert.Equal("Phone", (await user.SendText("Phone")).Text);
        Assert.Single(user.Messages);
    }
}
