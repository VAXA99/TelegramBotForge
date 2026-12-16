# Contributing

[Docs](../README.md) · **English** · [Русский](../ru/contributing.md)

## Projects

| Project | What it contains | Targets |
|---|---|---|
| `TelegramBotForge` | Routing, controllers, Views, results, state, Flows, payments, notifications, hosting | net8.0, net10.0 |
| `TelegramBotForge.AspNetCore` | Webhook endpoint, health check | net8.0, net10.0 |
| `TelegramBotForge.Testing` | Fake Telegram client, `BotTestHost` | net8.0, net10.0 |
| `TelegramBotForge.Generators` | Routes and `Str` generators, analyzers (Roslyn 4.8) | netstandard2.0 |
| `TelegramBotForge.Tests`, `TelegramBotForge.Generators.Tests` | Tests | net8.0, net10.0 |
| `TelegramBotForge.Docs.Tests` | Compiles every C# block of README and `docs/` | net10.0 |
| `examples/GamarjobaVPN` | A complete flow from a real bot, built with the solution | net10.0 |

The core has no dependency on ASP.NET, the test package or the generators. Storage stays in applications:
the library defines `IStateStorage`, `IProcessedPayments`, `INotificationQueue<T>`.

## Where things are

| Folder | Owns |
|---|---|
| `Hosting` | Receiving updates, queues, one operation per update |
| `Routing`, `Controllers` | Action discovery, matching, parameter binding, validation, filters |
| `Views` | `View`, `Message`, `ViewData`, buttons, emoji, system views |
| `Results` | Results, delivery, receipts, background sender, delayed deletion |
| `State`, `Flows`, `Interactions`, `Input` | Conversation state and the tools built on it |
| `Users`, `Middleware` | `UseUsers`, `UseErrors`, the pipeline |
| `Payments`, `Media`, `DeepLinks`, `Localization`, `Telemetry`, `Notifications`, `Broadcasting` | As named |

## Build and test

```bash
dotnet build TelegramBotForge.sln -warnaserror
dotnet test TelegramBotForge.sln
```

Tests use a fake Telegram: no token needed. All controllers of `TelegramBotForge.Tests` are loaded by every test host,
so a helper controller that needs special registration must be generic (it is then skipped by discovery), and a
loader or binder must have exactly one non-generic implementation in the assembly.

## Public API

Every package lists its API in `PublicAPI.Shipped.txt`. A new public member fails the build (RS0016) until it is added
to `PublicAPI.Unshipped.txt`; the IDE offers the fix, or run `dotnet format analyzers --diagnostics RS0016`.
New analyzer rules go to `AnalyzerReleases.Unshipped.md`. At release move the lines to the Shipped files.

Public members carry `///` XML documentation.

## Changelog

Every change gets a line in [CHANGELOG.md](../../CHANGELOG.md) with a short "before → after" example.

## Documentation

`docs/en` and `docs/ru` have the same files and sections. Each feature: a heading, one or two sentences, an example.
Update both languages in the same change.

Every ` ```csharp ` block is compiled by `TelegramBotForge.Docs.Tests`, so an example that drifts from the API breaks the
build. A block can be a fragment:

- methods without a class go into a controller, and methods with `Message()` go into a View;
- lines like `result.Text   // text` are checked as single expressions;
- `=> ...` and `{ ... }` stand for the reader's code;
- `view`, `bot`, `services`, `ct` and `chatId` are already declared; other lower-case names are treated as `dynamic`.

The reader's own types (`IDevices`, `Device`, `AppUser`…) live in `TelegramBotForge.Docs.Tests/Samples.cs`. A new name
must be added to `SnippetBase.ReaderTypes` on purpose, so a renamed library type is not missed.

Code that a block needs but the reader shouldn't see goes into an HTML comment right above the block. A
`<!-- csharp-page: ... -->` comment applies to every block of the page:

```markdown
<!-- csharp: IReadOnlyList<Device> devices; public record PlanRow(string Code); -->
```

Mark a block that uses another library's API, or leaves out members on purpose (`class X : IBinder { ... }`), as
` ```csharp no-compile `.
