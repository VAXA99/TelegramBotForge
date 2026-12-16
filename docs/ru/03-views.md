# Экраны (Views)

[Документация](../README.md) · [English](../en/03-views.md) · **Русский**

View — класс, публичные методы которого возвращают `Message`: описание одного экрана. View только рисует: не
вызывает сервисы и ничего не отправляет. Контроллер кладёт данные в `ViewData` и возвращает `Reply(...)` или `Edit(...)`.

- [Экран](#экран) · [Текст и форматирование](#текст-и-форматирование) · [Кнопки](#кнопки) · [Стиль и иконка кнопки](#стиль-и-иконка-кнопки)
- [Кастомные эмодзи: BotEmoji](#кастомные-эмодзи-botemoji) · [Список кнопок](#список-кнопок) · [Страницы](#страницы)
- [Таблицы, раскрывающиеся блоки, ссылки](#таблицы-раскрывающиеся-блоки-ссылки) · [Переиспользуемые части](#переиспользуемые-части) · [Медиа](#медиа)
- [Reply-клавиатура](#reply-клавиатура) · [Rich-сообщения](#rich-сообщения) · [Свой HTML](#свой-html)
- [ViewData](#viewdata) · [Типизированная ViewData](#типизированная-viewdata) · [Автозагрузка данных: Needs](#автозагрузка-данных-needs)
- [Переводы во View](#переводы-во-view) · [Ошибки проверки на экране](#ошибки-проверки-на-экране)
- [Тексты по умолчанию](#тексты-по-умолчанию) · [Правила для методов-экранов](#правила-для-методов-экранов)

## Экран

```csharp
public sealed class MenuView : View
{
    public Message Start() => Message()
        .Heading("Главное меню")
        .Paragraph("Выберите действие")
        .Row(Buttons.Callback("Профиль", "profile"), Buttons.Callback("Помощь", "help"));
}

public sealed class MenuController(MenuView view) : BotController
{
    [Command("start"), Callback("menu")]
    public IBotResult Start() => Edit(view.Start());
}
```

Несколько экранов одной области живут в одном View. View — scoped: один экземпляр на обновление.

## Текст и форматирование

Строки всегда экранируются: `<b>` от пользователя останется `<b>`. Форматирование — явное:

<!-- csharp: string[] tags; -->
```csharp
Message()
    .Heading("Заказ №42")
    .Paragraph(Text.Concat(Text.Bold("Статус: "), "оплачен"))
    .Paragraph(Text.Italic("Спасибо!"))
    .Space()
    .Paragraph(Text.Code("PROMO-2026"))
    .Paragraph(Text.Link("Условия", "https://example.com/terms"))
    .Paragraph(Text.Join(", ", tags.Select(Text.Plain)));
```

`Text`: `Bold`, `Italic`, `Underline`, `Strike`, `Code`, `Preformatted`, `Link`, `Emoji`, `Concat`, `Join`, `Plain`.

## Кнопки

<!-- csharp: [UpdateMapping("device:")] class DeviceController : BotController { [Callback("open:{id:int}")] public void Open(int id) { } } string accessKey; -->
```csharp
.Row(Buttons.Callback("Удалить", "device:delete:7"))                // callback
.Row(Buttons.Action("Открыть", DeviceRoutes.Open(7)))               // типизированная ссылка (генератор)
.Row(Buttons.Url("Сайт", "https://example.com"))
.Row(Buttons.Copy("Скопировать ключ", accessKey))                   // копирует текст в буфер
```

В ряду до 8 кнопок, в сообщении до 100.

## Стиль и иконка кнопки

```csharp
Buttons.Callback("Оплатить", "pay").Style(ButtonStyle.Primary)      // Default, Primary, Success, Danger
Buttons.Callback("Назад", "menu").Icon(Emojis.Back)                 // кастомный эмодзи перед надписью
Buttons.Callback("Премиум", "premium").Icon(Emojis.Star, EmojiPosition.After)   // только в rich-сообщениях
Buttons.Callback("x", "rate").Label(Text.Concat("Оценить ", Text.Emoji(Emojis.Star)))
```

## Кастомные эмодзи: BotEmoji

Каждый кастомный эмодзи объявляется один раз, вместе с запасным символом для клиентов, которые его не покажут:

```csharp
public static class Emojis
{
    public static readonly BotEmoji Back = new("5352759161945867747", "⬅️");
    public static readonly BotEmoji Star = new("5368324170671202286", "⭐");

    [DuplicateEmoji]                                 // тот же id — намеренно
    public static readonly BotEmoji Rating = new("5368324170671202286", "⭐");
}
```

```csharp
Message()
    .Heading(Emojis.Star, "Премиум")
    .Paragraph(Emojis.Star, "30 дней")
    .Paragraph(Text.Concat("Цена: 100 ", Emojis.Star))     // BotEmoji превращается в Text
    .Row(Buttons.Callback("Назад", "menu").Icon(Emojis.Back));
```

При старте предупреждение перечисляет id, объявленные дважды без `[DuplicateEmoji]`. Отключить:
`bot.AllowDuplicateEmoji()`.

## Список кнопок

<!-- csharp: IReadOnlyList<Device> devices; IReadOnlyList<(string Code, string Name)> plans; -->
```csharp
Message()
    .Heading("Ваши устройства")
    .Buttons(devices, d => Buttons.Callback(d.Name, $"device:{d.Id}"))           // по одной в ряд
    .Buttons(plans, p => Buttons.Callback(p.Name, $"plan:{p.Code}"), perRow: 2);
```

## Страницы

```csharp
public Message Products()
{
    var products = ViewData.Get<IReadOnlyList<Product>>();
    var page = ViewData.Get<CatalogPage>().Number;
    return Message().Heading("Каталог")
        .Page(products, page, pageSize: 5,
            (body, visible, info) => body.Buttons(visible, p => Buttons.Callback(p.Name, $"product:{p.Id}")),
            number => $"catalog:{number}");
}
```

`Page` режет список и добавляет ряд навигации. Только ряд, без нарезки: `.Pagination(page, totalPages, route)`.
Вид меняется для вызова, для View (`ConfigurePagination`) или для всего бота:

```csharp
bot.ConfigureViews(d => d.Pagination(p => p.Style(PaginationStyle.Numbered).Previous("‹").Next("›")));
```

## Таблицы, раскрывающиеся блоки, ссылки

```csharp
Message()
    .Table(t => t.Field("Тариф", "Премиум").Field("До", "1 мая"))
    .Table(t => t.Row("Устройство", "Трафик").Row("Телефон", "1,2 ГБ"))
    .Details("Как это работает", body => body.Paragraph("..."))
    .Link("Открыть сайт", "https://example.com");
```

## Переиспользуемые части

Компонент — функция, которая дописывает сообщение:

```csharp
public static class PriceTag
{
    public static Message Append(Message body, Plan plan) => body
        .Paragraph(Text.Concat(Text.Bold(plan.Name), $" — {plan.Price} ⭐"));
}

Message().Heading("Тарифы").Component(body => PriceTag.Append(body, plan));
```

## Медиа

<!-- csharp: Product product; string[] photos; -->
```csharp
Message()
    .Photo(MediaFile.FromFileId(MediaType.Photo, product.PhotoId))
    .Heading(product.Name);

Message().Slideshow(photos.Select(id => MediaFile.FromFileId(MediaType.Photo, id)));
Message().Video(MediaFile.FromUrl(MediaType.Video, "https://example.com/intro.mp4"));
```

`MediaFile.FromFileId`, `FromUrl`, `FromPath`, `From(BotMedia)`. Документ, голосовое или стикер отправляйте из
контроллера через `ReplyMedia(...)` ([Результаты](04-results.md#файлы)).

## Reply-клавиатура

```csharp
Message().Paragraph("Поделитесь телефоном").RequestContact("📱 Поделиться");
Message().Paragraph("Где вы?").RequestLocation("📍 Отправить геопозицию");
Message().Paragraph("Выберите друзей").RequestUsers("Выбрать", new KeyboardButtonRequestUsers(1) { MaxQuantity = 5 });
Message().Paragraph("Меню").ReplyButtons(["🛒 Каталог", "👤 Профиль"], perRow: 2);
Message().Paragraph("Готово").RemoveKeyboard();
```

Reply-клавиатуру нельзя смешивать с inline-кнопками, а `Edit` принимает только inline-кнопки.

## Rich-сообщения

Rich-режим встраивает фото, таблицы и раскрывающиеся блоки в одно сообщение и разрешает неактивные кнопки:

```csharp
[View(Rich = true)]
public sealed class ProfileView : View
{
    public Message Card() => Message()
        .Slideshow(ViewData.Get<ProfilePhotos>().Items)
        .Heading(ViewData.Get<Profile>().Name)
        .Row(Buttons.Callback("Нет в наличии", "noop").Disabled());

    [Standard]                                   // один экран в обычном режиме
    public Message Short() => Message().Paragraph("...");
}
```

В обычном режиме (по умолчанию) медиа отправляются отдельными сообщениями над текстом.

## Свой HTML

```csharp
Message().RawHtml("<b>проверенная</b> разметка");
```

Только для разметки, которую вы написали сами. Текст пользователя сюда не передавайте.

## ViewData

`ViewData` переносит значения из контроллера во View в пределах одного обновления:

```csharp
// контроллер
ViewData.Set("plans", plans);
return Edit(view.Plans());
```

```csharp
// View
var plans = ViewData.Get<IReadOnlyList<Plan>>("plans");
```

`TryGet` возвращает `false` вместо исключения. Следующее обновление начинается с пустой ViewData.

## Типизированная ViewData

Ключ — это тип, поэтому опечатка или несовпадение типов становятся ошибкой компиляции:

```csharp
public sealed record PaidUntil(DateTimeOffset? Value);

// контроллер
ViewData.Set(new PaidUntil(subscription.PaidUntil));

// View
var until = ViewData.Get<PaidUntil>().Value;
if (ViewData.TryGet<Discount>(out var discount)) { ... }
if (ViewData.Has<Trial>()) { ... }
```

Ошибка об отсутствующем значении называет тип и экран: `ViewData of type PaidUntil was not prepared for SubscriptionView.Paid`.
Тип сравнивается точно: пишите `Set<IReadOnlyList<Plan>>(plans)`, если View читает интерфейс.

## Автозагрузка данных: Needs

Если один и тот же объект нужен многим экранам, загрузите его один раз за обновление загрузчиком:

```csharp
public sealed class AccountLoader(IAccounts accounts) : IViewDataLoader<Account>
{
    public Task<Account> LoadAsync(BotContext context, CancellationToken ct) =>
        accounts.GetAsync(context.UserId!.Value, ct);
}

[Needs<Account>]                                  // на контроллере или на одном действии
public sealed class ProfileController(ProfileView view) : BotController
{
    [Command("profile")]
    public IBotResult Open() => Reply(view.Card());   // во View работает ViewData.Get<Account>()
}
```

- Загрузчик находится в сборке контроллера (ровно одна реализация) или регистрируется через
  `bot.AddViewDataLoader<AccountLoader>()`.
- Несколько `[Needs]` грузятся параллельно, до действия. Значение, которое действие положило само, важнее.
- Отсутствующий загрузчик — ошибка при старте.

## Переводы во View

`Strings` есть в каждом View и контроллере:

```csharp
Message()
    .Heading(Strings.Get("Profile.Title"))
    .Paragraph(Strings.Format("Profile.Devices", devices.Count))
    .Paragraph(Strings.Plural("Days", daysLeft))
    .Paragraph($"{Strings.Get("Profile.Since")}: {Strings.Date(account.CreatedAt)}")
    .Paragraph($"{Strings.Get("Device.Seen")}: {Strings.Ago(device.LastSeen)}")
    .Paragraph(Strings.FileSize(device.TrafficBytes));          // "1,2 ГБ"
```

Подробнее — в [Локализации](09-localization.md#strings).

## Ошибки проверки на экране

```csharp
public Message AskAge() => Message()
    .Heading("Сколько вам лет?")
    .ValidationErrors(Context.Validation);            // добавит ошибки этого обновления, если они есть
```

См. [Проверка ввода](07-validation.md#ошибки-на-своём-экране).

## Тексты по умолчанию

```csharp
bot.ConfigureViews(d =>
{
    d.CancelText = "✖ Отмена";                       // кнопка отмены у Ask
    d.Pagination(p => p.Previous("‹").Next("›"));
});
```

## Правила для методов-экранов

- Экран — **публичный** метод, который возвращает `Message`, `Task<Message>` или `ValueTask<Message>`; имена в одном View уникальны.
- `Message()` вызывается в самом методе-экране. Приватный помощник получает сообщение и возвращает его:

```csharp
public Message Card() => AddFooter(Message().Heading("Карточка"));      // правильно
private static Message AddFooter(Message m) => m.Paragraph("Подвал");

private Message Header() => Message().Heading("x");                     // BOTF001: ошибка сборки
```

- View не вызывает сервисы: данные грузит контроллер или `[Needs<T>]`.
- `Context` во View — для чтения (пользователь, язык, ошибки проверки), не для отправки.
