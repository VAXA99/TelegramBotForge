using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Payments;
using TelegramBotForge.Configurations;
using TelegramBotForge.Controllers;
using TelegramBotForge.Payments;
using TelegramBotForge.Results;
using TelegramBotForge.Routing;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;

namespace TelegramBotForge.Tests;

public sealed class SystemTextProbe
{
    public int Instances;
    public bool Empty { get; set; }
    public bool Throw { get; set; }
    public ConcurrentQueue<(string Kind, Guid Scope, string Culture, long? User)> Calls { get; } = [];
}

public sealed class ScopedSystemLocalizer
{
    private readonly BotContext _context;
    private readonly SystemTextProbe _probe;
    private readonly Guid _scope = Guid.NewGuid();
    public ScopedSystemLocalizer(BotContext context, SystemTextProbe probe)
    {
        _context = context; _probe = probe;
        Interlocked.Increment(ref probe.Instances);
    }
    public string? Get(string kind)
    {
        _probe.Calls.Enqueue((kind, _scope, CultureInfo.CurrentUICulture.Name, _context.UserId));
        if (_probe.Throw) throw new InvalidOperationException("secondary-localization-error");
        return _probe.Empty ? " \t" : "<unsafe & " + kind + ">";
    }
}

public sealed class SystemMessageTestController : BotController
{
    [Command("system_message_error")]
    public IBotResult Error() => throw new InvalidOperationException("original-action-error");
}

public abstract class ExplicitUnknownSystemView : UnknownCommandView
{
    public override TelegramBotForge.Views.Message Content() => Message().Paragraph("explicit-view");
}

public sealed class SystemMessageTests
{
    private static BotTestHost Create(SystemTextProbe probe, bool rate = false, Action<TelegramBotBuilder>? configure = null,
        Action<IServiceCollection>? moreServices = null) => TestBot.Create(services =>
    {
        services.AddSingleton(probe);
        services.AddScoped<ScopedSystemLocalizer>();
        moreServices?.Invoke(services);
    }, builder =>
    {
                builder.AnswerModeCallbacks(CallbackAnswerMode.Manual).UseLocalization(options =>
        {
            options.DefaultCulture = "en";
            options.SupportedCultures = ["en", "ru"];
        });
        builder.SystemMessages<ScopedSystemLocalizer>(messages =>
        {
            messages.Error(localization => localization.Get("error"));
            messages.UnknownCommand(localization => localization.Get("unknown"));
            messages.RateLimit(localization => localization.Get("rate"));
            messages.PaymentDeclined(localization => localization.Get("declined"));
            messages.PaySupport(localization => localization.Get("support"));
        });
        configure?.Invoke(builder);
    }, configuration: new Dictionary<string, string?>
    {
        ["RateLimit:Enabled"] = rate.ToString(), ["RateLimit:MaxUpdates"] = "1", ["RateLimit:PerSeconds"] = "60"
    });

    private static async Task<UpdateResult> Trigger(BotTestHost bot, TestChat user, string kind)
    {
        switch (kind)
        {
            case "error": return await user.SendText("/system_message_error");
            case "unknown": return await user.SendText("/system_message_missing");
            case "support": return await user.SendText("/paysupport");
            case "rate":
                await user.SendText("/start");
                return await user.SendCallback("menu");
            default:
                return await bot.SendUpdate(new Update
                {
                    PreCheckoutQuery = new PreCheckoutQuery
                    {
                        Id = "declined-query", From = user.User, Currency = "XTR", TotalAmount = 1,
                        InvoicePayload = "tbf:stars:invalid"
                    }
                });
        }
    }

