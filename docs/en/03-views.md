# Views

[Docs](../README.md) · **English** · [Русский](../ru/03-views.md)

A View is a class whose public methods return a `Message`: a description of one screen. A View only draws; it does
not call services or send anything. The controller prepares data in `ViewData` and returns `Reply(...)` or `Edit(...)`.

- [A screen](#a-screen) · [Text and formatting](#text-and-formatting) · [Buttons](#buttons) · [Button styles and icons](#button-styles-and-icons)
- [Custom emoji: BotEmoji](#custom-emoji-botemoji) · [Lists of buttons](#lists-of-buttons) · [Pages](#pages)
- [Tables, details, links](#tables-details-links) · [Reusable parts](#reusable-parts) · [Media](#media)
- [Reply keyboards](#reply-keyboards) · [Rich messages](#rich-messages) · [Raw HTML](#raw-html)
- [ViewData](#viewdata) · [Typed ViewData](#typed-viewdata) · [Load data automatically: Needs](#load-data-automatically-needs)
- [Translations in a View](#translations-in-a-view) · [Validation errors on a screen](#validation-errors-on-a-screen)
- [Default texts](#default-texts) · [Rules for screen methods](#rules-for-screen-methods)

## A screen

```csharp
public sealed class MenuView : View
{
    public Message Start() => Message()
        .Heading("Main menu")
        .Paragraph("Choose an action")
        .Row(Buttons.Callback("Profile", "profile"), Buttons.Callback("Help", "help"));
}

public sealed class MenuController(MenuView view) : BotController
{
    [Command("start"), Callback("menu")]
    public IBotResult Start() => Edit(view.Start());
}
```

Several screens of one area live in one View. Views are scoped: one instance per update.

## Text and formatting

Strings are always escaped: `<b>` from a user stays `<b>`. Formatting is explicit:

<!-- csharp: string[] tags; -->
```csharp
Message()
    .Heading("Order #42")
    .Paragraph(Text.Concat(Text.Bold("Status: "), "paid"))
    .Paragraph(Text.Italic("Thanks!"))
    .Space()
    .Paragraph(Text.Code("PROMO-2026"))
    .Paragraph(Text.Link("Terms", "https://example.com/terms"))
    .Paragraph(Text.Join(", ", tags.Select(Text.Plain)));
```

`Text`: `Bold`, `Italic`, `Underline`, `Strike`, `Code`, `Preformatted`, `Link`, `Emoji`, `Concat`, `Join`, `Plain`.

## Buttons

<!-- csharp: [UpdateMapping("device:")] class DeviceController : BotController { [Callback("open:{id:int}")] public void Open(int id) { } } string accessKey; -->
```csharp
.Row(Buttons.Callback("Delete", "device:delete:7"))                 // a callback
.Row(Buttons.Action("Open", DeviceRoutes.Open(7)))                  // a typed callback link (generator)
.Row(Buttons.Url("Website", "https://example.com"))
.Row(Buttons.Copy("Copy key", accessKey))                           // copies text to the clipboard
```

A row holds up to 8 buttons, a message up to 100.

## Button styles and icons

```csharp
Buttons.Callback("Pay", "pay").Style(ButtonStyle.Primary)          // Default, Primary, Success, Danger
Buttons.Callback("Back", "menu").Icon(Emojis.Back)                  // custom emoji before the label
Buttons.Callback("Premium", "premium").Icon(Emojis.Star, EmojiPosition.After)   // rich messages only
Buttons.Callback("x", "rate").Label(Text.Concat("Rate ", Text.Emoji(Emojis.Star)))
```

## Custom emoji: BotEmoji

Declare each custom emoji once, with its fallback for clients that cannot show it:

```csharp
public static class Emojis
{
    public static readonly BotEmoji Back = new("5352759161945867747", "⬅️");
    public static readonly BotEmoji Star = new("5368324170671202286", "⭐");

    [DuplicateEmoji]                                 // the same id on purpose
    public static readonly BotEmoji Rating = new("5368324170671202286", "⭐");
}
```

```csharp
Message()
    .Heading(Emojis.Star, "Premium")
    .Paragraph(Emojis.Star, "30 days")
    .Paragraph(Text.Concat("Price: 100 ", Emojis.Star))     // BotEmoji converts to Text
    .Row(Buttons.Callback("Back", "menu").Icon(Emojis.Back));
```

At startup a warning lists ids declared twice without `[DuplicateEmoji]`. Turn it off with
`bot.AllowDuplicateEmoji()`.

## Lists of buttons

<!-- csharp: IReadOnlyList<Device> devices; IReadOnlyList<(string Code, string Name)> plans; -->
```csharp
Message()
    .Heading("Your devices")
    .Buttons(devices, d => Buttons.Callback(d.Name, $"device:{d.Id}"))           // one per row
    .Buttons(plans, p => Buttons.Callback(p.Name, $"plan:{p.Code}"), perRow: 2);
```

## Pages

```csharp
public Message Products()
{
    var products = ViewData.Get<IReadOnlyList<Product>>();
    var page = ViewData.Get<CatalogPage>().Number;
    return Message().Heading("Catalog")
        .Page(products, page, pageSize: 5,
            (body, visible, info) => body.Buttons(visible, p => Buttons.Callback(p.Name, $"product:{p.Id}")),
            number => $"catalog:{number}");
}
```

`Page` slices the list and adds a navigation row. Only a row, without slicing: `.Pagination(page, totalPages, route)`.
Change the look per call, per View (`ConfigurePagination`) or for the whole bot:

```csharp
bot.ConfigureViews(d => d.Pagination(p => p.Style(PaginationStyle.Numbered).Previous("‹").Next("›")));
```

## Tables, details, links

```csharp
Message()
    .Table(t => t.Field("Plan", "Premium").Field("Until", "1 May"))
    .Table(t => t.Row("Device", "Traffic").Row("Phone", "1.2 GB"))
    .Details("How it works", body => body.Paragraph("..."))
    .Link("Open the website", "https://example.com");
```

## Reusable parts

A component is a function that appends to a message:

```csharp
public static class PriceTag
{
    public static Message Append(Message body, Plan plan) => body
        .Paragraph(Text.Concat(Text.Bold(plan.Name), $" — {plan.Price} ⭐"));
}

Message().Heading("Plans").Component(body => PriceTag.Append(body, plan));
```

## Media

<!-- csharp: Product product; string[] photos; -->
```csharp
Message()
    .Photo(MediaFile.FromFileId(MediaType.Photo, product.PhotoId))
    .Heading(product.Name);

Message().Slideshow(photos.Select(id => MediaFile.FromFileId(MediaType.Photo, id)));
Message().Video(MediaFile.FromUrl(MediaType.Video, "https://example.com/intro.mp4"));
```

`MediaFile.FromFileId`, `FromUrl`, `FromPath`, `From(BotMedia)`. For a document, voice or sticker use
`ReplyMedia(...)` in the controller ([Results](04-results.md#media)).

## Reply keyboards

```csharp
Message().Paragraph("Share your phone").RequestContact("📱 Share");
Message().Paragraph("Where are you?").RequestLocation("📍 Send location");
Message().Paragraph("Pick friends").RequestUsers("Choose", new KeyboardButtonRequestUsers(1) { MaxQuantity = 5 });
Message().Paragraph("Menu").ReplyButtons(["🛒 Catalog", "👤 Profile"], perRow: 2);
Message().Paragraph("Done").RemoveKeyboard();
```

A reply keyboard cannot be mixed with inline buttons, and `Edit` accepts only inline buttons.

## Rich messages

Rich mode embeds photos, tables and collapsible sections into one message and allows disabled buttons:

```csharp
[View(Rich = true)]
public sealed class ProfileView : View
{
    public Message Card() => Message()
        .Slideshow(ViewData.Get<ProfilePhotos>().Items)
        .Heading(ViewData.Get<Profile>().Name)
        .Row(Buttons.Callback("Sold out", "noop").Disabled());

    [Standard]                                   // one screen in the ordinary mode
    public Message Short() => Message().Paragraph("...");
}
```

In standard mode (the default) media is sent as separate messages above the text.

## Raw HTML

```csharp
Message().RawHtml("<b>trusted</b> markup");
```

Only for markup you wrote. Never put user text here.

## ViewData

`ViewData` carries values from the controller to the View within one update:

```csharp
// controller
ViewData.Set("plans", plans);
return Edit(view.Plans());
```

```csharp
// view
var plans = ViewData.Get<IReadOnlyList<Plan>>("plans");
```

`TryGet` returns `false` instead of throwing. The next update starts with empty ViewData.

## Typed ViewData

The key is the type, so a typo or a type mismatch becomes a compile error:

```csharp
public sealed record PaidUntil(DateTimeOffset? Value);

// controller
ViewData.Set(new PaidUntil(subscription.PaidUntil));

// view
var until = ViewData.Get<PaidUntil>().Value;
if (ViewData.TryGet<Discount>(out var discount)) { ... }
if (ViewData.Has<Trial>()) { ... }
```

A missing value names the type and the screen: `ViewData of type PaidUntil was not prepared for SubscriptionView.Paid`.
The type is matched exactly: write `Set<IReadOnlyList<Plan>>(plans)` when the View reads the interface.

## Load data automatically: Needs

When many screens need the same object, load it once per update with a loader:

```csharp
public sealed class AccountLoader(IAccounts accounts) : IViewDataLoader<Account>
{
    public Task<Account> LoadAsync(BotContext context, CancellationToken ct) =>
        accounts.GetAsync(context.UserId!.Value, ct);
}

[Needs<Account>]                                  // on the controller or on one action
public sealed class ProfileController(ProfileView view) : BotController
{
    [Command("profile")]
    public IBotResult Open() => Reply(view.Card());   // ViewData.Get<Account>() works in the View
}
```

- The loader is found in the controller's assembly (exactly one implementation) or registered with
  `bot.AddViewDataLoader<AccountLoader>()`.
- Several `[Needs]` load in parallel, before the action. A value the action sets itself wins.
- A missing loader is a startup error.

## Translations in a View

`Strings` is available in every View and controller:

```csharp
Message()
    .Heading(Strings.Get("Profile.Title"))
    .Paragraph(Strings.Format("Profile.Devices", devices.Count))
    .Paragraph(Strings.Plural("Days", daysLeft))
    .Paragraph($"{Strings.Get("Profile.Since")}: {Strings.Date(account.CreatedAt)}")
    .Paragraph($"{Strings.Get("Device.Seen")}: {Strings.Ago(device.LastSeen)}")
    .Paragraph(Strings.FileSize(device.TrafficBytes));          // "1.2 GB"
```

Details: [Localization](09-localization.md#strings).

## Validation errors on a screen

```csharp
public Message AskAge() => Message()
    .Heading("How old are you?")
    .ValidationErrors(Context.Validation);            // adds the errors of this update, if any
```

See [Validation](07-validation.md#show-errors-on-your-own-screen).

## Default texts

```csharp
bot.ConfigureViews(d =>
{
    d.CancelText = "✖ Cancel";                      // the Cancel button of Ask
    d.Pagination(p => p.Previous("‹").Next("›"));
});
```

## Rules for screen methods

- A screen is a **public** method returning `Message`, `Task<Message>` or `ValueTask<Message>`; names are unique in a View.
- Call `Message()` in the screen method itself. A private helper receives the message and returns it:

```csharp
public Message Card() => AddFooter(Message().Heading("Card"));      // correct
private static Message AddFooter(Message m) => m.Paragraph("Footer");

private Message Header() => Message().Heading("x");                 // BOTF001: build error
```

- Views don't call services: load data in the controller or with `[Needs<T>]`.
- `Context` in a View is for reading (user, culture, validation), not for sending.
