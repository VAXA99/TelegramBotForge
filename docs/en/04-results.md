# Results

[Docs](../README.md) · **English** · [Русский](../ru/04-results.md)

An action returns a **result**: a description of what to do. The library executes it after the action, so the
action stays easy to read and to test.

- [Return types](#return-types) · [Send a message](#send-a-message) · [Show a screen with Edit](#show-a-screen-with-edit)
- [Media](#media) · [Answer a button press](#answer-a-button-press) · [Delete a message](#delete-a-message)
- [Several results](#several-results) · [After delivery](#after-delivery) · [Delete later](#delete-later)
- [Delete the user's message](#delete-the-users-message) · [Clear state before an action](#clear-state-before-an-action)
- [All helpers](#all-helpers) · [Calling Telegram directly](#calling-telegram-directly)

## Return types

```csharp
public IBotResult A() => Reply("text");
public async Task<IBotResult> B(CancellationToken ct) { await ...; return Reply("text"); }
public IBotResult? C() => null;          // nothing to send
public Task D() => service.RunAsync();   // no answer
public void E() { }
```

## Send a message

```csharp
return Reply(view.Menu());                          // a View screen
return Reply("Saved!");                             // a string: HTML, encode user text yourself
```

## Show a screen with Edit

```csharp
[Command("menu"), Callback("menu")]
public IBotResult Menu() => Edit(view.Menu());
```

- From a button: the button's message is edited.
- From a command or text: a new message is sent.
- If the message can no longer be edited (too old, deleted), a new one is sent.
- "message is not modified" counts as success.

So one action serves both the command and the button.

## Media

```csharp
return ReplyMedia(MediaFile.FromPath(MediaType.Document, "report.pdf"), caption: "Your report");
return ReplyMedia(MediaFile.FromFileId(MediaType.Voice, voiceId));
```

Photos and videos inside a screen: [Views → Media](03-views.md#media).

## Answer a button press

```csharp
return Answer();                              // stop the spinner
return Answer("Saved!");                      // a short notification
return Answer("Not enough Stars", alert: true);   // an alert with OK
return Answer("Saved!").Then(Edit(view.Menu()));  // notification + new screen
```

By default buttons are answered immediately, before the action, so the text of `Answer("...")` is not shown. Turn on
manual answers to see it:

```csharp
bot.AnswerModeCallbacks(CallbackAnswerMode.Manual);
```

In manual mode a button that the action didn't answer gets an empty answer at the end.

## Delete a message

```csharp
return Delete();                       // the button's message, or the incoming message
return new DeleteMessage(messageId);   // a specific message in this chat
```

## Several results

```csharp
return Reply(view.Receipt()).Then(Reply(view.Menu()));
return new MultiResult(Reply("One"), Reply("Two"));
```

They run in order. It's not a transaction: if the second fails, the first stays sent.

## After delivery

```csharp
return Reply(view.Card())
    .OnDelivered((delivery, ct) => cards.RememberAsync(delivery.PrimaryMessageId, ct))   // only after Telegram confirmed
    .Finally(ct => audit.DoneAsync(ct));                                          // always, also on error
```

`MessageDelivery` has `ChatId`, `PrimaryMessageId` and `AssociatedMessageIds` (separately sent media). Keep it to edit the message later:

```csharp
return Edit(view.Card(), previous: savedDelivery);
```

## Delete later

```csharp
return Reply("Code: 4821").DeleteAfter(TimeSpan.FromMinutes(5));
```

The schedule is in memory: it is lost on restart.

## Delete the user's message

With an attribute, for every action of a controller or one action:

```csharp
[DeleteInput(DeleteInputOn.Always)]                 // Success (default), ValidationFailure, Always, Never
public sealed class RenameController : BotController
{
    [State("rename"), Text]
    public IBotResult Save(string text) => Reply("Saved");

    [Command("help"), DeleteInput(DeleteInputOn.Never)]
    public IBotResult Help() => Reply("Help");
}
```

Or on a result:

<!-- csharp: IReadOnlyList<BotMedia> accepted; -->
```csharp
return Reply("Saved").DeleteInput();                                     // after the answer is delivered
return Reply("Saved").DeleteInput(when: InputDeletionTiming.BeforeResponse);
return Reply("2 of 3 accepted").DeleteInput(messageIds: accepted.Select(m => m.SourceMessageId!.Value));
```

Only the user's own incoming message (or album) is deleted, never a bot message. If the answer fails, the input stays.
Delete a wrong message together with its error: [Validation](07-validation.md#delete-the-wrong-message).

## Clear state before an action

```csharp
[ClearState]                                   // all entry actions of the controller start from scratch
public sealed class MenuController : BotController
{
    [Command("menu")]
    public IBotResult Menu() => ...

    [Callback("menu:refresh"), KeepState]       // except this one
    public IBotResult Refresh() => ...
}
```

The state is cleared right before the action runs, after access checks and validation. Data the action writes stays.

## All helpers

| Helper | What it does |
|---|---|
| `Reply(message)` | Sends a new message (`Message`, string or `BotMessage`) |
| `Edit(message, previous)` | Edits the button's message or sends a new one |
| `ReplyMedia(media, caption, keyboard)` | Sends one file: photo, video, document, audio, voice, sticker |
| `Answer(text, alert)` | Answers a button press |
| `AnswerInline(results, ...)` | Answers an inline query |
| `Delete()` | Deletes the button's or the incoming message |
| `Ask(prompt, answer, values)` | Asks a question and waits for the answer ([Conversations](05-conversations.md#ask-a-question-and-wait-for-the-answer)) |
| `EnterState` / `ExitState` | Manual states ([Conversations](05-conversations.md#manual-states)) |
| `Invoice` / `AcceptCheckout` / `DeclineCheckout` / `Refund` | [Stars payments](10-payments-and-media.md) |

Result extensions: `Then`, `OnDelivered`, `Finally`, `DeleteAfter`, `DeleteInput`, `AsInteraction`.

## Calling Telegram directly

Anything the helpers don't cover is available through the client:

```csharp
await Context.Bot.SendChatAction(Context.ChatId!.Value, ChatAction.Typing, cancellationToken: ct);
```