    [Theory]
    [InlineData("error")]
    [InlineData("unknown")]
    [InlineData("rate")]
    [InlineData("declined")]
    [InlineData("support")]
    public async Task Only_the_requested_function_is_resolved_in_the_current_scope_and_culture(string kind)
    {
        var probe = new SystemTextProbe();
        await using var bot = Create(probe, kind == "rate");
        Assert.Equal(0, probe.Instances);
        var user = bot.PrivateChat(languageCode: "ru");
        var result = await Trigger(bot, user, kind);
        var call = Assert.Single(probe.Calls);
        Assert.Equal(kind, call.Kind);
        Assert.Equal("ru", call.Culture);
        Assert.Equal(user.User.Id, call.User);
        Assert.Equal(1, probe.Instances);
        if (kind == "declined")
        {
            var answer = Assert.Single(result.Of<AnswerPreCheckoutQueryRequest>());
            Assert.False(answer.Ok);
            Assert.Equal("<unsafe & declined>", answer.ErrorMessage);
            Assert.Empty(result.Of<SendMessageRequest>());
        }
        else if (kind == "rate") Assert.Equal("<unsafe & rate>", Assert.Single(result.Of<AnswerCallbackQueryRequest>()).Text);
        else Assert.Equal("&lt;unsafe &amp; " + kind + "&gt;", Assert.Single(result.Of<SendMessageRequest>()).Text);
    }

    [Fact]
    public async Task Scoped_services_and_sender_data_do_not_leak_between_updates()
    {
        var probe = new SystemTextProbe();
        await using var bot = Create(probe);
        await bot.PrivateChat(userId: 801, languageCode: "ru").SendText("/system_message_missing");
        await bot.PrivateChat(userId: 802, languageCode: "en").SendText("/system_message_missing");
        var calls = probe.Calls.ToArray();
        Assert.Equal(2, probe.Instances);
        Assert.NotEqual(calls[0].Scope, calls[1].Scope);
        Assert.Equal(("ru", (long?)801), (calls[0].Culture, calls[0].User));
        Assert.Equal(("en", (long?)802), (calls[1].Culture, calls[1].User));
    }

    [Theory]
    [InlineData("error")]
    [InlineData("unknown")]
    [InlineData("rate")]
    [InlineData("declined")]
    [InlineData("support")]
    public async Task Empty_functions_suppress_optional_texts_and_preserve_required_protocol_responses(string kind)
    {
        var probe = new SystemTextProbe { Empty = true };
        await using var bot = Create(probe, kind == "rate");
        var result = await Trigger(bot, bot.PrivateChat(), kind);
        Assert.Single(probe.Calls);
        if (kind == "declined") Assert.False(string.IsNullOrWhiteSpace(Assert.Single(result.Of<AnswerPreCheckoutQueryRequest>()).ErrorMessage));
        else if (kind == "support") Assert.Equal("Write to @support.", Assert.Single(result.Of<SendMessageRequest>()).Text);
        else if (kind == "rate") Assert.Null(Assert.Single(result.Of<AnswerCallbackQueryRequest>()).Text);
        else Assert.Empty(result.Of<SendMessageRequest>());
    }

    [Theory]
    [InlineData("error")]
    [InlineData("unknown")]
    [InlineData("rate")]
    [InlineData("declined")]
    [InlineData("support")]
    public async Task Localization_errors_fall_back_without_recursively_evaluating_Error(string kind)
    {
        var probe = new SystemTextProbe { Throw = true };
        await using var bot = Create(probe, kind == "rate");
        var result = await Trigger(bot, bot.PrivateChat(), kind);
        Assert.Equal(kind, Assert.Single(probe.Calls).Kind);
        if (kind == "declined") Assert.False(string.IsNullOrWhiteSpace(Assert.Single(result.Of<AnswerPreCheckoutQueryRequest>()).ErrorMessage));
        else if (kind == "rate") Assert.False(string.IsNullOrWhiteSpace(Assert.Single(result.Of<AnswerCallbackQueryRequest>()).Text));
        else Assert.False(string.IsNullOrWhiteSpace(Assert.Single(result.Of<SendMessageRequest>()).Text));
    }

