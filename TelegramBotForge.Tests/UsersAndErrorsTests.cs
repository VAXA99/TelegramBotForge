using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Configurations;
using TelegramBotForge.Controllers;
using TelegramBotForge.Middleware;
using TelegramBotForge.Results;
using TelegramBotForge.Testing;
using TelegramBotForge.Users;

namespace TelegramBotForge.Tests;

public sealed record TestUser(long Id, string Language);

public sealed class TestUserStore
{
    public ConcurrentDictionary<long, TestUser> Users { get; } = new();
    public int Calls;
    public bool Fail;
}

public sealed class TestUserResolver(TestUserStore store) : IBotUserResolver<TestUser>
{
    public Task<ResolvedUser<TestUser>?> ResolveAsync(BotContext context, CancellationToken ct)
    {
        Interlocked.Increment(ref store.Calls);
        if (store.Fail) throw new InvalidOperationException("Service is down");
        if (context.UserId is not { } id) return Task.FromResult<ResolvedUser<TestUser>?>(null);
        var isNew = false;
        var user = store.Users.GetOrAdd(id, key =>
        {
            isNew = true;
            return new TestUser(key, "ru");
        });
        return Task.FromResult<ResolvedUser<TestUser>?>(new ResolvedUser<TestUser>(user, isNew));
    }
}

public sealed class AppException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public sealed class UsersAndErrorsController : BotController
{
    [Command("whoami")]
    public IBotResult WhoAmI([FromServices] TestUser user) => Reply($"{Context.User<TestUser>().Id} {user.Language} {CultureInfo.CurrentUICulture.Name} {Strings.Get("Hello")}");

    [Callback("pick:{code}")]
    public IBotResult Pick(string code)
    {
        Context.SetCulture(code);
        return Reply($"{CultureInfo.CurrentUICulture.Name} {Strings.Get("Hello")}");
    }
}

public sealed class ErrorsController : BotController
{
    [Command("fail_known"), Callback("fail:known")]
    public IBotResult Known() => throw new AppException("device_not_found");

    [Command("fail_unknown")]
    public IBotResult Unknown() => throw new InvalidOperationException("boom");

    [Command("fail_slow"), Timeout(0.05)]
    public async Task<IBotResult> Slow(CancellationToken ct)
    {
        Assert.NotNull(Context.Deadline);
        await Task.Delay(TimeSpan.FromSeconds(10), ct);
        return Reply("never");
    }
}

public sealed class UsersAndErrorsTests
{
    private static readonly Dictionary<(string, string), string> Texts = new()
    {
        [("ru", "Hello")] = "Привет",
        [("en", "Hello")] = "Hello",
        [("en", "Error.device_not_found")] = "This device is gone.",
        [("en", "Error.unexpected_error")] = "Something went wrong.",
        [("en", "Error.timeout")] = "Too slow, try again."
    };

    private static BotTestHost Bot(TestUserStore store, bool newUserScreen = false) => TestBot.Create(
        services: s => s.Replace(store),
        bot: b =>
        {
            b.AnswerModeCallbacks(CallbackAnswerMode.Manual);
            b.UseLocalization(options =>
            {
                options.SupportedCultures = ["en", "ru"];
                options.Translate = (key, culture) => Texts.GetValueOrDefault((culture.TwoLetterISOLanguageName, key));
            });
            b.UseUsers<TestUser, TestUserResolver>(options =>
            {
                options.Language = user => user.Language;
                if (newUserScreen)
                    options.OnNewUser = (user, context, ct) => Task.FromResult<IBotResult?>(new SendText($"Choose a language, {user.Id}"));
            });
            b.UseErrors(errors =>
            {
                errors.Map<AppException>(exception => exception.Code);
                errors.Map<TimeoutException>(_ => "timeout");
            });
        });

    [Fact]
    public async Task The_user_is_found_once_and_gives_the_language()
    {
        var store = new TestUserStore();
        await using var bot = Bot(store);

        var result = await bot.PrivateChat(userId: 31, languageCode: "en").SendText("/whoami");

        Assert.Equal("31 ru ru Привет", result.LastScreen!.Text);
        Assert.Equal(1, store.Calls);
    }

