# Getting started

[Docs](../README.md) · **English** · [Русский](../ru/01-getting-started.md)

TelegramBotForge is a .NET 8/10 library for Telegram bots in the style of ASP.NET Core: **controllers** handle updates,
**Views** describe screens, and the library sends what your actions return.

- [Install](#install)
- [The smallest bot](#the-smallest-bot)
- [Controller + View](#controller--view)
- [How an update is processed](#how-an-update-is-processed)
- [Registration options](#registration-options)
- [Configuration file](#configuration-file)
- [Webhooks instead of polling](#webhooks-instead-of-polling)
- [Where to go next](#where-to-go-next)

## Install

| Package | What for |
|---|---|
| `TelegramBotForge` | The library itself |
| `TelegramBotForge.Generators` | Optional: typed callback links, `Str` keys, build-time checks |
| `TelegramBotForge.AspNetCore` | Optional: webhooks and a health check |
| `TelegramBotForge.Testing` | Optional: run the bot in tests without Telegram |

```bash
dotnet new worker -n MyBot
cd MyBot
dotnet add package TelegramBotForge
```

## The smallest bot

`Program.cs`:

```csharp
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddTelegramBot(builder.Configuration);
builder.Build().Run();
```

A controller anywhere in the project:

```csharp
public sealed class HelloController : BotController
{
    [Command("start")]
    public IBotResult Start() => Reply("Hello!");
}
```

The token from [@BotFather](https://t.me/BotFather), kept out of git:

```bash
dotnet user-secrets init
dotnet user-secrets set "TelegramBotConfiguration:Token" "123456:ABC..."
DOTNET_ENVIRONMENT=Development dotnet run
```

Send `/start` to the bot. Long polling is used, so no public URL is needed. In production pass the token as the
`TelegramBotConfiguration__Token` environment variable.

## Controller + View

Real screens are built by Views. The controller prepares data, the View draws it, the controller chooses how to deliver.

```csharp
public sealed record Profile(string Name, int Devices);

public sealed class ProfileController(IProfiles profiles, ProfileView view) : BotController
{
    [Command("profile"), Callback("profile")]
    public async Task<IBotResult> Open(CancellationToken ct)
    {
        ViewData.Set(await profiles.GetAsync(Context.UserId!.Value, ct));
        return Edit(view.Card());          // a command sends a new message, a button edits its card
    }
}

public sealed class ProfileView : View
{
    public Message Card()
    {
        var profile = ViewData.Get<Profile>();
        return Message()
            .Heading(profile.Name)
            .Paragraph($"Devices: {profile.Devices}")
            .Row(Buttons.Callback("Refresh", "profile"));
    }
}
```

`IProfiles` is your own service: register it in DI as usual. Controllers and Views are found automatically.

## How an update is processed

```
update → queue (one chat at a time) → middleware → router → filters → validation → action → result → Telegram
```

| Term | Meaning |
|---|---|
| Update | One event from Telegram: a message, a button press, a payment |
| Action | A public controller method with a route attribute (`[Command]`, `[Callback]`, `[Text]`…) |
| View | A class whose methods return a `Message` (a screen description) |
| Result | What to do: `Reply`, `Edit`, `Answer`, `Delete`, `Invoice`… The library executes it after the action |
| `Context` | `BotContext` of the current update: user, chat, text, state, culture, services |
| `ViewData` | Values for the screens of this update |
| `State` | `ChatState`: values that live until a later update |

Each update gets its own DI scope. Updates of one chat are processed in order.

## Registration options

```csharp
builder.Services.AddTelegramBot(builder.Configuration)
    .AnswerModeCallbacks(CallbackAnswerMode.Manual)   // actions may answer buttons with Answer("text")
    .QueueBy(QueueKeyStrategy.ChatAndUser)            // group members don't wait for each other
    .KeepStateFor(TimeSpan.FromHours(6))              // unfinished conversations expire
    .RegisterCommands()                               // the "/" menu comes from [Command(Description = ...)]
    .UseLocalization(o => o.SupportedCultures = ["en", "ru"])
    .UseMiddleware<AuditMiddleware>()
    .AddControllersFromAssembly(typeof(SomeController).Assembly);   // controllers in another project
```

| Method | What it does |
|---|---|
| `AnswerModeCallbacks` | `Immediate` (default) answers buttons at once; `Manual` lets actions show `Answer(text)` |
| `QueueBy` / `ParallelPerQueue` | How updates are queued and how many run at once per queue |
| `KeepStateFor` | Lifetime of `ChatState` |
| `UseStateStorage<T>` | Store state in your database instead of memory |
| `UseConversationLock<T>` | A distributed lock for several webhook instances |
| `ConfigureViews` | Default texts of Back/Next/Cancel and pagination |
| `UseMiddleware<T>` / `RemoveMiddleware<T>` / `ReplaceMiddleware<TOld, TNew>` | The middleware pipeline |
| `AddFilter<T>` | A filter for every action |
| `UseUsers` / `UseErrors` | [The current user and error texts](08-pipeline.md) |
| `AddStars` | [Telegram Stars payments](10-payments-and-media.md) |
| `Notifications` | [Durable notification jobs](11-background.md#durable-notifications) |

## Configuration file

Values that differ between environments live in the `TelegramBotConfiguration` section:

```json
{
  "TelegramBotConfiguration": {
    "Token": "from secrets or environment variables",
    "RateLimit": { "Enabled": true, "MaxUpdates": 30, "PerSeconds": 60 },
    "FloodControl": { "GlobalPerSecond": 30, "PrivateChatPerSecond": 1 },
    "Logging": { "MinimumLevel": "Information" }
  }
}
```

The full list is in [Production](14-production.md#configuration-reference).

## Webhooks instead of polling

```bash
dotnet add package TelegramBotForge.AspNetCore
```

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddTelegramBot(builder.Configuration).UseWebhook();

var app = builder.Build();
app.MapTelegramBotWebhook();
app.Run();
```

```json
{
  "TelegramBotConfiguration": {
    "Webhook": { "Url": "https://bot.example.com/telegram/webhook", "SecretToken": "a-long-random-string" }
  }
}
```

The webhook is registered when the app starts. Requests without the right secret get 401.

## Where to go next

| I want to… | Guide |
|---|---|
| Handle commands, buttons, text, media, deep links | [Routing](02-routing.md) |
| Build screens with buttons, emoji, tables, media, pages | [Views](03-views.md) |
| Send, edit, delete, answer buttons | [Results](04-results.md) |
| Ask a question, confirm an action, keep state | [Conversations](05-conversations.md) |
| Build a multi-step form | [Flows](06-flows.md) |
| Check user input | [Validation](07-validation.md) |
| Know the current user, map errors, set timeouts | [Pipeline](08-pipeline.md) |
| Translate the bot | [Localization](09-localization.md) |
| Sell for Stars, work with files | [Payments and media](10-payments-and-media.md) |
| Send from background jobs | [Background sending](11-background.md) |
| Test the bot | [Testing](12-testing.md) |
| Typed callback links and build-time checks | [Generators](13-generators.md) |
| Deploy and monitor | [Production](14-production.md) |
