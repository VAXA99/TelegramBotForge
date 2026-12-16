# Testing

<!-- csharp-page: BotTestHost bot; TestChat user; TestChat group; -->

[Docs](../README.md) · **English** · [Русский](../ru/12-testing.md)

`TelegramBotForge.Testing` runs your real controllers, Views, middleware, filters, state and payments against a fake
Telegram. It works with any test framework.

```bash
dotnet add package TelegramBotForge.Testing
```

- [First test](#first-test) · [The bot exactly as in Program.cs](#the-bot-exactly-as-in-programcs) · [Users and chats](#users-and-chats)
- [Sending](#sending) · [Pressing buttons](#pressing-buttons) · [Reading the answer](#reading-the-answer)
- [Payments](#payments) · [State](#state) · [Telegram errors](#telegram-errors) · [Time](#time)

## First test

```csharp
[Fact]
public async Task Start_shows_the_menu()
{
    await using var bot = BotTestHost.Create<StartController>(
        services => services.AddSingleton<IProfiles, FakeProfiles>());
    var user = bot.PrivateChat();

    var result = await user.SendText("/start");

    Assert.Equal("Main menu", result.LastScreen!.Text);
    Assert.Equal(["Profile", "Help"], user.Labels);
}
```

`Create<T>` loads all controllers and Views from T's assembly. The second argument configures the bot:
`bot => bot.AnswerModeCallbacks(CallbackAnswerMode.Manual)`.

## The bot exactly as in Program.cs

Move the registration into one method and call it from both places:

```csharp
// Program.cs
builder.Services.AddShopBot(builder.Configuration);

// test: the same registration, only external services are fakes
await using var bot = BotTestHost.CreateFrom(
    (services, configuration) => services.AddShopBot(configuration),
    services => services.Replace<IPayments>(new FakePayments()),
    new Dictionary<string, string?> { ["Shop:Currency"] = "XTR" });
```

`Replace<T>(instance)` removes every registration of `T` and adds the fake. The token is set for you.

## Users and chats

```csharp
var alice = bot.PrivateChat(userId: 1, languageCode: "ru", username: "alice");
var group = bot.GroupChat(userId: 2);
```

## Sending

```csharp
await user.SendText("/start");
await user.SendText("Phone");
await user.SendPhoto(caption: "receipt");
await user.SendAlbum(photos: 3);
await user.SendLocation(41.7, 44.8);
await user.SendContact(ownContact: true);
await user.EditText("new text");
await user.SendInlineQuery("phone");
await user.BlockBot();
await group.AddBot();
```

Each call returns when the bot has finished processing the update.

## Pressing buttons

```csharp
await user.Press("Profile");                       // by label, on the newest message that has it
await user.Press(ShopRoutes.Product(42));          // by generated route: renaming the route breaks the build
await user.SendCallback(ShopRoutes.Product(99));   // a route no message shows (an old button)
await user.SendCallback("raw:data");
```

`user.Buttons`, `user.Labels`, `user.Callbacks` show the keyboard of the newest message.

## Reading the answer

```csharp
var result = await user.SendText("/profile");

result.Text                    // the text of the last sent message
result.Texts                   // all sent texts
result.LastScreen              // the last sent or edited screen: Text, Labels, Callbacks, Edited
result.Alert                   // the button answer: Text, ShowAlert
result.Invoice                 // a sent invoice
result.Of<DeleteMessageRequest>()   // any request type
result.IsEmpty                 // the bot sent nothing

user.Messages                  // the chat as the user sees it, after edits and deletes
user.LastMessage
```

## Payments

```csharp
await using var bot = BotTestHost.Create<ShopController>(
    configureBot: b => b.AddStars(s => s.Product("premium", "Premium", "30 days", price: 100)));
var user = bot.PrivateChat();

await user.Press("Buy");
var payment = await user.PayInvoice();       // the check before payment, then the payment

Assert.True(payment.Accepted);
Assert.Contains("Premium is active", payment.Payment!.Text);
```

## State

```csharp
var state = await user.GetState();
Assert.Equal("Alice", state!.Get<string>("name"));
```

## Telegram errors

```csharp
bot.Telegram.Handle<SendMessageRequest>(_ =>
    throw new ApiRequestException("Forbidden: bot was blocked by the user", 403));
```

`bot.Telegram.Requests` lists every request the bot made; `ClearRequests()` resets it.

## Time

Register a `TimeProvider` to control expiry of `[Confirm]`, `Strings.Ago` and similar:

```csharp
var time = new ManualTime(DateTimeOffset.Parse("2026-05-01T12:00:00Z"));
await using var bot = BotTestHost.Create<StartController>(s => s.AddSingleton<TimeProvider>(time));
time.Advance(TimeSpan.FromMinutes(11));
```

`ManualTime` is your own small `TimeProvider` subclass that returns a settable time.
