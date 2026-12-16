# Генераторы и проверки при сборке

[Документация](../README.md) · [English](../en/13-generators.md) · **Русский**

`TelegramBotForge.Generators` работает при компиляции: создаёт типизированные ссылки для кнопок и ключи ресурсов и
сообщает об ошибках как об ошибках сборки.

- [Установка](#установка) · [Типизированные ссылки для кнопок](#типизированные-ссылки-для-кнопок) · [Необязательные части маршрута](#необязательные-части-маршрута)
- [Поддерживаемые значения](#поддерживаемые-значения) · [Типизированные ключи ресурсов](#типизированные-ключи-ресурсов) · [Message() вне экрана](#message-вне-экрана)
- [Ask и его ответ](#ask-и-его-ответ) · [Флоу](#флоу) · [Загрузчики и binder](#загрузчики-и-binder)
- [Все диагностики](#все-диагностики)

## Установка

```xml
<PackageReference Include="TelegramBotForge.Generators" Version="0.7.0" PrivateAssets="all" />
```

Из исходников: `<ProjectReference Include="..\TelegramBotForge.Generators\TelegramBotForge.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`.

## Типизированные ссылки для кнопок

```csharp
[UpdateMapping("shop:")]
public sealed class ShopController : BotController
{
    [Callback("product:{id:int}:{page:int}")]
    public IBotResult Product(int id, int page, IProducts products) => ...
}
```

Компилятор создаёт `ShopRoutes` в том же пространстве имён:

```csharp
Buttons.Action("Телефон", ShopRoutes.Product(id: 42, page: 2))      // "shop:product:42:2"
```

- В сигнатуре только параметры маршрута: сервисы, `BotContext` и `CancellationToken` не попадают.
- Неверный тип, пропущенный аргумент или переименованное действие — ошибка компиляции.
- Ссылка проверяется на лимит 64 байта при построении.
- Свой класс с тем же именем (`ShopRoutes`) — ошибка `TBF006`: удалите или переименуйте его.

## Необязательные части маршрута

```csharp
[UpdateMapping("premium:")]
public sealed class PremiumController : BotController
{
    [Callback("plan:{planId:long}")]
    [Callback("plan:{planId:long}:{source}")]
    public IBotResult Plan(long planId, string source = "") => ...
}
```

```csharp
PremiumRoutes.Plan(42)               // "premium:plan:42"
PremiumRoutes.Plan(42, "profile")    // "premium:plan:42:profile"
```

## Поддерживаемые значения

`string`, `bool`, `byte`, `short`, `int`, `long`, `float`, `double`, `decimal`, `Guid`, enum и их nullable-версии.
Числа пишутся без учёта языка, `bool` — как `1`/`0`, enum — числом. Строка не может быть пустой или содержать `:`.

## Типизированные ключи ресурсов

```xml
<ItemGroup>
  <AdditionalFiles Include="Resources\*.resx" />
</ItemGroup>
```

Для `Strings.resx` с ключами `Menu.Title`, `Common.Back`, `Command.Devices.Rename` получится:

```csharp
Str.Menu.Title                 // "Menu.Title"
Str.Common.Back                // "Common.Back"
Str.Command.Devices.Rename     // "Command.Devices.Rename"
```

`Str` — `internal`, в корневом пространстве имён проекта. Ключ, который одновременно и значение, и группа
(`Command.Devices` и `Command.Devices.Rename`), получает суффикс `Key`: `Str.Command.DevicesKey`.

Предупреждения:

- `BOTF002` — ключа из `Strings.resx` нет в `Strings.ru.resx` (или другом языковом файле);
- `BOTF003` — файл не читается как resx.

## Message() вне экрана

`Message()` вызывается в публичном методе-экране View. Анализатор находит ошибку прямо при наборе:

```csharp
public sealed class CardView : View
{
    public Message Card() => Footer(Message().Heading("Карточка"));    // правильно

    private Message Header() => Message().Heading("x");                // BOTF001
    private static Message Footer(Message m) => m.Paragraph("…");      // правильно: получает сообщение
}
```

## Ask и его ответ

Без анализатора эти ошибки проявятся, только когда пользователь ответит:

```csharp
[Callback("rename:{id:int}")]
public IBotResult Rename(int id) => Ask(view.NamePrompt(), nameof(SetName), new { id });    // правильно

public IBotResult Typo() => Ask(view.NamePrompt(), "SetNmae");                // BOTF004: нет такого метода с [Answer]
public IBotResult NoId() => Ask(view.NamePrompt(), nameof(SetName));          // BOTF005: [Answer("id")] нужен id

[Answer("id")]
public IBotResult SetName(int id, string text) => ...
```

## Флоу

Без анализатора эти ошибки останавливают бота при запуске или ломают нажатие кнопки:

```csharp
public enum DeviceStep { Platform, Name }

[Flow("new-device", typeof(DeviceStep))]                  // BOTF007 без [Flow] или без FlowController
public sealed class NewDeviceController : FlowController
{
    [Step(DeviceStep.Name, Next = Signup.Age), Text]      // BOTF008: Next должен быть DeviceStep
    public void SetName(string text) { }

    public IBotResult Done() => EditOrigin(view.Card());  // BOTF006: нужен ManageMessages = true

    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => ...;
}

public sealed class DeviceView : View
{
    [StepScreen(DeviceStep.Name)] public Message Name() => Message().Paragraph("Имя?");
    // BOTF009 (предупреждение): у DeviceStep.Platform нет [StepScreen]
    // BOTF010: второй [StepScreen(DeviceStep.Name)] в любом месте
}
```

## Загрузчики и binder

Загрузчик и binder находятся по типу, поэтому для каждого типа нужен ровно один:

```csharp no-compile
public sealed class DeviceBinder : IParameterBinder<Device> { ... }         // BOTF011 (предупреждение): два binder
public sealed class CachedDeviceBinder : IParameterBinder<Device> { ... }   // для Device, не используется ни один

[Needs<Account>]                                    // BOTF012 (предупреждение): нет IViewDataLoader<Account>
public sealed class ProfileController : BotController { ... }
```

Можно и зарегистрировать один явно (`bot.AddParameterBinder<DeviceBinder>()`, `bot.AddViewDataLoader<AccountLoader>()`);
тогда отключите предупреждение через `#pragma warning disable` или `.editorconfig`.

## Все диагностики

| Id | Уровень | Что значит |
|---|---|---|
| `TBF001` | Ошибка | У плейсхолдера нет параметра действия |
| `TBF002` | Ошибка | Тип параметра не подходит к ограничению плейсхолдера |
| `TBF003` | Ошибка | Неподдерживаемый тип параметра, значение по умолчанию или сигнатура |
| `TBF004` | Ошибка | Варианты маршрута нельзя однозначно выбрать |
| `TBF005` | Ошибка | Конфликт сгенерированных методов |
| `TBF006` | Ошибка | Класс `...Routes` конфликтует с существующим типом |
| `TBF007` | Ошибка | Неверный шаблон или префикс, либо маршрут не влезает в 64 байта |
| `BOTF001` | Ошибка | `Message()` вне публичного метода-экрана |
| `BOTF002` | Предупреждение | У ключа ресурса нет перевода в языковом файле |
| `BOTF003` | Предупреждение | Файл ресурсов не читается |
| `BOTF004` | Ошибка | `Ask` указывает на метод без `[Answer]` |
| `BOTF005` | Ошибка | `Ask` не передаёт значение, нужное `[Answer(...)]` |
| `BOTF006` | Ошибка | `EditOrigin` во флоу без `ManageMessages = true` |
| `BOTF007` | Ошибка | `FlowController` без `[Flow]` или `[Flow]` на другом классе |
| `BOTF008` | Ошибка | Значение шага из другого enum, чем у флоу |
| `BOTF009` | Предупреждение | У шага нет `[StepScreen]` |
| `BOTF010` | Ошибка | Два `[StepScreen]` для одного шага |
| `BOTF011` | Предупреждение | Несколько загрузчиков или binder для одного типа |
| `BOTF012` | Предупреждение | `[Needs<T>]` без `IViewDataLoader<T>` |
