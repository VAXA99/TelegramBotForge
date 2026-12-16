# Тестирование

<!-- csharp-page: BotTestHost bot; TestChat user; TestChat group; -->

[Документация](../README.md) · [English](../en/12-testing.md) · **Русский**

`TelegramBotForge.Testing` запускает ваши настоящие контроллеры, View, middleware, фильтры, состояние и оплату с
поддельным Telegram. Подходит любой тестовый фреймворк.

```bash
dotnet add package TelegramBotForge.Testing
```

- [Первый тест](#первый-тест) · [Бот точно как в Program.cs](#бот-точно-как-в-programcs) · [Пользователи и чаты](#пользователи-и-чаты)
- [Отправка](#отправка) · [Нажатие кнопок](#нажатие-кнопок) · [Чтение ответа](#чтение-ответа)
- [Оплата](#оплата) · [Состояние](#состояние) · [Ошибки Telegram](#ошибки-telegram) · [Время](#время)

## Первый тест

```csharp
[Fact]
public async Task Start_shows_the_menu()
{
    await using var bot = BotTestHost.Create<StartController>(
        services => services.AddSingleton<IProfiles, FakeProfiles>());
    var user = bot.PrivateChat();

    var result = await user.SendText("/start");

    Assert.Equal("Главное меню", result.LastScreen!.Text);
    Assert.Equal(["Профиль", "Помощь"], user.Labels);
}
```

`Create<T>` загружает все контроллеры и View из сборки T. Второй аргумент настраивает бота:
`bot => bot.AnswerModeCallbacks(CallbackAnswerMode.Manual)`.

## Бот точно как в Program.cs

Вынесите регистрацию в один метод и вызывайте его из обоих мест:

```csharp
// Program.cs
builder.Services.AddShopBot(builder.Configuration);

// тест: та же регистрация, подменены только внешние сервисы
await using var bot = BotTestHost.CreateFrom(
    (services, configuration) => services.AddShopBot(configuration),
    services => services.Replace<IPayments>(new FakePayments()),
    new Dictionary<string, string?> { ["Shop:Currency"] = "XTR" });
```

`Replace<T>(instance)` убирает все регистрации `T` и добавляет подделку. Токен задаётся сам.

## Пользователи и чаты

```csharp
var alice = bot.PrivateChat(userId: 1, languageCode: "ru", username: "alice");
var group = bot.GroupChat(userId: 2);
```

## Отправка

```csharp
await user.SendText("/start");
await user.SendText("Телефон");
await user.SendPhoto(caption: "чек");
await user.SendAlbum(photos: 3);
await user.SendLocation(41.7, 44.8);
await user.SendContact(ownContact: true);
await user.EditText("новый текст");
await user.SendInlineQuery("телефон");
await user.BlockBot();
await group.AddBot();
```

Каждый вызов возвращается, когда бот закончил обработку обновления.

## Нажатие кнопок

```csharp
await user.Press("Профиль");                       // по надписи, на самом новом сообщении, где она есть
await user.Press(ShopRoutes.Product(42));          // по сгенерированному маршруту: переименование сломает сборку
await user.SendCallback(ShopRoutes.Product(99));   // маршрут, которого нет на экране (старая кнопка)
await user.SendCallback("raw:data");
```

`user.Buttons`, `user.Labels`, `user.Callbacks` показывают клавиатуру самого нового сообщения.

## Чтение ответа

```csharp
var result = await user.SendText("/profile");

result.Text                    // текст последнего отправленного сообщения
result.Texts                   // все отправленные тексты
result.LastScreen              // последний отправленный или изменённый экран: Text, Labels, Callbacks, Edited
result.Alert                   // ответ на кнопку: Text, ShowAlert
result.Invoice                 // отправленный счёт
result.Of<DeleteMessageRequest>()   // запросы любого типа
result.IsEmpty                 // бот ничего не отправил

user.Messages                  // чат глазами пользователя, после правок и удалений
user.LastMessage
```

## Оплата

```csharp
await using var bot = BotTestHost.Create<ShopController>(
    configureBot: b => b.AddStars(s => s.Product("premium", "Премиум", "30 дней", price: 100)));
var user = bot.PrivateChat();

await user.Press("Купить");
var payment = await user.PayInvoice();       // проверка перед оплатой, затем оплата

Assert.True(payment.Accepted);
Assert.Contains("Премиум включён", payment.Payment!.Text);
```

## Состояние

```csharp
var state = await user.GetState();
Assert.Equal("Alice", state!.Get<string>("name"));
```

## Ошибки Telegram

```csharp
bot.Telegram.Handle<SendMessageRequest>(_ =>
    throw new ApiRequestException("Forbidden: bot was blocked by the user", 403));
```

`bot.Telegram.Requests` — все запросы бота; `ClearRequests()` их сбрасывает.

## Время

Зарегистрируйте `TimeProvider`, чтобы управлять сроками `[Confirm]`, `Strings.Ago` и т. п.:

```csharp
var time = new ManualTime(DateTimeOffset.Parse("2026-05-01T12:00:00Z"));
await using var bot = BotTestHost.Create<StartController>(s => s.AddSingleton<TimeProvider>(time));
time.Advance(TimeSpan.FromMinutes(11));
```

`ManualTime` — ваш небольшой наследник `TimeProvider` с изменяемым временем.