    [Fact]
    public async Task A_new_user_sees_the_first_screen_then_routes_as_usual()
    {
        var store = new TestUserStore();
        await using var bot = Bot(store, newUserScreen: true);
        var user = bot.PrivateChat(userId: 32);

        Assert.Equal("Choose a language, 32", (await user.SendText("/whoami")).LastScreen!.Text);
        Assert.StartsWith("32 ru", (await user.SendText("/whoami")).LastScreen!.Text);
    }

    [Fact]
    public async Task A_failing_user_lookup_shows_the_standard_error()
    {
        var store = new TestUserStore { Fail = true };
        await using var bot = Bot(store);

        var result = await bot.PrivateChat(languageCode: "en").SendText("/whoami");

        Assert.Equal("Something went wrong.", result.LastScreen!.Text);
    }

    [Fact]
    public async Task A_failing_user_lookup_declines_the_payment()
    {
        var store = new TestUserStore();
        await using var bot = Bot(store);
        var user = bot.PrivateChat(languageCode: "en");
        await user.SendCallback("buy");
        store.Fail = true;

        var payment = await user.PayInvoice();

        Assert.False(payment.Accepted);
        Assert.Equal("Something went wrong.", payment.Checkout.CheckoutAnswer!.ErrorMessage);
    }

    [Fact]
    public async Task SetCulture_changes_the_rest_of_the_update()
    {
        var store = new TestUserStore();
        await using var bot = Bot(store);
        var user = bot.PrivateChat(userId: 33);
        await user.SendText("/whoami");

        Assert.Equal("en Hello", (await user.SendCallback("pick:en")).LastScreen!.Text);
    }

    [Fact]
    public async Task Mapped_errors_become_translated_alerts_and_messages()
    {
        var store = new TestUserStore();
        store.Users[34] = new TestUser(34, "en");
        await using var bot = Bot(store);
        var user = bot.PrivateChat(userId: 34);

        Assert.Equal("This device is gone.", (await user.SendText("/fail_known")).LastScreen!.Text);
        Assert.Equal(new CallbackAlert("This device is gone.", true), (await user.SendCallback("fail:known")).Alert);
        Assert.Equal("Something went wrong.", (await user.SendText("/fail_unknown")).LastScreen!.Text);
    }

    [Fact]
    public async Task An_action_timeout_is_a_mapped_error()
    {
        var store = new TestUserStore();
        store.Users[35] = new TestUser(35, "en");
        await using var bot = Bot(store);

        var result = await bot.PrivateChat(userId: 35).SendText("/fail_slow");

        Assert.Equal("Too slow, try again.", result.LastScreen!.Text);
    }

    [Fact]
    public async Task Without_UseErrors_the_error_view_is_unchanged()
    {
        await using var bot = TestBot.Create();

        var result = await bot.PrivateChat().SendText("/fail_known");

        Assert.Equal("An error occurred", result.LastScreen!.Text);
    }

    [Fact]
    public async Task A_payment_carries_its_payload_and_currency()
    {
        await using var bot = TestBot.Create();
        var user = bot.PrivateChat();
        await user.SendCallback("buy");

        await user.PayInvoice();

        var payment = Assert.Single(bot.Services.GetRequiredService<PaymentLog>().Payments);
        Assert.Equal("XTR", payment.Currency);
        Assert.StartsWith("tbf:stars:premium:", payment.InvoicePayload);
        Assert.Equal(payment.Amount, payment.TotalAmount);
    }

    [Fact]
    public async Task A_budget_returns_instead_of_throwing()
    {
        var slow = await CancellationToken.None.WithBudget(TimeSpan.FromMilliseconds(20), async token =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), token);
            return 1;
        });
        Assert.True(slow.TimedOut);

        var fast = await CancellationToken.None.WithBudget(TimeSpan.FromSeconds(5), _ => Task.FromResult(7));
        Assert.Equal(7, fast.Value);

        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            stopped.Token.WithBudget(TimeSpan.FromSeconds(5), token => Task.Delay(TimeSpan.FromSeconds(10), token)));
    }
}
