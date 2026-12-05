# Typed callback routes

`TelegramBotForge.Generators` is an optional incremental source generator. It reads the existing controller annotations and creates callback links; it does not change routing, execute actions, resolve services or access user state.

## Connect the generator

Reference both the runtime package and generator in the project declaring your controllers. Use matching package versions:

```xml
<ItemGroup>
  <PackageReference Include="TelegramBotForge" Version="0.2.0" />
  <PackageReference Include="TelegramBotForge.Generators" Version="0.2.0" PrivateAssets="all" />
</ItemGroup>
```

The generator package contains a compiler analyzer under `analyzers/dotnet/cs`; no runtime registration or DI configuration is required. It requires a compiler supporting Roslyn 4.8 or later, available with the .NET 8 SDK and later. `PrivateAssets="all"` keeps this build-time dependency from flowing to consumers. The generated classes are compiled into your assembly.

When developing against this repository instead of NuGet, use an analyzer project reference:

```xml
<ProjectReference Include="../TelegramBotForge.Generators/TelegramBotForge.Generators.csproj"
                  OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
```

## Controller to Routes to View

```csharp
[UpdateMapping("matches:")]
public sealed class MatchesController : BotController
{
    [Callback("profile:{profileId:int}:{page:int}")]
    public IBotResult Profile(int profileId, int page) =>
        Reply($"Profile {profileId}, page {page}");
}
```

The compiler creates a static `MatchesRoutes` in the same namespace, with a method equivalent to:

```csharp
public static CallbackLink Profile(int profileId, int page);
```

Use it in your existing View:

```csharp
Message()
    .Paragraph("Choose a profile.")
    .Row(Buttons.Action("Open profile", MatchesRoutes.Profile(profileId: profile.Id, page: page))
        .Style(ButtonStyle.Primary));
```

The link contains `matches:profile:42:2`. `CallbackLink` is an immutable runtime object in `TelegramBotForge.Routing`; `Buttons.Action` creates an ordinary callback `BotButton`. Existing `Style`, `Icon`, `Label`, `Disabled` and other settings still work. `link.Data` exposes the validated callback data for custom integrations.

Controllers keep their existing actions, return types and routes. The class name removes the trailing `Controller` and adds `Routes`. The method name matches the action name; only parameters referenced by callback placeholders are included, in action-signature order. Their types and supported defaults are preserved. `BotContext`, `CancellationToken`, injected services and other non-route arguments do not appear. Commands and other non-callback handlers are omitted. Inherited callback annotations and controller prefixes are honored. Generic controllers and inaccessible route parameter types produce diagnostics.

Generated files need no manual editing. They are available to the compiler and IDE, even when no source file is written into your project directory.

## Optional callback variants

```csharp
[UpdateMapping("premium:")]
public sealed class PremiumController : BotController
{
    [Callback("plan:{planId:long}")]
    [Callback("plan:{planId:long}:{source}")]
    public IBotResult Plan(long planId, string source = "") => Reply($"Plan {planId}");
}
```

```csharp
PremiumRoutes.Plan(planId: 42);
PremiumRoutes.Plan(planId: 42, source: "");
PremiumRoutes.Plan(planId: 42, source: "profile");
```

The first two calls produce `premium:plan:42`; the third produces `premium:plan:42:profile`.

If an argument equals its action default and a variant omits it, the shorter applicable variant is selected. Every parameter absent from a variant must have a default in the action signature. A single template may also retain optional action parameters; when no shorter variant exists their default values must be valid in that template.

Variants must have an unambiguous selection. Two aliases with identical parameters cannot be chosen from argument values. Incomparable variants, such as `{source}` and `{page}`, require a shared variant for their common parameters; otherwise generation fails rather than choosing an arbitrary route. If valid branching variants do not represent a particular combination of non-default arguments, building that link throws `ArgumentException`.

## Values and compatibility

The generator and router share the template parser and supported type/constraint rules. Existing placeholders are `{name}`, `{name:int}` and `{name:long}`; parameter names match action arguments case-insensitively. `UpdateMapping` is prepended exactly as for normal callback routing. No separators are inserted automatically.

Supported parameter types are `string`, `bool`, `byte`, `short`, `int`, `long`, `float`, `double`, `decimal`, `Guid`, enum types and their nullable counterparts. Nullable values can be omitted by an optional variant, but a value actually written into callback data cannot be null. Integral types, booleans and enums support numeric constraints; strings, GUIDs and fractional types require an unconstrained placeholder. Constraints restrict syntax, while the action parameter type still determines conversion and range.

Values are formatted independently of the current culture: numbers use invariant formatting, booleans use `1`/`0`, defined enums use their numeric value and GUIDs use the standard `D` format. Links are checked against the existing matcher and converter so that values round-trip. Custom formatting and unsupported types produce a generator error instead of silently calling `ToString()`.

There is **no new escaping or encoding**. Empty strings, strings containing `:`, undefined enum values, invalid constraint values and ambiguous adjacent-placeholder boundaries are rejected when included. Telegram callback data must contain 1–64 **UTF-8 bytes**, not characters; Cyrillic characters and emoji can occupy multiple bytes. Static impossibilities are diagnosed at build time and dynamic values are checked when constructing a link, before any Telegram request.

`Buttons.Callback("Label", "manual:data")` and previously sent buttons retain their behavior. The generator neither rewrites handlers nor introduces redirects. Built-in flow navigation remains `FlowButtons.Back/Next/Edit`; it is not exposed as generated controller routes.

## Diagnostics

Diagnostics point to the controller, parameter or attribute in your source. Conflicting callback variants identify both annotations.

| ID | Meaning |
|---|---|
| `TBF001` | A placeholder has no matching action parameter. |
| `TBF002` | A parameter type is incompatible with its route constraint. |
| `TBF003` | Unsupported signature, formatter, optional default or inaccessible parameter type. |
| `TBF004` | Callback variants cannot be selected unambiguously from optional arguments. |
| `TBF005` | Generated method names/signatures conflict, including after service arguments are removed. |
| `TBF006` | The generated Routes class conflicts with an existing type or another generated class. |
| `TBF007` | Invalid template/prefix, unsupported constraint, duplicate placeholder or impossible UTF-8 length. |

Wrong argument types, missing required arguments and unknown named arguments at call sites are ordinary C# compilation errors.

## Migrate manual Routes classes

1. Keep callback strings in `[Callback]` annotations and their common prefix in `[UpdateMapping]`.
2. Remove or rename the old manual Routes class before enabling the generator. A same-name type intentionally triggers `TBF006`; generation does not silently merge with it.
3. Replace callback-string construction in Views with `Buttons.Action("Label", ControllerRoutes.Action(...))`.
4. Keep the same templates to remain compatible with already sent buttons. Fix any unsupported values or ambiguous aliases reported by the generator rather than introducing new encodings.

Migration is opt-in per controller project. No changes to Aura, flow navigation or existing manual callback buttons are required.
