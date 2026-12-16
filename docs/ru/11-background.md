# Отправка в фоне

[Документация](../README.md) · [English](../en/11-background.md) · **Русский**

Отправка без входящего обновления: из фоновой службы, задачи, HTTP-эндпоинта или админского действия.

- [Отправить одно сообщение](#отправить-одно-сообщение) · [Отредактировать позже](#отредактировать-позже) · [Экран, которому нужны данные](#экран-которому-нужны-данные)
- [Рассылка по многим чатам](#рассылка-по-многим-чатам) · [Надёжные уведомления](#надёжные-уведомления)

## Отправить одно сообщение

```csharp
[View]
public sealed class ReminderMessages
{
    public Message EndsTomorrow() => Message.Create<ReminderMessages>()
        .Paragraph("Подписка заканчивается завтра.")
        .Row(Buttons.Callback("Продлить", "subscription"));
}

public sealed class Reminders(IBotMessageSender sender, ISubscriptions subscriptions) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        foreach (var chatId in await subscriptions.EndingTomorrowAsync(ct))
            await sender.SendAsync(chatId, new ReminderMessages().EndsTomorrow(), ct);
    }
}
```

Класс с `[View]` строит сообщения без контекста бота; для scoped View с `ViewData` используйте
[фабрику](#экран-которому-нужны-данные). `SendAsync` возвращает `MessageDelivery` с настоящими id сообщений.
Flood control держит бота в пределах лимитов Telegram.

## Отредактировать позже

```csharp
delivery = await sender.EditAsync(delivery, updatedMessage, ct);
delivery = await sender.EditAsync(chatId, messageId, updatedMessage, ct);
```

## Экран, которому нужны данные

Передайте фабрику: она выполняется в своём scope, где View и ViewData работают как в контроллере:

```csharp
await sender.SendAsync(chatId, async (context, ct) =>
{
    var services = context.Services;
    var news = await services.GetRequiredService<INews>().GetAsync(postId, ct);
    services.GetRequiredService<ViewData>().Set(news);
    return services.GetRequiredService<NewsView>().Post();
}, ct);
```

В таком контексте нет входящего сообщения, отправителя и загруженного состояния, а middleware не выполняются.

## Рассылка по многим чатам

<!-- csharp: public interface IActiveUsers { Task<IReadOnlyList<long>> ActiveIdsAsync(CancellationToken ct); ValueTask MarkInactiveAsync(long chatId, CancellationToken ct); } IActiveUsers users; Message newsMessage; -->
```csharp
var report = await broadcaster.SendAsync(
    await users.ActiveIdsAsync(ct),
    newsMessage,
    new BroadcastOptions
    {
        OnUnreachable = (chatId, ct) => users.MarkInactiveAsync(chatId, ct),   // заблокировал бота, удалил аккаунт
        OnSent = (chatId, messageId, ct) => deliveries.RecordAsync(chatId, ct),
        Progress = new Progress<BroadcastProgress>(p => logger.LogInformation("{Done}/{Total}", p.Done, p.Total))
    },
    ct);

logger.LogInformation("Отправлено {Sent}, недоступно {Unreachable}, ошибок {Failed}",
    report.Sent, report.Unreachable.Count, report.Failed.Count);
```

Сообщение на языке каждого пользователя — передайте функцию, `null` пропускает чат:

<!-- csharp: Task<Message?> RenderForAsync(long chatId, CancellationToken ct) => null!; IReadOnlyList<long> ids; BroadcastOptions options; -->
```csharp
await broadcaster.SendAsync(ids, async (chatId, ct) => await RenderForAsync(chatId, ct), options, ct);
```

- По умолчанию 25 сообщений в секунду (`MessagesPerSecond`), чтобы бот продолжал отвечать пользователям.
- Ошибка в одном чате не останавливает рассылку. После отмены `report.Remaining` показывает, кто остался.

## Надёжные уведомления

Для задач в вашей очереди (таблица, брокер) с повторами и восстановлением после перезапуска. Задачи создаёте вы;
воркер библиотеки забирает их, отправляет и записывает результат.

<!-- csharp: public interface ILikes { Task<LikeRow?> FindAsync(Guid id, CancellationToken ct); } public record LikeRow(long RecipientId); -->
```csharp
public sealed record LikeNotification(Guid Id);

[Notification(typeof(LikeNotification))]
[DeliveryPolicy("likes")]
public sealed class LikeNotifications(ILikes likes, LikeView view) : NotificationController
{
    public async Task<IBotResult?> Handle(LikeNotification job, CancellationToken ct)
    {
        var like = await likes.FindAsync(job.Id, ct);
        if (like is null) return null;                 // отправлять нечего — задача завершается

        ViewData.Set(like);
        return Notify(like.RecipientId, view.Like);
    }
}
```

<!-- csharp: public class LikeQueue : INotificationQueue<LikeNotification> { public Task<INotificationLease<LikeNotification>?> TakeAsync(CancellationToken ct) => null!; } -->
```csharp
services.AddScoped<INotificationQueue<LikeNotification>, LikeQueue>();   // ваш адаптер очереди

bot.Notifications(o => o.Policy("likes", p =>
{
    p.PollInterval = TimeSpan.FromSeconds(2);
    p.BatchSize = 10;
    p.MaxAttempts = 5;
    p.UnknownDelivery = UnknownDeliveryPolicy.Hold;
}));
```

Очередь возвращает `INotificationLease<T>`: данные задачи, номер попытки и методы `MarkSendingAsync`,
`SaveDeliveryAsync`, `CompleteAsync`, `RetryAsync`, `HoldAsync`, `FailAsync`, `RenewAsync`.

| Ситуация | Что происходит |
|---|---|
| Ошибка до отправки | Повтор, не больше `MaxAttempts` |
| Доставлено и квитанция сохранена | Завершено и больше не отправляется, даже после перезапуска |
| Отправка началась, квитанции нет | `Hold`: остановиться и ждать человека; `Retry`: отправить снова (возможен дубль) |
| Telegram просит «повторить через N с» | Повтор через это время |
