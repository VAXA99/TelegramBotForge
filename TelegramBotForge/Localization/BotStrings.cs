using System.Globalization;

namespace TelegramBotForge.Localization;

/// <summary>Formats ordinary localized strings in the update culture. Does not interpret or escape HTML.</summary>
public sealed class BotStrings(BotContext context, BotLocalizationOptions options)
{
    private CultureInfo Culture => context.Culture ?? CultureInfo.CurrentUICulture;

    internal static BotStrings For(BotContext context) =>
        context.Services.GetService(typeof(BotStrings)) as BotStrings
        ?? new BotStrings(context, context.Services.GetService(typeof(BotLocalizationOptions)) as BotLocalizationOptions ?? new BotLocalizationOptions());

    /// <summary>Returns a translation, or its key if the store returns null.</summary>
    public string Get(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return options.Translate?.Invoke(key, Culture) ?? key;
    }

    /// <summary>Formats a translation using the update culture. Invalid resource formats throw FormatException.</summary>
    public string Format(string key, params object?[] arguments) => string.Format(Culture, Get(key), arguments);

    /// <summary>Tries key.form, key.other, then key. Count is argument zero; additional arguments follow it.</summary>
    public string Plural(string key, decimal count, params object?[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var culture = Culture;
        var form = options.PluralRule(count, culture);
        ArgumentException.ThrowIfNullOrWhiteSpace(form);
        var template = options.Translate?.Invoke(key + "." + form, culture)
            ?? (form == "other" ? null : options.Translate?.Invoke(key + ".other", culture))
            ?? options.Translate?.Invoke(key, culture) ?? key;
        return string.Format(culture, template, [count, .. arguments]);
    }

    /// <summary>A date in the update culture and the configured time zone, always in one format (DateFormat, "d" by default).</summary>
    public string Date(DateTimeOffset value) => Local(value).ToString(options.DateFormat, Culture);

    /// <summary>A date and time in the update culture and the configured time zone (DateTimeFormat, "g" by default).</summary>
    public string DateTime(DateTimeOffset value) => Local(value).ToString(options.DateTimeFormat, Culture);

    /// <summary>A day relative to today: "today", "yesterday", "3 days ago", "tomorrow", "in 3 days".</summary>
    /// <remarks>Keys: TelegramBotForge.Relative.Today, .Yesterday, .Tomorrow, .DaysAgo and .InDays (with plural forms such as .DaysAgo.one).</remarks>
    public string Relative(DateTimeOffset value)
    {
        var days = (Local(Now()).Date - Local(value).Date).Days;
        return days switch
        {
            0 => Library("Relative.Today", "today"),
            1 => Library("Relative.Yesterday", "yesterday"),
            -1 => Library("Relative.Tomorrow", "tomorrow"),
            > 1 => LibraryPlural("Relative.DaysAgo", days, "{0} day ago", "{0} days ago"),
            _ => LibraryPlural("Relative.InDays", -days, "in {0} day", "in {0} days")
        };
    }

    /// <summary>How long ago something happened: "just now", "5 minutes ago", "2 hours ago", then like <see cref="Relative"/>.</summary>
    /// <remarks>Keys: TelegramBotForge.Relative.JustNow, .MinutesAgo and .HoursAgo (with plural forms).</remarks>
    public string Ago(DateTimeOffset value)
    {
        var age = Now() - value;
        if (age < TimeSpan.FromMinutes(1)) return Library("Relative.JustNow", "just now");
        if (age < TimeSpan.FromHours(1)) return LibraryPlural("Relative.MinutesAgo", (int)age.TotalMinutes, "{0} minute ago", "{0} minutes ago");
        if (age < TimeSpan.FromDays(1)) return LibraryPlural("Relative.HoursAgo", (int)age.TotalHours, "{0} hour ago", "{0} hours ago");
        return Relative(value);
    }

    /// <summary>A size in bytes: "512 B", "1.5 KB", "3.25 GB", with the update culture's decimal separator.</summary>
    /// <remarks>Unit keys: TelegramBotForge.FileSize.B, .KB, .MB, .GB and .TB.</remarks>
    public string FileSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)Math.Abs(bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        var format = unit == 0 ? "0" : unit < 3 ? "0.#" : "0.##";
        var sign = bytes < 0 ? "-" : "";
        return $"{sign}{value.ToString(format, Culture)} {Library("FileSize." + units[unit], units[unit])}";
    }

    private DateTimeOffset Now() => (context.Services.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System).GetUtcNow();

    private DateTimeOffset Local(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, options.TimeZone);

    private string Library(string key, string fallback) =>
        options.Translate?.Invoke("TelegramBotForge." + key, Culture) ?? fallback;

    private string LibraryPlural(string key, int count, string one, string other)
    {
        var culture = Culture;
        var form = options.PluralRule(count, culture);
        var name = "TelegramBotForge." + key;
        var template = options.Translate?.Invoke(name + "." + form, culture)
            ?? options.Translate?.Invoke(name + ".other", culture)
            ?? options.Translate?.Invoke(name, culture)
            ?? (count == 1 ? one : other);
        return string.Format(culture, template, count);
    }
}

/// <summary>Default cardinal rules for en, ru and ka. Unknown languages use other. Decimal scale is significant for en and ru.</summary>
public static class CardinalPluralRules
{
    public static string Select(decimal count, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var number = Math.Abs(count);
        var scale = (decimal.GetBits(count)[3] >> 16) & 0xff;
        return culture.TwoLetterISOLanguageName switch
        {
            "en" => scale == 0 && number == 1 ? "one" : "other",
            "ka" => number == 1 ? "one" : "other",
            "ru" when scale != 0 => "other",
            "ru" when number % 10 == 1 && number % 100 != 11 => "one",
            "ru" when number % 10 is >= 2 and <= 4 && number % 100 is not (>= 12 and <= 14) => "few",
            "ru" => "many",
            _ => "other"
        };
    }
}
