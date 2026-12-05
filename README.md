# TelegramBotForge

**English** · [Русский](README.ru.md)

TelegramBotForge is a .NET library for building Telegram bots with dependency injection and the Generic Host.
You write **controllers** to handle commands and button presses, **Views** to describe screens, and application services
to perform business operations. The library routes incoming updates and executes the **results** returned by your actions.
Middleware, validation, conversation state, multi-step forms, payments and background delivery use the same infrastructure.

The programming model will feel familiar if you use ASP.NET Core, but an HTTP server is optional: a Worker application
can receive updates through long polling. Add the ASP.NET Core package when you need webhook endpoints.

```csharp
public sealed class StartController(MainMenuView menu) : BotController
{
    [Command("start")]
    public IBotResult Start() => Reply(menu.Start());

    [Callback("menu")]
    public IBotResult Menu() => Edit(menu.Start());
}
```

In this example, `/start` sends the screen built by `MainMenuView.Start()`. A button with callback data `menu` invokes
the second action and edits the existing message. Neither action needs to construct Telegram requests directly.
See [Views](#views) for screen construction and [controller results](#controller-results) for the delivery helpers.

> **Status: preview.** The API can still change before 1.0. Read the [migration notes](#migration) when updating.

## Choosing the right feature

Start with a controller and a View. Add the following mechanisms when the interaction needs them:

| What you want to build | Use | Why |
|---|---|---|
| A command, menu or callback button | `BotController`, route attributes and a `View` | An action prepares data, then returns `Reply`, `Edit` or another result. |
| A small form with a few explicit states | `ChatState`, `[State]`, `EnterState` and `ExitState` | You control each transition and store temporary answers between updates. |
| A multi-step form with navigation and editing | `FlowController` | Flow tracks visited/completed steps; you define transitions and screens. |
| Buttons that must stop working when a card is replaced | `Interaction` and `[RequireInteraction]` | A callback is checked against the current opening of the card. |
| A correlated location or user-selection request | `ITemporaryInput` | The request owns its prompt, expected response and cleanup. |
| An access check for selected actions | An action filter | The filter can inspect the selected action and stop execution before validation or business changes. |
| Typed input checks with useful feedback | `[ValidateWith]` and `[OnValidationFailure]` | Validation and error presentation remain separate from the action's business work. |
| An immediate message from a job or endpoint | `IBotMessageSender` | It creates a delivery scope and returns the actual Telegram message IDs. |
| An announcement to many recipients | `IBotBroadcaster` | It limits the sending rate and reports each recipient's outcome. |
| Stored jobs with retries and restart recovery | Notifications plus an application queue adapter | The worker coordinates leases, confirmed receipts and uncertain-delivery policies. |

Conversation state, Flow and TemporaryInput help manage a conversation. Keep application records, authorization rules,
transactions and idempotency in your own services and storage. The library provides interfaces for state, payment
deduplication and notification queues; it does not choose a database or make business changes transactional with Telegram.

## Packages

| Package | What it is for |
|---|---|
| `TelegramBotForge` | The library: long polling, routing, views, state, Stars payments. |
| `TelegramBotForge.Generators` | Optional incremental generator for compile-time-checked callback links. |
| `TelegramBotForge.AspNetCore` | Webhook mode and a health check for ASP.NET Core apps. |
| `TelegramBotForge.Testing` | Run your bot in tests without Telegram. |

```
dotnet new worker -n MyBot        # or any app with Microsoft.Extensions.Hosting
cd MyBot
dotnet add package TelegramBotForge
```

Targets .NET 8 and .NET 10 and uses [Telegram.Bot](https://github.com/TelegramBots/Telegram.Bot).

## Quick start

**1. Register the bot** in `Program.cs`:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TelegramBotForge;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddTelegramBot(builder.Configuration);
builder.Build().Run();
```

**2. Add the token** from [@BotFather](https://t.me/BotFather). Keep it out of source control:

```
dotnet user-secrets init
dotnet user-secrets set "TelegramBotConfiguration:Token" "123456:ABC..."
```

**3. Write a controller.** Controllers and views in your project are found automatically.

```csharp
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;

public sealed class HelloController : BotController
{
    [Command("start")]
    public IBotResult Start() => Reply("Hello from TelegramBotForge!");
}
```

**4. Run the bot** and send `/start` in a private chat with it. The default setup uses long polling, so this example
does not need a public URL or webhook server. The default host loads user secrets in the `Development` environment.
For example, in PowerShell:

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
dotnet run
```

In another environment, provide the token through your configuration provider, for example the
`TelegramBotConfiguration__Token` environment variable. Controllers and Views in the application's assembly are
discovered automatically; register your own application services in DI. For controllers in a separate assembly, use
`AddControllersFromAssembly(...)`.

The quick start is a complete minimal bot. Later examples are independent feature examples: types such as `IProducts`,
`IPremiumService` and `SubscriptionPlan` belong to the example application and need your own implementations and DI
registrations. They are not additional library packages. Each major topic links to a more detailed guide.

## Contents

| Topic | Start here |
|---|---|
| Getting started | [Choosing a feature](#choosing-the-right-feature), [installation](#packages), [quick start](#quick-start), [execution model](#how-it-works) |
| Processing updates | [Context and scope](#context-and-operation-scope), [routes](#routes), [middleware](#middleware), [filters](#filters), [validation](#validation) |
| Messages | [Views and ViewData](#views), [formatting and media](#message-content-and-media), [controller results](#controller-results), [result lifecycle](#results-and-delivery) |
| Conversations | [Flow](#step-based-flows), [Interaction](#interactive-card-protection), [state](#forms-and-conversation-state), [temporary input](#temporary-input), [input deletion](#deleting-processed-input) |
| Background work | [Scoped resources](#operation-owned-resources), [sends and broadcasts](#broadcasts), [durable notifications](#durable-notifications) |
| Application integration | [Stars](#telegram-stars), [localization](#localization), [system messages](#built-in-messages), [usernames](#telegram-usernames), [configuration](#configuration-vs-code), [webhooks](#webhooks) |
| Operations | [Delivery guarantees](#processing-and-delivery-guarantees), [monitoring](#monitoring), [multiple instances](#running-several-instances), [testing](#testing), [troubleshooting](#troubleshooting), [migration](#migration) |

## How it works

Use the [documentation map](docs/README.md) to find guides and migration notes.
Start with [ViewData and scoped Views](docs/view-data.md), then the [message guide](docs/views.md).
For library contributors, see the [project structure and review follow-ups](docs/architecture.md).

```
Update → queue (per chat) → middleware → router → action (in a controller) → services + views → result → Telegram
```

- **Controller**: a class deriving from `BotController`. It gets services through its constructor.
- **Action**: a public method of a controller with a route attribute. It returns an `IBotResult`.
- **View**: a class that builds a message (text, buttons, media). Views are registered in DI and injected into controllers.
- **Result**: what should happen (`Reply`, `Edit`, `Answer`, `Delete`, `Invoice`, …). The library executes it after the action returns; you can also use `ITelegramBotClient` directly when needed.

Each incoming update has one DI scope, `BotContext`, `ViewData` and operation lifetime. They remain available through
awaited delivery callbacks and finalization. The next update gets a fresh scope. Background sends and notification
attempts have separate scopes and do not run incoming-update middleware.

An **update** is one incoming Telegram event. An **action** is the method selected to handle it. A **Message** is an
immutable screen description, and an **IBotResult** describes an operation such as sending or editing that screen.
Calling `Reply(view.Menu())` builds a result; Telegram delivery happens later, when the runtime executes it.

For a typical stateful update, the runtime loads conversation state, selects the action, checks its input, and calls
your services. After the action returns successfully, modified state is saved before its result is delivered. Delivery
observers and finalizers then run; their state changes are saved again when needed. A state save and a Telegram send
are separate effects, so failures between these stages need explicit recovery; see [delivery guarantees](#processing-and-delivery-guarantees).

Use `ViewData` for values prepared for the current screen and `ChatState` for values that must be read on a later
update. A scoped service or ViewData value does not survive automatically into the next update. A background operation
also starts with a separate scope and must prepare its own screen data.

## Context and operation scope

`BotContext` describes the current operation. Controllers expose it as `Context`; middleware, scoped services and
action parameters can receive the same instance through DI. A scoped View also has the same protected `Context`.
Useful properties include:

| Property | Purpose |
|---|---|
| `Update`, `Message`, `EditedMessage`, `CallbackQuery` | The original Telegram update and the relevant message or callback, when present. |
| `From`, `UserId`, `Chat`, `ChatId` | Sender and chat information, when the update has them. |
| `Text`, `Command`, `CommandArgs`, `CallbackData` | Parsed text, command arguments and the callback route. |
| `Media`, `Album`, `Location`, `Contact`, `UsersShared` | Incoming structured data, if present. |
| `State`, `Items`, `Culture`, `Validation` | Conversation state, an update-local middleware bag, selected culture and the current validation snapshot. |
| `CancellationToken`, `Services`, `Bot`, `Deliveries` | Operation cancellation, its DI scope, Telegram client and confirmed message receipts. |

Many properties are nullable: an inline query has no chat, and background operations have no incoming sender or
message. State is loaded by middleware, not necessarily when an earlier middleware is constructed. `Items`, `ViewData`
and persisted `State` are distinct; none is automatically copied into another. Prefer controller results for delivery
and keep business-service calls and state changes out of Views. Do not capture the context or its scoped dependencies
for work that continues after the operation ends.

## Routes

| Attribute | Matches |
|---|---|
| `[Command("help")]` | `/help` and `/help@YourBot` (not `/help@OtherBot`); what follows is bound to `string args` |
| `[DeepLink("ref{id:long}")]` | `/start` payload matched and bound to the typed parameter |
| `[Callback("product:{id:int}")]` | Button data; `{id}` is bound to the `int id` parameter |
| `[UpdateMapping("profile:")]` | Controller-wide prefix for `[Callback]` templates; commands are unchanged |
| `[RequirePrivateChat]` | Denies a selected action outside a known private chat, with a configurable notification; also applies to a whole controller |
| `[ButtonText("🛒 Catalog")]` | A reply-keyboard button: text equal to one of the labels |
| `[Regex(@"^(?<amount>\d+) usd$")]` | Text that matches; named groups are bound to parameters (`decimal amount`) |
| `[Text]` | Any text that is not a command, bound to `string text` |
| `[Media]`, `[Media(MediaType.Photo)]` | Photos, videos, documents and more, bound to `BotMedia` |
| `[Album]` | Several photos or videos sent together, once, bound to `IReadOnlyList<BotMedia>` |
| `[Location]` | A shared location, bound to `Location` (and `Venue`) |
| `[Contact]`, `[Contact(OwnOnly = true)]` | A shared contact, bound to `Contact`; `OwnOnly` for the user's own number |
| `[UsersShared]` | A users-selection response, bound to the original `UsersShared`, including `RequestId` |
| `[EditedText]`, `[Edited]` | A message the user edited, bound to `string text` and `Message` |
| `[InlineQuery]` | `@YourBot something` typed in any chat, bound to `string query`; answer with `AnswerInline(...)` |
| `[BotBlocked]`, `[BotUnblocked]` | A user stopped or restarted the bot, bound to `ChatMemberUpdated` |
| `[AddedToChat]`, `[RemovedFromChat]` | The bot was added to or removed from a group or channel |
| `[State(MyForm.Name)]` | Only while the user is at that step of a form |
| `[Step(ProfileStep.Age)]` | Only on the current step of a `FlowController`; combine with an event route such as `[Text]` |
| `[ChatType(ChatType.Private)]` | Only in chats of those types; otherwise the next matching action runs |
| `[PreCheckout]`, `[Paid("code")]` | Telegram Stars payments |

An action can have several routes. A placeholder that only some routes have needs a default value:

```csharp
[Command("catalog")]
[Callback("catalog:{page:int}")]
public IBotResult Catalog(int page = 1) => ...
```

### Private-chat actions

Use `[RequirePrivateChat]` to protect an action without repeating chat checks in the controller or View:

```csharp
[RequirePrivateChat(Message = "Open a private chat with the bot.", ShowAlert = true)]
[Callback("matches:open")]
public IBotResult Open() => Reply("Your matches");
```

Or protect all actions of a controller:

```csharp
[RequirePrivateChat]
public sealed class MatchesController : BotController
{
    [Command("matches")]
    public IBotResult Open() => Reply("Your matches");
}
```

The check uses Telegram's `ChatType.Private`, not chat/user ID equality. Groups, channels, inline callbacks and unknown chat types are denied **before action filters, validation, controller execution and Flow transitions**. Unlike `[ChatType]`, a refusal does not fall through to another handler. `BotContext.Validation` is not changed.

`Message` and `ShowAlert` are optional and default to `TelegramBotConfiguration:RequirePrivateChat` settings (`ShowAlert: true`). A method annotation replaces the controller annotation; omitted method settings use global defaults. Callbacks get only one callback answer, messages get a separate plain-text reply, and updates without a reply chat finish safely. Refusal notifications work even with the default immediate callback acknowledgment.

For localized notifications, register `IPrivateChatRejectionHandler` from `TelegramBotForge.Controllers` in DI; it creates an ordinary `IBotResult` with access to the update's `BotContext.Culture`.
See [private-chat requirements](docs/private-chats.md) for global settings and a complete localized-handler example.

### Callback prefixes

Put `[UpdateMapping]` on an ordinary `BotController` or a `FlowController` to share a callback prefix:

```csharp
[UpdateMapping("profile:")]
public sealed class ProfileMenuController : BotController
{
    [Command("privacy"), Callback("privacy")]
    public IBotResult Privacy() => Reply("Privacy settings");

    [Callback("gender:{gender}")]
    public IBotResult Gender(string gender) => Reply($"Selected: {System.Net.WebUtility.HtmlEncode(gender)}");
}
```

The callbacks are `profile:privacy` and `profile:gender:{gender}`. The command remains `/privacy`.
Ordinary callback buttons still use these complete values, for example `Buttons.Callback("Privacy", "profile:privacy")`.
Built-in `FlowButtons` generate their own callback data.

### Generated callback links

Add the `TelegramBotForge.Generators` package to the project containing your controllers:

```xml
<PackageReference Include="TelegramBotForge.Generators" Version="0.2.0" PrivateAssets="all" />
```

Declare routes only on the controller:

```csharp
[UpdateMapping("premium:")]
public sealed class PremiumController(PremiumView view) : BotController
{
    [Callback("plan:{planId:long}")]
    [Callback("plan:{planId:long}:{source}")]
    public IBotResult Plan(long planId, string source = "")
    {
        ViewData.Set("planId", planId);
        ViewData.Set("source", source);
        return Edit(view.Plan());
    }
}

public sealed class PremiumView : View
{
    public Message Plan() => Message()
        .Paragraph($"Selected plan {ViewData.Get<long>("planId")}");
}
```

The generator creates `PremiumRoutes` in the controller's namespace. In a View, use the generated method instead of a callback string:

```csharp
Buttons.Action("Choose plan", PremiumRoutes.Plan(planId: plan.Id, source: source))
    .Style(ButtonStyle.Primary);
```

`source == ""` produces `premium:plan:42`; `source == "profile"` produces `premium:plan:42:profile`.
Only template parameters appear in generated signatures; context, cancellation tokens and services are excluded.
Wrong types, missing arguments and unknown argument names fail compilation. Link construction checks values and Telegram's **64 UTF-8 byte** limit without invoking the controller or DI.

Keep `Buttons.Callback` for manual strings and `FlowButtons` for built-in navigation.
When migrating a manual `PremiumRoutes`, remove or rename it before enabling generation to avoid a type conflict; existing callback data stays compatible.
See [typed callback routes](docs/routes.md) for setup, supported values, optional variants and generator diagnostics.

### Command arguments and deep links

What follows a command is bound to a parameter named `args`, as a `string` or split at spaces as a `string[]`.
A deep link `https://t.me/YourBot?start=ref_42` arrives as `/start ref_42`:

```csharp
[Command("start")]
public IBotResult Start(string? args) =>
    args is { } referrer
        ? Reply($"You were invited by {System.Net.WebUtility.HtmlEncode(referrer)}")
        : Reply("Welcome!");

[Command("ban")]
public IBotResult Ban(string[] args) => ...   // /ban 42 spam → ["42", "spam"]
```

### Typed deep links

Inject `IBotDeepLinks` from `TelegramBotForge.DeepLinks` to build links with the bot's username automatically:

```csharp
var link = await links.CreateAsync($"ref{userId}", ct: ct); // https://t.me/YourBot?start=ref42
var groupLink = await links.CreateAsync("welcome", group: true, ct: ct); // ?startgroup=welcome

[DeepLink("ref{userId:long}")]
public IBotResult Referral(long userId) => Reply($"Invited by {userId}");
```

Payloads are validated synchronously before any request: 1-64 characters, using only `A-Z`, `a-z`, `0-9`, `_`, `-`,
as specified by [Telegram](https://core.telegram.org/bots/features#deep-linking). The username comes from the connected
bot identity or `GetMe` before connection. Both private and group links arrive as `/start`; deep-link routes run before
general commands. Unknown payloads and values that cannot convert fall through to the usual `[Command("start")]` route.
Commands mentioning another bot are ignored. Templates, bindings and duplicate routes are checked at startup.

`ShortId.Encode(guid)` / `ShortId.Decode(text)` pack GUIDs into 22 base64url characters using .NET GUID byte order.
`TryDecode` rejects invalid or noncanonical values. A `Guid` action parameter accepts both ordinary and short GUIDs,
in callback and deep-link templates: `[DeepLink("ref{id}")]` with `Guid id`.
`$"cart:{ShortId.Encode(cartId)}:item:{ShortId.Encode(itemId)}"` takes 55 bytes of callback data.

### The `/` menu

Give commands a description and call `.RegisterCommands()`: when the bot starts, the menu is set from your code,
so it never gets out of date. Commands without a description stay hidden. A command limited with `[ChatType]` to private
chats or to groups appears only in that menu.

```csharp
[Command("help", Description = "Show what the bot can do")]
```

This replaces the menu set in @BotFather, so it is opt-in.

### Reply-keyboard buttons and patterns

A reply-keyboard button sends its label as a text message. `[ButtonText]` routes it, with one label per language if you
translate the keyboard. Like commands, it wins over `[State]` actions, so a menu button works in the middle of a form.

`[Regex]` routes text by a pattern. Named groups become parameters, converted like `{placeholders}`; a group that does not
take part in the match gives the parameter its default value. It is tried after commands and buttons, before `[Text]`.

```csharp
[ButtonText("🛒 Catalog", "🛒 Каталог")]
public IBotResult Catalog() => Reply(catalog.Menu());

[Regex(@"^(?<amount>\d+(\.\d+)?)\s*(?<currency>usd|eur)$", IgnoreCase = true)]
public IBotResult Convert(decimal amount, string currency) => ...   // "12.5 usd"
```

### Edits, contacts and membership

Edited messages only reach `[EditedText]` and `[Edited]` actions, so editing `/start` never runs it again; without such an
action, edits are ignored. `[Contact(OwnOnly = true)]` takes only the number from a "share my phone number" button
(`KeyboardButton.WithRequestContact`), not a contact forwarded from the address book.

`[BotBlocked]` is the place to mark a user inactive, so broadcasts skip them; nothing can be sent to them anymore, so these
actions usually return nothing. `[AddedToChat]` can greet the group: its result goes to that chat.

```csharp
[BotBlocked]
public Task Blocked() => users.SetActiveAsync(Context.UserId!.Value, false);

[AddedToChat]
public IBotResult Added() => Reply("Hi! Send /help to see what I can do.");
```

### Inline mode

Turn inline mode on in @BotFather with `/setinline`, then answer queries with results the user can pick.
`InlineResults.Article` covers the usual case, a message with a title; any Telegram `InlineQueryResult` works too.
Inline queries have no chat, so `[State]` does not apply, and they don't count against the rate limit.

```csharp
[InlineQuery]
public async Task<IBotResult> Search(string query, InlineQuery inline)
{
    var page = await products.SearchAsync(query, offset: inline.Offset);
    return AnswerInline(
        page.Items.Select(p => InlineResults.Article(p.Id.ToString(), p.Name,
            $"<b>{System.Net.WebUtility.HtmlEncode(p.Name)}</b>: {p.Price}⭐", description: p.Summary)),
        isPersonal: false,
        nextOffset: page.NextOffset);   // Telegram asks for the next page with it when the user scrolls
}
```

### Albums

Telegram sends every photo of an album as its own message. With an `[Album]` action in the bot, the queue collects the
items and the action runs once with all of them; the caption is on one of the items. Items count as one album when they
arrive less than `AlbumWaitMilliseconds` apart (500 by default), and the messages sent after an album are processed after it.

```csharp
[Album]
public IBotResult Album(IReadOnlyList<BotMedia> items) =>
    Reply($"Got {items.Count} files. Caption: {System.Net.WebUtility.HtmlEncode(items.FirstOrDefault(i => i.Caption is not null)?.Caption ?? "none")}");
```

Each item carries `SourceMessageId` from its own Telegram message, even after filtering or reordering the collection.
Use it with the source chat when deleting accepted items; see the [album deletion example](docs/stars-and-media.md#media-source-ids).
Manual `BotMedia` construction leaves it null. The property participates in record equality and is preserved by `with`.

Without an `[Album]` action, nothing changes: `[Media]` actions get each item separately. With one, an album that no
`[Album]` action takes (for example because of `[State]`) reaches `[Media]` as its first item only.
Collecting needs all items of an album to reach the same instance, which is the case with long polling and with one webhook instance.

### Your own routes

Derive from `RouteAttribute`. `TryMatch` decides whether the update is for the action and can fill values that are bound
to parameters with the names in `ParameterNames`. `Priority` decides the order: commands and buttons 100, `[Regex]` 30,
media 20–30, text 10; `[State]` adds 50. `Key` finds two actions with the same route at startup.

```csharp
public sealed class HashtagAttribute(string tag) : RouteAttribute
{
    public override int Priority => 25;
    public override string Key => "hashtag #" + tag;
    public override IReadOnlyList<string> ParameterNames => ["rest"];

    public override bool TryMatch(BotContext context, IDictionary<string, string> values)
    {
        if (context.Text?.Contains("#" + tag) != true)
            return false;
        values["rest"] = context.Text.Replace("#" + tag, "").Trim();
        return true;
    }
}

[Hashtag("news")]
public IBotResult News(string rest) => ...
```

To limit an existing route instead of making a new one, use a `BotConstraintAttribute` (see `[ChatType]`) or a filter.

### Action parameters

Besides the values of its route, an action can take the update itself (`BotContext`, `Message`, `CallbackQuery`, `User`,
`Chat`, `CancellationToken`…) and any registered service, like ASP.NET Core actions. Services most actions need belong in
the constructor; a service only one action needs can be a parameter, optionally marked `[FromServices]`:

```csharp
[Callback("order:{id:int}")]
public async Task<IBotResult> Order(int id, IOrders orders) => ...
```

Problems such as a parameter with no source, an unknown placeholder or two actions with the same route stop the bot at startup with a list of every problem.

### Answers to button presses

`Answer` is a protected `BotController` helper for **callback button presses**. It returns an `IBotResult` describing a
Telegram callback answer; the library executes it after the action. It stops the button's loading spinner and can show
a short notification or an alert. It does not send or edit a chat message, and it does not perform the business action:

```csharp
return Answer();                       // acknowledge without text
return Answer("Saved!");               // show a short notification
return Answer("Please try again", alert: true); // show an alert
```

Use `Reply(...)` or `Edit(...)` for a message or screen. `Answer(...)` requires a callback query and cannot be returned
from an ordinary text or command update. Telegram accepts only one answer per button press.

By default, `CallbackAnswerMode.Immediate` acknowledges ordinary callbacks as soon as they arrive. Their spinner stops
quickly, but a later `Answer("Saved!")` cannot display its text. To show action-specific notifications for ordinary
callbacks, configure the bot builder:

```csharp
using TelegramBotForge.Configurations;

bot.AnswerModeCallbacks(CallbackAnswerMode.Manual);
```

In Manual mode, actions can return `Answer(...)`; if they do not, the library sends an empty acknowledgment after
processing. For callbacks protected by `RequireInteraction`, acknowledgment is deferred even in Immediate mode so the
guard can report a stale card. Consequently, the protected action's `Answer("Liked")` in the
[Interaction example](#interactive-card-protection) can also show its text with the default setting. Callbacks that may
need a private-chat rejection are similarly deferred when the update is not from a private chat. Callbacks configured
with `[OnValidationFailure(ValidationFeedback.Alert)]` are also deferred so a validation alert can be shown.

## Middleware

Middleware runs around the incoming-update pipeline, before action selection. It can add data to the current operation,
call the rest of the pipeline with `next`, or return a result without continuing:

```csharp
using TelegramBotForge;
using TelegramBotForge.Middleware;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

public sealed class DisplayNameMiddleware(ViewData data) : IBotMiddleware
{
    public Task<IBotResult?> InvokeAsync(BotContext context, BotNext next, CancellationToken ct)
    {
        data.Set("displayName", context.From?.FirstName ?? "Guest");
        return next(context, ct);
    }
}
```

Register the middleware with the bot builder:

```csharp
bot.UseMiddleware<DisplayNameMiddleware>();
```

`bot` is the `TelegramBotBuilder` returned by `AddTelegramBot`. Middleware is scoped by default and is resolved from
the update's scope. `Context.Items` is a separate bag: values are not automatically copied into ViewData. Use
`RemoveMiddleware<T>()` or `ReplaceMiddleware<TOld, TNew>()` to customize built-ins. State middleware loads conversation
state before routing; do not assume `context.State` has been loaded in an earlier middleware constructor.

Use middleware for update-wide work and an action filter for logic that needs the selected action. Background sends and
notification attempts have their own operation scopes and do not pass through this incoming-update pipeline.

## Filters

A filter runs around chosen actions after routing. Use it to check access, require a subscription or audit selected
actions. For example, restrict administration commands to users from an application-owned admin list:

```csharp
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;

public interface IAdminList
{
    Task<bool> ContainsAsync(long userId, CancellationToken ct);
}

public sealed class AdminOnlyFilter(IAdminList admins) : IBotActionFilter
{
    public async Task<IBotResult?> OnActionAsync(BotActionContext action, BotActionNext next, CancellationToken ct)
    {
        if (action.Context.UserId is not { } userId || !await admins.ContainsAsync(userId, ct))
            return new SendText("Admins only.");

        return await next();
    }
}

[UseFilter<AdminOnlyFilter>]
public sealed class AdminController : BotController
{
    [Command("admin_status")]
    public IBotResult Status() => Reply("Administration is available.");
}
```

Register the filter and an implementation of `IAdminList` in DI:

```csharp
services.AddScoped<AdminOnlyFilter>();
services.AddScoped<IAdminList, AdminList>();
```

`AdminList` is an application service that implements the interface above. The filter applies to every action of
`AdminController`. A refusal returns a result without calling `next()`, so input validation and the action are skipped.
An admitted request continues through the existing action pipeline. Filters can also await `next()` and inspect its
result for auditing; that result may describe validation feedback when the action was skipped.

Put `[UseFilter<T>]` on an action for one action only, derive from `BotFilterAttribute` for a filter that needs no
services, or call `.AddFilter<T>()` at startup for every action. They run in that order: startup, controller, action.
Within the controller or action, use `Order` to order filters, with lower values first. Filters added at startup skip
`[PreCheckout]` and `[Paid]` actions, so a payment is never lost to them.

For typed input checks such as an age range, use [declarative validation](#validation). The validator reports errors,
and `[OnValidationFailure]` chooses how the library displays them.

`[ChatType]` is not a filter but a condition of the route: an update that doesn't meet it goes on to the next action,
so `/where` can have one action for private chats and another for groups. Derive from `BotConstraintAttribute` for your own.

## Validation

Declare the input source, attach a typed validator and choose how to show errors. The library converts the value once,
passes it to the validator and records a localized snapshot in `Context.Validation`. On success the action receives the
same typed value. On failure the action is skipped and the configured feedback is returned through normal result delivery.

| Part | Responsibility |
|---|---|
| `[FromInput]` | Reads the incoming message text. A callback placeholder already supplies its own value. |
| Conversion | Produces the declared parameter type using the update culture for numeric text input. |
| `[ValidateWith]` | Runs an `IInputValidator<T>` from the current DI scope against the typed value. |
| `[OnValidationFailure]` | Selects a message, callback alert, current Flow screen or custom View. |
| `Context.Validation` | Exposes `NotRun`, `Valid` or `Invalid` with ordered, localized errors for the current update. |

### Age from a text message

Use `[FromInput]` to bind the incoming message text, `[ValidateWith]` to select a typed validator, and
`[OnValidationFailure]` to choose feedback. For example:

```csharp
using TelegramBotForge;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;

public sealed class AdultAgeValidator : IInputValidator<int>
{
    public ValueTask<ValidationCheck> ValidateAsync(int age, BotContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(age is >= 18 and <= 120
            ? ValidationCheck.Success()
            : ValidationCheck.Failure("Validation.Age.Range", 18, 120));
    }
}

public sealed class AgeView : View
{
    public Message Prompt() => Message().Heading("How old are you?")
        .ValidationErrors(Context.Validation);
}

public enum Signup { Age }

public interface IAgeStore
{
    Task SaveAsync(long userId, int age, CancellationToken ct);
}

public sealed class SignupController(IAgeStore ages) : BotController
{
    [State(Signup.Age), Text]
    [ValidateWith(typeof(AdultAgeValidator))]
    [OnValidationFailure(typeof(AgeView), nameof(AgeView.Prompt))]
    public async Task<IBotResult> SaveAge([FromInput] int age, CancellationToken ct)
    {
        await ages.SaveAsync(Context.UserId!.Value, age, ct);
        return ExitState("Age saved.");
    }
}
```

Register `AdultAgeValidator` with `services.AddScoped<AdultAgeValidator>()`, implement/register `IAgeStore`, and enter
`Signup.Age` before accepting input. Conversion and validation happen once before the action; on failure the action is
not called, the state remains unchanged, and the View sees the current errors. `IAgeStore` saves the value before
`ExitState` clears the conversation data. A single unambiguous text data parameter can omit `[FromInput]`.

Missing required text input produces `Validation.Required`; invalid formats and numeric overflow produce
`Validation.InvalidFormat`. Conversion failures skip the validator for that value and use the same feedback policy.
Supported types include `string`, `int`, `long`, `decimal`, `double`, `bool`, `Guid`, enums and nullable value types.
See the [conversion rules](docs/validation.md#input-and-conversion) for culture, empty values and supported formats.

### Callback values and validator binding

Callback parameters continue to come from their routes. For example, an application validator can check whether a plan
is available before the action runs:

```csharp
[Callback("premium:plan:{planId:long}")]
[ValidateWith(typeof(AvailablePlanValidator))]
[OnValidationFailure(ValidationFeedback.Alert)]
public IBotResult Plan(long planId) => Reply("Plan available.");
```

`AvailablePlanValidator` implements `IInputValidator<long>`; register it in DI. Its
[asynchronous implementation](docs/validation.md#validators) can read plan availability from an injected service.
`[FromInput]` is unnecessary for `planId`: its source is the callback route, whose numeric format stays invariant.

On a method, `[ValidateWith]` must match exactly one compatible data parameter. To select a particular parameter, use
`[FromInput, ValidateWith(typeof(AdultAgeValidator))] int age`. Multiple validators require distinct `Order` values;
errors are collected in that order into one feedback result. Ambiguous bindings fail registration.

### Choosing feedback

| Annotation | On failure |
|---|---|
| `[OnValidationFailure(ValidationFeedback.Message)]` | Sends a separate message with safely escaped localized errors. This is the default. |
| `[OnValidationFailure(ValidationFeedback.Alert)]` | Shows one callback alert; for ordinary text input, sends a message. |
| `[OnValidationFailure(ValidationFeedback.CurrentScreen)]` | Redisplays the current Flow StepScreen without advancing or completing an editor. Requires a Flow step action. |
| `[OnValidationFailure(typeof(AgeView), nameof(AgeView.Prompt))]` | Resolves the View and sends its `Message`, `Task<Message>` or `ValueTask<Message>` screen as a separate message. |

The View reads prepared errors through `Context.Validation`. Its ViewData contains data from middleware and stages
that already ran; the skipped action has not prepared its data, and data from a previous update is not restored.
Validators report error codes and arguments. They can await read-only services; exceptions use the existing error
pipeline. Business changes stay in the action and application services. For access checks, see [filters](#filters).

### Validation snapshots and localization

`Context.Validation` starts at `NotRun` for every update. A snapshot's `Errors` contain `Code`, read-only `Arguments`
and a prepared plain-text `Message`. `Message.ValidationErrors(Context.Validation)` returns the original message for
`NotRun`/`Valid` and appends safely escaped error paragraphs for `Invalid`; pass
`error => Text.Bold(error.Message)` for custom formatting. Read the current result directly from Context, not ViewData.

The action pipeline records the snapshot after input conversion and registered `[ValidateWith]` checks. The setter
remains internal; `ValidationErrors` only renders existing errors and does not itself run validation or move a Flow.

`IBotValidationMessageFormatter` from `TelegramBotForge.Validation` can be registered in DI to turn an internally recorded
error code and arguments into plain localized text using the update's culture. The default returns the code unchanged.
Registering a formatter alone does not execute a validator or populate the snapshot. See the
[validation guide](docs/validation.md) and [message guide](docs/views.md#validation-results-in-a-screen) for details.

## Views

Controllers load data and choose delivery. Views read prepared data and build `Message`; they do not fetch business data or send messages. Related screen methods can share one scoped View.

```csharp
using TelegramBotForge.Views;

public sealed class PremiumController(IPremiumService premium, PremiumView view) : BotController
{
    [Callback("premium:open")]
    public async Task<IBotResult> Menu(CancellationToken ct)
    {
        var plans = await premium.GetActivePlansAsync(ct);
        ViewData.Set("plans", plans);
        return Edit(view.Menu());
    }

    [Callback("premium:plan:{planId:long}")]
    public IBotResult Plan(long planId) => Reply($"Selected plan {planId}");
}

public sealed class PremiumView : View
{
    public Message Menu()
    {
        var plans = ViewData.Get<IReadOnlyList<SubscriptionPlan>>("plans");
        return Message().Heading("Choose a plan")
            .Buttons(plans, plan => Buttons.Action(plan.Name, PremiumRoutes.Plan(plan.Id)))
            .ValidationErrors(Context.Validation);
    }
}
```

`PremiumRoutes` comes from the optional [callback generator](docs/routes.md). `IPremiumService` and `SubscriptionPlan` are application types.
Use `Reply(view.Menu())` for a new message, or build once and choose `Reply(message)` / `Edit(message)` conditionally.
The library initializes protected `Context` and `ViewData` before a DI-resolved View is used, including `StepScreen` calls.
Middleware can inject `ViewData` and explicitly populate common values. All middleware, controllers and Views share one container per update; the next update starts empty.

Keys are ordinal, nonempty strings; `Get<T>` throws for a missing/incompatible value and `TryGet<T>` returns false. Required keys are **not compiler-checked**. Values remain references, with no serialization, conversion, deep copy or automatic disposal.

Fetch data in parallel, then fill ViewData sequentially. Do not retain Context/ViewData in work that outlives the operation. Views using this base cannot be singletons; the scope stays alive through awaited result callbacks and finalizers.
Do not use a View's Context to call Telegram, resolve business services or navigate a flow.

Strings are escaped text. `RawHtml(trustedHtml)` explicitly inserts markup.
Method annotations override inherited view annotations; standard is the default.
Messages are immutable, and components inherit the parent mode.

Tables, details, inline formatting, button rows and structured photo/video slideshows work through one API.
Standard media is delivered alongside a primary text/control message; rich media is embedded with library-managed
attachments. Delivery receipts expose primary and associated IDs for tracked edits and cleanup.

See [ViewData and operation scopes](docs/view-data.md) and the [message guide](docs/views.md) for middleware, parallel work, components, media, receipts and migration.
`ConfigureViews` is local to one builder/container and frozen at startup. Scoped Views inherit these defaults;
independent factories use `Message.Create<TView>(injectedDefaults)`. See [View defaults](docs/views.md#view-defaults).
`View<T>`, `Build`/`Render`, `ViewBase`, `IView` and `IBotView` are removed, without compatibility adapters. System-view overrides now return `Message` from `Content()`.

## Message content and media

`Message` and its fluent methods are immutable: each call returns a new description. Use `Heading`, `Paragraph`,
`Space`, `Table`, `Details`, `Component`, `Link`, `Row` and `Buttons` to build a screen. `Text.Bold`, `Italic`,
`Underline`, `Strike`, `Code`, `Preformatted`, `Link`, `Emoji`, `Concat` and `Join` compose formatted inline text.

```csharp
public sealed class ProductView : View
{
    public Message Card()
    {
        var product = ViewData.Get<Product>("product");
        return Message()
            .Heading(product.Name)
            .Paragraph(Text.Bold(product.Description))
            .Table(table => table.Field("Price", product.PriceLabel))
            .Row(Buttons.Callback("Buy", $"product:buy:{product.Id}"),
                 Buttons.Url("Website", product.Url))
            .Photo(MediaFile.FromFileId(MediaType.Photo, product.PhotoFileId));
    }
}
```

`Product` is an application type; `MediaFile` and `MediaType` are in `TelegramBotForge.Media`. Inline strings in the
structured Message API are escaped, including values from users. `RawHtml` is for trusted markup only. In contrast,
the lower-level `Reply(string)` / `Edit(string)` helpers use HTML by default; HTML-encode untrusted data or use Message.

- Buttons support callback data, generated `CallbackLink` values through `Buttons.Action`, URLs, copy-to-clipboard,
  styles and custom emoji. Callback data must fit **64 UTF-8 bytes**, including any Interaction binding.
- `ReplyButtons`, `RequestContact`, `RequestLocation`, `RequestUsers` and `RemoveKeyboard` create reply-keyboard content.
  Reply keyboards cannot be combined with inline keyboards or rich messages, and edits require an inline keyboard.
- Standard mode is the default. `[View(Rich = true)]`, `[Rich]` and `[Standard]` select a view/method mode. Rich mode
  supports embedded structured photo/video media and disabled buttons; standard structured media uses associated messages.
- `Pagination` creates navigation rows; `Page` slices items and supplies `PageInfo`. `ConfigureViews`, a View override
  and per-call options allow progressively more specific pagination configuration.
- `Photo`, `Video` and `Slideshow` support `MediaFile.FromFileId`, `FromPath` and `FromUrl`. For documents, audio, voice,
  stickers and other single media, use `ReplyMedia` / `SendMedia`.

For received media, `[Media]` binds `BotMedia`, including `FileId`, `FileUniqueId`, dimensions, caption and
`SourceMessageId`. `IBotFiles.DownloadAsync` downloads by `FileId` to a stream;
`DownloadToFileAsync` writes a path and removes a partially written file on failure. Telegram's official Bot API
download limit is 20 MB. `[Album]` gathers related incoming messages; see [albums](#albums).

See the [message guide](docs/views.md) for formatting, button layouts, pagination, content limits, media and receipts.

## Controller results

`BotController` provides these **protected helpers** to its actions. Most create an `IBotResult` describing work;
Telegram requests happen when the library executes the returned result, not when the helper is called. `IBotResult` and
result extensions are in `TelegramBotForge.Results`.

### Messages and interactions

| Helper | What it does |
|---|---|
| `Reply(message)` | Sends a new message to the current chat. Accepts a structured `Message`, a string with optional keyboard, or a `BotMessage`. |
| `Edit(message, previous)` | Edits a structured `Message`, optionally using an earlier `MessageDelivery` to track its media. Overloads also accept a string or `BotMessage`. Usually edits the callback's message; if there is no editable target, it can send a new message to the current chat. |
| `ReplyMedia(media, caption, keyboard)` | Sends a single `MediaFile`, including photos, videos, documents, audio, voice messages and stickers. Caption and keyboard are optional. |
| `Answer(text, alert)` | Acknowledges a callback button; optionally shows a short notification or an alert. It does not send a chat message. |
| `AnswerInline(results, cacheSeconds, isPersonal, nextOffset)` | Answers an `[InlineQuery]` with up to 50 selectable inline results, optionally paginated. |
| `Delete()` | Deletes the callback's message, or the incoming message if there is no callback message. |

`Reply` and `Edit` with structured `Message` values use the View formatting API. The string overloads and
`ReplyMedia` captions use HTML by default: encode untrusted text or use a structured Message. See
[answers to button presses](#answers-to-button-presses) for callback acknowledgment modes; `Answer` needs a callback
query. `AnswerInline` needs an inline query and is not a chat reply. `Delete` requires both a chat and a message to
delete. Telegram does not allow captions on stickers or video notes. See [inline mode](#inline-mode) and
[media](#message-content-and-media) for examples.

### Stars payment helpers

| Helper | What it does |
|---|---|
| `Invoice(productCode)` | Sends an invoice for a configured Stars product. |
| `AcceptCheckout()` | Accepts a `[PreCheckout]` query after any additional application checks. |
| `DeclineCheckout(reason)` | Rejects a `[PreCheckout]` query with a nonempty plain-text reason. |
| `Refund(chargeId, userId)` | Requests a Stars refund for a payment charge; the user ID is optional and defaults to the current user. |

Configure Stars products before using these helpers. The library performs its own checkout checks and automatically
accepts a valid checkout when no application action supplies an answer. See [Telegram Stars](#telegram-stars).

### Manual conversation state

| Helper | What it does |
|---|---|
| `EnterState(state, text)` / `EnterState(state, result)` | Sets the manual state to an enum value and returns a response; existing conversation data is retained. A `BotMessage` overload is also available. |
| `ExitState(text)` / `ExitState(result)` | Clears the current state and **all** data in the conversation's `ChatState`, then returns a response. |
| `ExitState()` | Clears that state and data without returning a result. |

Unlike deferred delivery, these state helpers change the operation's state when called. They are for manual forms, not
for moving a Flow between steps; Flow tracks its own progress. Because `ExitState` clears the entire `ChatState`, do not
use it to reset only one application field or Flow. See [manual state](#forms-and-conversation-state) and
[Flow](#step-based-flows).

### Composing and customizing results

Use `Then` or `MultiResult` to execute several results in order. For example, on a callback:

```csharp
return Answer("Saved!").Then(Edit(view.Menu()));
```

The callback acknowledgment rules still apply; ordinary callbacks need Manual mode to display this text. Composition is
not a transaction: if a later result fails, earlier effects are not automatically undone. `OnDelivered`, `Finally`,
`DeleteAfter` and `DeleteInput` are result extensions, not additional controller methods. Their timing and failure
behavior are described in [results and delivery](#results-and-delivery) and [deleting processed input](#deleting-processed-input).

For options a helper does not expose, return a concrete result directly. For example, `new DeleteMessage(messageId)`
deletes a specific message in the current chat, rather than using the default target selected by `Delete()`.
Other built-in result types
include `DeliverMessage`, `SendText`, `EditText`, `SendMedia`, `EditMedia`, `AnswerCallback`, `AnswerInline`,
`StarsInvoice`, `AnswerPreCheckout` and `RefundStars`.

`FlowController` additionally provides Flow operations such as `Started`, `Completed` and `ShowStep`;
`NotificationController` is a separate base with `Notify`, not another `BotController` helper. See
[Flow](#step-based-flows) and [durable notifications](#durable-notifications).

## Results and delivery

Actions can return `IBotResult?`, `Task<IBotResult?>`, `Task` or `void`. See the
[controller-result reference](#controller-results) for available helpers and context requirements.

```csharp
return Reply(view.Card())
    .OnDelivered((receipt, token) => deliveries.RecordAsync(receipt, token))
    .Finally(token => audit.ResultFinishedAsync(token));
```

`OnDelivered` runs for confirmed receipts. A `MessageDelivery` records the chat, primary message ID, associated media
IDs and mode; pass the previous receipt to `Edit(message, previous)` to track cleanup when media changes. If later
cleanup or a callback fails, `MessageDeliveryException.Delivery` retains the confirmed receipt: do not resend that
message merely because post-delivery work failed.

`Finally` is result-specific and also runs on failure/cancellation once its wrapped result is reached. `DeleteAfter`
schedules deletion of delivered output; its in-memory schedule is lost on restart. `DeleteInput` controls deletion of
the incoming message or selected album items; see [deleting processed input](#deleting-processed-input).
`MaxPendingDeletions` bounds pending expiry receipts and `MaxPendingDeletionMessageIds` bounds their retained IDs; overflow preserves the delivered receipt and reports a
post-delivery error. See [capacity and metrics](docs/load-testing.md) and the [failure matrix](docs/delivery-guarantees.md).
Completion callbacks and final state persistence get a bounded token independent of main cancellation. See
[delivery lifecycle](docs/views.md#delivery-lifecycle) and [finalization budgets](docs/runtime-consistency.md#bounded-finalization).

## Processing and delivery guarantees

Processing an update, saving state and sending a message are separate steps. A successful action does not by itself
prove that its result was delivered, and a later exception does not prove that Telegram received nothing.

| Situation | What the runtime preserves | How to recover |
|---|---|---|
| An ordinary update arrives again | It can execute the action again; queue ordering does not deduplicate update IDs. | Use application idempotency for business effects that must happen once. |
| A successful-payment update repeats | A retained processed-charge marker suppresses the payment action. | Use an atomic shared `IProcessedPayments` store when duplicates must be recognized across instances or restarts. |
| The initial state save fails | The action has run, but its returned result is not executed. A store can also commit before reporting an error. | Reload/reconcile state and business effects before replaying. |
| Cancellation occurs during sending | A started Telegram request can have an uncertain outcome. Reached finalizers still get their own completion budget. | Distinguish a confirmed receipt from an unknown outcome; do not assume cancellation undid the send. |
| Delivery is confirmed, then cleanup or an observer fails | `MessageDeliveryException.Delivery` keeps the confirmed message IDs. Broadcasts count the recipient as sent and record `PostDeliveryErrors`. | Repair the failed follow-up operation without resending the confirmed message. |
| Some parts of a notification were sent | Confirmed part IDs are retained, but no complete delivery receipt is available. | The default `Hold` policy avoids an automatic duplicate; `Retry` explicitly accepts that risk. |
| The process restarts | Only data persisted by an application's adapters can be recovered. Default state, payment markers and delayed deletions are in memory. | Configure durable/shared adapters and an external deletion scheduler when those guarantees are required. |

`FinalizationTimeout` defaults to 30 seconds and is independent of the main cancellation token. Payment rollback and
broadcast `OnUnreachable` have bounded waits even when their implementation ignores cancellation. Their original
processing/send error remains available, and late cleanup failures are observed and logged. A timed-out cleanup can
still finish later, so it must own its dependencies until it actually completes. Result finalizers and state
persistence use cooperative budgets; arbitrary DI/resource disposal is still awaited.

Delayed output deletion is bounded by `MaxPendingDeletions` and `MaxPendingDeletionMessageIds`. If admission fails,
the message is already delivered but its deletion was not scheduled. The error retains its receipt; accepted schedules
are not evicted. Retry or reconcile deletion separately. An in-memory schedule does not survive a restart.

See the [full failure matrix and regression coverage](docs/delivery-guarantees.md) and the
[capacity measurements and load-test commands](docs/load-testing.md) for the detailed contracts and limitations.

## Operation-owned resources

Register a resource immediately after acquiring it when it must remain alive until delivery and all awaited completion
handlers finish:

```csharp
public sealed class DiscoveryService(IProfilesSessionStore sessions, IBotOperationLifetime lifetime)
{
    public async Task<BrowsingResult> ExecuteAsync(long userId, CancellationToken ct)
    {
        var lease = await sessions.AcquireAsync(userId, ct);
        lifetime.RegisterForDispose(lease);
        return await BuildResultAsync(lease.Session, ct);
    }
}
```

Alternatively, call `Context.RegisterForDispose(lease)` in a controller or middleware. These APIs use the same
operation-scoped registry. `IProfilesSessionStore`, `BrowsingResult` and `BuildResultAsync` are application examples.

Registration transfers ownership to the operation; do not also use `using` / `await using` or dispose the lease manually.
The library awaits resources in reverse registration order on success, error, cancellation or no result; duplicate
instances are ignored by reference and `DisposeAsync` wins when both disposal interfaces are implemented. Errors are
logged without replacing an existing processing error. A resource already owned by DI can be disposed twice if you
register it here as well. `IAsyncDisposable` has no cancellation token, so a non-returning disposer can delay shutdown.
This mechanism does not commit business transactions or replace `OnDelivered`. See [operation lifetime](docs/operation-lifetime.md).

## Step-based flows

Use `FlowController` for a scenario with explicit enum steps, automatic screens, Back/Next buttons and separate field
editing. It derives from `BotController` and uses the same `BotContext`, DI, `View` and `IBotResult` APIs.

Flow attributes are in `TelegramBotForge.Controllers`; `StepScreen` and `FlowButtons` are in `TelegramBotForge.Views`.

| Attribute | Where | Behavior |
|---|---|---|
| `[Flow("profile", typeof(ProfileStep), Start = ProfileStep.Age)]` | Flow controller | Declares a unique flow ID, its enum and the initial step when no progress is saved. |
| `[UpdateMapping("profile:")]` | Any controller | Prefixes its ordinary callback routes, leaving commands unchanged. |
| `[Step(ProfileStep.Age, Next = ProfileStep.City)]` | Input action or navigation hook | Restricts it to Age and declares forward navigation. `Previous` declares Back; `Complete = true` completes the flow. |
| `[StepScreen(ProfileStep.Age)]` | View method | Displays Age automatically when it opens. Returns `Message`, `Task<Message>` or `ValueTask<Message>`; accepts optional `BotContext` and `CancellationToken`. |
| `[OnStarted]` | `Started` override | Runs once per opening, including Edit. The inherited default resumes saved progress or uses Start; `ShowStep(context, step, ct)` lets an override choose a step. |
| `[OnCompleted]` | Required `Completed` override | Returns the application's result after the full flow finishes. |
| `[OnNext]`, `[OnBack]` | Controller method with `[Step(...)]` | Optional work before the corresponding transition. These methods are not input routes and do not declare a direction. |
| `[OnEdited]`, `[OnEdited(ProfileStep.City)]` | Controller method of any name | Returns the response after closing a separate editor, for all steps or one particular step. |

### A complete flow and its screens

```csharp
using TelegramBotForge;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;

public enum ProfileStep { Age, City }

[Flow("profile", typeof(ProfileStep), Start = ProfileStep.Age)]
[UpdateMapping("profile:")]
public sealed class ProfileController(IProfiles profiles, ProfileView view) : FlowController
{
    [Command("profile"), Callback("open")]
    public Task<IBotResult?> Open(BotContext context, CancellationToken ct) => Started(context, ct);

    [Step(ProfileStep.Age, Next = ProfileStep.City), Text]
    [ValidateWith(typeof(AdultAgeValidator))]
    [OnValidationFailure(ValidationFeedback.CurrentScreen)]
    public Task SaveAge([FromInput] int age, CancellationToken ct) => profiles.SaveAgeAsync(age, ct);

    [Step(ProfileStep.City, Previous = ProfileStep.Age, Complete = true), Text]
    public Task SaveCity(string text, CancellationToken ct) => profiles.SaveCityAsync(text, ct);

    [OnCompleted]
    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) =>
        Task.FromResult<IBotResult?>(Reply(view.Profile()));

    [OnEdited]
    public Task<IBotResult?> Edited(BotContext context, CancellationToken ct) =>
        Task.FromResult<IBotResult?>(Reply(view.Profile()));

    [OnEdited(ProfileStep.City)]
    public Task<IBotResult?> CityEdited(BotContext context, CancellationToken ct) =>
        Task.FromResult<IBotResult?>(Reply("City updated."));
}

public sealed class ProfileView : View
{
    [StepScreen(ProfileStep.Age)]
    public Message Age() => Message()
        .Heading("Age").Paragraph("How old are you?")
        .ValidationErrors(Context.Validation)
        .Row(FlowButtons.Next("Next"));

    [StepScreen(ProfileStep.City)]
    public Message City() => Message()
        .Heading("City").Paragraph("Where do you live?")
        .ValidationErrors(Context.Validation)
        .Row(FlowButtons.Back("Back"), FlowButtons.Next("Done"));

    public Message Profile() => Message()
        .Paragraph("Profile saved.")
        .Row(FlowButtons.Edit("Edit age", ProfileStep.Age),
            FlowButtons.Edit("Edit city", ProfileStep.City));
}

public interface IProfiles
{
    Task SaveAgeAsync(int age, CancellationToken ct);
    Task SaveCityAsync(string text, CancellationToken ct);
}
```

`/profile` or `profile:open` calls `Started` once and shows the saved step, or Age on the first opening. Successful age
input saves the value and displays City. Successful city input completes the full flow and calls `Completed`.
`IProfiles` is an application service: implement and register it in DI, including any business validation and storage.
Register `AdultAgeValidator` from the [validation example](#age-from-a-text-message) with
`services.AddScoped<AdultAgeValidator>()`. Invalid age input redisplays Age with its errors and keeps the current step;
the save action and transition hooks run only after conversion and validation succeed.
`Started` already has `[OnStarted]` on the base method; an override inherits it. Its signature, like `Completed`, is
`public override Task<IBotResult?> Started(BotContext context, CancellationToken ct)`.

`Step` is combined with existing event routes such as `Text`, `Callback`, `Media` or `Album`, without `[State]`.
Only an input method's own `Next` or `Complete` advances after successful execution. A method declaring neither stays on
the step, even if another handler declares its navigation. Enum order never defines transitions. Navigation declarations
on different handlers of one step are shared by the built-in buttons; repeated declarations must agree, and `Next` cannot
be combined with `Complete`.

### Automatic progress and customization

Flow tracks its current step and navigation binding automatically in internal entries of `ChatState`, using the
configured `IStateStorage`. After a successful transition, progress for a new screen is recorded when its delivery is
confirmed. You do not need `State.Set` to move between steps, and Flow progress is not the manual `State.Current` value.
The application is responsible for its own input and business data; in the example, `IProfiles` saves those values.

Configure the normal transition graph with `Start`, `Next`, `Previous` and `Complete`. To choose a different opening
step, override `Started` in the controller. For example, to start an ordinary opening at City:

```csharp
public override Task<IBotResult?> Started(BotContext context, CancellationToken ct) =>
    ShowStep(context, ProfileStep.City, ct);
```

An override can instead make a choice using an application service or call `base.Started(context, ct)` to keep the
default resume behavior. `Started` runs on opening, not on every transition; an explicit `FlowButtons.Edit` target still
takes precedence. Override `Completed` to choose the result after completion. Configure a custom
`IStateStorage` with `UseStateStorage<T>()` to change where progress is stored; this does not change the navigation rules.

### Navigation hooks and separate editing

`FlowButtons.Back("Back")` follows Previous; `FlowButtons.Next("Next")` follows Next or completes a step marked Complete. They
display the destination screen without invoking its input handler. A missing direction does nothing, and Back preserves
application data. No additional callback actions or service callback strings are required.

Optional `[OnNext]` and `[OnBack]` methods associated with a `[Step(...)]` run **before** the corresponding transition,
using the ordinary action executor with DI, filters and cancellation. Use them for application checks or preparation,
not to update the Flow's current step. An exception or a filter that rejects the hook prevents the transition. Forward
navigation after input also uses OnNext. Hooks do not replace the declared destination; use manual state and routing
if your application needs a completely custom transition model.

The summary above offers `FlowButtons.Edit` without requiring an active flow. The enum type identifies the flow; Edit
selects the target, calls Started once and displays that step. Its explicit target takes precedence over saved progress
and a step chosen with `ShowStep` in a Started override.

In separate editing, successful input with Next/Complete or the Next button closes the editor instead of continuing the
full flow. Input methods with neither stay on the step, allowing several photo additions. Back also closes the editor
without undoing saved data. The closing handler is chosen in this order:

1. `[OnEdited(targetStep)]` — CityEdited for City in the example.
2. `[OnEdited]` — Edited for Age in the example.
3. `[OnCompleted]` — when no matching OnEdited handler exists.

Exactly one selected handler runs; editing does not then continue the full flow or invoke another completion handler.
Previously saved full-flow progress remains available for a later ordinary opening.

Flow state uses the existing `ChatState` and `IStateStorage`, in its own namespace, without clearing application data or
manual state. Screen progress and the full delivery receipt are committed after confirmed delivery, including replacement
message IDs and associated media. Navigation buttons are scoped to the flow, user, chat and current opening, so stale
buttons cannot control a newer opening. Controllers and screens receive the same BotContext. See
[Flow validation](docs/validation.md#flow) for input checks and feedback.

Startup checks flow IDs and enum ownership, step values and screens, navigation consistency, handler signatures and
ambiguities. See the [flow guide](docs/flows.md) for custom opening logic, delivery behavior and validation integration.

## Interactive card protection

Use Interaction for an ordinary callback card whose buttons must belong to the latest confirmed opening, user, chat
and message. A group identifies a kind of card; each `AsInteraction` delivery creates a new opening in that group:

```csharp
using TelegramBotForge.Interactions;

public enum CardGroup { Discovery, ProfileEditor }

public sealed class DiscoveryView : View
{
    public Message Candidate() => Message()
        .Heading(ViewData.Get<string>("candidateName"))
        .Row(Buttons.Callback("Like", "profiles:like"));
}

public sealed class DiscoveryController(DiscoveryView view) : BotController
{
    [Callback("profiles:open")]
    public IBotResult Open()
    {
        ViewData.Set("candidateName", "Prepared candidate");
        return Edit(view.Candidate()).AsInteraction(CardGroup.Discovery);
    }

    [RequireInteraction(CardGroup.Discovery), Callback("profiles:like")]
    public IBotResult Like() => Answer("Liked");
}
```

Configure the stale-card response during registration:

```csharp
bot.Interactions(options =>
{
    options.Message = "This card is out of date. Open it again.";
    options.ShowAlert = true;
});
```

`Reply(...).AsInteraction(...)` works too. Callback buttons, including generated Routes, are bound automatically without
mutating the original Message. A new **confirmed** opening replaces the previous one for the same group/user/chat;
different enum values and types are independent. Stale, unbound, foreign or uncheckable callbacks are rejected before
the action. Register `IInteractionRejectionHandler` for an application-localized rejection.

`Answer("Liked")` only acknowledges the button and displays a notification; it does not record a like. Call an
application service and check business permissions in the action as needed. See [answers to button presses](#answers-to-button-presses)
for acknowledgment modes and alerts.

Interaction uses the configured state storage and conversation locking; its distributed guarantees are no stronger than
those implementations. It does not authorize a business operation or replace Flow/TemporaryInput correlation. The binding
uses 29 ASCII bytes of callback data, leaving at most 35 UTF-8 bytes for the original route. See the
[Interaction guide](docs/interactions-and-system-messages.md#typed-card-groups-and-individual-openings).

## Forms and conversation state

For manual state management, limit each action with `[State]` and choose transitions with `EnterState`/`ExitState`:

```csharp
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;

public enum Signup { Name, Age }

public sealed class SignupController : BotController
{
    [Command("signup")]
    public IBotResult Start() => EnterState(Signup.Name, "What's your name?");

    [State(Signup.Name), Text]
    public IBotResult OnName(string text)
    {
        State.Set("name", text);
        return EnterState(Signup.Age, "How old are you?");
    }

    [State(Signup.Age), Text]
    [ValidateWith(typeof(AdultAgeValidator))]
    [OnValidationFailure(ValidationFeedback.Message)]
    public IBotResult OnAge([FromInput] int age) =>
        ExitState($"Thanks, {System.Net.WebUtility.HtmlEncode(State.Get<string>("name"))}! Age {age} accepted.");
}
```

This example uses `AdultAgeValidator` from the [validation section](#age-from-a-text-message). Register it with
`services.AddScoped<AdultAgeValidator>()`. An invalid format or age sends the configured feedback and keeps
`Signup.Age` current; only valid input reaches `OnAge` and exits the state.

States are kept in memory by default, so they are lost when the bot restarts and are not shared between instances.
To keep them in Redis, a database or anything else, implement `IStateStorage` (three methods: get, save with a time to live,
remove) and register it with `.UseStateStorage<MyStateStorage>()`. The library does not ship storage packages, so you
choose your own database and client.

Enum state identities include the full type and assembly, not just a short name such as `Signup.Name`.
**Existing persisted enum states require an explicit migration or reset**; string states are unchanged.
See the [enum-state migration](docs/runtime-consistency.md#typed-state-identity-breaking-storage-change) before deployment.

## Temporary input

`ITemporaryInput` temporarily opens a correlated input request without discarding the existing conversation data.
For example, ask a user to select Telegram users and process only the response to this opening:

```csharp
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramBotForge.Controllers;
using TelegramBotForge.Input;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

public sealed class SelectionView : View
{
    public Message Prompt() => Message().Paragraph("Select users.");
}

public sealed class SelectionController(ITemporaryInput input, SelectionView view) : BotController
{
    [Command("select")]
    public IBotResult Open() => input.Begin("select-users", TemporaryInputKind.Users,
        request => view.Prompt().RequestUsers("Select users",
            new KeyboardButtonRequestUsers(request.RequestId!.Value) { MaxQuantity = 5 }),
        new TemporaryInputOptions(TimeSpan.FromMinutes(5), "Selection expired."));

    [State("select-users"), UsersShared]
    public IBotResult Selected(UsersShared selection)
    {
        if (!input.TryMatch(out var request))
            return new MultiResult();

        State.Set("selectedUsers", selection.Users.Select(user => user.UserId).ToArray());
        return input.Complete(request.Id, "Selection saved.");
    }
}
```

Check application permissions and validate the selected users before saving them. `Begin` returns a result that must be
executed: delivery confirms the prompt and starts its lifetime. `TryMatch` verifies the user, chat, state, expiration
and Telegram request ID; `Complete` rechecks the response and closes the request. `Cancel` closes it by opening ID.
Closing restores the previous state and cleans up the old prompt and keyboard. `TemporaryInputKind.Location` and
`RequestLocation` are also supported, but location responses must explicitly reply to the current prompt because
Telegram supplies no request ID for them.

Commands and callbacks preserve the request by default. Configure them independently when beginning a request:

```csharp
var options = new TemporaryInputOptions(
    lifetime: TimeSpan.FromMinutes(15),
    cleanupText: "Input closed.",
    commands: TemporaryInputCommandPolicy.Cancel,
    callbacks: TemporaryInputCallbackPolicy.Cancel);
```

Pass `options` to `Begin`. With callback cancellation enabled, annotate a controller or action that should keep the
request instead of maintaining a list of callback strings:

```csharp
[PreserveTemporaryInput]
[Callback("selection-page:{page:int}")]
public IBotResult Page(int page) => Edit($"Page {page}");
```

The annotation does not extend the deadline, relax correlation or prevent explicit `Complete`/`Cancel`. Unknown or
rejected callbacks do not close the request. Expiration cleanup is performed on a later update, so use durable state
storage if requests must survive restarts. See the [temporary input guide](docs/temporary-input.md) for cancellation,
replacement, location correlation and state-storage details.

## Deleting processed input

Import `TelegramBotForge.Results` and wrap an ordinary or nullable `IBotResult` with `DeleteInput`:

```csharp
return result.DeleteInput();
return menu.DeleteInput(when: InputDeletionTiming.BeforeResponse);
return result.DeleteInput(messageIds: processedIds);
return result.DeleteInput(messageIds: processedIds, when: InputDeletionTiming.BeforeResponse);
```

Without `messageIds`, this deletes the original incoming message (text, location, contact or media), or **every source
message of the current album**. For a partially processed album, explicitly pass only the accepted items' source IDs
from `BotMedia.SourceMessageId`. The library does not decide which items your application accepted. An empty selection
deletes nothing; duplicate IDs are removed. All selected IDs must belong to this operation's incoming message or album;
an invalid ID rejects the wrapped operation before its response or deletions.

By default, `InputDeletionTiming.AfterResponse` deletes input only after the entire wrapped result succeeds, including
its `MultiResult` items, delivery observers and inner finalizers. A failed or cancelled response keeps the input.
`BeforeResponse` deletes input first and then attempts the response; a deletion failure prevents that response.

```csharp
[Text]
public IBotResult Accept(string text) =>
    Reply($"Saved: {System.Net.WebUtility.HtmlEncode(text)}").DeleteInput();
```

If `result` is null, `result.DeleteInput()` performs only deletion. On callbacks and other updates without a supported
incoming message, the default selection is empty: it never selects `CallbackQuery.Message`, an editor or another bot
message. Existing `DeleteMessage` behavior is unchanged.

Deletion uses the execution cancellation token. Telegram's specific "message to delete not found" error is treated as
success; other errors propagate. When the response is already delivered, a deletion failure exposes its confirmed
receipt through `MessageDeliveryException`; do not resend the response. Deletion adds no receipts or OnDelivered calls.
Register an acquired disposable resource immediately so it survives the entire operation, including deletion failures:

```csharp
Context.RegisterForDispose(lease);
return result.DeleteInput();
```

See [input deletion and lifecycle](docs/views.md#deleting-processed-input) and the
[partial album example](docs/stars-and-media.md#media-source-ids). The [operation lifetime](docs/operation-lifetime.md)
owns registered resources; `Finally` remains available for other result-specific completion logic.

## Telegram Stars

```csharp
builder.Services.AddTelegramBot(builder.Configuration)
    .AddStars(stars => stars
        .Product("premium_month", "Premium", "30 days of Premium", price: 100));
```

```csharp
[Callback("buy:{code}")]
public IBotResult Buy(string code) => Invoice(code);

[Paid("premium_month")]
public IBotResult OnPremium(StarsPayment payment) => Reply("⭐ Premium is active!");
```

The `OnPremium` example only sends a reply: activate the purchased feature in an application service before returning
the result. Use `StarsPayment.ChargeId` as an idempotency key where appropriate; the processed-payment marker and
your business transaction are separate effects. See [payment recovery guarantees](docs/delivery-guarantees.md).

The library checks every order before Telegram's 10-second deadline, ignores repeated payment notices, answers `/paysupport` and refunds with `Refund(chargeId)`. Load products from a database with `UseStarsProducts<T>()`.

For a provider with scoped dependencies, use `.UseStarsProducts<DatabaseStarsProducts>(ServiceLifetime.Scoped)`.
The existing no-argument registration stays singleton; transient registration is also supported, with one instance per
resolution. Invoice creation, checkout and payment handling use their operation's DI scope, with no price cache.
See [scoped Stars providers and media sources](docs/stars-and-media.md) for registration and album examples.

Repeated payment notices are recognized by their charge id, kept in memory for 30 days by default. In production, and
always with more than one instance, store them in your database: implement `IProcessedPayments` and register it with
`UseProcessedPayments<T>()`.

## Localization

```csharp
builder.Services.AddTelegramBot(builder.Configuration)
    .UseLocalization(options =>
    {
        options.DefaultCulture = "en";
        options.SupportedCultures = ["en", "ru", "ka"];
    });
```

Every update then runs in the user's language: `CultureInfo.CurrentUICulture` (and `CurrentCulture`) is set, so
`IStringLocalizer`, `.resx` resources and formatting work as in ASP.NET Core. The library doesn't pick a translation
system for you. By default the language is the one of the user's Telegram app. A language that isn't supported falls back to its
parent (`pt-br` → `pt`), then to the default. An action can take a `CultureInfo` parameter, and middleware can read `context.Culture`.

The selected culture also applies while executing results: service lookups such as Stars product descriptions,
`OnDelivered`, `Finally`, final state persistence and update-scope disposal all use that language, including on delivery
failure or cancellation. The previous culture is restored when processing finishes. `SetCurrentCulture = false`
changes only `CurrentUICulture`, preserving the caller's number/date formatting culture throughout.

When users pick a language in your bot, return it from your own resolver. `null` falls back to the Telegram language:

```csharp
public sealed class UserLanguageResolver(IUserRepository users) : IBotCultureResolver
{
    public async ValueTask<string?> GetLanguageAsync(BotContext context, CancellationToken ct) =>
        context.UserId is { } id ? (await users.FindAsync(id, ct))?.Language : null;
}

.UseCultureResolver<UserLanguageResolver>()
```

With `RegisterCommands()`, set `options.TranslateCommand = (description, culture) => ...` to register the `/` menu in
every supported language. The description is then a text or a resource key.

## Telegram usernames

`TelegramUsername` contains helpers for normalizing a username or displaying it with exactly one leading `@`:

```csharp
var username = TelegramUsername.NormalizeUsername(context.From?.Username);
var displayName = TelegramUsername.GetGreetingName(context.From?.Username);
```

Both return `null` for missing, whitespace-only or `@`-only input. Normalization trims surrounding whitespace and
removes all leading `@` characters while preserving case and the remaining characters. These methods return plain
strings; pass them through `Text` or another safe formatter when composing a message. They do not validate that a
username is allowed or exists, parse `t.me` links, or fall back to a first name or user ID. See the
[username guide](docs/telegram-username.md) for additional examples.

## Built-in messages

The library can send error, unknown-command, rate-limit, payment-declined and `/paysupport` responses. To configure
plain localized text without creating a View for each response, register application-provided functions and a service:

```csharp
bot.SystemMessages<ILocalizationService>(messages =>
{
    messages.Error(localization => localization.Get("Bot.Error"));
    messages.UnknownCommand(localization => localization.Get("Bot.UnknownCommand"));
    messages.RateLimit(localization => localization.Get("Bot.RateLimit"));
    messages.PaymentDeclined(localization => localization.Get("Bot.PaymentError"));
    messages.PaySupport(localization => localization.Get("Payment.Stars.Support"));
});

builder.Services.AddScoped<ILocalizationService, ApplicationLocalizationService>();
```

The interface, implementation and keys belong to the application. Only the needed function runs, resolving its
service in the current operation scope and using the already-selected culture; strings are treated as plain text, not
as resource keys or markup. They are not evaluated during registration. Empty Error or UnknownCommand suppresses that
optional message; empty RateLimit suppresses chat text but still acknowledges callbacks. PaymentDeclined and
PaySupport fall back to nonempty protocol-appropriate text. If a function fails, the failure is logged and the standard
text is used without recursively calling the configured Error function.

For richer formatting, derive from the relevant system View. An explicit application View takes precedence over a
configured function, which in turn takes precedence over the standard response:

```csharp
public sealed class MyUnknownCommandView : UnknownCommandView
{
    public override Message Content() => Message()
        .Paragraph("I don't know that one. Try /help.");
}
```

Some Telegram protocol responses, including payment-decline reasons, accept plain text only. See
[system message configuration](docs/interactions-and-system-messages.md#runtime-system-texts-through-di) for
precedence, empty results and fallback behavior.

## Configuration vs code

Settings that change between environments are in configuration, in the `TelegramBotConfiguration` section:

```json
{
  "TelegramBotConfiguration": {
    "Token": "from user secrets or an environment variable",
    "MaxGlobalConcurrency": 32,
    "MaxPendingDeletions": 100000,
    "MaxPendingDeletionMessageIds": 1000000,
    "FinalizationTimeout": "00:00:30",
    "RateLimit": { "Enabled": true, "MaxUpdates": 30, "PerSeconds": 60 },
    "FloodControl": { "GlobalPerSecond": 30, "PrivateChatPerSecond": 1, "PrivateChatBurst": 3, "GroupPerMinute": 20 },
    "Stars": { "PaySupportMessage": "Problems with a purchase? Write to @MyShopSupport." },
    "Logging": { "MinimumLevel": "Information" }
  }
}
```

`RateLimit` limits what users send to the bot. `FloodControl` (on by default) keeps what the bot sends under Telegram's
limits: new messages wait for their turn per chat and overall, so a busy bot or a broadcast doesn't get
`429 Too Many Requests`. If a 429 still comes, the request is repeated after the wait Telegram asks for
(`RetryCount`, `MaxRetryAfterSeconds`). Edits and button answers are not delayed.

`FinalizationTimeout` is a cooperative budget for result callbacks, final state persistence and delivery/input cleanup,
independent of main-operation cancellation. It also bounds how long payment rollback and broadcast `OnUnreachable`
are awaited, even when they ignore cancellation; late failures are observed and logged. Those cleanup operations must
own their dependencies until completion. It does not forcibly interrupt application work or DI/resource disposal.
Notification attempts use their policy's CompletionTimeout.
See [bounded finalization](docs/runtime-consistency.md#bounded-finalization).

Decisions your code relies on are set in code:

```csharp
builder.Services.AddTelegramBot(builder.Configuration)
    .AnswerModeCallbacks(CallbackAnswerMode.Manual) // actions answer buttons with Answer(...)
    .QueueBy(QueueKeyStrategy.ChatAndUser)       // users in a group don't wait for each other
    .KeepStateFor(TimeSpan.FromHours(6))         // unfinished forms expire
    .UseMiddleware<EnsureUserMiddleware>();
```

## Webhooks

Use webhooks when Telegram should POST updates to your ASP.NET Core application. Start with an ASP.NET Core project
(for example, `dotnet new web -n MyWebhookBot`) and add `TelegramBotForge.AspNetCore` with `dotnet add package`.
In `Program.cs`:

```csharp
using TelegramBotForge;
using TelegramBotForge.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddTelegramBot(builder.Configuration).UseWebhook();

var app = builder.Build();
app.MapTelegramBotWebhook();
app.Run();
```

`UseWebhook()` disables long polling and registers the configured webhook when the host starts.
`MapTelegramBotWebhook()` maps the receiving POST endpoint. By default it uses the path from `Webhook:Url`
or `/telegram/webhook`; if you pass a different route pattern, keep the public URL consistent with it.
Configure the public HTTPS URL and the secret header value:

```json
{
  "TelegramBotConfiguration": {
    "Webhook": {
      "Url": "https://bot.example.com/telegram/webhook",
      "SecretToken": "a-long-random-string"
    }
  }
}
```

Supply the bot token as in the [quick start](#quick-start), and make this URL reachable by Telegram.
When configured, `SecretToken` is checked against Telegram's `X-Telegram-Bot-Api-Secret-Token` header.
The endpoint returns 401 for a missing/wrong secret and 400 for an invalid update body.
HTTP 200 acknowledges the webhook request; it is not proof of successful business processing or durable storage.
See [delivery guarantees](#processing-and-delivery-guarantees) before relying on restart recovery.

## Broadcasts

`IBotMessageSender` from `TelegramBotForge.Results` sends structured `Views.Message` values from background jobs
and endpoints through the same delivery engine used by controllers:

```csharp
var receipt = await sender.SendAsync(chatId, newsMessage, ct);
receipt = await sender.EditAsync(receipt, updatedMessage, ct);
// Or edit by chat/message ID when there are no earlier associated media to track:
receipt = await sender.EditAsync(chatId, messageId, updatedMessage, ct);
```

Each call owns its DI scope and returns actual `MessageDelivery` IDs. Pass a previous receipt to track attached media
across edits. For preparation and a contextual View inside that scope, use a deferred factory:

```csharp
var receipt = await sender.SendAsync(chatId, async (context, token) =>
{
    var data = await context.Services.GetRequiredService<INewsService>().GetAsync(postId, token);
    context.Services.GetRequiredService<ViewData>().Set("news", data);
    return context.Services.GetRequiredService<NewsView>().News();
}, ct);
```

The factory orchestrates services/data; the View only builds Message. Do not capture a View from an expired update.
INewsService and NewsView are illustrative application types; newsMessage/updatedMessage above are already-built descriptions.
Background Context has no incoming Message, sender or loaded conversation state, and no incoming middleware runs.
See [deferred background screens](docs/runtime-consistency.md#deferred-background-screens) for Edit overloads and scope rules.

`IBotBroadcaster.SendAsync` accepts both `Message` and per-chat factories returning `ValueTask<Message?>`
(return `null` to skip); these overloads use the registered `IBotMessageSender`. `OnSent` receives the primary ID,
and `Message.OnDelivered` receives the complete receipt. Legacy `BotMessage` overloads remain available.
Broadcaster factories run before the per-send scope, and `OnSent` runs after it closes. They must not use that scope's
Context, contextual View or registered resources; use `Message.OnDelivered` for work that needs the delivery scope.

If a callback, finalizer or cleanup fails after confirmation, `IBotMessageSender` throws `MessageDeliveryException`:
its `Delivery` is the confirmed receipt, and `InnerExceptions` / `Flatten()` retain the original errors. Do not resend
that message. Broadcasts count such chats in `Sent` and record these errors separately in `PostDeliveryErrors`, including
`OnSent` failures. They never enter `Failed`, `Unreachable` or `Remaining`. `OnSent` is still attempted when an earlier
post-delivery callback failed. Cancellation after confirmation also keeps the chat sent; genuine sending failures
retain their existing retry behavior.

See [delivery lifecycle](docs/views.md#delivery-lifecycle) for finalization, automatic deletion and state callbacks.

Inject `IBotBroadcaster` anywhere (a background job, an admin action, an endpoint) to message many chats:

```csharp
var report = await broadcaster.SendAsync(
    await users.ActiveIdsAsync(ct),
    newsMessage,
    new BroadcastOptions
    {
        OnUnreachable = (chatId, ct) => users.MarkInactiveAsync(chatId, ct), // blocked the bot, deleted account, removed from group
        OnSent = (chatId, messageId, ct) => deliveries.RecordAsync(post.Id, chatId, ct),
        Progress = new Progress<BroadcastProgress>(p => logger.LogInformation("{Done}/{Total}", p.Done, p.Total))
    },
    ct);
```

It sends at 25 messages per second by default (Telegram allows about 30), so the bot can still answer users during
a broadcast. It never throws for one chat: the report has `Sent`, `Unreachable`, `Failed` (with the error) and `Skipped`.
Cancelling returns the report too. To resume, send again to `report.Remaining`; to survive a restart, record deliveries in
`OnSent` and leave those chats out next time. To send each user a message in their language, pass a function instead:
`SendAsync(ids, (chatId, ct) => RenderFor(chatId, ct))`. Return `null` to skip a chat.

## Durable notifications

Notifications add worker-managed attempts, leases and recovery to application-created jobs. The application owns job
creation, queue storage, business checks and screen data; the library supplies the worker and delivery lifecycle.
For example:

```csharp
using TelegramBotForge.Notifications;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

public sealed record LikeNotification(Guid Id);
public sealed record PreparedLike(long RecipientTelegramId, string SenderName);

public interface ILikeNotificationPreparation
{
    Task<PreparedLike?> PrepareAsync(Guid notificationId, CancellationToken ct);
}

[Notification(typeof(LikeNotification))]
[DeliveryPolicy("likes")]
public sealed class LikeNotificationController(
    ILikeNotificationPreparation preparation,
    LikeNotificationView view) : NotificationController
{
    public async Task<IBotResult?> Handle(LikeNotification notification, CancellationToken ct)
    {
        var data = await preparation.PrepareAsync(notification.Id, ct);
        if (data is null)
            return null;

        ViewData.Set("like", data);
        return Notify(data.RecipientTelegramId, view.Like);
    }
}

public sealed class LikeNotificationView : View
{
    public Message Like()
    {
        var data = ViewData.Get<PreparedLike>("like");
        return Message().Heading("You have a new like").Paragraph(Text.Bold(data.SenderName));
    }
}
```

`PrepareAsync` is an application service, not a library feature. Returning `null` skips and completes the job.
`Notify` describes one recipient and one deferred screen; it sends nothing until the result executes. It also accepts
screen methods returning `Task<Message>` or `ValueTask<Message>`. Each attempt has its own DI scope, `Context`,
`ViewData` and resource lifetime. It does not run incoming-update middleware or invent a sender; at screen execution
`Context.ChatId` is the explicit recipient.

Register the application service and a scoped queue adapter, then choose a policy:

```csharp
builder.Services.AddScoped<ILikeNotificationPreparation, LikeNotificationPreparation>();
builder.Services.AddScoped<INotificationQueue<LikeNotification>, LikeNotificationQueue>();

bot.Notifications(options =>
{
    options.Policy("likes", policy =>
    {
        policy.PollInterval = TimeSpan.FromSeconds(2);
        policy.BatchSize = 10;
        policy.LeaseDuration = TimeSpan.FromMinutes(5);
        policy.MaxAttempts = 5;
        policy.InitialRetryDelay = TimeSpan.FromSeconds(5);
        policy.MaxRetryDelay = TimeSpan.FromHours(1);
        policy.UnknownDelivery = UnknownDeliveryPolicy.Hold;
    });
});
```

`LikeNotificationPreparation` and `LikeNotificationQueue` are application implementations. The queue implements
`INotificationQueue<T>.TakeAsync` and returns an owned `INotificationLease<T>` with the payload, attempt number,
progress and any confirmed `MessageDelivery`. The adapter durably verifies lease ownership on every change, supports
renewal and recovers expired claims. No specific database, broker or enqueue mechanism is required. Handler uniqueness,
signatures, policies and queue registrations are checked at startup.

| Situation | Recovery behavior |
| --- | --- |
| Preparation has not started sending | A new attempt can prepare again, subject to the policy and attempt limit. |
| Delivery is confirmed and its receipt is saved | Complete the job without sending again, including after restart. |
| Sending began but no complete receipt is available | `Hold` stops automatic delivery; `Retry` accepts the risk of duplicates. |
| Only part of a multi-message screen was delivered | Treat the outcome as uncertain; a retry can duplicate individual parts. |
| A post-delivery callback or finalizer fails | Keep the confirmed receipt and do not resend the message. |

The worker renews the lease, classifies failures, respects Telegram's `RetryAfter`, and records a diagnosable failure
when attempts are exhausted. A confirmation is persisted before optional delivery callbacks; on storage errors the
worker retries persistence, not a known successful send. Telegram cannot guarantee exactly-once delivery: a process can
fail after Telegram accepts a request but before confirmation is stored. `Hold` may leave an undelivered message without
automatic retry; `Retry` may duplicate it. Restart recovery depends on the adapter's durable storage and correct lease
fencing; an in-memory adapter cannot survive a restart. See the [notification guide](docs/notifications.md) for the
complete lease contract, recovery scenarios, configuration and an illustrative Aura adapter.

## Monitoring

**Metrics and traces.** The library publishes OpenTelemetry-compatible metrics and traces through .NET's built-in
`Meter` and `ActivitySource`, both named `TelegramBotForge`. Nothing is recorded until you listen:

```csharp
using TelegramBotForge.Telemetry;

builder.Services.AddOpenTelemetry()
    .WithMetrics(m => m.AddMeter(BotTelemetry.MeterName).AddPrometheusExporter())
    .WithTracing(t => t.AddSource(BotTelemetry.ActivitySourceName).AddOtlpExporter());
```

| Metric | What it shows |
|---|---|
| `telegrambot.updates` | Processed updates by `update.type` and `outcome` (handled, ignored, failed) |
| `telegrambot.update.duration` | Seconds to process an update and send the answer, by action |
| `telegrambot.api.requests` / `.api.duration` | Bot API calls by method and outcome (ok or the error code) |
| `telegrambot.floodcontrol.wait` | How long messages waited for Telegram's limits |
| `telegrambot.broadcast.messages` | Broadcast messages by outcome |
| `telegrambot.queue.length` | Updates waiting to be processed |
| `telegrambot.deletions.pending` / `.deletions.oldest.age` | Pending deletion receipts, including the active attempt, and the oldest receipt's age in seconds |
| `telegrambot.deletions.delay` / `.deletions` | Lateness relative to the deletion deadline, and receipt counts by outcome, including rejected or abandoned work |
| `telegrambot.deletions.message_ids.pending` / `.deletions.payload.bytes` | Retained message IDs and their payload bytes; object/queue overhead is additional |
| `telegrambot.memory.managed` / `.memory.working_set` | Process managed-heap and resident-memory bytes, including other application components |

The example uses OpenTelemetry configuration/exporter packages chosen by the application; TelegramBotForge itself
publishes instruments through .NET diagnostics and does not install an exporter.

Each update is a `telegram.update` trace with a child span for every Bot API call, so a slow answer shows where the time went.

For delayed deletion, alert on rejected schedules, growing pending counts and rising deadline lateness. Receipt/ID
limits bound the scheduler's retained work, not the whole process heap. Choose limits using representative message
sizes, expiry horizons and measured deletion throughput; see [load testing and capacity](docs/load-testing.md).

**Health check** (`TelegramBotForge.AspNetCore`):

```csharp
builder.Services.AddHealthChecks().AddTelegramBot();
app.MapHealthChecks("/health");
```

It is unhealthy when Telegram rejects the token, the webhook could not be registered, or Telegram cannot be reached, and
degraded when another process polls with the same token or Telegram reports webhook delivery errors. Telegram is asked
at most every 30 seconds.

## Running several instances

Inside one process, the updates of a conversation are processed one at a time and in order. With webhooks behind a
load balancer, two instances can receive updates of the same chat at the same moment: answers can arrive out of order,
and conversation state written by one can be overwritten by the other. (Long polling always runs as a single
instance, because Telegram gives updates to only one poller.)

Give the bot a distributed lock, for example in Redis, and every update of a conversation runs inside it:

```csharp
.UseConversationLock<RedisConversationLock>()   // implements IConversationLock; an example is in its XML docs
```

The conversation state then needs shared storage too (`UseStateStorage<T>()`), and so does payment
de-duplication (`UseProcessedPayments<T>()`). Checks before payment don't take the lock, because Telegram allows them
only 10 seconds.

## Testing

```
dotnet add package TelegramBotForge.Testing
```

`BotTestHost` runs your real controllers, views, middleware, filters, state and payments against a fake Telegram client.
It works with any test framework. The example below uses xUnit and assumes that the application's controllers
implement the welcome screen, catalog menu and purchase routes shown in the test:

```csharp
[Fact]
public async Task Catalog_opens_from_the_menu()
{
    await using var bot = BotTestHost.Create<StartController>(
        services => services.AddSingleton<IProducts, FakeProducts>(),
        bot => bot.AddStars(stars => stars.Product("premium", "Premium", "30 days", price: 100)));
    var user = bot.PrivateChat(languageCode: "en");

    Assert.Equal("Welcome!", (await user.SendText("/start")).Text);

    await user.PressButton("🛒 Catalog");            // by its label, on the newest message that has it
    Assert.Contains("Page 1", user.LastMessage!.Text);

    await user.SendCallback("buy:premium");
    var payment = await user.PayInvoice();           // the check before payment, then the payment
    Assert.True(payment.Accepted);
}
```

Each call returns when the bot has answered, with the requests it made (`Text`, `Texts`, `Of<SendInvoiceRequest>()`,
`CallbackAnswer`, `InlineAnswer`…). Besides text and buttons, a `TestChat` can `SendContact`, `SendAlbum`, `EditText`,
`SendInlineQuery`, `BlockBot`/`UnblockBot` and, in a group, `AddBot`/`RemoveBot`. `user.Messages` shows the chat as it looks after edits and deletes. To simulate Telegram errors,
use `bot.Telegram.Handle<SendMessageRequest>(_ => throw new ApiRequestException("Forbidden: bot was blocked by the user", 403))`.

## Troubleshooting

| Symptom | What to check |
|---|---|
| Startup reports several route or binding errors | Read the complete startup diagnostics. Resolve duplicate routes, unknown placeholders and parameters with no unambiguous input/service source. |
| A controller or application service is not found | Keep controllers in the application assembly or add their assembly explicitly; register application services in DI. The sample service interfaces are not library implementations. |
| `Answer("Saved!")` shows no text | Ordinary callbacks are acknowledged immediately by default. Use `CallbackAnswerMode.Manual` when the action must choose its acknowledgment text. |
| A button invokes an old screen | Bind the card with Interaction and require the matching interaction on its actions. Ordinary callback routes alone do not expire old buttons. |
| A View cannot find a ViewData key | Prepare that key during the current operation before building the screen. ViewData from a previous update is not restored. |
| Conversation state or payment deduplication disappears after a restart | Replace the default in-memory adapters with application-owned durable stores. A shared lock alone does not persist data. |
| An exception occurs after a visible successful send | Inspect `MessageDeliveryException.Delivery` or `BroadcastReport.PostDeliveryErrors`; reconcile follow-up work without blindly resending. |
| A delivered message remains after `DeleteAfter` | Check scheduler capacity errors and deletion metrics/logs. Schedules are volatile, and a failed deletion is logged without automatic retry. |

For failure-by-failure behavior, use the [delivery matrix](docs/delivery-guarantees.md). For step navigation, input
correlation or notification leases, follow the corresponding guide in the [documentation map](docs/README.md).

## Migration

- Replace `AckCallbacks(CallbackAckMode.Manual)` with `AnswerModeCallbacks(CallbackAnswerMode.Manual)`; the answer behavior is unchanged.
- Replace legacy `View<T>`, `Build`/`Render` and view interfaces with scoped `View` classes whose methods return
  `Message`. Prepare values in the controller's `ViewData`, then choose `Reply` or `Edit`; see the
  [View migration guide](docs/views.md#migration).
- Use `Complete = true` to mark a final Flow step. Transitions and screens are still explicit.
- Existing persisted enum state names need a [migration or reset](docs/runtime-consistency.md#typed-state-identity-breaking-storage-change)
  because their identity now includes the full type and assembly.
- Register an acquired resource with `Context.RegisterForDispose` or `IBotOperationLifetime` instead of passing a
  disposal callback through DTOs and Views. Keep separate business `OnDelivered` logic; see the
  [resource migration example](docs/operation-lifetime.md#aura-migration-example).
- New notification recovery guarantees require a queue adapter that persists sending state and confirmed receipts,
  verifies and renews leases, and supports hold/failure outcomes. Existing application queues are not migrated
  automatically; see the [adapter example](docs/notifications.md#aura-adapter-example).

## Roadmap

Not supported yet, planned in this order:

- **Mini Apps**: validate the `initData` a Mini App sends to your backend (Telegram's HMAC signature and its age) in
  TelegramBotForge.AspNetCore, and give the endpoint the verified user. Handle `web_app_data` from a Mini App's
  `sendData` with a route.
- **Admin features** for group bots: `[JoinRequest]` with approve and decline results, `[UserJoined]` and `[UserLeft]`,
  results to ban, mute (restrict) and unban members and to pin messages, and a `[ChatAdmin]` condition that checks the
  user is an administrator of the group (cached).
- **Form timeouts**: remind or reset a user who leaves a form unfinished, instead of the state expiring silently.
- **Faster actions**: call actions through compiled delegates instead of reflection.
- **A documentation site**, with one page per topic.

Not planned: storage packages (implement `IStateStorage` and `IProcessedPayments` for your database), a translation
system (use `.resx` or `IStringLocalizer` with `UseLocalization`), and a general-purpose calendar/cron scheduler (use
Quartz.NET or Hangfire). [Notifications](docs/notifications.md) already process application-created durable jobs;
`IBotMessageSender`/`IBotBroadcaster` remain available for explicitly scheduled delivery.

## Contributing

See the [architecture and structural review](docs/architecture.md) for package boundaries, validation commands and
prioritized follow-ups. Use the [documentation map](docs/README.md) when updating examples and migration notes.

Each package lists its public API in `PublicAPI.Shipped.txt`. A change to the public API makes the build fail until it is
added to `PublicAPI.Unshipped.txt` (the IDE offers the fix, or run
`dotnet format analyzers --diagnostics RS0016`), so API changes are always deliberate and visible in review.
When a version is released, move its lines to `PublicAPI.Shipped.txt` and describe it in [CHANGELOG.md](CHANGELOG.md).

## License

[MIT](https://github.com/VAXA99/TelegramBotForge/blob/main/LICENSE)
