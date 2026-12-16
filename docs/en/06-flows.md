# Flows

[Docs](../README.md) · **English** · [Русский](../ru/06-flows.md)

A Flow is a form with enum steps, automatic screens, Back/Next buttons and editing of single fields. You declare the
transitions; the library keeps the progress.

- [A complete flow](#a-complete-flow) · [Steps and transitions](#steps-and-transitions) · [Buttons](#buttons)
- [Choice buttons](#choice-buttons) · [Typed data](#typed-data) · [Completion result](#completion-result)
- [Opening id](#opening-id) · [Edit one field](#edit-one-field) · [Hooks](#hooks) · [Start at another step](#start-at-another-step)
- [Prompts as separate messages](#prompts-as-separate-messages) · [Validation on a step](#validation-on-a-step)
- [Outdated buttons](#outdated-buttons) · [Startup checks](#startup-checks)

## A complete flow

```csharp
public enum ProfileStep { Age, City }

[Flow("profile", typeof(ProfileStep), Start = ProfileStep.Age)]
[UpdateMapping("profile:")]
public sealed class ProfileController(IProfiles profiles, ProfileView view) : FlowController
{
    [Command("profile"), Callback("open")]
    public Task<IBotResult?> Open(CancellationToken ct) => Started(Context, ct);

    [Step(ProfileStep.Age, Next = ProfileStep.City), Text]
    public Task SaveAge([FromInput] int age, CancellationToken ct) => profiles.SaveAgeAsync(age, ct);

    [Step(ProfileStep.City, Previous = ProfileStep.Age, Complete = true), Text]
    public Task SaveCity(string text, CancellationToken ct) => profiles.SaveCityAsync(text, ct);

    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) =>
        Task.FromResult<IBotResult?>(Reply(view.Done()));
}

public sealed class ProfileView : View
{
    [StepScreen(ProfileStep.Age)]
    public Message Age() => Message().Heading("How old are you?").ValidationErrors(Context.Validation);

    [StepScreen(ProfileStep.City)]
    public Message City() => Message().Heading("Your city?").Row(FlowButtons.Back("Back"));

    public Message Done() => Message().Paragraph("Profile saved.");
}
```

`/profile` shows Age; a valid age saves it and shows City; a city completes the flow and calls `Completed`.

## Steps and transitions

| Attribute | Meaning |
|---|---|
| `[Flow("id", typeof(Steps), Start = ...)]` | The flow, its enum and the first step |
| `[Step(X, Next = Y)]` | An input action of step X; after success go to Y |
| `[Step(X, Previous = W)]` | Where Back goes from X |
| `[Step(X, Complete = true)]` | After success the flow completes |
| `[StepScreen(X)]` | The View method shown for step X |

`[Step]` is combined with an event route: `[Text]`, `[Callback]`, `[Media]`, `[Choice]`… An action without `Next` or
`Complete` stays on its step (handy for "add another photo").

## Buttons

```csharp
.Row(FlowButtons.Back("Back"), FlowButtons.Next("Next"))
.Row(FlowButtons.Edit("Change city", ProfileStep.City))
.Row(FlowButtons.Cancel("Cancel"))
```

They need no actions or callback strings and only work for this user, chat and opening.

## Choice buttons

```csharp
public enum Platform { Android, Ios, Windows }

[StepScreen(DeviceStep.Platform)]
public Message ChoosePlatform() => Message().Paragraph("Which device?")
    .Row(FlowButtons.Choice("Android", Platform.Android), FlowButtons.Choice("iPhone", Platform.Ios));
```

<!-- csharp: public class DeviceDraft { public Platform? Platform { get; set; } } partial class SnippetController : FlowController<DeviceDraft> { public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => null!; } -->
```csharp
[Step(DeviceStep.Platform, Next = DeviceStep.Name), Choice]
public void SelectPlatform(Platform platform) => Data.Platform = platform;
```

The callback carries only an index; the allowed values are the enum.

## Typed data

`FlowController<TData>` keeps one object for the whole opening, instead of `State` keys:

```csharp
public sealed class DeviceDraft
{
    public Platform? Platform { get; set; }
}

[Flow("new-device", typeof(DeviceStep), Start = DeviceStep.Platform)]
public sealed class NewDeviceController : FlowController<DeviceDraft>
{
    [Command("new_device")]
    public Task<IBotResult?> Open(CancellationToken ct) => Start(new DeviceDraft(), ct);

    [Step(DeviceStep.Platform, Next = DeviceStep.Name), Choice]
    public void SelectPlatform(Platform platform) => Data.Platform = platform;

    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => ...;
}
```

- `Data` is saved with the chat state after each update and removed on completion or cancel.
- `Start(data, step, ct)` starts at another step.
- `Data` of an ended or replaced opening throws `FlowExpiredException` (see [outdated buttons](#outdated-buttons)).

## Completion result

`FlowController<TData, TResult>`: the completing step returns a value, and `Completed` receives it:

```csharp
public sealed class NewDeviceController(IDevices devices, DeviceView view) : FlowController<DeviceDraft, Device>
{
    [Step(DeviceStep.Name, Previous = DeviceStep.Platform, Complete = true), Text]
    public Task<Device> SetName(string text, CancellationToken ct) =>
        devices.CreateAsync(text.Trim(), Data.Platform!.Value, ct);

    protected override Task<IBotResult?> Completed(Device device, BotContext context, CancellationToken ct)
    {
        ViewData.Set(device);
        return Task.FromResult<IBotResult?>(Edit(view.Card()));
    }
}
```

## Opening id

`Flow.OpeningId` is the same `Guid` for every update of one opening (and after a restart with a persistent storage).
Use it as an idempotency key so a repeated update doesn't create a second device:

<!-- csharp: public class DeviceDraft { public string? CreationKey { get; set; } } partial class SnippetController : FlowController<DeviceDraft> { public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => null!; } -->
```csharp
public Task<IBotResult?> Open(CancellationToken ct) =>
    Start(opening => new DeviceDraft { CreationKey = $"tg:{opening}" }, ct);
```

## Edit one field

`FlowButtons.Edit("Change city", ProfileStep.City)` opens just that step. After the input the editor closes and one
of these runs, in this order:

```csharp
[OnEdited(ProfileStep.City)]            // 1. for this step
public Task<IBotResult?> CityEdited(BotContext context, CancellationToken ct) => ...;

[OnEdited]                              // 2. for any step
public Task<IBotResult?> Edited(BotContext context, CancellationToken ct) => ...;

// 3. otherwise Completed
```

## Hooks

```csharp
[OnNext, Step(ProfileStep.Age)]
public Task BeforeNext(CancellationToken ct) => ...;   // runs before moving forward from Age; an exception cancels the move

[OnBack, Step(ProfileStep.City)]
public Task BeforeBack(CancellationToken ct) => ...;
```

## Start at another step

```csharp
public override async Task<IBotResult?> Started(BotContext context, CancellationToken ct) =>
    await profiles.HasAgeAsync(ct)
        ? await ShowStep(context, ProfileStep.City, ct)
        : await base.Started(context, ct);
```

The default `Started` resumes the saved step or shows `Start`.

## Prompts as separate messages

With `ManageMessages = true` the steps are sent as a separate prompt under the card that opened the flow. The prompt is
edited between steps and removed at the end; `EditOrigin` updates the original card:

<!-- csharp: public class RenameDraft; -->
```csharp
[Flow("rename", typeof(RenameStep), Start = RenameStep.Name, ManageMessages = true)]
public sealed class RenameController(DeviceView view) : FlowController<RenameDraft, Device>
{
    // steps as usual

    protected override Task<IBotResult?> Completed(Device device, BotContext context, CancellationToken ct)
    {
        ViewData.Set(device);
        return Task.FromResult<IBotResult?>(EditOrigin(view.Card()));
    }
}
```

`FlowButtons.Cancel("Cancel")` ends the run and removes the prompt. From code: `CancelFlow(context, ct)`.

## Validation on a step

```csharp
[Step(ProfileStep.Age, Next = ProfileStep.City), Text]
[ValidateWith(typeof(AgeCheck))]
[OnValidationFailure(ValidationFeedback.CurrentScreen)]       // show the Age screen again with errors
public Task SaveAge([FromInput] int age, CancellationToken ct) => profiles.SaveAgeAsync(age, ct);
```

## Outdated buttons

A Back/Next/Choice/Cancel button of an opening that ended or was replaced, or `FlowExpiredException` from your code:

- with `CallbackAnswerMode.Manual` — an alert "This screen is out of date. Please open it again.";
- with the default `Immediate` mode the button is already answered, so it stays silent;
- after text input — a message.

Change the text: `FlowExpiredMessage` in configuration, `SystemMessages(m => m.FlowExpired(...))` or a View derived from
`FlowExpiredView`. Throw it yourself when your data says the opening is no longer valid:

```csharp
if (device is null) throw new FlowExpiredException();
```

## Startup checks

Flow ids, enums, missing screens, inconsistent `Next`/`Previous`, `[Choice]` without exactly one enum parameter and
wrong signatures are reported at startup.
