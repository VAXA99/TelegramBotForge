# Эксплуатация

[Документация](../README.md) · [English](../en/14-production.md) · **Русский**

- [Все настройки](#все-настройки) · [Вебхуки](#вебхуки) · [Проверка здоровья](#проверка-здоровья)
- [Метрики и трассировки](#метрики-и-трассировки) · [Несколько экземпляров](#несколько-экземпляров) · [Что переживает перезапуск](#что-переживает-перезапуск)
- [Гарантии доставки](#гарантии-доставки) · [Если что-то не так](#если-что-то-не-так)

## Все настройки

Секция `TelegramBotConfiguration` (`appsettings.json` или переменные окружения вида `TelegramBotConfiguration__Token`):

| Настройка | По умолчанию | Смысл |
|---|---|---|
| `Token` | — | Токен бота |
| `MaxGlobalConcurrency` | 32 | Сколько обновлений обрабатывается одновременно всего |
| `PerChatQueueCapacity`, `DropOnOverflow` | 200, false | Размер очереди чата и отбрасывать ли обновления при переполнении |
| `AlbumWaitMilliseconds` | 500 | Пауза, после которой альбом считается собранным |
| `FinalizationTimeout` | 00:00:30 | Время на колбэки и сохранение состояния после ответа |
| `MaxPendingDeletions`, `MaxPendingDeletionMessageIds` | 100 000, 1 000 000 | Пределы расписаний `DeleteAfter` |
| `UnknownCommandMessage`, `FallbackErrorMessage` | "Unknown command", "An error occurred" | Встроенные тексты |
| `FlowExpiredMessage` | "This screen is out of date…" | Устаревшие кнопки Flow |
| `ConfirmYesText`, `ConfirmCancelText`, `ConfirmTimeout` | "Yes", "Cancel", 00:10:00 | `[Confirm]` |
| `ConfirmFallbackQuestion` | "Are you sure?" | `.Confirm(...)` на кнопке после перезапуска |
| `DeleteInvalidInput` | false | Удалять сообщения, не прошедшие проверку |
| `RequirePrivateChat:Message`, `:ShowAlert` | "Please open a private chat with the bot.", true | Отказ `[RequirePrivateChat]` |
| `RateLimit:Enabled`, `MaxUpdates`, `PerSeconds`, `ExemptUserIds`, `Message` | выкл., 30, 60 | Ограничение частоты от пользователя |
| `FloodControl:Enabled`, `GlobalPerSecond`, `PrivateChatPerSecond`, `PrivateChatBurst`, `GroupPerMinute`, `RetryCount`, `MaxRetryAfterSeconds` | вкл., 30, 1, 3, 20, 3, 60 | Держит отправку в пределах лимитов Telegram |
| `Stars:PaySupportMessage`, `DeclineMessage`, `PreCheckoutTimeoutSeconds` | —, "Payment verification failed…", 8 | Оплата |
| `Webhook:Url`, `SecretToken`, `MaxConnections`, `DropPendingUpdates`, `DeleteOnShutdown` | — | Режим вебхука |
| `Logging:MinimumLevel`, `LogUpdates`, `IncludeMessageText`, `SlowUpdateWarningMs`, `PrettyConsole` | Information, true, true, 3000, true | Логирование |
| `BotApiBaseUrl` | — | Свой локальный Bot API сервер |

Решения, от которых зависит код, задаются в коде: `AnswerModeCallbacks`, `QueueBy`, `KeepStateFor`, хранилища, middleware.

## Вебхуки

См. [Начало работы](01-getting-started.md#вебхуки-вместо-опроса). HTTP 200 значит, что запрос Telegram принят, а не что
обновление обработано.

## Проверка здоровья

```csharp
builder.Services.AddHealthChecks().AddTelegramBot();
app.MapHealthChecks("/health");
```

Unhealthy — токен отклонён, вебхук не установился или Telegram недоступен; Degraded — тем же токеном опрашивает другой
процесс или Telegram сообщает об ошибках вебхука. Telegram опрашивается не чаще раза в 30 секунд.

## Метрики и трассировки

```csharp no-compile
builder.Services.AddOpenTelemetry()
    .WithMetrics(m => m.AddMeter(BotTelemetry.MeterName).AddPrometheusExporter())
    .WithTracing(t => t.AddSource(BotTelemetry.ActivitySourceName).AddOtlpExporter());
```

| Метрика | Показывает |
|---|---|
| `telegrambot.updates` | Обновления по типу и исходу |
| `telegrambot.update.duration` | Время обработки по действиям |
| `telegrambot.api.requests`, `.api.duration` | Вызовы Bot API по методу и исходу |
| `telegrambot.floodcontrol.wait` | Ожидание лимитов Telegram |
| `telegrambot.queue.length` | Обновления в очереди |
| `telegrambot.broadcast.messages` | Исходы рассылки |
| `telegrambot.deletions.*` | Расписания `DeleteAfter` |

Каждое обновление — трасса `telegram.update` со span на каждый вызов Bot API.

## Несколько экземпляров

Long polling всегда работает одним экземпляром. Для вебхуков за балансировщиком каждому экземпляру нужно:

```csharp
bot.UseConversationLock<RedisConversationLock>()     // обновления одного чата — по одному
   .UseStateStorage<RedisStateStorage>()             // общее состояние
   .UseProcessedPayments<DbProcessedPayments>();     // общая защита от повторных оплат
```

## Что переживает перезапуск

| Данные | По умолчанию | Надёжно с |
|---|---|---|
| Состояние, прогресс Flow, `Ask`, `[Confirm]` | память | `UseStateStorage<T>` |
| Обработанные оплаты | память, 30 дней | `UseProcessedPayments<T>` |
| Расписания `DeleteAfter` | память | свой планировщик |
| Задачи уведомлений | ваша очередь | ваш `INotificationQueue<T>` |

## Гарантии доставки

| Ситуация | Что важно знать |
|---|---|
| Одно обновление пришло дважды | Действие выполнится дважды: делайте бизнес-операции идемпотентными (`Flow.OpeningId`, `ChargeId`) |
| Не удалось сохранить состояние | Ответ не отправляется |
| Отмена во время отправки | Telegram мог получить сообщение |
| Отправлено, потом упал колбэк | `MessageDeliveryException.Delivery` содержит id отправленного: не отправляйте заново |
| Упал колбэк рассылки | Чат считается отправленным; ошибка — в `PostDeliveryErrors` |

## Если что-то не так

| Симптом | Что проверить |
|---|---|
| При старте список ошибок маршрутов | Повторяющиеся маршруты, неизвестные плейсхолдеры, параметры без источника, нет загрузчика/binder |
| Контроллер не находится | Он в другой сборке: `AddControllersFromAssembly` |
| `Answer("Сохранено")` ничего не показывает | Включите `AnswerModeCallbacks(CallbackAnswerMode.Manual)` |
| Старые кнопки всё ещё работают | `AsInteraction` + `[RequireInteraction]` или кнопки Flow |
| «ViewData of type X was not prepared» | Задайте значение в действии или добавьте `[Needs<X>]` |
| `BOTF001` / «Message() must be called directly» | Вызывайте `Message()` в публичном методе-экране |
| Состояние теряется после перезапуска | Нужен постоянный `IStateStorage` |
| Сообщение осталось после `DeleteAfter` | Расписания в памяти; посмотрите метрики удаления |
