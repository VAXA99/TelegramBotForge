# Маршруты

[Документация](../README.md) · [English](../en/02-routing.md) · **Русский**

**Действие** — публичный метод контроллера с атрибутом маршрута. Маршрутизатор выбирает одно действие на обновление
и заполняет его параметры.

- [Команды](#команды) · [Меню «/»](#меню-) · [Аргументы команды](#аргументы-команды)
- [Кнопки (callback)](#кнопки-callback) · [Префикс callback](#префикс-callback) · [Типизированные ссылки](#типизированные-ссылки)
- [Текст](#текст) · [Кнопки reply-клавиатуры](#кнопки-reply-клавиатуры) · [Шаблоны](#шаблоны)
- [Файлы и альбомы](#файлы-и-альбомы) · [Геопозиция, контакт, пользователи](#геопозиция-контакт-пользователи)
- [Deep links](#deep-links) · [Изменённые сообщения](#изменённые-сообщения) · [Inline-режим](#inline-режим)
- [Бота заблокировали, добавили в группу](#бота-заблокировали-добавили-в-группу)
- [Только в некоторых чатах](#только-в-некоторых-чатах) · [Только в личном чате](#только-в-личном-чате)
- [Параметры действия](#параметры-действия) · [Несколько маршрутов у одного действия](#несколько-маршрутов-у-одного-действия)
- [Свой маршрут](#свой-маршрут) · [Проверки при старте](#проверки-при-старте)

## Команды

```csharp
[Command("help")]
public IBotResult Help() => Reply("Покажу профиль: /profile");
```

Срабатывает на `/help` и `/help@YourBot`, но не на `/help@OtherBot`.

## Меню «/»

```csharp
[Command("profile", Description = "Мой профиль", Order = 1)]
public IBotResult Profile() => ...

[Command("help", Description = "Что я умею", Order = 2)]
public IBotResult Help() => ...
```

```csharp
bot.RegisterCommands();
```

При старте меню берётся из кода. Команды без `Description` скрыты. `Order` задаёт порядок. Команда с
`[ChatType(ChatType.Private)]` попадает только в меню личного чата. С [локализацией](09-localization.md#перевод-меню-команд)
описание может быть ключом ресурса.

## Аргументы команды

```csharp
[Command("start")]
public IBotResult Start(string? args) => Reply(args is null ? "Добро пожаловать!" : $"Код: {args}");

[Command("ban")]
public IBotResult Ban(string[] args) => ...   // "/ban 42 spam" → ["42", "spam"]
```

## Кнопки (callback)

```csharp
[Callback("product:{id:int}")]
public IBotResult Product(int id) => Edit(view.Product());
```

```csharp
Buttons.Callback("Телефон", "product:42")
```

Плейсхолдеры: `{name}`, `{name:int}`, `{name:long}`. Преобразование делает тип параметра (`int`, `long`, `Guid`,
`bool`, enum, `decimal`…). Данные кнопки — не больше 64 байт.

## Префикс callback

```csharp
[UpdateMapping("profile")]
public sealed class ProfileController : BotController
{
    [Command("profile"), Callback("")]          // callback "profile"
    public IBotResult Open() => ...

    [Callback(":privacy")]                      // callback "profile:privacy"
    public IBotResult Privacy() => ...
}
```

Префикс добавляется только к callback и дословно (`:` пишите сами). Команды не меняются.

## Типизированные ссылки

С `TelegramBotForge.Generators` у каждого контроллера появляется класс `...Routes`, и в View не нужно писать строки:

```csharp
[UpdateMapping("shop:")]
public sealed class ShopController : BotController
{
    [Callback("product:{id:int}")]
    public IBotResult Product(int id) => ...
}

// во View
Buttons.Action("Телефон", ShopRoutes.Product(42))     // "shop:product:42"
```

Неверный тип или переименованное действие ломают сборку. Подробнее — в [Генераторах](13-generators.md#типизированные-ссылки-для-кнопок).

## Текст

```csharp
[Text]
public IBotResult Echo(string text) => Reply($"Вы написали: {text}");
```

Любой текст, который не команда.

## Кнопки reply-клавиатуры

Кнопка reply-клавиатуры присылает свою надпись текстом. `[ButtonText]` ловит её, даже посреди формы:

```csharp
[ButtonText("🛒 Catalog", "🛒 Каталог")]
public IBotResult Catalog() => Reply(view.Catalog());
```

## Шаблоны

```csharp
[Regex(@"^(?<amount>\d+(\.\d+)?)\s*(?<currency>usd|eur)$", IgnoreCase = true)]
public IBotResult Convert(decimal amount, string currency) => ...   // "12.5 usd"
```

Именованные группы становятся параметрами.

## Файлы и альбомы

```csharp
[Media(MediaType.Photo)]
public IBotResult Photo(BotMedia photo) => Reply($"Фото {photo.Width}×{photo.Height}");

[Media]                                     // любое фото, видео, документ, голосовое…
public IBotResult File(BotMedia file) => ...

[Album]                                     // несколько фото одним альбомом — один вызов
public IBotResult Album(IReadOnlyList<BotMedia> items) => Reply($"Получено файлов: {items.Count}");
```

Элементы, пришедшие с интервалом меньше `AlbumWaitMilliseconds` (500), собираются в альбом. Без действия `[Album]`
каждый элемент идёт в `[Media]` отдельно. Скачивание — в разделе [Оплата и файлы](10-payments-and-media.md#скачать-файл).

## Геопозиция, контакт, пользователи

```csharp
[Location]
public IBotResult Where(Location location) => ...

[Contact(OwnOnly = true)]                   // только собственный номер с кнопки «поделиться телефоном»
public IBotResult Phone(Contact contact) => ...

[UsersShared]
public IBotResult Picked(UsersShared shared) => ...
```

Кнопки, которые их запрашивают: `RequestLocation`, `RequestContact`, `RequestUsers` в [экранах](03-views.md#reply-клавиатура).

## Deep links

`https://t.me/YourBot?start=ref42` приходит как `/start ref42`. Типизированный маршрут:

```csharp
[DeepLink("ref{inviter:long}")]
public IBotResult Invited(long inviter) => Reply($"Вас пригласил {inviter}");

[Command("start")]                          // всё остальное
public IBotResult Start() => Reply("Добро пожаловать!");
```

Ссылки строятся без имени бота в коде:

```csharp
public sealed class InviteController(IBotDeepLinks links) : BotController
{
    [Command("invite")]
    public async Task<IBotResult> Invite(CancellationToken ct) =>
        Reply(await links.CreateAsync($"ref{Context.UserId}", ct: ct));   // https://t.me/YourBot?start=ref42
}
```

Payload: 1–64 символа `A-Z a-z 0-9 _ -`. `Guid` помещается как `ShortId.Encode(id)` (22 символа); параметр типа
`Guid` принимает его напрямую.

## Изменённые сообщения

```csharp
[EditedText]
public IBotResult Edited(string text) => Reply($"Теперь там: {text}");
```

Без такого действия правки игнорируются: исправленный `/start` не запустится снова.

## Inline-режим

Включите его в @BotFather (`/setinline`), затем:

<!-- csharp: public interface IProductSearch { Task<(IReadOnlyList<Product> Items, string? NextOffset)> SearchAsync(string query, string offset); } IProductSearch products; -->
```csharp
[InlineQuery]
public async Task<IBotResult> Search(string query, InlineQuery inline)
{
    var page = await products.SearchAsync(query, inline.Offset);
    return AnswerInline(
        page.Items.Select(p => InlineResults.Article(p.Id.ToString(), p.Name, p.Name, description: p.Summary)),
        nextOffset: page.NextOffset);
}
```

## Бота заблокировали, добавили в группу

```csharp
[BotBlocked]
public Task Blocked() => users.SetActiveAsync(Context.UserId!.Value, false);

[BotUnblocked]
public Task Unblocked() => users.SetActiveAsync(Context.UserId!.Value, true);

[AddedToChat]
public IBotResult Added() => Reply("Привет! Напишите /help.");
```

`[RemovedFromChat]` — обратное к `[AddedToChat]`.

## Только в некоторых чатах

```csharp
[Command("where"), ChatType(ChatType.Private)]
public IBotResult InPrivate() => Reply("Это наш личный чат");

[Command("where"), ChatType(ChatType.Group, ChatType.Supergroup)]
public IBotResult InGroup() => Reply("Это группа");
```

`[ChatType]` — часть маршрута: в других чатах маршрутизатор пробует следующее действие.

## Только в личном чате

```csharp
[RequirePrivateChat(Message = "Откройте личный чат со мной.")]
[Callback("matches:open")]
public IBotResult Matches() => ...
```

В отличие от `[ChatType]`, отказывает сообщением (для кнопки — всплывающим окном) и другие действия не пробует. Можно
повесить на весь контроллер. Значения по умолчанию — `TelegramBotConfiguration:RequirePrivateChat`; переведённый отказ —
через `IPrivateChatRejectionHandler`.

## Параметры действия

Кроме значений маршрута действие может принимать само обновление и любой сервис:

```csharp
[Callback("order:{id:int}")]
public async Task<IBotResult> Order(
    int id,                       // из маршрута
    CallbackQuery callback,       // из обновления: BotContext, Message, User, Chat, CancellationToken…
    IOrders orders,               // сервис; [FromServices] не обязателен
    CancellationToken ct) => ...
```

Параметр можно также [загрузить по id из маршрута](07-validation.md#загрузить-объект-по-id-из-маршрута) (`OwnedDevice` из
`{id}`) или [получить от валидатора](07-validation.md#передать-найденный-объект-в-действие).

## Несколько маршрутов у одного действия

```csharp
[Command("catalog")]
[Callback("catalog:{page:int}")]
public IBotResult Catalog(int page = 1) => ...
```

Плейсхолдеру, который есть не во всех маршрутах, нужно значение по умолчанию.

## Свой маршрут

```csharp
public sealed class HashtagAttribute(string tag) : RouteAttribute
{
    public override int Priority => 25;
    public override string Key => "hashtag #" + tag;
    public override IReadOnlyList<string> ParameterNames => ["rest"];

    public override bool TryMatch(BotContext context, IDictionary<string, string> values)
    {
        if (context.Text?.Contains("#" + tag) != true) return false;
        values["rest"] = context.Text.Replace("#" + tag, "").Trim();
        return true;
    }
}

[Hashtag("news")]
public IBotResult News(string rest) => ...
```

Приоритеты: команды и кнопки 100, `[Regex]` 30, файлы 20–30, текст 10; `[State]` добавляет 50. Чтобы сузить
существующий маршрут, унаследуйтесь от `BotConstraintAttribute` (как `[ChatType]`).

## Проверки при старте

Повторяющиеся маршруты, неизвестные плейсхолдеры, параметры без источника, отсутствующие загрузчики и binders
останавливают бота при старте с полным списком проблем — до продакшена они не доходят.

С `TelegramBotForge.Generators` большая часть этого становится ошибками сборки: маршруты кнопок, ответы `Ask`, шаги и
экраны флоу, загрузчики и binder. См. [все диагностики](13-generators.md#все-диагностики).