    [Fact]
    public async Task Explicit_system_view_has_priority_and_does_not_resolve_the_localizer()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("SystemOverrides" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
        var type = assembly.DefineDynamicModule("Views").DefineType("CustomUnknownView", TypeAttributes.Public, typeof(ExplicitUnknownSystemView));
        type.DefineDefaultConstructor(MethodAttributes.Public); type.CreateType();
        var probe = new SystemTextProbe();
        await using var bot = Create(probe, configure: builder => builder.AddControllersFromAssembly(assembly));
        Assert.Equal("explicit-view", (await bot.PrivateChat().SendText("/system_message_missing")).Text);
        Assert.Empty(probe.Calls);
        Assert.Equal(0, probe.Instances);
    }

    [Fact]
    public async Task Without_configuration_the_original_standard_view_is_used()
    {
        await using var bot = TestBot.Create();
        var result = await bot.PrivateChat().SendText("/system_message_missing");
        Assert.Equal("Unknown command", result.Text);
    }

    [Fact]
    public async Task Missing_text_service_falls_back_without_invoking_the_function()
    {
        var probe = new SystemTextProbe();
        var called = false;
        await using var bot = Create(probe, configure: builder => builder.SystemMessages<IUnregisteredLocalizer>(messages =>
            messages.UnknownCommand(_ => { called = true; return "unused"; })));
        Assert.Equal("Unknown command", (await bot.PrivateChat().SendText("/system_message_missing")).Text);
        Assert.False(called);
        Assert.Empty(probe.Calls);
    }

    private interface IUnregisteredLocalizer;

    [Fact]
    public void PaySupport_function_satisfies_startup_without_resolving_text_or_requiring_a_configuration_string()
    {
        var probe = new SystemTextProbe();
        using var provider = BuildSupportOnly();
        _ = provider.GetRequiredService<ActionRegistry>();
        Assert.Equal(0, probe.Instances);
        probe.Empty = true;
        using var scope = provider.CreateScope();
        var context = new BotContext(new Update(), new FakeTelegramBotClient(), scope.ServiceProvider, CancellationToken.None);
        scope.ServiceProvider.GetRequiredService<Hosting.BotContextScope>().Initialize(context);
        Assert.False(string.IsNullOrWhiteSpace(scope.ServiceProvider.GetRequiredService<PaySupportView>().PlainText()));

        ServiceProvider BuildSupportOnly()
        {
            var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["TelegramBotConfiguration:Token"] = "123456:TEST", ["TelegramBotConfiguration:Stars:PaySupportMessage"] = "" }).Build();
            var services = new ServiceCollection();
            services.AddSingleton(probe);
            services.AddSingleton<Counter>();
            services.AddScoped<ScopedSystemLocalizer>();
            services.AddTelegramBot(configuration).AddStars(stars => stars.Product("premium", "Premium", "Premium", 50).Product("pro", "Pro", "Pro", 100))
                .SystemMessages<ScopedSystemLocalizer>(messages => messages.PaySupport(localizer => localizer.Get("support")));
            return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        }
    }

    [Fact]
    public async Task Original_and_secondary_errors_are_both_logged_without_recursion()
    {
        var probe = new SystemTextProbe { Throw = true };
        var logs = new SystemTextLogger();
        await using var bot = Create(probe, moreServices: services => services.AddLogging(logging =>
            logging.AddProvider(logs).AddFilter("TelegramBotForge", LogLevel.Error)));
        await bot.PrivateChat().SendText("/system_message_error");
        Assert.Single(probe.Calls);
        Assert.Contains("original-action-error", logs.Errors);
        Assert.Contains("secondary-localization-error", logs.Errors);
    }

    private sealed class SystemTextLogger : ILoggerProvider, ILogger
    {
        public ConcurrentBag<string> Errors { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception is not null) Errors.Add(exception.Message);
        }
        public void Dispose() { }
    }
}
