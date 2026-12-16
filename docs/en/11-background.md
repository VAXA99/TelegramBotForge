# Background sending

[Docs](../README.md) · **English** · [Русский](../ru/11-background.md)

Sending without an incoming update: from a hosted service, a job, an HTTP endpoint or an admin action.

- [Send one message](#send-one-message) · [Edit it later](#edit-it-later) · [A screen that needs data](#a-screen-that-needs-data)
- [Broadcast to many chats](#broadcast-to-many-chats) · [Durable notifications](#durable-notifications)

## Send one message

```csharp
[View]
public sealed class ReminderMessages
{
    public Message EndsTomorrow() => Message.Create<ReminderMessages>()
        .Paragraph("Your subscription ends tomorrow.")
        .Row(Buttons.Callback("Renew", "subscription"));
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

A class marked `[View]` builds messages without a bot context; for a scoped View with `ViewData` use a
[factory](#a-screen-that-needs-data).

`SendAsync` returns `MessageDelivery` with the real message ids. Flood control keeps the bot under Telegram's limits.

## Edit it later

```csharp
delivery = await sender.EditAsync(delivery, updatedMessage, ct);
delivery = await sender.EditAsync(chatId, messageId, updatedMessage, ct);
```

## A screen that needs data

Pass a factory: it runs in its own scope, where Views and ViewData work as in a controller:

```csharp
await sender.SendAsync(chatId, async (context, ct) =>
{
    var services = context.Services;
    var news = await services.GetRequiredService<INews>().GetAsync(postId, ct);
    services.GetRequiredService<ViewData>().Set(news);
    return services.GetRequiredService<NewsView>().Post();
}, ct);
```

There is no incoming message, no sender and no loaded state in such a context, and middleware does not run.

## Broadcast to many chats

<!-- csharp: public interface IActiveUsers { Task<IReadOnlyList<long>> ActiveIdsAsync(CancellationToken ct); ValueTask MarkInactiveAsync(long chatId, CancellationToken ct); } IActiveUsers users; Message newsMessage; -->
```csharp
var report = await broadcaster.SendAsync(
    await users.ActiveIdsAsync(ct),
    newsMessage,
    new BroadcastOptions
    {
        OnUnreachable = (chatId, ct) => users.MarkInactiveAsync(chatId, ct),   // blocked the bot, deleted account
        OnSent = (chatId, messageId, ct) => deliveries.RecordAsync(chatId, ct),
        Progress = new Progress<BroadcastProgress>(p => logger.LogInformation("{Done}/{Total}", p.Done, p.Total))
    },
    ct);

logger.LogInformation("Sent {Sent}, unreachable {Unreachable}, failed {Failed}",
    report.Sent, report.Unreachable.Count, report.Failed.Count);
```

A message in each user's language: pass a function, `null` skips the chat:

<!-- csharp: Task<Message?> RenderForAsync(long chatId, CancellationToken ct) => null!; IReadOnlyList<long> ids; BroadcastOptions options; -->
```csharp
await broadcaster.SendAsync(ids, async (chatId, ct) => await RenderForAsync(chatId, ct), options, ct);
```

- 25 messages per second by default (`MessagesPerSecond`), so the bot keeps answering users.
- One failing chat never stops the broadcast. After a cancel, `report.Remaining` lists who is left.

## Durable notifications

For jobs in your own queue (a table, a broker) with retries and restart recovery. You create jobs; the library's
worker takes them, sends and records the result.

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
        if (like is null) return null;                 // nothing to send: the job completes

        ViewData.Set(like);
        return Notify(like.RecipientId, view.Like);
    }
}
```

<!-- csharp: public class LikeQueue : INotificationQueue<LikeNotification> { public Task<INotificationLease<LikeNotification>?> TakeAsync(CancellationToken ct) => null!; } -->
```csharp
services.AddScoped<INotificationQueue<LikeNotification>, LikeQueue>();   // your queue adapter

bot.Notifications(o => o.Policy("likes", p =>
{
    p.PollInterval = TimeSpan.FromSeconds(2);
    p.BatchSize = 10;
    p.MaxAttempts = 5;
    p.UnknownDelivery = UnknownDeliveryPolicy.Hold;
}));
```

The queue returns `INotificationLease<T>`: the payload, the attempt number and methods `MarkSendingAsync`,
`SaveDeliveryAsync`, `CompleteAsync`, `RetryAsync`, `HoldAsync`, `FailAsync`, `RenewAsync`.

| Situation | What happens |
|---|---|
| Failed before sending | Retried, up to `MaxAttempts` |
| Delivered and the receipt saved | Completed, never sent again, also after restart |
| Sending started, no receipt | `Hold`: stop and wait for a person; `Retry`: send again (may duplicate) |
| Telegram says "retry after N s" | Retried after that time |
