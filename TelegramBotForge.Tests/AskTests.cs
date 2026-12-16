using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Requests;
using TelegramBotForge.Controllers;
using TelegramBotForge.Payments;
using TelegramBotForge.Results;
using TelegramBotForge.Testing;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;

namespace TelegramBotForge.Tests;

public sealed class ThingNameCheck : IInputValidator<string>
{
    public ValueTask<ValidationCheck> ValidateAsync(string value, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(value.Length >= 3 ? ValidationCheck.Success() : ValidationCheck.Failure("name_short"));
}

public sealed class AskView : View
{
    public Message Prompt() => Message().Paragraph("New name?");
}

public sealed class AskController(AskView view) : BotController
{
    [Command("rename_thing")]
    public IBotResult Start() => Ask(view.Prompt(), nameof(SetName), new { id = 7 });

    [Answer("id")]
    public IBotResult SetName(int id, [ValidateWith(typeof(ThingNameCheck))] string text) => Reply($"Thing {id} is {text}");

    [Command("rename_kept")]
    public IBotResult StartKept() => Ask(view.Prompt(), nameof(SetKept), cancel: false);

    [Answer, DeleteInput(DeleteInputOn.Success)]
    public IBotResult SetKept([ValidateWith(typeof(ThingNameCheck))] string text) => Reply($"Kept {text}");

    [Command("rename_cleaned")]
    public IBotResult StartCleaned() => Ask(view.Prompt(), nameof(SetCleaned));

    [Answer, DeleteInput(DeleteInputOn.Success), OnValidationFailure(ValidationFeedback.Message, DeleteInput = true)]
    public IBotResult SetCleaned([ValidateWith(typeof(ThingNameCheck))] string text) => Reply($"Cleaned {text}");
}

public sealed class ProductRevision
{
    public string Value { get; set; } = "1";
    public int Price { get; set; } = 100;
}

public sealed class RevisionProducts(ProductRevision revision) : IStarsProducts
{
    public ValueTask<StarsProduct?> FindAsync(string code, CancellationToken ct) =>
        ValueTask.FromResult<StarsProduct?>(code switch
        {
            "premium" => new StarsProduct("premium", "Premium", "30 days", 50) { Revision = revision.Value },
            "pro" => new StarsProduct("pro", "Pro", "90 days", revision.Price) { Revision = revision.Value },
            _ => null
        });
}

public sealed class PriceChangeController(PaymentLog log) : BotController
{
    [Callback("buy_pro")]
    public IBotResult Buy() => Invoice("pro");

    [PriceChanged("pro")]
    public IBotResult Changed(StarsPriceChange change)
    {
        log.Paid.Add($"changed {change.OldPrice}->{change.NewPrice} {change.OldRevision}->{change.NewRevision} {change.PriceChanged}");
        return Reply($"The price is now {change.NewPrice} Stars").Then(Invoice(change.Product.Code));
    }

    [Paid("pro")]
    public IBotResult Paid(StarsPayment payment) => Reply("Pro is active");
}

public sealed class AskTests
{
    private static BotTestHost Bot(Action<TelegramBotBuilder>? bot = null, IDictionary<string, string?>? configuration = null) =>
        TestBot.Create(services: s => s.AddScoped<ThingNameCheck>(), bot: bot, configuration: configuration);

    [Fact]
    public async Task An_answer_reaches_its_method_and_cleans_up()
    {
        await using var bot = Bot();
        var user = bot.PrivateChat();
        var asked = await user.SendText("/rename_thing");
        var prompt = user.LastMessage!;
        Assert.Equal(["✖ Cancel"], asked.LastScreen!.Labels);

        var answered = await user.SendText("Box");

        Assert.Equal("Thing 7 is Box", answered.LastScreen!.Text);
        var deleted = answered.Of<DeleteMessageRequest>().Select(request => request.MessageId).ToList();
        Assert.Contains(prompt.Id, deleted);
        Assert.Equal(2, deleted.Count);
        Assert.Equal("Unknown command", (await user.SendText("Again")).LastScreen!.Text);
    }

