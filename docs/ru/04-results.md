# Результаты

[Документация](../README.md) · [English](../en/04-results.md) · **Русский**

Действие возвращает **результат** — описание того, что сделать. Библиотека выполняет его после действия, поэтому
действие легко читать и тестировать.

- [Что может вернуть действие](#что-может-вернуть-действие) · [Отправить сообщение](#отправить-сообщение) · [Показать экран через Edit](#показать-экран-через-edit)
- [Файлы](#файлы) · [Ответить на нажатие кнопки](#ответить-на-нажатие-кнопки) · [Удалить сообщение](#удалить-сообщение)
- [Несколько результатов](#несколько-результатов) · [После доставки](#после-доставки) · [Удалить позже](#удалить-позже)
- [Удалить сообщение пользователя](#удалить-сообщение-пользователя) · [Очистить состояние перед действием](#очистить-состояние-перед-действием)
- [Все помощники](#все-помощники) · [Прямой вызов Telegram](#прямой-вызов-telegram)

## Что может вернуть действие

```csharp
public IBotResult A() => Reply("текст");
public async Task<IBotResult> B(CancellationToken ct) { await ...; return Reply("текст"); }
public IBotResult? C() => null;          // нечего отправлять
public Task D() => service.RunAsync();   // без ответа
public void E() { }
```

## Отправить сообщение

```csharp
return Reply(view.Menu());                          // экран View
return Reply("Сохранено!");                         // строка — это HTML, текст пользователя экранируйте сами
```

## Показать экран через Edit

```csharp
[Command("menu"), Callback("menu")]
public IBotResult Menu() => Edit(view.Menu());
```

- С кнопки — редактируется сообщение с этой кнопкой.
- С команды или текста — отправляется новое сообщение.
- Если сообщение уже нельзя править (старое, удалено) — отправляется новое.
- «message is not modified» считается успехом.

Одно действие обслуживает и команду, и кнопку.

## Файлы

```csharp
return ReplyMedia(MediaFile.FromPath(MediaType.Document, "report.pdf"), caption: "Ваш отчёт");
return ReplyMedia(MediaFile.FromFileId(MediaType.Voice, voiceId));
```

Фото и видео внутри экрана — в разделе [Экраны → Медиа](03-views.md#медиа).

## Ответить на нажатие кнопки

```csharp
return Answer();                                   // остановить «часики»
return Answer("Сохранено!");                       // короткое уведомление
return Answer("Не хватает звёзд", alert: true);    // окно с кнопкой OK
return Answer("Сохранено!").Then(Edit(view.Menu()));   // уведомление + новый экран
```

По умолчанию на кнопки отвечают сразу, до действия, и текст `Answer("...")` не показывается. Чтобы он показывался,
включите ручные ответы:

```csharp
bot.AnswerModeCallbacks(CallbackAnswerMode.Manual);
```

В ручном режиме кнопка, на которую действие не ответило, в конце получает пустой ответ.

## Удалить сообщение

```csharp
return Delete();                       // сообщение с кнопкой или входящее сообщение
return new DeleteMessage(messageId);   // конкретное сообщение в этом чате
```

## Несколько результатов

```csharp
return Reply(view.Receipt()).Then(Reply(view.Menu()));
return new MultiResult(Reply("Раз"), Reply("Два"));
```

Выполняются по порядку. Это не транзакция: если второй упадёт, первый останется отправленным.

## После доставки

```csharp
return Reply(view.Card())
    .OnDelivered((delivery, ct) => cards.RememberAsync(delivery.PrimaryMessageId, ct))   // только после подтверждения Telegram
    .Finally(ct => audit.DoneAsync(ct));                                                  // всегда, и при ошибке
```

У `MessageDelivery` есть `ChatId`, `PrimaryMessageId` и `AssociatedMessageIds` (отдельно отправленные медиа).
Сохраните её, чтобы потом отредактировать сообщение:

```csharp
return Edit(view.Card(), previous: savedDelivery);
```

## Удалить позже

```csharp
return Reply("Код: 4821").DeleteAfter(TimeSpan.FromMinutes(5));
```

Расписание хранится в памяти и теряется при перезапуске.

## Удалить сообщение пользователя

Атрибутом — для всех действий контроллера или для одного:

```csharp
[DeleteInput(DeleteInputOn.Always)]                 // Success (по умолчанию), ValidationFailure, Always, Never
public sealed class RenameController : BotController
{
    [State("rename"), Text]
    public IBotResult Save(string text) => Reply("Сохранено");

    [Command("help"), DeleteInput(DeleteInputOn.Never)]
    public IBotResult Help() => Reply("Помощь");
}
```

Или на результате:

<!-- csharp: IReadOnlyList<BotMedia> accepted; -->
```csharp
return Reply("Сохранено").DeleteInput();                                     // после доставки ответа
return Reply("Сохранено").DeleteInput(when: InputDeletionTiming.BeforeResponse);
return Reply("Принято 2 из 3").DeleteInput(messageIds: accepted.Select(m => m.SourceMessageId!.Value));
```

Удаляется только входящее сообщение (или альбом) пользователя, никогда — сообщение бота. Если ответ не отправился,
ввод остаётся. Удалить неверное сообщение вместе с ошибкой — в [Проверке ввода](07-validation.md#удалить-неверное-сообщение).

## Очистить состояние перед действием

```csharp
[ClearState]                                   // все входные действия контроллера начинают с чистого листа
public sealed class MenuController : BotController
{
    [Command("menu")]
    public IBotResult Menu() => ...

    [Callback("menu:refresh"), KeepState]       // кроме этого
    public IBotResult Refresh() => ...
}
```

Состояние очищается прямо перед вызовом действия — после проверок доступа и ввода. То, что запишет само действие,
сохранится.

## Все помощники

| Помощник | Что делает |
|---|---|
| `Reply(message)` | Отправляет новое сообщение (`Message`, строка или `BotMessage`) |
| `Edit(message, previous)` | Редактирует сообщение с кнопкой или отправляет новое |
| `ReplyMedia(media, caption, keyboard)` | Отправляет один файл: фото, видео, документ, аудио, голосовое, стикер |
| `Answer(text, alert)` | Отвечает на нажатие кнопки |
| `AnswerInline(results, ...)` | Отвечает на inline-запрос |
| `Delete()` | Удаляет сообщение с кнопкой или входящее сообщение |
| `Ask(prompt, answer, values)` | Задаёт вопрос и ждёт ответа ([Диалоги](05-conversations.md#задать-вопрос-и-дождаться-ответа)) |
| `EnterState` / `ExitState` | Ручные состояния ([Диалоги](05-conversations.md#ручные-состояния)) |
| `Invoice` / `AcceptCheckout` / `DeclineCheckout` / `Refund` | [Оплата Stars](10-payments-and-media.md) |

Расширения результатов: `Then`, `OnDelivered`, `Finally`, `DeleteAfter`, `DeleteInput`, `AsInteraction`.

## Прямой вызов Telegram

Всё, чего нет в помощниках, доступно через клиент:

```csharp
await Context.Bot.SendChatAction(Context.ChatId!.Value, ChatAction.Typing, cancellationToken: ct);
```
