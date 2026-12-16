# Conversations

[Docs](../README.md) · **English** · [Русский](../ru/05-conversations.md)

Tools for dialogs that span several messages. Pick the smallest one that fits:

| Need | Tool |
|---|---|
| Ask one question and take the next message as the answer | [`Ask` + `[Answer]`](#ask-a-question-and-wait-for-the-answer) |
| "Are you sure?" before a button does something | [`[Confirm]` or `.Confirm(...)` on the button](#confirm-a-button) |
| Old buttons of a card must stop working | [`AsInteraction` + `[RequireInteraction]`](#protect-a-card-from-old-buttons) |
| A few states you switch yourself | [Manual states](#manual-states) |
| A form with steps, Back/Next and editing | [Flows](06-flows.md) |
| Ask for a location or a user selection | [Temporary input](#temporary-input) |

## Ask a question and wait for the answer

```csharp
public sealed class DeviceController(DeviceView view) : BotController
{
    [Callback("device:rename:{id:int}")]
    public IBotResult Rename(int id) =>
        Ask(view.NamePrompt(), nameof(SetName), new { id });

    [Answer("id")]
    public async Task<IBotResult> SetName(int id, [ValidateWith(typeof(DeviceNameCheck))] string text, CancellationToken ct)
    {
        await devices.RenameAsync(id, text, ct);
        return Reply(view.Renamed());
    }
}
```

What happens:

1. `Ask` sends the question with a **Cancel** button and remembers `id`.
2. The user's next text message goes to `SetName` with `id` restored.
3. A valid answer: the question and the user's message are deleted, the answer is processed.
4. An invalid answer: the error is shown and the user's message is deleted; the question stays for another try.
5. Cancel removes the question.

- `new { id }` — the property names must match `[Answer("id")]` and the method parameters.
- `Ask(prompt, answer, values, cancel: false)` — without the Cancel button.
- Commands and buttons keep working while a question is open.
- The user's message is deleted after the answer; change it with `[DeleteInput(...)]` on the answer method.
- Cancel text: `bot.ConfigureViews(d => d.CancelText = "✖ Cancel")`.

## Confirm a button

```csharp
[Callback("device:delete:{id:int}"), Confirm("Delete this device?")]
public async Task<IBotResult> Delete(int id, CancellationToken ct)
{
    await devices.DeleteAsync(id, ct);
    return Edit(view.List());
}
```

The press sends a separate question with **Yes** and **Cancel**. **Yes** runs the action as if the original button
was pressed (`Edit` changes the original card), **Cancel** removes the question.

- Only the user who pressed can answer, once, within `ConfirmTimeout` (10 minutes).
- The question can be a resource key: `[Confirm("Device.Delete.Question")]` is translated.
- Texts in configuration: `ConfirmYesText`, `ConfirmCancelText`, `ConfirmTimeout`.
- A custom look: derive from `ConfirmView`:

```csharp
public sealed class MyConfirmView : ConfirmView
{
    public override Message Content() => Message()
        .Paragraph(Text.Bold(Question))
        .Row(Yes("🗑 Delete"), Cancel("Keep"));
}
```

### Confirm on the button itself

When only one button needs the question, put it on the button instead of the action:

```csharp
public sealed class DeviceCardView : View
{
    public Message Card(int id) => Message()
        .Paragraph($"Device {id}")
        .Row(Buttons.Callback("🗑 Delete", $"device:delete:{id}").Confirm("Delete this device?"),
             Buttons.Callback("🧹 Clear", $"device:clear:{id}"));
}
```

The action stays an ordinary `[Callback]`; other buttons with the same route run it at once.

- `[Confirm]` on the action wins over the button's question.
- The button keeps 15 bytes for the question's reference, so its data can be at most 49 bytes.
- Only callback buttons can ask; URL, copy and flow navigation buttons throw.
- After a bot restart an old button asks `ConfirmFallbackQuestion` ("Are you sure?") instead of its own question.

## Protect a card from old buttons

```csharp
public enum Cards { Candidate }

[Callback("match:next")]
public IBotResult Next() => Edit(view.Candidate()).AsInteraction(Cards.Candidate);

[Callback("match:like"), RequireInteraction(Cards.Candidate)]
public IBotResult Like() => Answer("Liked");
```

Only the buttons of the latest card of this kind work. A press on an older card gets a refusal:

```csharp
bot.Interactions(o =>
{
    o.Message = "This card is out of date. Open it again.";
    o.ShowAlert = true;
});
```

For a translated refusal implement `IInteractionRejectionHandler`. The binding takes 29 bytes of the 64-byte callback data.

## Manual states

```csharp
public enum Signup { Name, Age }

public sealed class SignupController : BotController
{
    [Command("signup")]
    public IBotResult Start() => EnterState(Signup.Name, "What's your name?");

    [State(Signup.Name), Text]
    public IBotResult Name(string text)
    {
        State.Set("name", text);
        return EnterState(Signup.Age, "How old are you?");
    }

    [State(Signup.Age), Text]
    public IBotResult Age([FromInput] int age) => ExitState($"Thanks, {State.Get<string>("name")}!");
}
```

- `[State(x)]` makes an action work only in that state.
- `EnterState` switches the state and keeps data; `ExitState` clears the state **and all data**.
- `State.Set/Get/Remove/Clear` — values are stored as JSON.
- Commands and `[ButtonText]` win over `[State]` actions, so `/help` works in the middle of a form.

## Where state is kept

In memory by default: lost on restart. Keep it in your database:

```csharp
public sealed class DbStateStorage(AppDb db) : IStateStorage
{
    public ValueTask<ChatState?> GetAsync(StateKey key, CancellationToken ct) => ...;
    public ValueTask SaveAsync(StateKey key, ChatState state, TimeSpan timeToLive, CancellationToken ct) => ...;
    public ValueTask RemoveAsync(StateKey key, CancellationToken ct) => ...;
}

bot.UseStateStorage<DbStateStorage>().KeepStateFor(TimeSpan.FromHours(6));
```

Flows, `Ask`, `[Confirm]` and interactions all use this storage.

## Temporary input

A one-off request with its own prompt, expected answer and cleanup, without losing the current state:

```csharp
public sealed class FriendsController(ITemporaryInput input, FriendsView view) : BotController
{
    [Command("invite_friends")]
    public IBotResult Open() => input.Begin("pick-friends", TemporaryInputKind.Users,
        request => view.Pick().RequestUsers("Choose friends",
            new KeyboardButtonRequestUsers(request.RequestId!.Value) { MaxQuantity = 5 }),
        new TemporaryInputOptions(TimeSpan.FromMinutes(5), "Selection closed."));

    [State("pick-friends"), UsersShared]
    public IBotResult Picked(UsersShared shared)
    {
        if (!input.TryMatch(out var request)) return new MultiResult();
        State.Set("friends", shared.Users.Select(u => u.UserId).ToArray());
        return input.Complete(request.Id, "Saved.");
    }
}
```

- `TryMatch` checks the user, chat, request id and expiry; `Complete` / `Cancel` close the request and restore the
  previous state.
- `TemporaryInputKind.Location` with `RequestLocation` works too (the location must reply to the prompt).
- Commands and buttons keep the request by default; `TemporaryInputCommandPolicy.Cancel` /
  `TemporaryInputCallbackPolicy.Cancel` close it instead. `[PreserveTemporaryInput]` keeps it for chosen buttons.
