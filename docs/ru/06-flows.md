# Flow: пошаговые формы

[Документация](../README.md) · [English](../en/06-flows.md) · **Русский**

Flow — форма с шагами-enum, автоматическими экранами, кнопками «Назад/Далее» и правкой отдельных полей. Вы описываете
переходы, библиотека хранит прогресс.

- [Полный пример](#полный-пример) · [Шаги и переходы](#шаги-и-переходы) · [Кнопки](#кнопки)
- [Кнопки выбора](#кнопки-выбора) · [Типизированные данные](#типизированные-данные) · [Результат завершения](#результат-завершения)
- [Id открытия](#id-открытия) · [Правка одного поля](#правка-одного-поля) · [Хуки](#хуки) · [Начать с другого шага](#начать-с-другого-шага)
- [Вопросы отдельными сообщениями](#вопросы-отдельными-сообщениями) · [Проверка ввода на шаге](#проверка-ввода-на-шаге)
- [Устаревшие кнопки](#устаревшие-кнопки) · [Проверки при старте](#проверки-при-старте)

## Полный пример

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
    public Message Age() => Message().Heading("Сколько вам лет?").ValidationErrors(Context.Validation);

    [StepScreen(ProfileStep.City)]
    public Message City() => Message().Heading("Ваш город?").Row(FlowButtons.Back("Назад"));

    public Message Done() => Message().Paragraph("Профиль сохранён.");
}
```

`/profile` показывает Age; верный возраст сохраняется и открывается City; город завершает форму и вызывает `Completed`.

## Шаги и переходы

| Атрибут | Смысл |
|---|---|
| `[Flow("id", typeof(Steps), Start = ...)]` | Форма, её enum и первый шаг |
| `[Step(X, Next = Y)]` | Действие ввода шага X; после успеха — шаг Y |
| `[Step(X, Previous = W)]` | Куда ведёт «Назад» с шага X |
| `[Step(X, Complete = true)]` | После успеха форма завершается |
| `[StepScreen(X)]` | Метод View, который показывается на шаге X |

`[Step]` сочетается с маршрутом события: `[Text]`, `[Callback]`, `[Media]`, `[Choice]`… Действие без `Next` и
`Complete` остаётся на своём шаге (удобно для «добавить ещё фото»).

## Кнопки

```csharp
.Row(FlowButtons.Back("Назад"), FlowButtons.Next("Далее"))
.Row(FlowButtons.Edit("Изменить город", ProfileStep.City))
.Row(FlowButtons.Cancel("Отмена"))
```

Им не нужны действия и строки callback, и работают они только для этого пользователя, чата и открытия.

## Кнопки выбора

```csharp
public enum Platform { Android, Ios, Windows }

[StepScreen(DeviceStep.Platform)]
public Message ChoosePlatform() => Message().Paragraph("Какое устройство?")
    .Row(FlowButtons.Choice("Android", Platform.Android), FlowButtons.Choice("iPhone", Platform.Ios));
```

<!-- csharp: public class DeviceDraft { public Platform? Platform { get; set; } } partial class SnippetController : FlowController<DeviceDraft> { public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => null!; } -->
```csharp
[Step(DeviceStep.Platform, Next = DeviceStep.Name), Choice]
public void SelectPlatform(Platform platform) => Data.Platform = platform;
```

В callback лежит только индекс; допустимые значения — это enum.

## Типизированные данные

`FlowController<TData>` хранит один объект на всё открытие вместо ключей `State`:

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

- `Data` сохраняется вместе с состоянием чата после каждого обновления и удаляется при завершении или отмене.
- `Start(data, step, ct)` начинает с другого шага.
- `Data` завершённого или заменённого открытия бросает `FlowExpiredException` (см. [устаревшие кнопки](#устаревшие-кнопки)).

## Результат завершения

`FlowController<TData, TResult>`: последний шаг возвращает значение, и `Completed` его получает:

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

## Id открытия

`Flow.OpeningId` — один и тот же `Guid` для всех обновлений одного открытия (и после перезапуска, если хранилище
постоянное). Это ключ идемпотентности: повторное обновление не создаст второе устройство:

<!-- csharp: public class DeviceDraft { public string? CreationKey { get; set; } } partial class SnippetController : FlowController<DeviceDraft> { public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => null!; } -->
```csharp
public Task<IBotResult?> Open(CancellationToken ct) =>
    Start(opening => new DeviceDraft { CreationKey = $"tg:{opening}" }, ct);
```

## Правка одного поля

`FlowButtons.Edit("Изменить город", ProfileStep.City)` открывает только этот шаг. После ввода редактор закрывается и
вызывается одно из этого, по порядку:

```csharp
[OnEdited(ProfileStep.City)]            // 1. для этого шага
public Task<IBotResult?> CityEdited(BotContext context, CancellationToken ct) => ...;

[OnEdited]                              // 2. для любого шага
public Task<IBotResult?> Edited(BotContext context, CancellationToken ct) => ...;

// 3. иначе Completed
```

## Хуки

```csharp
[OnNext, Step(ProfileStep.Age)]
public Task BeforeNext(CancellationToken ct) => ...;   // перед переходом вперёд с Age; исключение отменяет переход

[OnBack, Step(ProfileStep.City)]
public Task BeforeBack(CancellationToken ct) => ...;
```

## Начать с другого шага

```csharp
public override async Task<IBotResult?> Started(BotContext context, CancellationToken ct) =>
    await profiles.HasAgeAsync(ct)
        ? await ShowStep(context, ProfileStep.City, ct)
        : await base.Started(context, ct);
```

Стандартный `Started` продолжает с сохранённого шага или показывает `Start`.

## Вопросы отдельными сообщениями

С `ManageMessages = true` шаги отправляются отдельным сообщением-вопросом под карточкой, с которой открыта форма.
Вопрос редактируется между шагами и удаляется в конце; `EditOrigin` обновляет исходную карточку:

<!-- csharp: public class RenameDraft; -->
```csharp
[Flow("rename", typeof(RenameStep), Start = RenameStep.Name, ManageMessages = true)]
public sealed class RenameController(DeviceView view) : FlowController<RenameDraft, Device>
{
    // шаги как обычно

    protected override Task<IBotResult?> Completed(Device device, BotContext context, CancellationToken ct)
    {
        ViewData.Set(device);
        return Task.FromResult<IBotResult?>(EditOrigin(view.Card()));
    }
}
```

`FlowButtons.Cancel("Отмена")` завершает прохождение и удаляет вопрос. Из кода — `CancelFlow(context, ct)`.

## Проверка ввода на шаге

```csharp
[Step(ProfileStep.Age, Next = ProfileStep.City), Text]
[ValidateWith(typeof(AgeCheck))]
[OnValidationFailure(ValidationFeedback.CurrentScreen)]       // снова экран Age, с ошибками
public Task SaveAge([FromInput] int age, CancellationToken ct) => profiles.SaveAgeAsync(age, ct);
```

## Устаревшие кнопки

Кнопка «Назад/Далее/выбор/Отмена» завершённого или заменённого открытия либо `FlowExpiredException` из вашего кода:

- при `CallbackAnswerMode.Manual` — окно «This screen is out of date. Please open it again.»;
- при режиме по умолчанию `Immediate` на кнопку уже ответили, поэтому она молчит;
- после текстового ввода — сообщение.

Текст меняется через `FlowExpiredMessage` в конфигурации, `SystemMessages(m => m.FlowExpired(...))` или наследника
`FlowExpiredView`. Бросайте исключение сами, если ваши данные говорят, что открытие больше не действительно:

```csharp
if (device is null) throw new FlowExpiredException();
```

## Проверки при старте

Id форм, enum, отсутствующие экраны, несогласованные `Next`/`Previous`, `[Choice]` не с одним enum-параметром и
неверные сигнатуры обнаруживаются при старте.
