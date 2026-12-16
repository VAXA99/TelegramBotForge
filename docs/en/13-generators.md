# Generators and build-time checks

[Docs](../README.md) · **English** · [Русский](../ru/13-generators.md)

`TelegramBotForge.Generators` works at compile time: it creates typed callback links and resource keys and reports
mistakes as build errors.

- [Install](#install) · [Typed callback links](#typed-callback-links) · [Optional parts of a route](#optional-parts-of-a-route)
- [Supported values](#supported-values) · [Typed resource keys](#typed-resource-keys) · [Message() outside a screen](#message-outside-a-screen)
- [Ask and its answer](#ask-and-its-answer) · [Flows](#flows) · [Loaders and binders](#loaders-and-binders)
- [All diagnostics](#all-diagnostics)

## Install

```xml
<PackageReference Include="TelegramBotForge.Generators" Version="0.7.0" PrivateAssets="all" />
```

From the source repository: `<ProjectReference Include="..\TelegramBotForge.Generators\TelegramBotForge.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`.

## Typed callback links

```csharp
[UpdateMapping("shop:")]
public sealed class ShopController : BotController
{
    [Callback("product:{id:int}:{page:int}")]
    public IBotResult Product(int id, int page, IProducts products) => ...
}
```

The compiler creates `ShopRoutes` in the same namespace:

```csharp
Buttons.Action("Phone", ShopRoutes.Product(id: 42, page: 2))      // "shop:product:42:2"
```

- Only route parameters are in the signature: services, `BotContext` and `CancellationToken` are left out.
- A wrong type, a missing argument or a renamed action is a compile error.
- The link is checked against the 64-byte limit when it is built.
- A class named like the generated one (`ShopRoutes`) is an error `TBF006`: delete or rename your own.

## Optional parts of a route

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

## Supported values

`string`, `bool`, `byte`, `short`, `int`, `long`, `float`, `double`, `decimal`, `Guid`, enums and their nullable
versions. Numbers are written without culture, `bool` as `1`/`0`, enums as numbers. A string must not be empty or
contain `:`.

## Typed resource keys

```xml
<ItemGroup>
  <AdditionalFiles Include="Resources\*.resx" />
</ItemGroup>
```

For `Strings.resx` with keys `Menu.Title`, `Common.Back`, `Command.Devices.Rename` you get:

```csharp
Str.Menu.Title                 // "Menu.Title"
Str.Common.Back                // "Common.Back"
Str.Command.Devices.Rename     // "Command.Devices.Rename"
```

`Str` is `internal`, in the project's root namespace. A key that is both a value and a group
(`Command.Devices` and `Command.Devices.Rename`) gets the suffix `Key`: `Str.Command.DevicesKey`.

Warnings:

- `BOTF002` — a key of `Strings.resx` is missing in `Strings.ru.resx` (or another culture file);
- `BOTF003` — a file could not be read as resx.

## Message() outside a screen

`Message()` must be called in a public screen method of a View. The analyzer finds the mistake while you type:

```csharp
public sealed class CardView : View
{
    public Message Card() => Footer(Message().Heading("Card"));        // fine

    private Message Header() => Message().Heading("x");                // BOTF001
    private static Message Footer(Message m) => m.Paragraph("…");      // fine: receives a message
}
```

## Ask and its answer

Without the analyzer these mistakes show up only when a user answers:

```csharp
[Callback("rename:{id:int}")]
public IBotResult Rename(int id) => Ask(view.NamePrompt(), nameof(SetName), new { id });    // fine

public IBotResult Typo() => Ask(view.NamePrompt(), "SetNmae");                // BOTF004: no such [Answer] method
public IBotResult NoId() => Ask(view.NamePrompt(), nameof(SetName));          // BOTF005: [Answer("id")] needs id

[Answer("id")]
public IBotResult SetName(int id, string text) => ...
```

## Flows

Without the analyzer these stop the bot at startup, or fail when a button is pressed:

```csharp
public enum DeviceStep { Platform, Name }

[Flow("new-device", typeof(DeviceStep))]                  // BOTF007 without [Flow] or without FlowController
public sealed class NewDeviceController : FlowController
{
    [Step(DeviceStep.Name, Next = Signup.Age), Text]      // BOTF008: Next must be a DeviceStep
    public void SetName(string text) { }

    public IBotResult Done() => EditOrigin(view.Card());  // BOTF006: needs ManageMessages = true

    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => ...;
}

public sealed class DeviceView : View
{
    [StepScreen(DeviceStep.Name)] public Message Name() => Message().Paragraph("Name?");
    // BOTF009 (warning): DeviceStep.Platform has no [StepScreen]
    // BOTF010: a second [StepScreen(DeviceStep.Name)] anywhere
}
```

## Loaders and binders

A loader and a binder are found by type, so each type needs exactly one:

```csharp no-compile
public sealed class DeviceBinder : IParameterBinder<Device> { ... }         // BOTF011 (warning): two binders
public sealed class CachedDeviceBinder : IParameterBinder<Device> { ... }   // for Device, none is used

[Needs<Account>]                                    // BOTF012 (warning): no IViewDataLoader<Account>
public sealed class ProfileController : BotController { ... }
```

Registering one explicitly (`bot.AddParameterBinder<DeviceBinder>()`, `bot.AddViewDataLoader<AccountLoader>()`) also
works; then silence the warning with `#pragma warning disable` or `.editorconfig`.

## All diagnostics

| Id | Severity | Meaning |
|---|---|---|
| `TBF001` | Error | A placeholder has no action parameter |
| `TBF002` | Error | A parameter type doesn't fit the placeholder constraint |
| `TBF003` | Error | Unsupported parameter type, default value or signature |
| `TBF004` | Error | Route variants can't be chosen unambiguously |
| `TBF005` | Error | Generated methods conflict |
| `TBF006` | Error | The `...Routes` class conflicts with an existing type |
| `TBF007` | Error | Invalid template or prefix, or the route can't fit 64 bytes |
| `BOTF001` | Error | `Message()` outside a public screen method |
| `BOTF002` | Warning | A resource key has no translation in a culture file |
| `BOTF003` | Warning | A resource file can't be read |
| `BOTF004` | Error | `Ask` names a method without `[Answer]` |
| `BOTF005` | Error | `Ask` misses a value that `[Answer(...)]` needs |
| `BOTF006` | Error | `EditOrigin` in a flow without `ManageMessages = true` |
| `BOTF007` | Error | `FlowController` without `[Flow]`, or `[Flow]` on another class |
| `BOTF008` | Error | A step value of another enum than the flow's |
| `BOTF009` | Warning | A step has no `[StepScreen]` |
| `BOTF010` | Error | Two `[StepScreen]` for one step |
| `BOTF011` | Warning | Several loaders or binders for one type |
| `BOTF012` | Warning | `[Needs<T>]` without `IViewDataLoader<T>` |
