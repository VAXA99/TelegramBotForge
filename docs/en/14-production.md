# Production

[Docs](../README.md) · **English** · [Русский](../ru/14-production.md)

- [Configuration reference](#configuration-reference) · [Webhooks](#webhooks) · [Health check](#health-check)
- [Metrics and traces](#metrics-and-traces) · [Several instances](#several-instances) · [What survives a restart](#what-survives-a-restart)
- [Delivery guarantees](#delivery-guarantees) · [Troubleshooting](#troubleshooting)

## Configuration reference

Section `TelegramBotConfiguration` (`appsettings.json` or environment variables like `TelegramBotConfiguration__Token`):

| Setting | Default | Meaning |
|---|---|---|
| `Token` | — | Bot token |
| `MaxGlobalConcurrency` | 32 | Updates processed at once in total |
| `PerChatQueueCapacity`, `DropOnOverflow` | 200, false | Queue size per chat and whether to drop updates when it is full |
| `AlbumWaitMilliseconds` | 500 | Pause that ends an album |
| `FinalizationTimeout` | 00:00:30 | Time for callbacks and saving state after the answer |
| `MaxPendingDeletions`, `MaxPendingDeletionMessageIds` | 100 000, 1 000 000 | Limits of `DeleteAfter` schedules |
| `UnknownCommandMessage`, `FallbackErrorMessage` | "Unknown command", "An error occurred" | Built-in texts |
| `FlowExpiredMessage` | "This screen is out of date…" | Outdated Flow buttons |
| `ConfirmYesText`, `ConfirmCancelText`, `ConfirmTimeout` | "Yes", "Cancel", 00:10:00 | `[Confirm]` |
| `ConfirmFallbackQuestion` | "Are you sure?" | `.Confirm(...)` on a button after a restart |
| `DeleteInvalidInput` | false | Delete messages that fail validation |
| `RequirePrivateChat:Message`, `:ShowAlert` | "Please open a private chat with the bot.", true | `[RequirePrivateChat]` refusal |
| `RateLimit:Enabled`, `MaxUpdates`, `PerSeconds`, `ExemptUserIds`, `Message` | off, 30, 60 | Limit of updates per user |
| `FloodControl:Enabled`, `GlobalPerSecond`, `PrivateChatPerSecond`, `PrivateChatBurst`, `GroupPerMinute`, `RetryCount`, `MaxRetryAfterSeconds` | on, 30, 1, 3, 20, 3, 60 | Keeps sending under Telegram's limits |
| `Stars:PaySupportMessage`, `DeclineMessage`, `PreCheckoutTimeoutSeconds` | —, "Payment verification failed…", 8 | Payments |
| `Webhook:Url`, `SecretToken`, `MaxConnections`, `DropPendingUpdates`, `DeleteOnShutdown` | — | Webhook mode |
| `Logging:MinimumLevel`, `LogUpdates`, `IncludeMessageText`, `SlowUpdateWarningMs`, `PrettyConsole` | Information, true, true, 3000, true | Logging |
| `BotApiBaseUrl` | — | A local Bot API server |

Decisions your code depends on are set in code: `AnswerModeCallbacks`, `QueueBy`, `KeepStateFor`, storage, middleware.

## Webhooks

See [Getting started](01-getting-started.md#webhooks-instead-of-polling). HTTP 200 means Telegram's request was
accepted, not that the update was processed.

## Health check

```csharp
builder.Services.AddHealthChecks().AddTelegramBot();
app.MapHealthChecks("/health");
```

Unhealthy when the token is rejected, the webhook couldn't be set or Telegram is unreachable; degraded when another
process polls with the same token or Telegram reports webhook errors. Telegram is asked at most every 30 seconds.

## Metrics and traces

```csharp no-compile
builder.Services.AddOpenTelemetry()
    .WithMetrics(m => m.AddMeter(BotTelemetry.MeterName).AddPrometheusExporter())
    .WithTracing(t => t.AddSource(BotTelemetry.ActivitySourceName).AddOtlpExporter());
```

| Metric | Shows |
|---|---|
| `telegrambot.updates` | Updates by type and outcome |
| `telegrambot.update.duration` | Processing time by action |
| `telegrambot.api.requests`, `.api.duration` | Bot API calls by method and outcome |
| `telegrambot.floodcontrol.wait` | Waiting for Telegram's limits |
| `telegrambot.queue.length` | Updates waiting |
| `telegrambot.broadcast.messages` | Broadcast outcomes |
| `telegrambot.deletions.*` | `DeleteAfter` schedules |

Every update is a `telegram.update` trace with a span per Bot API call.

## Several instances

Long polling always runs as one instance. With webhooks behind a load balancer, give every instance:

```csharp
bot.UseConversationLock<RedisConversationLock>()     // updates of one chat run one at a time
   .UseStateStorage<RedisStateStorage>()             // shared state
   .UseProcessedPayments<DbProcessedPayments>();     // shared payment de-duplication
```

## What survives a restart

| Data | Default | Durable with |
|---|---|---|
| State, Flow progress, `Ask`, `[Confirm]` | memory | `UseStateStorage<T>` |
| Processed payments | memory, 30 days | `UseProcessedPayments<T>` |
| `DeleteAfter` schedules | memory | your own scheduler |
| Notification jobs | your queue | your `INotificationQueue<T>` |

## Delivery guarantees

| Situation | What to know |
|---|---|
| The same update arrives twice | The action runs twice: make business effects idempotent (`Flow.OpeningId`, `ChargeId`) |
| Saving state fails | The answer is not sent |
| Cancelled while sending | Telegram may have received the message |
| Sent, then a callback failed | `MessageDeliveryException.Delivery` has the sent ids: don't send again |
| A broadcast callback failed | The chat counts as sent; the error is in `PostDeliveryErrors` |

## Troubleshooting

| Symptom | Check |
|---|---|
| Startup lists route errors | Duplicate routes, unknown placeholders, parameters with no source, missing loaders/binders |
| A controller isn't found | It is in another assembly: `AddControllersFromAssembly` |
| `Answer("Saved")` shows nothing | Turn on `AnswerModeCallbacks(CallbackAnswerMode.Manual)` |
| Old buttons still work | `AsInteraction` + `[RequireInteraction]`, or Flow buttons |
| "ViewData of type X was not prepared" | Set it in the action or add `[Needs<X>]` |
| `BOTF001` / "Message() must be called directly" | Call `Message()` in the public screen method |
| State is lost after restart | Use a durable `IStateStorage` |
| A message stays after `DeleteAfter` | Schedules are in memory; check deletion metrics |
