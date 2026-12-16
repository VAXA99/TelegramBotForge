# Оплата и файлы

[Документация](../README.md) · [English](../en/10-payments-and-media.md) · **Русский**

- [Продажа за Stars](#продажа-за-stars) · [Проверка перед оплатой](#проверка-перед-оплатой) · [После оплаты](#после-оплаты)
- [Товары из базы](#товары-из-базы) · [Изменение цены: Revision](#изменение-цены-revision)
- [Возврат](#возврат) · [/paysupport](#paysupport) · [Повторные уведомления об оплате](#повторные-уведомления-об-оплате)
- [Входящие файлы](#входящие-файлы) · [Скачать файл](#скачать-файл) · [Отправить файл](#отправить-файл) · [Удалить принятые элементы альбома](#удалить-принятые-элементы-альбома)

## Продажа за Stars

```csharp
bot.AddStars(stars => stars
    .Product("premium_month", "Премиум", "30 дней премиума", price: 100)
    .Product("premium_year", "Премиум", "365 дней премиума", price: 1000));
```

<!-- csharp: ISubscriptions subscriptions; -->
```csharp
[Callback("buy:{code}")]
public IBotResult Buy(string code) => Invoice(code);

[Paid("premium_month")]
public async Task<IBotResult> Paid(StarsPayment payment, CancellationToken ct)
{
    await subscriptions.ExtendAsync(payment.UserId, days: 30, payment.ChargeId, ct);
    return Reply("⭐ Премиум включён!");
}
```

Библиотека проверяет каждый заказ до 10-секундного срока Telegram (товар ещё существует и цена та же) и принимает его.

## Проверка перед оплатой

Своё правило добавляется через `[PreCheckout]`:

```csharp
[PreCheckout("premium_month")]
public async Task<IBotResult> Check(StarsOrder order, CancellationToken ct) =>
    await subscriptions.CanBuyAsync(order.UserId, ct)
        ? AcceptCheckout()
        : DeclineCheckout("У вас уже бессрочный тариф.");
```

`StarsOrder`: `Product`, `UserId`, `OrderId`, `InvoicePayload`, `Currency`, `TotalAmount`. Исключение отклоняет заказ
с [текстом ошибки](08-pipeline.md#тексты-ошибок); `Context.Deadline` показывает, сколько осталось времени.

## После оплаты

`[Paid]` без кода ловит все товары. `StarsPayment`: `ProductCode`, `Product` (null, если товар удалён), `UserId`,
`Amount`, `ChargeId`, `OrderId`, `InvoicePayload`, `Currency`.

`ChargeId` уникален для каждой оплаты — используйте его как ключ идемпотентности в своей базе.

## Товары из базы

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

Без аргумента времени жизни провайдер — singleton.

## Изменение цены: Revision

Если тариф изменился, счёт, отправленный раньше, нельзя оплатить на старых условиях:

```csharp
new StarsProduct(p.Code, p.Title, p.Description, p.Price) { Revision = p.Version.ToString() }
```

Ревизия (до 24 символов `A-Z a-z 0-9 _ . -`) записывается в счёт. Если при оплате она другая, заказ отклоняется.
Товары без ревизии работают как раньше.

### Сообщить пользователю о новой цене

По умолчанию пользователь видит только текст отказа в форме оплаты. Добавьте `[PriceChanged]`, чтобы объяснить и отправить новый счёт:

```csharp
[PriceChanged]
public IBotResult PriceChanged(StarsPriceChange change) =>
    Reply($"Цена {change.Product.Title} теперь {change.NewPrice} ⭐").Then(Invoice(change.Product.Code));
```

- Старый заказ отклоняется в любом случае; действие только добавляет сообщения. Они уходят в личный чат покупателя.
- `StarsPriceChange`: `Product` (уже новый), `UserId`, `OldPrice`, `NewPrice`, `OldRevision`, `NewRevision`,
  `PriceChanged` (false, если изменилась только ревизия), `InvoicePayload`.
- `[PriceChanged("premium_month")]` — для одного товара; `DeclineCheckout("текст")` заменяет текст в форме оплаты.

## Возврат

```csharp
[Command("refund")]
public IBotResult RefundLast(string args) => Refund(chargeId: args);   // userId по умолчанию — текущий пользователь
```

## /paysupport

Telegram требует у платных ботов команду поддержки. Библиотека отвечает на `/paysupport` текстом:

```json
{ "TelegramBotConfiguration": { "Stars": { "PaySupportMessage": "Проблемы с покупкой? Напишите @MyShopSupport." } } }
```

## Повторные уведомления об оплате

Telegram может прислать одну успешную оплату дважды. Библиотека помнит id платежей 30 дней в памяти. В продакшене
храните их в своей базе:

```csharp
public sealed class DbProcessedPayments(AppDb db) : IProcessedPayments
{
    public ValueTask<bool> TryAddAsync(string chargeId, CancellationToken ct) => ...;   // false, если уже был
    public ValueTask RemoveAsync(string chargeId, CancellationToken ct) => ...;
}

bot.UseProcessedPayments<DbProcessedPayments>();
```

## Входящие файлы

```csharp
[Media(MediaType.Document)]
public IBotResult Document(BotMedia file) =>
    Reply($"{file.FileName}, {Strings.FileSize(file.FileSize ?? 0)}");
```

`BotMedia`: `Type`, `FileId`, `FileUniqueId`, `FileName`, `MimeType`, `FileSize`, `Width`, `Height`, `Duration`,
`Caption`, `SourceMessageId`.

## Скачать файл

```csharp
public sealed class UploadController(IBotFiles files) : BotController
{
    [Media(MediaType.Document)]
    public async Task<IBotResult> Save(BotMedia file, CancellationToken ct)
    {
        await files.DownloadToFileAsync(file.FileId, $"uploads/{file.FileUniqueId}", ct);
        return Reply("Сохранено");
    }
}
```

`DownloadAsync(fileId, stream)` пишет в поток. Ограничение Bot API — 20 МБ.

## Отправить файл

```csharp
return ReplyMedia(MediaFile.FromPath(MediaType.Document, "invoice.pdf"), caption: "Ваш счёт");
return ReplyMedia(MediaFile.From(received));          // вернуть то, что прислал пользователь
```

## Удалить принятые элементы альбома

```csharp
[Album]
public IBotResult Album(IReadOnlyList<BotMedia> items)
{
    var accepted = items.Where(i => i.Type == MediaType.Photo).ToList();
    return Reply($"Принято: {accepted.Count}")
        .DeleteInput(messageIds: accepted.Select(i => i.SourceMessageId!.Value));
}
```
