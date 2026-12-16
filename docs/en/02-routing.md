# Routing

[Docs](../README.md) · **English** · [Русский](../ru/02-routing.md)

An **action** is a public controller method with a route attribute. The router picks one action per update and
fills its parameters.

- [Commands](#commands) · [The "/" menu](#the--menu) · [Command arguments](#command-arguments)
- [Buttons (callbacks)](#buttons-callbacks) · [Callback prefix](#callback-prefix) · [Typed callback links](#typed-callback-links)
- [Text](#text) · [Reply-keyboard buttons](#reply-keyboard-buttons) · [Patterns](#patterns)
- [Media and albums](#media-and-albums) · [Location, contact, users](#location-contact-users)
- [Deep links](#deep-links) · [Edited messages](#edited-messages) · [Inline mode](#inline-mode)
- [Bot blocked, added to a group](#bot-blocked-added-to-a-group)
- [Only in some chats](#only-in-some-chats) · [Only in a private chat](#only-in-a-private-chat)
- [Action parameters](#action-parameters) · [Several routes on one action](#several-routes-on-one-action)
- [Your own route](#your-own-route) · [Startup checks](#startup-checks)

## Commands

```csharp
[Command("help")]
public IBotResult Help() => Reply("I can show your profile: /profile");
```

Matches `/help` and `/help@YourBot`, but not `/help@OtherBot`.

## The "/" menu

```csharp
[Command("profile", Description = "My profile", Order = 1)]
public IBotResult Profile() => ...

[Command("help", Description = "What I can do", Order = 2)]
public IBotResult Help() => ...
```

```csharp
bot.RegisterCommands();
```

At startup the menu is set from code. Commands without `Description` stay hidden. `Order` sorts the menu.
A command limited with `[ChatType(ChatType.Private)]` appears only in the private-chat menu.
With [localization](09-localization.md#translated-command-menu) the description can be a resource key.

## Command arguments

```csharp
[Command("start")]
public IBotResult Start(string? args) => Reply(args is null ? "Welcome!" : $"Code: {args}");

[Command("ban")]
public IBotResult Ban(string[] args) => ...   // "/ban 42 spam" → ["42", "spam"]
```

## Buttons (callbacks)

```csharp
[Callback("product:{id:int}")]
public IBotResult Product(int id) => Edit(view.Product());
```

```csharp
Buttons.Callback("Phone", "product:42")
```

Placeholders: `{name}`, `{name:int}`, `{name:long}`. The parameter type does the conversion (`int`, `long`, `Guid`,
`bool`, enums, `decimal`…). Callback data is limited to 64 bytes.

## Callback prefix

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

The prefix is added to callbacks only, literally (write `:` yourself). Commands are not changed.

## Typed callback links

With `TelegramBotForge.Generators` every controller gets a `...Routes` class, so a View never types callback strings:

```csharp
[UpdateMapping("shop:")]
public sealed class ShopController : BotController
{
    [Callback("product:{id:int}")]
    public IBotResult Product(int id) => ...
}

// in a View
Buttons.Action("Phone", ShopRoutes.Product(42))     // "shop:product:42"
```

A wrong type or a renamed action breaks the build. See [Generators](13-generators.md#typed-callback-links).

## Text

```csharp
[Text]
public IBotResult Echo(string text) => Reply($"You wrote: {text}");
```

Any message text that is not a command.

## Reply-keyboard buttons

A reply-keyboard button sends its label as text. `[ButtonText]` catches it, also in the middle of a form:

```csharp
[ButtonText("🛒 Catalog", "🛒 Каталог")]
public IBotResult Catalog() => Reply(view.Catalog());
```

## Patterns

```csharp
[Regex(@"^(?<amount>\d+(\.\d+)?)\s*(?<currency>usd|eur)$", IgnoreCase = true)]
public IBotResult Convert(decimal amount, string currency) => ...   // "12.5 usd"
```

Named groups become parameters.

## Media and albums

```csharp
[Media(MediaType.Photo)]
public IBotResult Photo(BotMedia photo) => Reply($"Photo {photo.Width}×{photo.Height}");

[Media]                                     // any photo, video, document, voice…
public IBotResult File(BotMedia file) => ...

[Album]                                     // several photos sent together: one call
public IBotResult Album(IReadOnlyList<BotMedia> items) => Reply($"Got {items.Count} files");
```

Album items that arrive less than `AlbumWaitMilliseconds` (500) apart are collected. Without an `[Album]` action each
item goes to `[Media]` separately. Downloading files: [Payments and media](10-payments-and-media.md#download-a-file).

## Location, contact, users

```csharp
[Location]
public IBotResult Where(Location location) => ...

[Contact(OwnOnly = true)]                   // only the user's own number from a "share phone" button
public IBotResult Phone(Contact contact) => ...

[UsersShared]
public IBotResult Picked(UsersShared shared) => ...
```

The buttons that request them: `RequestLocation`, `RequestContact`, `RequestUsers` in [Views](03-views.md#reply-keyboards).

## Deep links

`https://t.me/YourBot?start=ref42` arrives as `/start ref42`. A typed route:

```csharp
[DeepLink("ref{inviter:long}")]
public IBotResult Invited(long inviter) => Reply($"Invited by {inviter}");

[Command("start")]                          // everything else
public IBotResult Start() => Reply("Welcome!");
```

Build links without hard-coding the bot name:

```csharp
public sealed class InviteController(IBotDeepLinks links) : BotController
{
    [Command("invite")]
    public async Task<IBotResult> Invite(CancellationToken ct) =>
        Reply(await links.CreateAsync($"ref{Context.UserId}", ct: ct));   // https://t.me/YourBot?start=ref42
}
```

Payload: 1–64 characters of `A-Z a-z 0-9 _ -`. A `Guid` fits as `ShortId.Encode(id)` (22 characters); a `Guid`
parameter accepts it directly.

## Edited messages

```csharp
[EditedText]
public IBotResult Edited(string text) => Reply($"Now it says: {text}");
```

Without such an action, edits are ignored: editing `/start` never runs it again.

## Inline mode

Turn it on in @BotFather (`/setinline`), then:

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

## Bot blocked, added to a group

```csharp
[BotBlocked]
public Task Blocked() => users.SetActiveAsync(Context.UserId!.Value, false);

[BotUnblocked]
public Task Unblocked() => users.SetActiveAsync(Context.UserId!.Value, true);

[AddedToChat]
public IBotResult Added() => Reply("Hi! Send /help.");
```

`[RemovedFromChat]` is the opposite of `[AddedToChat]`.

## Only in some chats

```csharp
[Command("where"), ChatType(ChatType.Private)]
public IBotResult InPrivate() => Reply("This is our private chat");

[Command("where"), ChatType(ChatType.Group, ChatType.Supergroup)]
public IBotResult InGroup() => Reply("This is a group");
```

`[ChatType]` is part of the route: in other chats the router tries the next action.

## Only in a private chat

```csharp
[RequirePrivateChat(Message = "Open a private chat with me.")]
[Callback("matches:open")]
public IBotResult Matches() => ...
```

Unlike `[ChatType]`, it refuses with a message (an alert for a button) and does not try other actions. It can be put on
a whole controller. Global defaults: `TelegramBotConfiguration:RequirePrivateChat`; a localized refusal: implement
`IPrivateChatRejectionHandler`.

## Action parameters

Besides route values an action can take the update and any service:

```csharp
[Callback("order:{id:int}")]
public async Task<IBotResult> Order(
    int id,                       // from the route
    CallbackQuery callback,       // from the update: BotContext, Message, User, Chat, CancellationToken…
    IOrders orders,               // a service; [FromServices] is optional
    CancellationToken ct) => ...
```

Parameters can also be [loaded by a binder](07-validation.md#load-an-object-by-route-id) (an `OwnedDevice` from `{id}`)
or [handed over by a validator](07-validation.md#pass-the-found-object-to-the-action).

## Several routes on one action

```csharp
[Command("catalog")]
[Callback("catalog:{page:int}")]
public IBotResult Catalog(int page = 1) => ...
```

A placeholder that only some routes have needs a default value.

## Your own route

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

Priorities: commands and buttons 100, `[Regex]` 30, media 20–30, text 10; `[State]` adds 50. To narrow an existing
route instead, derive from `BotConstraintAttribute` (like `[ChatType]`).

## Startup checks

Duplicate routes, unknown placeholders, parameters without a source, missing loaders or binders stop the bot at
startup with the full list of problems, so they never surface in production.

With `TelegramBotForge.Generators` most of these are build errors instead: callback routes, `Ask` answers, flow steps
and screens, loaders and binders. See [all diagnostics](13-generators.md#all-diagnostics).
