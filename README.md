# TelegramBotForge

**English** · [Русский](README.ru.md)

A .NET library for Telegram bots in the style of ASP.NET Core. **Controllers** handle commands and buttons, **Views**
describe screens, and the library takes care of routing, delivery, state, validation, payments and tests.

```csharp
public sealed class DevicesController(IDevices devices, DevicesView view) : BotController
{
    [Command("devices", Description = "My devices"), Callback("devices")]
    public async Task<IBotResult> List(CancellationToken ct)
    {
        ViewData.Set(await devices.ListAsync(Context.UserId!.Value, ct));
        return Edit(view.List());                       // new message for a command, edit for a button
    }

    [Callback("device:delete:{id:int}"), Confirm("Delete this device?")]
    public async Task<IBotResult> Delete(int id, OwnedDevice device, CancellationToken ct)
    {
        await devices.DeleteAsync(device.Id, ct);
        return await List(ct);
    }
}

public sealed class DevicesView : View
{
    public Message List() => Message()
        .Heading(Emojis.Phone, "Your devices")
        .Buttons(ViewData.Get<DeviceList>().Items, d => Buttons.Action(d.Name, DevicesRoutes.Delete(d.Id)));
}
```

> **Status: preview.** The API may change before 1.0; see [CHANGELOG](CHANGELOG.md).

## Install

```bash
dotnet add package TelegramBotForge
dotnet add package TelegramBotForge.Generators     # optional: typed callback links, build-time checks
dotnet add package TelegramBotForge.AspNetCore     # optional: webhooks, health check
dotnet add package TelegramBotForge.Testing        # optional: tests without Telegram
```

.NET 8 and .NET 10, built on [Telegram.Bot](https://github.com/TelegramBots/Telegram.Bot).

## Quick start

```csharp
// Program.cs
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddTelegramBot(builder.Configuration);
builder.Build().Run();

// HelloController.cs
public sealed class HelloController : BotController
{
    [Command("start")]
    public IBotResult Start() => Reply("Hello!");
}
```

```bash
dotnet user-secrets set "TelegramBotConfiguration:Token" "123456:ABC..."
DOTNET_ENVIRONMENT=Development dotnet run
```

More in [Getting started](docs/en/01-getting-started.md).

## Features

| Feature | Example | Guide |
|---|---|---|
| Commands, buttons, text, media | `[Command("help")]`, `[Callback("product:{id:int}")]`, `[Text]`, `[Media]` | [Routing](docs/en/02-routing.md) |
| Typed callback links | `Buttons.Action("Open", ShopRoutes.Product(42))` | [Generators](docs/en/13-generators.md) |
| Deep links | `[DeepLink("ref{inviter:long}")]` | [Routing](docs/en/02-routing.md#deep-links) |
| Screens | `Message().Heading("Menu").Row(Buttons.Callback("Help", "help"))` | [Views](docs/en/03-views.md) |
| Custom emoji | `.Icon(Emojis.Back)`, `.Heading(Emojis.Star, "Premium")` | [Views](docs/en/03-views.md#custom-emoji-botemoji) |
| Typed ViewData | `ViewData.Set(new PaidUntil(date))` → `ViewData.Get<PaidUntil>()` | [Views](docs/en/03-views.md#typed-viewdata) |
| Load screen data once | `[Needs<Account>]` + `IViewDataLoader<Account>` | [Views](docs/en/03-views.md#load-data-automatically-needs) |
| Pages | `.Page(items, page, 5, ..., n => $"catalog:{n}")` | [Views](docs/en/03-views.md#pages) |
| Send, edit, answer, delete | `Reply`, `Edit`, `Answer("Saved")`, `Delete()` | [Results](docs/en/04-results.md) |
| Ask and wait for the answer | `Ask(view.Prompt(), nameof(SetName), new { id })` + `[Answer("id")]` | [Conversations](docs/en/05-conversations.md#ask-a-question-and-wait-for-the-answer) |
| "Are you sure?" | `[Confirm("Delete this device?")]`, `Buttons.Callback(...).Confirm("...")` | [Conversations](docs/en/05-conversations.md#confirm-a-button) |
| Old buttons stop working | `.AsInteraction(Cards.Candidate)` + `[RequireInteraction]` | [Conversations](docs/en/05-conversations.md#protect-a-card-from-old-buttons) |
| Multi-step forms | `FlowController<TData, TResult>`, `[Step]`, `FlowButtons.Choice` | [Flows](docs/en/06-flows.md) |
| Input validation | `[FromInput] int age`, `[ValidateWith(typeof(AgeCheck))]` | [Validation](docs/en/07-validation.md) |
| Load an object by id | `Open(int id, OwnedDevice device)` + `IParameterBinder<OwnedDevice>` | [Validation](docs/en/07-validation.md#load-an-object-by-route-id) |
| Current user | `UseUsers<AppUser, UserResolver>()`, `Context.User<AppUser>()` | [Pipeline](docs/en/08-pipeline.md#the-current-user) |
| Error texts | `UseErrors(e => e.Map<ServiceException>(x => x.Code))` | [Pipeline](docs/en/08-pipeline.md#error-texts) |
| Time limits | `[Timeout(6)]`, `ct.WithBudget(TimeSpan.FromSeconds(2), ...)` | [Pipeline](docs/en/08-pipeline.md#time-limit-for-an-action) |
| Access checks | `[UseFilter<AdminOnly>]` | [Pipeline](docs/en/08-pipeline.md#filters) |
| Translations | `Strings.Plural("Devices", n)`, `Strings.Ago(lastSeen)`, `Strings.FileSize(bytes)` | [Localization](docs/en/09-localization.md) |
| Telegram Stars | `Invoice("premium")`, `[Paid("premium")]`, `Revision`, `[PriceChanged]` | [Payments](docs/en/10-payments-and-media.md) |
| Files | `[Media(MediaType.Document)]`, `IBotFiles.DownloadToFileAsync` | [Payments and media](docs/en/10-payments-and-media.md#incoming-files) |
| Background sending | `IBotMessageSender`, `IBotBroadcaster`, notifications | [Background](docs/en/11-background.md) |
| Tests | `await user.Press("Buy")`, `result.Alert`, `user.PayInvoice()` | [Testing](docs/en/12-testing.md) |
| Webhooks, metrics, health | `UseWebhook()`, `AddHealthChecks().AddTelegramBot()` | [Production](docs/en/14-production.md) |

## Documentation

All guides: [docs/README.md](docs/README.md). Contributing: [docs/en/contributing.md](docs/en/contributing.md).

## License

[MIT](https://github.com/VAXA99/TelegramBotForge/blob/main/LICENSE)
