# Проверка ввода

[Документация](../README.md) · [English](../en/07-validation.md) · **Русский**

Проверка выполняется до действия. Если ввод неверный, действие пропускается, а пользователь видит ошибки.

- [Число из текста](#число-из-текста) · [Свой валидатор](#свой-валидатор) · [Проверка значения кнопки](#проверка-значения-кнопки)
- [Несколько валидаторов](#несколько-валидаторов) · [Как показываются ошибки](#как-показываются-ошибки) · [Ошибки на своём экране](#ошибки-на-своём-экране)
- [Перевод кодов ошибок](#перевод-кодов-ошибок) · [Удалить неверное сообщение](#удалить-неверное-сообщение)
- [Загрузить объект по id из маршрута](#загрузить-объект-по-id-из-маршрута) · [Передать найденный объект в действие](#передать-найденный-объект-в-действие)
- [Проверка ввода или фильтр](#проверка-ввода-или-фильтр)

## Число из текста

```csharp
[State(Signup.Age), Text]
public IBotResult SaveAge([FromInput] int age) => ExitState($"Возраст {age} сохранён.");
```

`[FromInput]` превращает текст сообщения в тип параметра: `string`, `int`, `long`, `decimal`, `double`, `bool`,
`Guid`, enum и nullable-типы. Числа читаются с учётом языка пользователя.

| Ввод | Код ошибки |
|---|---|
| пусто / только пробелы | `Validation.Required` (nullable-параметр получает `null`) |
| «abc» для `int`, переполнение, неизвестное значение enum | `Validation.InvalidFormat` |

У действия `[Text]` с одним текстовым параметром `[FromInput]` можно не писать.

## Свой валидатор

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
public IBotResult SaveAge([FromInput] int age) => ExitState("Сохранено.");
```

Валидатор может быть асинхронным и пользоваться сервисами (только чтение; изменения — в действии).

## Проверка значения кнопки

```csharp
[Callback("plan:{code}")]
[ValidateWith(typeof(PlanAvailable))]
[OnValidationFailure(ValidationFeedback.Alert)]
public IBotResult Plan(string code) => ...
```

Значениям маршрута `[FromInput]` не нужен.

## Несколько валидаторов

```csharp
public IBotResult Save(
    [FromInput, ValidateWith(typeof(NotEmpty), Order = 1), ValidateWith(typeof(UniqueName), Order = 2)] string name) => ...
```

Если параметров несколько, вешайте `[ValidateWith]` на параметр; у валидаторов должны быть разные `Order`.
Все ошибки собираются в один ответ.

## Как показываются ошибки

| Атрибут | При ошибке |
|---|---|
| нет, или `[OnValidationFailure(ValidationFeedback.Message)]` | Отдельное сообщение с ошибками |
| `[OnValidationFailure(ValidationFeedback.Alert)]` | Всплывающее окно на кнопке (для текста — сообщение) |
| `[OnValidationFailure(ValidationFeedback.CurrentScreen)]` | Снова текущий шаг Flow, с ошибками |
| `[OnValidationFailure(typeof(AgeView), nameof(AgeView.Ask))]` | Ваш экран новым сообщением |

## Ошибки на своём экране

```csharp
public sealed class AgeView : View
{
    public Message Ask() => Message()
        .Heading("Сколько вам лет?")
        .ValidationErrors(Context.Validation);                       // без ошибок ничего не добавит

    public Message AskBold() => Message()
        .ValidationErrors(Context.Validation, error => Text.Bold(error.Message));
}
```

`Context.Validation.Status` — `NotRun`, `Valid` или `Invalid`; у `Errors` есть `Code`, `Arguments` и `Message`.

## Перевод кодов ошибок

Назовите ключи по кодам и задайте один шаблон:

```csharp
bot.UseLocalization(o =>
{
    o.SupportedCultures = ["en", "ru"];
    o.Translate = (key, culture) => Resources.ResourceManager.GetString(key, culture);
    o.ValidationMessageKey = "Error.{code}";            // "age_range" → "Error.age_range"
});
```

```
Error.age_range = Возраст должен быть от {0} до {1}
Error.Validation.InvalidFormat = Пришлите число
```

Аргументы `Failure(code, args)` подставляются в `{0}`, `{1}`. Без перевода показывается сам код. Для полного
контроля зарегистрируйте свой `IBotValidationMessageFormatter`.

## Удалить неверное сообщение

```csharp
[OnValidationFailure(ValidationFeedback.Message, DeleteInput = true)]
public IBotResult SaveName([FromInput, ValidateWith(typeof(NameCheck))] string name) => ...
```

Или для всех действий:

```json
{ "TelegramBotConfiguration": { "DeleteInvalidInput": true } }
```

Сообщение пользователя удаляется после показа ошибки. `[DeleteInput(DeleteInputOn.ValidationFailure)]` делает то же
для одного действия.

## Загрузить объект по id из маршрута

`IParameterBinder<T>` превращает значение маршрута в объект или отказывает с кодом ошибки — до действия:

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
public IBotResult Open(int id, OwnedDevice device) => ...         // устройство загружено и проверено

[Callback("device:delete:{id:int}")]
[OnValidationFailure(ValidationFeedback.Alert)]
public IBotResult Delete(int id, OwnedDevice device) => ...
```

- Binder находится в сборке контроллера или регистрируется через `bot.AddParameterBinder<OwnedDeviceBinder>()`.
- Отказ показывается как любая ошибка проверки.

## Передать найденный объект в действие

Валидатор, который уже нашёл объект, передаёт его через `Success(value)`:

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

## Проверка ввода или фильтр

Валидатор проверяет **значение** и возвращает коды ошибок. Проверка доступа («только админам», «нужна подписка») —
это [фильтр](08-pipeline.md#фильтры): он выполняется до проверки ввода и может остановить действие.
