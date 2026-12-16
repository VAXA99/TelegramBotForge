# Localization

[Docs](../README.md) · **English** · [Русский](../ru/09-localization.md)

- [Turn it on](#turn-it-on) · [Where the language comes from](#where-the-language-comes-from) · [Connect your translations](#connect-your-translations)
- [Strings](#strings) · [Plural forms](#plural-forms) · [Dates and "5 minutes ago"](#dates-and-5-minutes-ago) · [File sizes](#file-sizes)
- [Typed keys: Str](#typed-keys-str) · [Translated command menu](#translated-command-menu) · [Usernames](#usernames)

## Turn it on

```csharp
bot.UseLocalization(o =>
{
    o.DefaultCulture = "en";
    o.SupportedCultures = ["en", "ru", "ka"];
});
```

Every update then runs with `CultureInfo.CurrentUICulture` set to the user's language, so `.resx`, `IStringLocalizer`
and formatting work as in ASP.NET Core. An unsupported language falls back to its parent (`pt-br` → `pt`), then to the
default.

## Where the language comes from

1. By default — the language of the user's Telegram app.
2. Your own choice stored in the database — with [UseUsers](08-pipeline.md#the-current-user):

```csharp
bot.UseUsers<AppUser, UserResolver>(o => o.Language = user => user.Language);
```

3. Or a resolver without users:

```csharp
public sealed class LanguageResolver(IUsers users) : IBotCultureResolver
{
    public async ValueTask<string?> GetLanguageAsync(BotContext context, CancellationToken ct) =>
        context.UserId is { } id ? (await users.FindAsync(id, ct))?.Language : null;
}

bot.UseCultureResolver<LanguageResolver>();
```

4. Right now, in an action: `Context.SetCulture("ru")`.

`null` from a resolver means "use the Telegram language". An action can take a `CultureInfo` parameter.

## Connect your translations

`Translate` connects any store: resx, a database, a dictionary.

```csharp
bot.UseLocalization(o =>
{
    o.SupportedCultures = ["en", "ru"];
    o.Translate = (key, culture) => Resources.ResourceManager.GetString(key, culture);
});
```

It is used by `Strings`, [error texts](08-pipeline.md#error-texts), [validation codes](07-validation.md#translate-error-codes),
`[Confirm]` questions and the command menu.

## Strings

`Strings` is available in every controller and View, also without `UseLocalization` (then keys come back unchanged):

```csharp
Strings.Get("Menu.Title")                       // "Main menu"
Strings.Format("Device.Renamed", device.Name)   // "Device {0} renamed" → "Device Phone renamed"
```

In a service inject `BotStrings`. A missing translation returns the key itself.

## Plural forms

```csharp
Strings.Plural("Devices", 3)                    // "3 devices" / "3 устройства"
Strings.Plural("Days", days, planName)          // {0} = count, {1} = planName
```

| Key | en | ru |
|---|---|---|
| `Devices.one` | {0} device | {0} устройство |
| `Devices.few` | | {0} устройства |
| `Devices.many` | | {0} устройств |
| `Devices.other` | {0} devices | {0} устройства |

Rules for en, ru and ka are built in; other languages use `other`. Add rules with `o.PluralRule`.

## Dates and "5 minutes ago"

```csharp
Strings.Date(paidUntil)        // "01.05.2026" (ru), "5/1/2026" (en)
Strings.DateTime(createdAt)    // with time
Strings.Relative(paidUntil)    // "today", "yesterday", "tomorrow", "3 days ago", "in 2 days"
Strings.Ago(lastSeen)          // "just now", "5 minutes ago", "2 hours ago", then like Relative
```

```csharp
bot.UseLocalization(o =>
{
    o.DateFormat = "d MMMM";                                              // default "d"
    o.DateTimeFormat = "d MMMM HH:mm";                                    // default "g"
    o.TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Moscow");   // default UTC
});
```

Library texts have English defaults; translate them with these keys:

```
TelegramBotForge.Relative.Today / Yesterday / Tomorrow / JustNow
TelegramBotForge.Relative.DaysAgo.one/.few/.many/.other      = {0} дней назад
TelegramBotForge.Relative.InDays.*, MinutesAgo.*, HoursAgo.*
TelegramBotForge.FileSize.B / KB / MB / GB / TB
```

## File sizes

```csharp
Strings.FileSize(1_288_490_189)   // "1.2 GB" (en), "1,2 ГБ" (ru with translated units)
```

## Typed keys: Str

With `TelegramBotForge.Generators`, add the resx files as `AdditionalFiles` and get a constant for every key:

```xml
<ItemGroup>
  <AdditionalFiles Include="Resources\*.resx" />
</ItemGroup>
```

```csharp
Strings.Get(Str.Menu.Title)            // "Menu.Title"
Strings.Format(Str.Device.Renamed, name)   // "Device.Renamed"
```

A key missing in `Strings.ru.resx` gives warning `BOTF002`. Details: [Generators](13-generators.md#typed-resource-keys).

## Translated command menu

```csharp
bot.RegisterCommands().UseLocalization(o =>
{
    o.SupportedCultures = ["en", "ru"];
    o.TranslateCommand = (description, culture) => Resources.ResourceManager.GetString(description, culture);
});

[Command("profile", Description = "Command.Profile")]   // a key now
```

The menu is registered once per language.

## Usernames

```csharp
TelegramUsername.NormalizeUsername("  @@Alice ")   // "Alice"
TelegramUsername.GetGreetingName("alice")          // "@alice"
```

Both return `null` for empty input. They don't check that the user exists.
