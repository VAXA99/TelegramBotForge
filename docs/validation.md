# Declarative input validation

The action pipeline selects an action, checks guards and runs action filters before converting input and running its
validators. Invalid input skips the controller action and returns one configured feedback result. Existing result
delivery and completion still run normally. Validators check values; they do not send messages, select screens, move
flows or commit business changes. Exceptions from validators are processing errors, not validation failures.

Use [action filters](../README.md#filters) for access checks, subscription requirements and auditing. A filter controls
whether processing continues with `next()`; an `IInputValidator<T>` checks a typed value and returns error codes. Filters
wrap conversion, validators and the action, so a filter that denies access also prevents validation from running.

## Input and conversion

```csharp
using TelegramBotForge;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;

[State(Signup.Age), Text]
[ValidateWith(typeof(AdultAgeValidator))]
[OnValidationFailure(typeof(AgeView), nameof(AgeView.Prompt))]
public async Task<IBotResult> SaveAge([FromInput] int age, CancellationToken ct)
{
    await ages.SaveAsync(Context.UserId!.Value, age, ct);
    return ExitState("Age saved.");
}
```

The source chooses where a value comes from, conversion produces its declared type, and validation checks that value.
`[FromInput]` reads `BotContext.Text`, never callback data or a service. A single unambiguous unbound supported data
parameter of a `[Text]` action may omit it; context, cancellation and registered services do not count. Existing
`string text` binding is preserved. Ambiguous parameters or a conflict with another explicit source fail startup.
Callback placeholders already have a source and do not need `[FromInput]`:

```csharp
[Callback("premium:plan:{planId:long}")]
[ValidateWith(typeof(AvailablePlanValidator))]
[OnValidationFailure(ValidationFeedback.Alert)]
public IBotResult Plan(long planId) => Reply("Plan available.");
```

Text input supports `string`, `int`, `long`, `decimal`, `double`, `bool`, `Guid`, enums and nullable value types.
Whitespace-only input is missing: nullable values and nullable strings become null; other inputs get
`Validation.Required`. Failed conversion, overflow, undefined enum values, NaN and infinity get
`Validation.InvalidFormat`. Raw input is not included in either error. Nonempty strings are preserved as entered.
Boolean input accepts true/false, case-insensitively, and 1/0. Numeric conversion uses the current context culture,
or `CurrentCulture` when no context culture is set: integers use `NumberStyles.Integer`, decimal uses
`NumberStyles.Number`, and double uses `NumberStyles.Float | NumberStyles.AllowThousands`. Existing callback route
conversion stays invariant and also rejects non-finite floating-point values. Each input parameter is converted once,
and its typed value is shared with its validators and action.

## Validators

```csharp
public sealed class AdultAgeValidator : IInputValidator<int>
{
    public ValueTask<ValidationCheck> ValidateAsync(int age, BotContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(age is >= 18 and <= 120
            ? ValidationCheck.Success()
            : ValidationCheck.Failure("Validation.Age.Range", 18, 120));
    }
}
```

Register it in DI:

```csharp
services.AddScoped<AdultAgeValidator>();
```

The validator is resolved from the current operation's DI scope. It can have read-only dependencies and await them:

```csharp
public sealed class AvailablePlanValidator(IPlanReader plans) : IInputValidator<long>
{
    public async ValueTask<ValidationCheck> ValidateAsync(long planId, BotContext context, CancellationToken ct) =>
        await plans.IsAvailableAsync(planId, ct)
            ? ValidationCheck.Success()
            : ValidationCheck.Failure("Validation.Plan.Unavailable");
}
```

Register this application validator and its `IPlanReader` dependency:

```csharp
services.AddScoped<AvailablePlanValidator>();
```

`IPlanReader` is an application service. Apply `[ValidateWith(typeof(AdultAgeValidator))]` to an action when exactly one
data parameter matches the validator, or put it on a particular parameter when there are several:

```csharp
public IBotResult Save([FromInput, ValidateWith(typeof(AdultAgeValidator))] int age) => Reply("Saved.");
```

Multiple validators on one action must specify **distinct** `Order` values; lower values run first. Each validly
converted parameter is checked once by each assigned validator; conversion failure skips validators for that parameter.
Failures are collected into one response. `ValidationCheck.Failure(code, arguments)` creates one failure;
`ValidationCheck.Failure(IEnumerable<ValidationFailure>)` accepts several. Codes and argument collections are
snapshotted, not deep copies of referenced argument objects. Validators may not return null.

### Replacing a manual filter

To migrate an existing `AdultAgeFilter`, move its age rule into `AdultAgeValidator` above, register the validator in DI
and replace the action's `UseFilter<AdultAgeFilter>` annotation with `ValidateWith`. The action accepts the converted
value directly:

```csharp
[State(Signup.Age), Text]
[ValidateWith(typeof(AdultAgeValidator))]
[OnValidationFailure(ValidationFeedback.Message)]
public IBotResult SaveAge([FromInput] int age) => ExitState($"Age {age} saved.");
```

The same converted value reaches the validator and action. Error screens read `Context.Validation` directly; no
`ageError` in ViewData or message delivery from the filter is needed. Filters used for authorization or auditing can
remain on the same controller or action; see the [admin access example](../README.md#filters).

## Feedback and Views

`[OnValidationFailure]` selects one result; omitting it defaults to Message:

| Setting | Behavior |
| --- | --- |
| `ValidationFeedback.Message` | Sends one safely escaped message containing the localized errors. |
| `ValidationFeedback.Alert` | Answers a callback with an alert, or sends a normal message for incoming text. |
| `ValidationFeedback.CurrentScreen` | Redisplays the current Flow step and does not advance it. Requires a Flow step input action. |
| `typeof(AgeView), nameof(AgeView.Prompt)` | Resolves the View from the operation scope and sends its screen as a new message. |

For example, use `[OnValidationFailure(ValidationFeedback.Message)]` for a separate message,
`[OnValidationFailure(ValidationFeedback.Alert)]` for a callback alert, or
`[OnValidationFailure(ValidationFeedback.CurrentScreen)]` on a Flow step. Callback alert text is limited to the first
200 Unicode characters to fit Telegram's callback answer limit.

The screen can return `Message`, `Task<Message>` or `ValueTask<Message>` and optionally accept `BotContext` and/or
`CancellationToken`. It can belong to a `View` subclass or an existing `[View]` factory. It shares the operation's
Context and ViewData. The failed action is not invoked to prepare screen
data: ViewData contains only data from middleware and already executed stages, never a previous update's ViewData.
Populate any required feedback data in an earlier stage. For example, the custom screen from the input example is:

```csharp
using TelegramBotForge.Views;

public sealed class AgeView : View
{
    public Message Prompt() => Message()
        .Heading("How old are you?")
        .ValidationErrors(Context.Validation);
}
```

`ValidationErrors(Context.Validation)` renders escaped localized errors, optionally using
`render: error => Text.Bold(error.Message)`; it never validates or sends.

The callback dispatcher defers the automatic empty acknowledgment for callbacks that can return validation alerts,
even in Immediate mode. The alert is the only callback answer; other feedback does not also produce an alert. On success
no feedback is generated and the action runs normally. A validator exception follows the normal error pipeline.

## Flow

```csharp
[Text, Step(ProfileStep.Age, Next = ProfileStep.City)]
[ValidateWith(typeof(AdultAgeValidator))]
[OnValidationFailure(ValidationFeedback.CurrentScreen)]
public async Task<IBotResult?> SaveAge([FromInput] int age, CancellationToken ct)
{
    await profiles.SetAgeAsync(Context.UserId!.Value, age, ct);
    return null;
}
```

Invalid input does not call the action, OnNext, OnCompleted or OnEdited and does not advance or close a separate editor.
CurrentScreen uses the existing StepScreen and tracked delivery. Successful input records Valid and uses ordinary Flow
transitions. Navigation buttons are independent actions: validate required saved data in an OnNext hook too, or do not
offer Next until it is appropriate. Validation is not a replacement for transactional business checks.

## Localization and lifetime

Register an `IBotValidationMessageFormatter` to convert codes and arguments using the update culture. For example:

```csharp
using System.Globalization;
using TelegramBotForge.Validation;

public sealed class ApplicationValidationFormatter(ILocalizationService localization) : IBotValidationMessageFormatter
{
    public string Format(string code, IReadOnlyList<object?> arguments, CultureInfo culture) =>
        string.Format(culture, localization.Get(code), arguments.ToArray());
}
```

Register the formatter:

```csharp
services.AddScoped<IBotValidationMessageFormatter, ApplicationValidationFormatter>();
```

`ILocalizationService` is application-owned. The default formatter returns the code. Formatting happens in the current
operation, not at startup, and error messages are plain text. `Context.Validation` starts at NotRun, becomes Valid or
Invalid after a check, and is replaced by the next check. It is not stored in ChatState, copied to ViewData, or carried
to a later update. A service or Flow hook with no checks does not reset it. Error and argument collections are immutable
snapshots; the lifetime of referenced objects remains the application's responsibility.
