# ViewData and operation-scoped Views

The rendering pipeline is explicit:

**services → controller → ViewData → View method → Message → Reply/Edit**

Controllers call services, perform business checks, prepare data and choose an `IBotResult`. Views only describe the message using prepared data and update information. A single View can contain several related screen methods. The controller calls them directly; there are no screen lookup annotations, string paths, view resolvers, `ReplyView` or `EditView` helpers. `[StepScreen]` remains specific to Flow navigation.

## Complete example

These application types illustrate the contract; business implementations remain in your project:

```csharp
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

public sealed record SubscriptionPlan(long Id, string Name);

public interface IPremiumService
{
    Task<IReadOnlyList<SubscriptionPlan>> GetActivePlansAsync(CancellationToken ct);
}

public sealed class PremiumController(IPremiumService premium, PremiumView view) : BotController
{
    [Callback("premium:open")]
    public async Task<IBotResult> Menu(CancellationToken ct)
    {
        var plans = await premium.GetActivePlansAsync(ct);
        ViewData.Set("plans", plans);
        return Edit(view.Menu());
    }

    [Callback("premium:plan:{planId:long}")]
    public IBotResult Plan(long planId) => Reply($"Selected plan {planId}");
}

public sealed class PremiumView : View
{
    public Message Menu()
    {
        var plans = ViewData.Get<IReadOnlyList<SubscriptionPlan>>("plans");
        return Message()
            .Heading("Выберите тариф")
            .Buttons(plans, plan => Buttons.Action(plan.Name, PremiumRoutes.Plan(plan.Id)))
            .ValidationErrors(Context.Validation);
    }
}
```

The optional [Routes generator](routes.md) creates `PremiumRoutes.Plan(long planId)` from the controller annotation. Register your `IPremiumService` implementation in DI. Views in the controller assemblies are discovered automatically; no constructor plumbing for Context or ViewData is required.

To send instead of editing, return `Reply(view.Menu())`. To choose conditionally, build once:

```csharp
var message = view.Menu();
return shouldSendNew ? Reply(message) : Edit(message);
```

`Reply(Message)` and `Edit(Message)` remain controller helpers. The View has no delivery helpers and does not send the description it returns. Media, safe text formatting, message receipts, result composition, OnDelivered, Finally and DeleteAfter continue through the existing result executor.

## ViewData contract

`TelegramBotForge.Views.ViewData` exposes:

```csharp
void Set<T>(string key, T value);
T Get<T>(string key);
bool TryGet<T>(string key, out T value);
```

- Keys must not be null, empty or whitespace. Comparison is `StringComparer.Ordinal`: `plans` and `Plans` are different keys.
- Setting an existing key replaces its value.
- Values remain the original objects, with normal assignment compatibility. A `List<Plan>` can be retrieved as `IReadOnlyList<Plan>` or `IEnumerable<Plan>`; the instance is not cloned.
- No serialization or automatic conversion takes place. An `int` is not a `long` or `string`.
- Missing `Get` keys throw `KeyNotFoundException` naming the key and expected type. Incompatible values throw `InvalidCastException` naming the key, expected type and actual type.
- `TryGet` returns false for absence or incompatibility. Invalid keys still throw.
- Stored null is returned only for a compatible reference or nullable value type. Null cannot be retrieved as a nonnullable value type. Nullable-reference annotations are compile-time metadata; runtime checks cannot distinguish `string` from `string?`.

**Required ViewData keys are not checked by the compiler.** Test the controller-to-View contract or use application-owned constants for key names if helpful. This feature does not introduce generated key schemas or automatic providers.

ViewData does not own its objects. It never calls `Dispose` or `DisposeAsync` on saved values. Ownership and valid lifetimes remain with the application or DI service that created them. To transfer an application-acquired disposable lease to the operation, register it explicitly with [IBotOperationLifetime](operation-lifetime.md), not by putting it in ViewData. Objects already owned by DI must not be registered again.

## Context is the current context

The base View provides protected, read-only `Context` and `ViewData`. Context is the actual `BotContext` of this operation, not copied sender/culture fields. It exposes the current `Validation`, `Culture`, sender and update information. Reading `Context.Validation` on a later View call sees the latest validation snapshot; do not store a snapshot in ViewData.

