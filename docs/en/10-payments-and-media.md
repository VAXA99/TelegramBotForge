# Payments and media

[Docs](../README.md) · **English** · [Русский](../ru/10-payments-and-media.md)

- [Sell for Stars](#sell-for-stars) · [Check before payment](#check-before-payment) · [After payment](#after-payment)
- [Products from a database](#products-from-a-database) · [Price changes: Revision](#price-changes-revision)
- [Refunds](#refunds) · [/paysupport](#paysupport) · [Repeated payment notices](#repeated-payment-notices)
- [Incoming files](#incoming-files) · [Download a file](#download-a-file) · [Send a file](#send-a-file) · [Delete accepted album items](#delete-accepted-album-items)

## Sell for Stars

```csharp
bot.AddStars(stars => stars
    .Product("premium_month", "Premium", "30 days of Premium", price: 100)
    .Product("premium_year", "Premium", "365 days of Premium", price: 1000));
```

<!-- csharp: ISubscriptions subscriptions; -->
```csharp
[Callback("buy:{code}")]
public IBotResult Buy(string code) => Invoice(code);

[Paid("premium_month")]
public async Task<IBotResult> Paid(StarsPayment payment, CancellationToken ct)
{
    await subscriptions.ExtendAsync(payment.UserId, days: 30, payment.ChargeId, ct);
    return Reply("⭐ Premium is active!");
}
```

The library checks every order before Telegram's 10-second deadline (the product still exists and the price is the same)
and accepts it.

## Check before payment

Add your own rule with `[PreCheckout]`:

```csharp
[PreCheckout("premium_month")]
public async Task<IBotResult> Check(StarsOrder order, CancellationToken ct) =>
    await subscriptions.CanBuyAsync(order.UserId, ct)
        ? AcceptCheckout()
        : DeclineCheckout("You already have a lifetime plan.");
```

`StarsOrder`: `Product`, `UserId`, `OrderId`, `InvoicePayload`, `Currency`, `TotalAmount`. An exception declines the
order with the [error text](08-pipeline.md#error-texts); `Context.Deadline` shows how much time is left.

## After payment

`[Paid]` without a code catches every product. `StarsPayment`: `ProductCode`, `Product` (null if removed), `UserId`,
`Amount`, `ChargeId`, `OrderId`, `InvoicePayload`, `Currency`.

Use `ChargeId` as an idempotency key in your database: it is unique per payment.

## Products from a database

```csharp
public sealed class DbProducts(AppDb db) : IStarsProducts
{
    public async ValueTask<StarsProduct?> FindAsync(string code, CancellationToken ct) =>
        await db.Plans.Where(p => p.Code == code)
            .Select(p => new StarsProduct(p.Code, p.Title, p.Description, p.Price))
            .FirstOrDefaultAsync(ct);
}

bot.AddStars().UseStarsProducts<DbProducts>(ServiceLifetime.Scoped);
```

Without the lifetime argument the provider is a singleton.

## Price changes: Revision

When a plan changes, an invoice sent earlier must not be paid at the old terms:

```csharp
new StarsProduct(p.Code, p.Title, p.Description, p.Price) { Revision = p.Version.ToString() }
```

The revision (up to 24 characters `A-Z a-z 0-9 _ . -`) is written into the invoice. If it differs at payment time,
the order is declined. Products without a revision work as before.

### Tell the user about the new price

By default the user only sees the decline text in the payment form. Add `[PriceChanged]` to explain and send a new invoice:

```csharp
[PriceChanged]
public IBotResult PriceChanged(StarsPriceChange change) =>
    Reply($"The price of {change.Product.Title} is now {change.NewPrice} ⭐").Then(Invoice(change.Product.Code));
```

- The old order is declined anyway; the action only adds messages. They go to the buyer's private chat.
- `StarsPriceChange`: `Product` (as it is now), `UserId`, `OldPrice`, `NewPrice`, `OldRevision`, `NewRevision`,
  `PriceChanged` (false when only the revision changed), `InvoicePayload`.
- `[PriceChanged("premium_month")]` handles one product; `DeclineCheckout("text")` replaces the text in the payment form.

## Refunds

```csharp
[Command("refund")]
public IBotResult RefundLast(string args) => Refund(chargeId: args);   // userId defaults to the current user
```

## /paysupport

Telegram requires a support command for paid bots. The library answers `/paysupport` with:

```json
{ "TelegramBotConfiguration": { "Stars": { "PaySupportMessage": "Problems with a purchase? Write to @MyShopSupport." } } }
```

## Repeated payment notices

Telegram may send the same successful payment twice. The library remembers charge ids for 30 days in memory. In
production keep them in your database:

```csharp
public sealed class DbProcessedPayments(AppDb db) : IProcessedPayments
{
    public ValueTask<bool> TryAddAsync(string chargeId, CancellationToken ct) => ...;   // false if already there
    public ValueTask RemoveAsync(string chargeId, CancellationToken ct) => ...;
}

bot.UseProcessedPayments<DbProcessedPayments>();
```

## Incoming files

```csharp
[Media(MediaType.Document)]
public IBotResult Document(BotMedia file) =>
    Reply($"{file.FileName}, {Strings.FileSize(file.FileSize ?? 0)}");
```

`BotMedia`: `Type`, `FileId`, `FileUniqueId`, `FileName`, `MimeType`, `FileSize`, `Width`, `Height`, `Duration`,
`Caption`, `SourceMessageId`.

## Download a file

```csharp
public sealed class UploadController(IBotFiles files) : BotController
{
    [Media(MediaType.Document)]
    public async Task<IBotResult> Save(BotMedia file, CancellationToken ct)
    {
        await files.DownloadToFileAsync(file.FileId, $"uploads/{file.FileUniqueId}", ct);
        return Reply("Saved");
    }
}
```

`DownloadAsync(fileId, stream)` writes to a stream. The Bot API limit is 20 MB.

## Send a file

```csharp
return ReplyMedia(MediaFile.FromPath(MediaType.Document, "invoice.pdf"), caption: "Your invoice");
return ReplyMedia(MediaFile.From(received));          // send back what the user sent
```

## Delete accepted album items

```csharp
[Album]
public IBotResult Album(IReadOnlyList<BotMedia> items)
{
    var accepted = items.Where(i => i.Type == MediaType.Photo).ToList();
    return Reply($"Accepted {accepted.Count}")
        .DeleteInput(messageIds: accepted.Select(i => i.SourceMessageId!.Value));
}
```
