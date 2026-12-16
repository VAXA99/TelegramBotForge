using System.Globalization;
using Microsoft.Extensions.Logging;
using TelegramBotForge.Controllers;
using TelegramBotForge.Localization;
using TelegramBotForge.Results;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;

namespace TelegramBotForge.Tests;

public static class TestEmojis
{
    public static readonly BotEmoji Device = new("5400000000000000001", "📱");
    public static readonly BotEmoji Rename = new("5400000000000000002", "✏️");
}

public sealed class StringsView : View
{
    public Message Card() => Message()
        .Heading(TestEmojis.Device, "Phone")
        .Paragraph(Strings.Date(new DateTimeOffset(2026, 12, 1, 22, 30, 0, TimeSpan.Zero)))
        .Paragraph(Strings.Relative(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero)))
        .Paragraph(Strings.FileSize(1536))
        .Row(Buttons.Callback("Rename", "strings:rename").Icon(TestEmojis.Rename));
}

public sealed class StringsController(StringsView view) : BotController
{
    [Command("strings_card")]
    public IBotResult Card() => Reply(view.Card());

    [Command("strings_ago")]
    public IBotResult Ago() => Reply(Strings.Ago(new DateTimeOffset(2026, 12, 16, 11, 55, 0, TimeSpan.Zero)));
}

public sealed class StringsAndEmojiTests
{
    private static readonly Dictionary<string, string> Russian = new()
    {
        ["TelegramBotForge.Relative.DaysAgo.one"] = "{0} день назад",
        ["TelegramBotForge.Relative.DaysAgo.few"] = "{0} дня назад",
        ["TelegramBotForge.Relative.DaysAgo.many"] = "{0} дней назад",
        ["TelegramBotForge.Relative.MinutesAgo.many"] = "{0} минут назад",
        ["TelegramBotForge.FileSize.KB"] = "КБ"
    };

    private static BotTestHost Bot(bool russian) => TestBot.Create(
        services: s => s.Replace<TimeProvider>(new ManualTime()),
        bot: b => b.UseLocalization(options =>
        {
            options.SupportedCultures = ["en", "ru"];
            options.Translate = (key, culture) => russian && culture.TwoLetterISOLanguageName == "ru" ? Russian.GetValueOrDefault(key) : null;
            options.TimeZone = TimeZoneInfo.CreateCustomTimeZone("UTC+4", TimeSpan.FromHours(4), "UTC+4", "UTC+4");
        }));

    [Fact]
    public async Task Formatters_use_the_language_and_the_time_zone()
    {
        await using var bot = Bot(russian: true);

        var screen = (await bot.PrivateChat(languageCode: "ru").SendText("/strings_card")).LastScreen!;

        Assert.Contains("02.12.2026", screen.Text);
        Assert.Contains("2 дня назад", screen.Text);
        Assert.Contains("1,5 КБ", screen.Text);
    }

    [Fact]
    public async Task English_works_without_translations()
    {
        await using var bot = Bot(russian: false);
        var user = bot.PrivateChat(languageCode: "en");

        var screen = (await user.SendText("/strings_card")).LastScreen!;
        Assert.Contains("12/2/2026", screen.Text);
        Assert.Contains("2 days ago", screen.Text);
        Assert.Contains("1.5 KB", screen.Text);
        Assert.Equal("5 minutes ago", (await user.SendText("/strings_ago")).LastScreen!.Text);
    }

    [Fact]
    public async Task Emoji_are_declared_once_and_used_in_text_and_buttons()
    {
        await using var bot = Bot(russian: false);

        var result = await bot.PrivateChat().SendText("/strings_card");

        var request = Assert.Single(result.Of<Telegram.Bot.Requests.SendMessageRequest>());
        Assert.Contains("emoji-id=\"5400000000000000001\"", request.Text);
        Assert.Contains("</tg-emoji> Phone", request.Text);
        Assert.Contains("Rename", result.LastScreen!.Labels[0]);
    }

    [Fact]
    public void Duplicate_ids_are_found_unless_marked()
    {
        var duplicates = EmojiRegistry.Duplicates([typeof(DuplicateEmojis).Assembly]).ToList();
        Assert.Contains(duplicates, text => text.Contains("DuplicateEmojis.Stars") && text.Contains("DuplicateEmojis.Quarter"));
        Assert.DoesNotContain(duplicates, text => text.Contains("DuplicateEmojis.Allowed"));
    }
}

public static class DuplicateEmojis
{
    public static readonly BotEmoji Stars = new("5499999999999999999", "⭐");
    public static readonly BotEmoji Quarter = new("5499999999999999999", "⭐");
    public static readonly BotEmoji Single = new("5499999999999999998", "🔹");
    [DuplicateEmoji] public static readonly BotEmoji Allowed = new("5499999999999999998", "🔹");
}