Context access is for display information. It is **not** permission for a View to call `Context.Bot`, fetch business services via `Context.Services`, modify conversation state or drive Flow navigation. Put service calls and business decisions in the controller. A View builds Message; the controller or Flow delivery mechanism selects how to deliver it.

If Context or ViewData is accessed on a manually constructed, uninitialized View, an `InvalidOperationException` explains that it must be resolved through the bot's scoped DI registration. Resolving a View outside an active operation does not create a fictitious update; contextual properties fail clearly. Initialization occurs after constructor injection and before DI returns the instance, so constructor bodies must not read these protected properties. They are ready before the first screen call, including calls from StepScreen.

## Middleware and lifetime

There is one DI scope, one BotContext and one ViewData container for an update. Middleware can inject the container before a controller or View is invoked:

```csharp
using TelegramBotForge;
using TelegramBotForge.Middleware;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

public sealed class DisplayNameMiddleware(ViewData data) : IBotMiddleware
{
    public Task<IBotResult?> InvokeAsync(BotContext context, BotNext next, CancellationToken ct)
    {
        data.Set("displayName", context.From?.FirstName ?? "Guest");
        return next(context, ct);
    }
}
```

Register with `.UseMiddleware<DisplayNameMiddleware>()`. A screen can explicitly read `ViewData.Get<string>("displayName")`. The library does **not** populate the container from Context.Items, ChatState, callback parameters, incoming messages or application service providers. This is explicit middleware, not a new common-data subsystem.

Ordinary awaits and successive View calls retain the container. All Views in the operation see the same instance, including separate View types and automatic Flow StepScreens. View subclasses are scoped by default; singleton View registrations are rejected. A transient View can still use the operation's shared container, but should not escape its operation. ViewData itself must remain scoped.

The scope stays alive through result execution and all awaited library delivery/finalization handlers. Those handlers can resolve the same ViewData and services. Scope disposal occurs on success, exception and cancellation. A captured contextual View no longer provides an active Context after the scope ends.

Nothing in ViewData is written to ChatState or IStateStorage. Each next update starts with a new empty container, including updates from the same sender and parallel updates of the same user. This isolates containers, **not the objects the application chooses to share between them**.

## Parallel work and background jobs

ViewData is not a concurrent collection and does not make stored objects thread-safe. Prefer parallel fetching followed by sequential preparation and message construction:

```csharp
var plansTask = premium.GetActivePlansAsync(ct);
var profileTask = profiles.GetAsync(Context.UserId!.Value, ct);
await Task.WhenAll(plansTask, profileTask);
ViewData.Set("plans", await plansTask);
ViewData.Set("profile", await profileTask);
return Reply(view.Menu());
```

Objects are retained by reference. If an application stores the same mutable object in two updates, later mutations can be visible to both. Isolation is not deep copying, and concurrent modification of values is not guaranteed safe.

Do not retain Context, ViewData, a scoped View or scoped services in fire-and-forget/background work that outlives update processing. Build a self-contained immutable Message or prepare independently owned data while the scope is active. Background delivery uses its own operation scope; it does not carry ViewData from the originating update.
For contextual background screens, [deferred IBotMessageSender factories](runtime-consistency.md#deferred-background-screens)
prepare data and resolve Views inside the new operation. Notifications provide the same separation through their controller and Notify.

## Migration

1. Replace `View<TModel>` and `Build(MessageBuilder, model)` with a `View` subclass whose ordinary screen methods return Message. Remove `Render` calls and old `IView`/`IBotView` registrations.
2. Move service calls and business checks out of Views into controllers.
3. Populate ViewData explicitly before each direct screen call; read those keys inside the screen. Do not copy Context.Validation into it.
4. Replace `Reply(view.Render(model))` with `ViewData.Set("model", model)` followed by `Reply(view.Menu())` or `Edit(view.Menu())`.
5. Replace system-view Build overrides with `public override Message Content() => Message().Paragraph(...)`.
6. Remove singleton registrations for View subclasses. Resolve them from the update's DI scope, not with `new` when contextual properties are needed.

`View<T>`, Build/Render, ViewBase, IView and IBotView are removed without adapters or a parallel old implementation. Low-level MessageBuilder/BotMessage types remain message/delivery primitives, not a second View lifecycle. Flow, validation and Routes retain their existing roles. Aura is not migrated automatically.
