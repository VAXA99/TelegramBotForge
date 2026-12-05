using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramBotForge.Controllers;
using TelegramBotForge.Hosting;
using TelegramBotForge.Input;
using TelegramBotForge.Interactions;
using TelegramBotForge.Results;
using TelegramBotForge.Routing;
using TelegramBotForge.State;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Tests;

public enum CardInteraction { Discovery, Editor }
public enum OtherCardInteraction { Discovery }

public sealed class CardTestSettings
{
    public int Hits { get; set; }
    public bool Edit { get; set; }
    public bool PostDeliveryError { get; set; }
    public bool Allow { get; set; }
    public TemporaryInputCallbackPolicy Callbacks { get; set; }
    public TemporaryInputCommandPolicy Commands { get; set; }
    public string Data { get; set; } = "card:hit:7";
    public Message? Source { get; set; }
    public bool? InputAtAction { get; set; }
    public bool? DeleteInputInside { get; set; }
}

public sealed class CardAccessFilter(CardTestSettings settings) : IBotActionFilter
{
    public Task<IBotResult?> OnActionAsync(BotActionContext action, BotActionNext next, CancellationToken ct) =>
        settings.Allow ? next() : Task.FromResult<IBotResult?>(new AnswerCallback("filter-denied"));
}

public sealed class CardTestController(CardTestSettings settings, ITemporaryInput input) : BotController
{
    [Command("card_open"), Callback("card:open:{mode}")]
    public IBotResult Open(string mode = "discovery")
    {
        settings.Source ??= Message.Create<FactoryView>(nameof(FactoryView.Home)).Heading("Card")
            .Row(Buttons.Action("Hit", CallbackLink.Create(settings.Data)), Buttons.Url("Site", "https://example.org"));
        var message = settings.Source;
        if (settings.PostDeliveryError) message = message.OnDelivered((_, _) => throw new IOException("optional handler"));
        var result = settings.Edit ? Edit(message) : Reply(message);
        if (settings.DeleteInputInside is { } inside)
            return inside ? result.DeleteInput().AsInteraction(CardInteraction.Discovery)
                : result.AsInteraction(CardInteraction.Discovery).DeleteInput();
        return mode switch
        {
            "other" => result.AsInteraction(OtherCardInteraction.Discovery),
            "editor" => result.AsInteraction(CardInteraction.Editor),
            _ => result.AsInteraction(CardInteraction.Discovery)
        };
    }

    [RequireInteraction(CardInteraction.Discovery), Callback("card:hit:{id:int}")]
    public IBotResult Hit(int id)
    {
        settings.Hits++;
        settings.InputAtAction = input.Current is not null;
        return Answer("hit:" + id);
    }

    [RequireInteraction(CardInteraction.Editor), Callback("card:editor")]
    public IBotResult Editor() { settings.Hits++; return Answer("editor"); }

    [RequireInteraction(OtherCardInteraction.Discovery), Callback("card:other")]
    public IBotResult Other() { settings.Hits++; return Answer("other"); }

    [Command("card_input")]
    public IBotResult Input() => BeginInput();

    private IBotResult BeginInput() => input.Begin("card-input", TemporaryInputKind.Users,
        request => Message.Create<FactoryView>(nameof(FactoryView.Home)).Paragraph("Choose users")
            .RequestUsers("Select", new KeyboardButtonRequestUsers(request.RequestId!.Value)),
        new TemporaryInputOptions(TimeSpan.FromMinutes(15), "Input closed", settings.Commands, settings.Callbacks));

    [Callback("card:transition")]
    public IBotResult Transition() { settings.InputAtAction = input.Current is not null; return Answer("transition"); }

    [PreserveTemporaryInput, Callback("card:preserve")]
    public IBotResult Preserve() { settings.InputAtAction = input.Current is not null; return Answer("preserved"); }

    [UseFilter<CardAccessFilter>, Callback("card:filtered")]
    public IBotResult Filtered() => Answer("allowed");

