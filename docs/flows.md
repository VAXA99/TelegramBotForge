# Enum-based flows

`FlowController : BotController` adds explicit step navigation to the existing action, view and result pipeline.
Controllers keep application work; views build ordinary immutable `Message` descriptions. No additional view base,
response type or screen context is needed. Existing controllers, routes, `View`, `IBotResult` and manual state remain usable.

## Complete example

```csharp
using TelegramBotForge;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;

public enum ProfileStep { Age, City }

[Flow("profile", typeof(ProfileStep), Start = ProfileStep.Age)]
[UpdateMapping("profile:")]
public sealed class ProfileController(IProfiles profiles, ProfileView view) : FlowController
{
    [Command("profile"), Callback("open")]
    public Task<IBotResult?> Open(BotContext context, CancellationToken ct) => Started(context, ct);

    [Step(ProfileStep.Age, Next = ProfileStep.City), Text]
    [ValidateWith(typeof(AdultAgeValidator))]
    [OnValidationFailure(ValidationFeedback.CurrentScreen)]
    public Task SaveAge([FromInput] int age, CancellationToken ct) => profiles.SaveAgeAsync(age, ct);

    [Step(ProfileStep.City, Previous = ProfileStep.Age, Complete = true), Text]
    public Task SaveCity(string text, CancellationToken ct) => profiles.SaveCityAsync(text, ct);

    [OnCompleted]
    public override async Task<IBotResult?> Completed(BotContext context, CancellationToken ct)
    {
        ViewData.Set("profile", await profiles.ReadAsync(ct));
        return Reply(view.Profile());
    }

    [OnEdited]
    public async Task<IBotResult?> Edited(BotContext context, CancellationToken ct)
    {
        ViewData.Set("profile", await profiles.ReadAsync(ct));
        return Reply(view.Profile());
    }

    [OnEdited(ProfileStep.City)]
    public async Task<IBotResult?> CityEdited(BotContext context, CancellationToken ct)
    {
        ViewData.Set("profile", await profiles.ReadAsync(ct));
        return Reply(view.Profile());
    }
}

public sealed class ProfileView : View
{
    [StepScreen(ProfileStep.Age)]
    public Message Age() => Message()
        .Heading("Возраст")
        .Paragraph("Сколько вам лет?")
        .ValidationErrors(Context.Validation)
        .Row(FlowButtons.Next("Далее"));

    [StepScreen(ProfileStep.City)]
    public Message City() => Message()
        .Heading("Город")
        .Paragraph("Где вы живёте?")
        .ValidationErrors(Context.Validation)
        .Row(FlowButtons.Back("Назад"), FlowButtons.Next("Готово"));

    public Message Profile() => Message()
        .Paragraph(ViewData.Get<string>("profile"))
        .Row(FlowButtons.Edit("Изменить возраст", ProfileStep.Age),
            FlowButtons.Edit("Изменить город", ProfileStep.City));
}

public interface IProfiles
{
    Task SaveAgeAsync(int age, CancellationToken ct);
    Task SaveCityAsync(string text, CancellationToken ct);
    Task<string> ReadAsync(CancellationToken ct);
}
```

