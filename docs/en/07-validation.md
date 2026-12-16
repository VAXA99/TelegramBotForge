# Validation

[Docs](../README.md) · **English** · [Русский](../ru/07-validation.md)

Validation runs before the action. If the input is wrong, the action is skipped and the user sees the errors.

- [Take a number from text](#take-a-number-from-text) · [Write a validator](#write-a-validator) · [Check a button value](#check-a-button-value)
- [Several validators](#several-validators) · [How errors are shown](#how-errors-are-shown) · [Show errors on your own screen](#show-errors-on-your-own-screen)
- [Translate error codes](#translate-error-codes) · [Delete the wrong message](#delete-the-wrong-message)
- [Load an object by route id](#load-an-object-by-route-id) · [Pass the found object to the action](#pass-the-found-object-to-the-action)
- [Validation vs filters](#validation-vs-filters)

## Take a number from text

```csharp
[State(Signup.Age), Text]
public IBotResult SaveAge([FromInput] int age) => ExitState($"Age {age} saved.");
```

`[FromInput]` converts the message text to the parameter type: `string`, `int`, `long`, `decimal`, `double`, `bool`,
`Guid`, enums and nullable types. Numbers use the user's culture.

| Input | Error code |
|---|---|
| empty / only spaces | `Validation.Required` (a nullable parameter gets `null`) |
| "abc" for `int`, overflow, unknown enum | `Validation.InvalidFormat` |

A single text parameter of a `[Text]` action may omit `[FromInput]`.

## Write a validator

```csharp
public sealed class AgeCheck : IInputValidator<int>
{
    public ValueTask<ValidationCheck> ValidateAsync(int age, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(age is >= 18 and <= 120
            ? ValidationCheck.Success()
            : ValidationCheck.Failure("age_range", 18, 120));
}

services.AddScoped<AgeCheck>();
```

```csharp
[State(Signup.Age), Text]
[ValidateWith(typeof(AgeCheck))]
public IBotResult SaveAge([FromInput] int age) => ExitState("Saved.");
```

Validators may be async and use services (read-only work; changes belong to the action).

## Check a button value

```csharp
[Callback("plan:{code}")]
[ValidateWith(typeof(PlanAvailable))]
[OnValidationFailure(ValidationFeedback.Alert)]
public IBotResult Plan(string code) => ...
```

Route values need no `[FromInput]`.

## Several validators

```csharp
public IBotResult Save(
    [FromInput, ValidateWith(typeof(NotEmpty), Order = 1), ValidateWith(typeof(UniqueName), Order = 2)] string name) => ...
```

Put `[ValidateWith]` on a parameter when the action has several; give validators distinct `Order` values.
All errors are collected into one answer.

## How errors are shown

| Attribute | On failure |
|---|---|
| none, or `[OnValidationFailure(ValidationFeedback.Message)]` | A separate message with the errors |
| `[OnValidationFailure(ValidationFeedback.Alert)]` | An alert on the button (a message for text) |
| `[OnValidationFailure(ValidationFeedback.CurrentScreen)]` | The current Flow step again, with errors |
| `[OnValidationFailure(typeof(AgeView), nameof(AgeView.Ask))]` | Your View screen as a new message |

## Show errors on your own screen

```csharp
public sealed class AgeView : View
{
    public Message Ask() => Message()
        .Heading("How old are you?")
        .ValidationErrors(Context.Validation);                       // nothing is added when there are no errors

    public Message AskBold() => Message()
        .ValidationErrors(Context.Validation, error => Text.Bold(error.Message));
}
```

`Context.Validation.Status` is `NotRun`, `Valid` or `Invalid`; `Errors` have `Code`, `Arguments` and `Message`.

## Translate error codes

Name the keys after the codes and set one template:

```csharp
bot.UseLocalization(o =>
{
    o.SupportedCultures = ["en", "ru"];
    o.Translate = (key, culture) => Resources.ResourceManager.GetString(key, culture);
    o.ValidationMessageKey = "Error.{code}";            // "age_range" → "Error.age_range"
});
```

```
Error.age_range = Age must be from {0} to {1}
Error.Validation.InvalidFormat = Please send a number
```

Arguments of `Failure(code, args)` fill `{0}`, `{1}`. Without a translation the code itself is shown. For full control
register your own `IBotValidationMessageFormatter`.

## Delete the wrong message

```csharp
[OnValidationFailure(ValidationFeedback.Message, DeleteInput = true)]
public IBotResult SaveName([FromInput, ValidateWith(typeof(NameCheck))] string name) => ...
```

Or for every action:

```json
{ "TelegramBotConfiguration": { "DeleteInvalidInput": true } }
```

The user's message is deleted after the error is shown. `[DeleteInput(DeleteInputOn.ValidationFailure)]` does the same
for one action.

## Load an object by route id

An `IParameterBinder<T>` turns a route value into an object, or refuses with an error code, before the action:

```csharp
public sealed class OwnedDeviceBinder(IDevices devices) : IParameterBinder<OwnedDevice>
{
    public async ValueTask<ValidationCheck> BindAsync(BotContext context, IReadOnlyDictionary<string, object?> route, CancellationToken ct)
    {
        var device = await devices.FindAsync((int)route["id"]!, ct);
        return device?.OwnerId == context.UserId
            ? ValidationCheck.Success(new OwnedDevice(device))
            : ValidationCheck.Failure("device_not_found");
    }
}
```

```csharp
[Callback("device:{id:int}")]
public IBotResult Open(int id, OwnedDevice device) => ...         // device is loaded and checked

[Callback("device:delete:{id:int}")]
[OnValidationFailure(ValidationFeedback.Alert)]
public IBotResult Delete(int id, OwnedDevice device) => ...
```

- The binder is found in the controller's assembly or registered with `bot.AddParameterBinder<OwnedDeviceBinder>()`.
- A refusal is shown like any validation error.

## Pass the found object to the action

A validator that already found an object can hand it over with `Success(value)`:

```csharp
public sealed class PlanCheck(IPlans plans) : IInputValidator<string>
{
    public async ValueTask<ValidationCheck> ValidateAsync(string code, BotContext context, CancellationToken ct) =>
        await plans.FindAsync(code, ct) is { } plan
            ? ValidationCheck.Success(plan)
            : ValidationCheck.Failure("plan_unknown");
}

[Callback("buy:{code}")]
public IBotResult Buy([ValidateWith(typeof(PlanCheck))] string code, [FromValidated] Plan plan) => Invoice(plan.Code);
```

## Validation vs filters

A validator checks a **value** and returns error codes. An access check ("admins only", "needs a subscription") is a
[filter](08-pipeline.md#filters): it runs before validation and can stop the action.