    [PreserveTemporaryInput, Callback("card:cancel")]
    public IBotResult Cancel()
    {
        var id = input.Current!.Id;
        return input.Cancel(id, "Explicit cancel").Then(input.Cancel(id, "Repeated"));
    }

    [Callback("card:replace")]
    public IBotResult Replace()
    {
        settings.InputAtAction = input.Current is not null;
        return BeginInput();
    }

    [PreserveTemporaryInput, Callback("card:replace-explicit")]
    public IBotResult ReplaceExplicit()
    {
        var old = input.Cancel(input.Current!.Id, "Old cleanup");
        return BeginInput().Then(old);
    }

    [State("card-input"), UsersShared]
    public IBotResult Users()
    {
        if (!input.TryMatch(out var request)) return Answer("stale input");
        return input.Complete(request.Id, "Completed");
    }
}

[PreserveTemporaryInput]
public sealed class PreserveInputController(ITemporaryInput input, CardTestSettings settings) : BotController
{
    [Callback("card:class-preserve")]
    public IBotResult Page() { settings.InputAtAction = input.Current is not null; return Answer("class preserved"); }
    [Command("card_preserve_command")]
    public IBotResult Command() { settings.InputAtAction = input.Current is not null; return Reply("command"); }
}

public sealed class InteractionAndInputTests
{
    private static BotTestHost Create(CardTestSettings settings, Action<TelegramBotBuilder>? configure = null,
        Action<IServiceCollection>? services = null) => TestBot.Create(collection =>
    {
        collection.AddSingleton(settings);
        collection.AddScoped<CardAccessFilter>();
        services?.Invoke(collection);
    }, builder =>
    {
        builder.Interactions(options => options.Message = "stale-card");
        configure?.Invoke(builder);
    });

