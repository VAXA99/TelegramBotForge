# Локализация

[Документация](../README.md) · [English](../en/09-localization.md) · **Русский**

- [Включить](#включить) · [Откуда берётся язык](#откуда-берётся-язык) · [Подключить свои переводы](#подключить-свои-переводы)
- [Strings](#strings) · [Множественное число](#множественное-число) · [Даты и «5 минут назад»](#даты-и-5-минут-назад) · [Размер файла](#размер-файла)
- [Типизированные ключи: Str](#типизированные-ключи-str) · [Перевод меню команд](#перевод-меню-команд) · [Имена пользователей](#имена-пользователей)

## Включить

```csharp
bot.UseLocalization(o =>
{
    o.DefaultCulture = "en";
    o.SupportedCultures = ["en", "ru", "ka"];
});
```

Каждое обновление выполняется с `CultureInfo.CurrentUICulture` языка пользователя, поэтому `.resx`, `IStringLocalizer`
и форматирование работают как в ASP.NET Core. Неподдерживаемый язык заменяется родительским (`pt-br` → `pt`), затем
языком по умолчанию.

## Откуда берётся язык

1. По умолчанию — язык приложения Telegram у пользователя.
2. Выбор пользователя из вашей базы — через [UseUsers](08-pipeline.md#текущий-пользователь):

```csharp
bot.UseUsers<AppUser, UserResolver>(o => o.Language = user => user.Language);
```

3. Или резолвер без пользователей:

```csharp
public sealed class LanguageResolver(IUsers users) : IBotCultureResolver
{
    public async ValueTask<string?> GetLanguageAsync(BotContext context, CancellationToken ct) =>
        context.UserId is { } id ? (await users.FindAsync(id, ct))?.Language : null;
}

bot.UseCultureResolver<LanguageResolver>();
```

4. Прямо сейчас, в действии: `Context.SetCulture("ru")`.

`null` от резолвера означает «язык Telegram». Действие может принять параметр `CultureInfo`.

## Подключить свои переводы

`Translate` подключает любое хранилище: resx, базу, словарь.

```csharp
bot.UseLocalization(o =>
{
    o.SupportedCultures = ["en", "ru"];
    o.Translate = (key, culture) => Resources.ResourceManager.GetString(key, culture);
});
```

Им пользуются `Strings`, [тексты ошибок](08-pipeline.md#тексты-ошибок), [коды проверки](07-validation.md#перевод-кодов-ошибок),
вопросы `[Confirm]` и меню команд.

## Strings

`Strings` есть в каждом контроллере и View, даже без `UseLocalization` (тогда ключи возвращаются как есть):

```csharp
Strings.Get("Menu.Title")                       // "Главное меню"
Strings.Format("Device.Renamed", device.Name)   // "Устройство {0} переименовано" → "Устройство Телефон переименовано"
```

В сервисе внедрите `BotStrings`. Если перевода нет, возвращается сам ключ.

## Множественное число

```csharp
Strings.Plural("Devices", 3)                    // "3 устройства" / "3 devices"
Strings.Plural("Days", days, planName)          // {0} = число, {1} = planName
```

| Ключ | en | ru |
|---|---|---|
| `Devices.one` | {0} device | {0} устройство |
| `Devices.few` | | {0} устройства |
| `Devices.many` | | {0} устройств |
| `Devices.other` | {0} devices | {0} устройства |

Правила для en, ru и ka встроены; для остальных языков берётся `other`. Свои правила — `o.PluralRule`.

## Даты и «5 минут назад»

```csharp
Strings.Date(paidUntil)        // "01.05.2026" (ru), "5/1/2026" (en)
Strings.DateTime(createdAt)    // со временем
Strings.Relative(paidUntil)    // "сегодня", "вчера", "завтра", "3 дня назад", "через 2 дня"
Strings.Ago(lastSeen)          // "только что", "5 минут назад", "2 часа назад", дальше как Relative
```

```csharp
bot.UseLocalization(o =>
{
    o.DateFormat = "d MMMM";                                              // по умолчанию "d"
    o.DateTimeFormat = "d MMMM HH:mm";                                    // по умолчанию "g"
    o.TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Moscow");   // по умолчанию UTC
});
```

Тексты библиотеки по умолчанию английские; переведите их этими ключами:

```
TelegramBotForge.Relative.Today / Yesterday / Tomorrow / JustNow
TelegramBotForge.Relative.DaysAgo.one/.few/.many/.other      = {0} дней назад
TelegramBotForge.Relative.InDays.*, MinutesAgo.*, HoursAgo.*
TelegramBotForge.FileSize.B / KB / MB / GB / TB
```

## Размер файла

```csharp
Strings.FileSize(1_288_490_189)   // "1.2 GB" (en), "1,2 ГБ" (ru с переведёнными единицами)
```

## Типизированные ключи: Str

С `TelegramBotForge.Generators` добавьте resx-файлы как `AdditionalFiles` и получите константу на каждый ключ:

```xml
<ItemGroup>
  <AdditionalFiles Include="Resources\*.resx" />
</ItemGroup>
```

```csharp
Strings.Get(Str.Menu.Title)                  // "Menu.Title"
Strings.Format(Str.Device.Renamed, name)     // "Device.Renamed"
```

Ключ, которого нет в `Strings.ru.resx`, даёт предупреждение `BOTF002`. Подробнее — в [Генераторах](13-generators.md#типизированные-ключи-ресурсов).

## Перевод меню команд

```csharp
bot.RegisterCommands().UseLocalization(o =>
{
    o.SupportedCultures = ["en", "ru"];
    o.TranslateCommand = (description, culture) => Resources.ResourceManager.GetString(description, culture);
});

[Command("profile", Description = "Command.Profile")]   // теперь это ключ
```

Меню регистрируется для каждого языка.

## Имена пользователей

```csharp
TelegramUsername.NormalizeUsername("  @@Alice ")   // "Alice"
TelegramUsername.GetGreetingName("alice")          // "@alice"
```

Оба возвращают `null` для пустого ввода. Существование пользователя не проверяется.