Register `IProfiles` in DI and call `services.AddTelegramBot(configuration)`. Controllers and views are discovered in
the calling assembly; use `AddControllersFromAssembly` for other assemblies. Add the `AdultAgeValidator` from the
[validation guide](validation.md#validators) and register it with `services.AddScoped<AdultAgeValidator>()`.
An invalid format or age redisplays the current StepScreen with localized errors and skips the save action and
navigation hooks. The action receives an `int` after successful conversion and validation.

In this example `/profile` and the ordinary
callback `profile:open` open the flow. `UpdateMapping` prefixes only `[Callback]` templates, on both ordinary and flow
controllers. A template `gender:{gender}` becomes `profile:gender:{gender}`; commands and built-in navigation are unchanged.

Application input is responsible for saving its data. Entering a step by navigation displays its screen without calling
that step's input action. `Back` preserves data already saved by the application. Flow itself tracks the current step
and navigation binding: the application does not call `State.Set` to perform a transition. The `IProfiles` service in
the example saves application data, not Flow progress.

## Opening and step navigation

Each flow ID and enum type has exactly one owning controller. Set `Start` explicitly. Enum order has no navigation meaning;
`Previous`, `Next` and `Complete` are the only navigation declarations. Every defined step needs exactly one `StepScreen`.

`Started(BotContext, CancellationToken)` is virtual and marked `OnStarted`. Its default opens the saved full-flow step or
`Start`. An explicit Edit target wins over both saved progress and a choice made through `ShowStep` in an override:

```csharp
public override async Task<IBotResult?> Started(BotContext context, CancellationToken ct)
{
    var firstMissing = await profiles.FirstMissingStepAsync(ct);
    return await ShowStep(context, firstMissing, ct);
}
```

`Started` runs once when opening, including separate editing, rather than at every transition. Override it to choose an
initial screen, and return `base.Started(...)` or `ShowStep(...)` to use the built-in screen delivery and edit-target rules.
`Completed` is an abstract method that every concrete flow controller must override. It returns the ordinary result to
deliver after a full completion; there is no `CompletedScreen` annotation.

Combine `Step` with any existing event route (`Text`, `Callback`, `Media`, `Album`, etc.). The `[State]` route constraint is
unnecessary and cannot be combined with `Step`; the application may still use `ChatState` for its own data. After
successful input, a method's own `Next` or `Complete` triggers automatic navigation. A method
declaring neither stays on the step, even if another method declares navigation for that same step. This supports adding
several photos before pressing Next.

Navigation declarations from different methods of one step are merged. Repeated nonempty declarations must agree;
`Next` and `Complete` cannot coexist. A built-in Next/Back uses the merged description. If no direction exists, it does
nothing. Input exceptions do not trigger automatic navigation.

## Optional navigation hooks

```csharp
[Step(ProfileStep.City)]
[OnNext]
public Task PrepareCity(CancellationToken ct) => profiles.PrepareCityAsync(ct);

[Step(ProfileStep.City)]
[OnBack]
public Task LeaveCity(CancellationToken ct) => profiles.LeaveCityAsync(ct);
```

Hooks do not declare navigation. They run once before an available transition, through the ordinary action executor,
with constructor/parameter DI, filters and cancellation. An exception, validation rejection or a filter that does not
call the action prevents the transition. Hooks are not also registered as input handlers. Automatic forward navigation
after input uses the same OnNext hook; the destination's input action is never called by navigation. A hook does not
override `Next` or `Previous`; configure those on the steps, or use manual state and routes for a completely custom
transition model.

## Editing one field

Return any ordinary structured message containing `FlowButtons.Edit("Изменить возраст", ProfileStep.Age)` to offer an
editor, even when no flow is active. The enum type identifies its owning flow. The built-in action selects the target,
calls `Started` once and displays that step with the same operation's `BotContext`.

The step's existing input handlers are reused. A successful handler with `Next`/`Complete`, or the Next button, closes the
editor instead of continuing the full flow. Handlers with neither stay in the editor. Back also closes it, without undoing
saved data. Previously saved full-flow progress is retained for a later ordinary opening.

Exactly one closing handler is selected: `OnEdited(targetStep)`, then general `OnEdited`, then `Completed`. Names of
OnEdited methods are arbitrary. After it runs, no additional completion handler or next step is invoked.

## Screens, delivery and state

`StepScreen` methods belong to DI-resolved views, including ordinary classes marked `[View]`. They return `Message`,
`Task<Message>` or `ValueTask<Message>` and accept an optional `BotContext`, an optional `CancellationToken`, or both.
They receive the same context used by the controller. View subclasses already have initialized `Context` and `ViewData`
properties, so the example reads `Context.Validation` without a context parameter. ViewData is per-update prepared data,
not flow state; prepare keys needed by a destination screen in the controller/hook of the current operation.

Flow progress is kept in namespaced `ChatState` entries, using the existing `IStateStorage` and its default
`InMemoryStateStorage`. Navigation uses `context.State`, without rereading storage. The active flow, explicit step,
full/edit mode, opening identifier and full `MessageDelivery` are saved separately from application data. Completion
does not clear `ChatState.Current`, application fields or other mechanisms. Flow progress is separate from the manual
`ChatState.Current` value; do not modify Flow's internal entries yourself. Configure `UseStateStorage<T>()` to change
the backing store without changing the navigation algorithm. No visit history is maintained.

Screens use `DeliverMessage` and `OnDelivered`. The previous full receipt is passed when replacing a screen, including
associated media. Progress and actual output IDs are committed only when delivery is confirmed. An unavailable message
can be replaced, and the saved receipt uses its actual new ID. A send failure retains the previous step. Cleanup,
OnDelivered or finalizer failures after confirmed delivery retain the new receipt and progress; an old navigation button
cannot repeat that confirmed transition.

Use FlowButtons in structured `Message` rows, including nested components/details. Their callback data is bound at
delivery to the owning flow, user, chat, confirmed message and current opening. Reopening or moving to another screen
invalidates old navigation buttons. Edit links are also invalidated when a newer editor opens. Default update queues
serialize a conversation, as they do for ordinary stateful actions.

## Validation integration

Flows use the existing `BotContext.Validation`; there is no separate validation store. `[FromInput]` and `[ValidateWith]`
convert and validate before the action. Invalid input does not invoke the action or navigation hooks. With
`[OnValidationFailure(ValidationFeedback.CurrentScreen)]`, the current StepScreen is redisplayed with the same context
and prepared errors. Successful validation continues through the normal transition. See the
[validation guide](validation.md#flow) for examples and independent Next-button checks.

## Startup checks

Flow progress also references enum state identities. If upgrading from short persisted enum names, migrate/reset saved
conversations consistently, including active Flow/TemporaryInput return states. Renaming only ChatState.Current is not
sufficient for such records. See the [persisted-state migration](runtime-consistency.md#typed-state-identity-breaking-storage-change).

Startup rejects duplicate flow IDs/enum owners, invalid or foreign step values, missing screens, conflicting navigation,
ambiguous screens/hooks, invalid method signatures, duplicate general/step-specific OnEdited handlers, incorrect
Started/Completed overrides, and hidden or overloaded built-in navigation handlers. Commands and ordinary callback route
duplicates continue to use the existing startup checks, after applying UpdateMapping.