    private static string Data(Telegram.Bot.Types.Message message) =>
        Assert.IsType<InlineKeyboardMarkup>(message.ReplyMarkup).InlineKeyboard.SelectMany(row => row).First().CallbackData!;
    private static InputSession Session(ChatState? state) => state!.Get<InputSession>(TemporaryInput.SessionKey)!;
    private static string Refusal(UpdateResult result) => Assert.Single(result.Of<AnswerCallbackQueryRequest>()).Text!;

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DeleteInput_and_Interaction_compose_in_both_orders_for_reply_and_edit(bool inside, bool edit)
    {
        var settings = new CardTestSettings { DeleteInputInside = inside, Edit = edit };
        await using var bot = Create(settings);
        var user = bot.PrivateChat();
        var first = await user.SendText("/card_open");
        Assert.Single(first.Of<DeleteMessageRequest>());
        var message = user.LastMessage!;
        var originalData = Data(message);
        Assert.Equal("hit:7", Refusal(await user.SendCallback(originalData, message)));
        await user.SendCallback("card:open:discovery", message);
        var replacement = user.LastMessage!;
        Assert.NotEqual(originalData, Data(replacement));
        if (edit) Assert.Equal(message.Id, replacement.Id);
        Assert.Equal("hit:7", Refusal(await user.SendCallback(Data(replacement), replacement)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reply_and_Edit_create_new_openings_in_the_same_group(bool edit)
    {
        var settings = new CardTestSettings { Edit = edit };
        await using var bot = Create(settings);
        var user = bot.PrivateChat();
        await user.SendText("/card_open");
        var firstMessage = user.LastMessage!;
        var first = Data(firstMessage);
        Assert.Equal("hit:7", Refusal(await user.SendCallback(first, firstMessage)));
        await user.SendCallback("card:open:discovery", firstMessage);
        var secondMessage = user.LastMessage!;
        var second = Data(secondMessage);
        Assert.NotEqual(first, second);
        if (edit) Assert.Equal(firstMessage.Id, secondMessage.Id);
        Assert.Equal("stale-card", Refusal(await user.SendCallback(first, firstMessage)));
        Assert.Equal("hit:7", Refusal(await user.SendCallback(second, secondMessage)));
        Assert.Equal("hit:7", Refusal(await user.SendCallback(second, secondMessage)));
        Assert.Equal(3, settings.Hits);
    }

    [Fact]
    public async Task Enum_types_and_values_have_independent_groups_and_group_mismatch_is_rejected()
    {
        var settings = new CardTestSettings();
        await using var bot = Create(settings);
        var user = bot.PrivateChat();
        await user.SendText("/card_open");
        var discovery = user.LastMessage!;
        settings.Source = null; settings.Data = "card:editor";
        await user.SendCallback("card:open:editor");
        var editor = user.LastMessage!;
        settings.Source = null; settings.Data = "card:other";
        await user.SendCallback("card:open:other");
        var other = user.LastMessage!;
        Assert.Equal("hit:7", Refusal(await user.SendCallback(Data(discovery), discovery)));
        Assert.Equal("editor", Refusal(await user.SendCallback(Data(editor), editor)));
        Assert.Equal("other", Refusal(await user.SendCallback(Data(other), other)));
        var forged = Data(discovery)[..29] + "card:editor";
        Assert.Equal("stale-card", Refusal(await user.SendCallback(forged, discovery)));
        Assert.Equal(3, settings.Hits);
    }

    [Theory]
    [InlineData("user")]
    [InlineData("chat")]
    [InlineData("message")]
    [InlineData("inline")]
    public async Task Ownership_chat_message_and_missing_metadata_fail_closed(string variation)
    {
        var settings = new CardTestSettings();
        await using var bot = Create(settings);
        var user = bot.PrivateChat();
        await user.SendText("/card_open");
        var message = user.LastMessage!;
        var callback = new CallbackQuery { Id = "forged", Data = Data(message), From = user.User, Message = message };
        if (variation == "user") callback.From = new User { Id = user.User.Id + 1, FirstName = "Other" };
        if (variation == "chat") callback.Message = new Telegram.Bot.Types.Message { Id = message.Id, Chat = new Chat { Id = 99, Type = ChatType.Private } };
        if (variation == "message") callback.Message = new Telegram.Bot.Types.Message { Id = message.Id + 1, Chat = user.Chat };
        if (variation == "inline") { callback.Message = null; callback.InlineMessageId = "inline"; }
        Assert.Equal("stale-card", Refusal(await bot.SendUpdate(new Update { CallbackQuery = callback })));
        Assert.Equal(0, settings.Hits);
        Assert.Equal("hit:7", Refusal(await user.SendCallback(Data(message), message)));
    }

    [Fact]
    public async Task Raw_routes_missing_bindings_and_lost_state_cannot_bypass_the_guard()
    {
        var settings = new CardTestSettings();
        await using var bot = Create(settings);
        var user = bot.PrivateChat();
        Assert.Equal("stale-card", Refusal(await user.SendCallback("card:hit:7")));
        await user.SendText("/card_open");
        var message = user.LastMessage!;
        Assert.Equal("stale-card", Refusal(await user.SendCallback("card:hit:7", message)));
        await bot.Services.GetRequiredService<IStateStorage>().RemoveAsync(new StateKey(user.Chat.Id, user.User.Id), CancellationToken.None);
        Assert.Equal("stale-card", Refusal(await user.SendCallback(Data(message), message)));
        Assert.Equal(0, settings.Hits);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_confirmed_delivery_replaces_the_previous_opening_even_if_a_callback_fails(bool confirmed)
    {
        var settings = new CardTestSettings();
        await using var bot = Create(settings);
        var user = bot.PrivateChat();
        await user.SendText("/card_open");
        var old = user.LastMessage!;
        settings.PostDeliveryError = confirmed;
        if (!confirmed) bot.Telegram.Handle<SendMessageRequest>(_ => throw new ApiRequestException("bad message", 400));
        await user.SendText("/card_open");
        Assert.Equal(confirmed ? "stale-card" : "hit:7", Refusal(await user.SendCallback(Data(old), old)));
        if (confirmed) Assert.Equal("hit:7", Refusal(await user.SendCallback(Data(user.LastMessage!), user.LastMessage)));
    }

    [Fact]
    public async Task Binding_preserves_source_messages_buttons_and_non_callback_buttons()
    {
        var settings = new CardTestSettings();
        await using var bot = Create(settings);
        await bot.PrivateChat().SendText("/card_open");
        var original = MessageEvaluation.Evaluate(settings.Source!).Message.Keyboard as InlineKeyboardMarkup;
        Assert.Equal("card:hit:7", original!.InlineKeyboard.First().First().CallbackData);
        var sent = Assert.Single(bot.Telegram.RequestsOf<SendMessageRequest>()).ReplyMarkup as InlineKeyboardMarkup;
        Assert.StartsWith(InteractionRuntime.Prefix, sent!.InlineKeyboard.First().First().CallbackData);
        Assert.Equal("https://example.org", sent.InlineKeyboard.First().Last().Url);
    }

    [Theory]
    [InlineData(17, true)]
    [InlineData(18, false)]
    public async Task Callback_limit_is_checked_in_UTF8_after_binding(int characters, bool valid)
    {
        var settings = new CardTestSettings { Data = new string('я', characters) };
        await using var bot = Create(settings);
        await bot.PrivateChat().SendText("/card_open");
        var sends = bot.Telegram.RequestsOf<SendMessageRequest>();
        if (valid) Assert.True(Encoding.UTF8.GetByteCount(Assert.IsType<InlineKeyboardMarkup>(Assert.Single(sends).ReplyMarkup).InlineKeyboard.First().First().CallbackData!) <= 64);
        else Assert.Empty(sends);
    }

    [Fact]
    public void Undefined_groups_and_unsupported_results_are_rejected_clearly()
    {
        var result = new DeliverMessage(Message.Create<FactoryView>(nameof(FactoryView.Home)));
        Assert.Throws<ArgumentException>(() => result.AsInteraction((CardInteraction)999));
        Assert.Throws<ArgumentException>(() => new RequireInteractionAttribute("Discovery"));
        Assert.Throws<InvalidOperationException>(() => new SendText("legacy").AsInteraction(CardInteraction.Discovery));
        Assert.Throws<InvalidOperationException>(() => result.Then(result).AsInteraction(CardInteraction.Discovery));
        Assert.Throws<InvalidOperationException>(() => result.AsInteraction(CardInteraction.Discovery).AsInteraction(CardInteraction.Editor));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invalid_guard_groups_and_non_callback_actions_are_rejected_at_startup(bool undefined)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("InvalidInteraction" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
        var type = assembly.DefineDynamicModule("Controllers").DefineType("InvalidInteractionController", TypeAttributes.Public,
            typeof(InvalidInteractionControllerBase));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        type.SetCustomAttribute(new CustomAttributeBuilder(typeof(RequireInteractionAttribute).GetConstructor([typeof(object)])!,
            [undefined ? (CardInteraction)999 : CardInteraction.Discovery]));
        type.CreateType();
        var error = Assert.Throws<InvalidOperationException>(() => ActionRegistry.Build([assembly]));
        Assert.Contains(undefined ? "defined enum" : "ordinary callback", error.Message);
    }

    [Fact]
    public async Task Reply_keyboard_cards_are_rejected_without_changing_state_or_sending()
    {
        await using var bot = Create(new CardTestSettings());
        using var scope = bot.Services.CreateScope();
        var user = bot.PrivateChat();
        var context = new BotContext(new Update { Message = new Telegram.Bot.Types.Message { Chat = user.Chat, From = user.User } },
            bot.Telegram, scope.ServiceProvider, CancellationToken.None) { State = new ChatState() };
        var card = new DeliverMessage(Message.Create<FactoryView>(nameof(FactoryView.Home)).Paragraph("Location").RequestLocation("Share"));
        var interaction = Assert.IsType<InteractionResult>(card.AsInteraction(CardInteraction.Discovery));
        Assert.Throws<InvalidOperationException>(() => InteractionRuntime.Bind(context, interaction));
        Assert.Empty(context.State.Data);
        Assert.Empty(bot.Telegram.Requests);
    }

    [Fact]
    public void Callback_policy_preserves_existing_defaults_and_rejects_undefined_values()
    {
        var options = new TemporaryInputOptions(TimeSpan.FromMinutes(1), "Closed");
        Assert.Equal(TemporaryInputCallbackPolicy.Preserve, options.Callbacks);
        Assert.Equal(TemporaryInputCommandPolicy.Preserve, options.Commands);
        Assert.Throws<ArgumentOutOfRangeException>(() => new TemporaryInputOptions(TimeSpan.FromMinutes(1), "Closed",
            callbacks: (TemporaryInputCallbackPolicy)999));
    }

    [Theory]
    [InlineData(TemporaryInputCallbackPolicy.Preserve, "card:transition", true)]
    [InlineData(TemporaryInputCallbackPolicy.Cancel, "card:transition", false)]
    [InlineData(TemporaryInputCallbackPolicy.Cancel, "card:preserve", true)]
    [InlineData(TemporaryInputCallbackPolicy.Cancel, "card:class-preserve", true)]
    public async Task Callback_policy_and_annotations_control_cancellation_before_the_action(TemporaryInputCallbackPolicy policy, string route, bool preserved)
    {
        var settings = new CardTestSettings { Callbacks = policy };
        await using var bot = Create(settings);
        var user = bot.PrivateChat();
        await user.SendText("/card_input");
        var before = Session(await user.GetState());
        var result = await user.SendCallback(route);
        Assert.Equal(preserved, settings.InputAtAction);
        var after = (await user.GetState())?.Get<InputSession>(TemporaryInput.SessionKey);
        if (preserved)
        {
            Assert.Equal(before.Id, after!.Id);
            Assert.Equal(before.ExpiresAt, after.ExpiresAt);
            Assert.Empty(result.Of<DeleteMessageRequest>());
        }
        else
        {
            Assert.Null(after);
            Assert.Single(result.Of<DeleteMessageRequest>());
            Assert.IsType<ReplyKeyboardRemove>(Assert.Single(result.Of<SendMessageRequest>()).ReplyMarkup);
        }
    }

    [Theory]
    [InlineData("card:hit:7")]
    [InlineData("card:filtered")]
    [InlineData("card:unknown")]
    public async Task Rejected_or_unmatched_callbacks_preserve_the_current_input(string route)
    {
        var settings = new CardTestSettings { Callbacks = TemporaryInputCallbackPolicy.Cancel };
        await using var bot = Create(settings);
        var user = bot.PrivateChat();
        await user.SendText("/card_input");
        var before = Session(await user.GetState());
        var result = await user.SendCallback(route);
        Assert.Equal(before.Id, Session(await user.GetState()).Id);
        Assert.Empty(result.Of<DeleteMessageRequest>());
    }

    [Fact]
    public async Task Preserve_annotation_does_not_override_command_policy()
    {
        var settings = new CardTestSettings { Commands = TemporaryInputCommandPolicy.Cancel, Callbacks = TemporaryInputCallbackPolicy.Preserve };
        await using var bot = Create(settings);
        var user = bot.PrivateChat();
        await user.SendText("/card_input");
        await user.SendText("/card_preserve_command");
        Assert.False(settings.InputAtAction);
        Assert.Null((await user.GetState())?.Get<InputSession>(TemporaryInput.SessionKey));
    }

    [Fact]
    public async Task Expected_response_and_explicit_cancel_still_close_exactly_once()
    {
        var settings = new CardTestSettings { Callbacks = TemporaryInputCallbackPolicy.Cancel };
        await using var bot = Create(settings);
        var user = bot.PrivateChat();
        await user.SendText("/card_input");
        var session = Session(await user.GetState());
        var answer = await user.SendMessage(message => message.UsersShared = new UsersShared { RequestId = session.RequestId!.Value, Users = [] });
        Assert.Single(answer.Of<DeleteMessageRequest>());
        Assert.Null((await user.GetState())?.Get<InputSession>(TemporaryInput.SessionKey));
        await user.SendText("/card_input");
        var cancel = await user.SendCallback("card:cancel");
        Assert.Single(cancel.Of<DeleteMessageRequest>());
        Assert.Single(cancel.Of<SendMessageRequest>());
    }

    [Theory]
    [InlineData("card:replace")]
    [InlineData("card:replace-explicit")]
    public async Task Closing_old_input_cannot_remove_the_new_prompt_or_its_keyboard(string route)
    {
        var settings = new CardTestSettings { Callbacks = TemporaryInputCallbackPolicy.Cancel };
        await using var bot = Create(settings);
        var user = bot.PrivateChat();
        await user.SendText("/card_input");
        var old = Session(await user.GetState());
        var result = await user.SendCallback(route);
        var current = Session(await user.GetState());
        Assert.NotEqual(old.Id, current.Id);
        Assert.NotNull(current.Prompt);
        Assert.Single(result.Of<DeleteMessageRequest>());
        Assert.DoesNotContain(result.Of<DeleteMessageRequest>(), request => request.MessageId == current.Prompt.PrimaryMessageId);
        Assert.IsType<ReplyKeyboardMarkup>(result.Of<SendMessageRequest>().Last().ReplyMarkup);
    }

    [Fact]
    public async Task Production_queue_serializes_openings_and_defers_protected_callback_acknowledgment()
    {
        var settings = new CardTestSettings();
        var locking = new CardConversationLock();
        await using var bot = Create(settings, services: services => services.AddSingleton<IConversationLock>(locking));
        var user = bot.PrivateChat();
        var queues = bot.Services.GetRequiredService<UpdateQueues>();
        await queues.StartAsync(CancellationToken.None);
        await Task.WhenAll(Enumerable.Range(1, 6).Select(index => queues.EnqueueAsync(new Update
        {
            Id = index, Message = new Telegram.Bot.Types.Message { Id = index, Chat = user.Chat, From = user.User, Text = "/card_open" }
        }, CancellationToken.None).AsTask()));
        await NotificationTests.Eventually(() => user.Messages.Count == 6);
        var cards = user.Messages.ToArray();
        Assert.Equal(6, cards.Length);
        foreach (var card in new[] { cards[0], cards[^1] })
            await queues.EnqueueAsync(new Update { CallbackQuery = new CallbackQuery
            {
                Id = "queued-" + card.Id, From = user.User, Message = card, Data = Data(card)
            } }, CancellationToken.None);
        await queues.StopAsync(CancellationToken.None);
        Assert.Equal(8, locking.Acquisitions);
        Assert.Equal(1, locking.MaxActive);
        var answers = bot.Telegram.RequestsOf<AnswerCallbackQueryRequest>();
        Assert.Equal(2, answers.Count);
        Assert.Contains(answers, answer => answer.Text == "stale-card");
        Assert.Contains(answers, answer => answer.Text == "hit:7");
    }

    private sealed class CardConversationLock : IConversationLock
    {
        private readonly SemaphoreSlim _gate = new(1);
        public int Acquisitions { get; private set; }
        public int MaxActive { get; private set; }
        private int _active;
        public async ValueTask<IAsyncDisposable> AcquireAsync(string key, CancellationToken ct)
        {
            await _gate.WaitAsync(ct);
            Acquisitions++; MaxActive = Math.Max(MaxActive, ++_active);
            return new Release(this);
        }
        private sealed class Release(CardConversationLock owner) : IAsyncDisposable
        {
            public ValueTask DisposeAsync() { owner._active--; owner._gate.Release(); return ValueTask.CompletedTask; }
        }
    }
}

public abstract class InvalidInteractionControllerBase : BotController
{
    [Command("invalid_interaction_guard")]
    public IBotResult Open() => Reply("Not a callback");
}