    [Fact]
    public async Task An_invalid_answer_keeps_the_question()
    {
        await using var bot = Bot();
        var user = bot.PrivateChat();
        await user.SendText("/rename_thing");

        Assert.Equal("name_short", (await user.SendText("ab")).LastScreen!.Text);
        Assert.Equal("Thing 7 is Boxy", (await user.SendText("Boxy")).LastScreen!.Text);
    }

    [Fact]
    public async Task Cancel_removes_the_prompt_and_the_question()
    {
        await using var bot = Bot();
        var user = bot.PrivateChat();
        await user.SendText("/rename_thing");
        var prompt = user.LastMessage!;

        var cancelled = await user.Press("✖ Cancel");

        Assert.Equal(prompt.Id, Assert.Single(cancelled.Of<DeleteMessageRequest>()).MessageId);
        Assert.Equal("Unknown command", (await user.SendText("Box")).LastScreen!.Text);
    }

    [Fact]
    public async Task Validation_codes_are_translated_with_the_key_template()
    {
        await using var bot = Bot(b => b.UseLocalization(options =>
        {
            options.Translate = (key, _) => key == "Error.name_short" ? "The name is too short." : null;
            options.ValidationMessageKey = "Error.{code}";
        }));
        var user = bot.PrivateChat();
        await user.SendText("/rename_thing");

        Assert.Equal("The name is too short.", (await user.SendText("ab")).LastScreen!.Text);
    }

    [Fact]
    public async Task Invalid_input_is_deleted_by_attribute_or_by_option()
    {
        await using (var bot = Bot())
        {
            var user = bot.PrivateChat();
            await user.SendText("/rename_kept");
            Assert.Empty((await user.SendText("ab")).Of<DeleteMessageRequest>());
            await user.SendText("/rename_cleaned");
            Assert.Single((await user.SendText("ab")).Of<DeleteMessageRequest>());
        }

        await using (var bot = Bot(configuration: new Dictionary<string, string?> { ["DeleteInvalidInput"] = "true" }))
        {
            var user = bot.PrivateChat();
            await user.SendText("/rename_kept");
            Assert.Single((await user.SendText("ab")).Of<DeleteMessageRequest>());
        }
    }

    [Fact]
    public async Task A_payment_for_an_older_revision_is_declined()
    {
        var revision = new ProductRevision();
        await using var bot = TestBot.Create(services: s => s.Replace(revision), bot: b => b.UseStarsProducts<RevisionProducts>());
        var user = bot.PrivateChat();

        Assert.EndsWith(":1", (await user.SendCallback("buy")).Invoice!.Payload);
        revision.Value = "2";
        var payment = await user.PayInvoice();

        Assert.False(payment.Accepted);
        await user.SendCallback("buy");
        Assert.True((await user.PayInvoice()).Accepted);
    }

    [Fact]
    public async Task A_PriceChanged_action_declines_the_old_invoice_and_sends_a_new_one()
    {
        var revision = new ProductRevision();
        var log = new PaymentLog();
        await using var bot = TestBot.Create(services: s => { s.Replace(revision); s.Replace(log); },
            bot: b => b.UseStarsProducts<RevisionProducts>());
        var user = bot.PrivateChat();
        await user.SendCallback("buy_pro");
        revision.Price = 120;

        var payment = await user.PayInvoice();

        Assert.False(payment.Accepted);
        Assert.Equal(["changed 100->120 1->1 True"], log.Paid);
        Assert.Equal("The price is now 120 Stars", payment.Checkout.Texts[0]);
        Assert.Equal(120, payment.Checkout.Invoice!.Prices.Sum(price => price.Amount));
        Assert.IsType<AnswerPreCheckoutQueryRequest>(payment.Checkout.Requests[0]);
        Assert.True((await user.PayInvoice()).Accepted);
    }

    [Fact]
    public async Task A_PriceChanged_action_also_sees_a_new_revision()
    {
        var revision = new ProductRevision();
        var log = new PaymentLog();
        await using var bot = TestBot.Create(services: s => { s.Replace(revision); s.Replace(log); },
            bot: b => b.UseStarsProducts<RevisionProducts>());
        var user = bot.PrivateChat();
        await user.SendCallback("buy_pro");
        revision.Value = "2";

        var payment = await user.PayInvoice();

        Assert.False(payment.Accepted);
        Assert.Equal(["changed 100->100 1->2 False"], log.Paid);
    }
}
