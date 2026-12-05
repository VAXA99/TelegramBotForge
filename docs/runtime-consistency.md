# Result composition and operation boundaries

## Result trees

Transparent result wrappers share one internal child/rewrite contract. Execution, Interaction binding, notification validation and result logging use that contract rather than maintaining separate lists of supported wrappers. Applications still implement/return the existing IBotResult API; there is no second result executor or public result-tree API.

Both compositions are supported for Reply and Edit:

```csharp
return Reply(view.Menu())
    .AsInteraction(AuraInteraction.Discovery)
    .DeleteInput();

return Reply(view.Menu())
    .DeleteInput()
    .AsInteraction(AuraInteraction.Discovery);
```

Binding rewrites only the structured delivery, preserving input deletion and lifecycle callbacks without mutating the source. One Interaction still requires exactly one structured delivery: sequences, nested Interaction and non-delivery results are rejected. Notification validation similarly requires one Notify belonging to the current controller; it does not permit direct sends or Interaction cards just because their children can be traversed. DeleteInput without explicit IDs has no input to delete in a background operation.

Allowing composition does **not** make all side effects commutative: BeforeResponse/AfterResponse and the position of Finally still determine when their work executes. A failure after confirmed delivery retains its receipt.

## One operation boundary

The internal operation runner creates and initializes the scope/Context, applies the finalization budget, and drains registered resources before disposing the scope. It has explicit incoming-update and background-delivery modes. Incoming updates retain routing, middleware, state persistence and callback acknowledgment. Background sends, notification attempts and legacy broadcaster sends use the same operation boundary but do not run incoming routing or middleware.

Background Context has no fabricated incoming Message, From, UserId or loaded ChatState. ChatId is the explicit delivery target, not the identity of a user who sent an update. Context, ViewData and IBotOperationLifetime are shared within an operation and isolated across operations, including nested/background sends.

Notification preparation may not have a ChatId yet; it is set for the deferred screen after Notify selects its target.
Broadcaster per-chat factories run before the per-send operation starts, and BroadcastOptions.OnSent runs after it
closes. Neither can use resources from that per-send scope. Message.OnDelivered is the delivery-scope callback; the
deferred IBotMessageSender factory below is the scope-aware preparation entry point.

### Deferred background screens

IBotMessageSender still accepts prebuilt Message objects. New SendAsync/EditAsync overloads also accept `Func<BotContext, CancellationToken, Task<Message>>`. The factory runs **inside** the initialized delivery scope, before rendering/delivery, and is awaited before that scope can close:

```csharp
await sender.SendAsync(recipientId, async (context, ct) =>
{
    var premium = context.Services.GetRequiredService<IPremiumService>();
    var plans = await premium.GetActivePlansAsync(ct);
    context.Services.GetRequiredService<ViewData>().Set("plans", plans);
    return context.Services.GetRequiredService<PremiumView>().Menu();
}, cancellationToken);
```

The factory is the orchestration boundary: resolve application services and populate data here, not inside the View. The View still only builds Message from its initialized Context/ViewData. For synchronous preparation, return Task.FromResult(view.Menu()). Edit overloads accept either chatId/messageId or a previous MessageDelivery with the same factory signature. Custom IBotMessageSender implementations must implement these new overloads as well.

No localization middleware is run implicitly for background sends. Application preparation/View mechanisms remain responsible for choosing their culture; the runner does not infer a recipient's language. Factories must not capture a View, Context, scoped service or lifetime registry from a completed update. Resolve them from the supplied context's Services. A factory failure/cancellation disposes its registered resources and its scope without sending a message.

## Bounded finalization

Configure the independent completion budget in the existing configuration section:

```json
{
  "TelegramBotConfiguration": {
    "FinalizationTimeout": "00:00:30"
  }
}
```

The default is 30 seconds. Startup validates that it is positive and at most 4294967294 milliseconds. Notification attempts retain their policy-specific CompletionTimeout override and their existing bounded receipt/outcome persistence. All deadlines use the registered TimeProvider.

OnDelivered, Finally, output cleanup and the final state save receive a finalization token independent of the main request cancellation. TemporaryInput uses that token for deleting the prompt and removing its reply keyboard; it no longer makes unbounded CancellationToken.None requests. Nested finalization shares the active phase's token/deadline instead of resetting its timeout. A later independent phase (for example the final state save after result callbacks) gets a new budget, so this setting is not a hard total duration limit for the entire operation. Cleanup remains best-effort, retains its original ordering/correlation checks and does not remove a newer input's keyboard.

Result callbacks/Telegram/state-storage code must cooperate with the supplied cancellation token. The result runner does not abandon unawaited tasks at the deadline or dispose their scope underneath them. IAsyncDisposable and ordinary DI disposal do not accept cancellation tokens and cannot be forcibly bounded by this option. Registered resources are still awaited, even after a finalization deadline.

Finalization diagnostics include the failing stage, whether its budget expired and confirmed delivery count. Existing lifecycle aggregation preserves processing and completion errors. A post-delivery timeout is a MessageDeliveryException with the confirmed receipt, not permission to resend. Notification durable recovery remains authoritative even when receipt persistence times out after Telegram already confirmed delivery.

Payment rollback and broadcaster OnUnreachable receive independent tokens and have bounded waits, including for code
that blocks synchronously or ignores cancellation. They run on the thread pool. On expiry, the caller continues, the
runtime observes the outstanding task and logs late failures, and the token source stays alive until that task finishes.
The singleton payment store must own its dependencies; an OnUnreachable callback must own captured resources for its
entire execution and observe cancellation. Timed-out cleanup can still finish later; reconcile its effects before retrying.
A rollback failure is logged and attached to the original processing exception under TelegramBotForge.PaymentCleanupError.
An OnUnreachable timeout or exception is attached to the original send error as TelegramBotForge.UnreachableCleanupError
and logged with it; the recipient stays classified as unreachable.
Broadcaster OnSent retains its existing execution token. See the [failure matrix](delivery-guarantees.md) for state,
delivery and recovery boundaries.

## Container-local View defaults

ConfigureViews configures only the current builder/container. Defaults are frozen at startup (or first service resolution); late mutation throws InvalidOperationException. Pagination configuration actions run once when the snapshot is frozen. Each message/page receives a fresh copy of those options; rendering does not accumulate callbacks or change another bot's defaults. Avoid configuration delegates which capture mutable runtime state.

Scoped View subclasses automatically capture the container's frozen defaults. Standalone Message.Create calls with no DI context use standard defaults, not an ambient/process-global bot. An independent annotated factory can explicitly use its injected defaults:

```csharp
[View]
public sealed class CatalogFactory(ViewDefaults defaults)
{
    public Message Menu() => Message.Create<CatalogFactory>(defaults)
        .Heading("Catalog")
        .Pagination(2, 3, page => $"catalog:{page}");
}
```

The description keeps its own defaults through immutable fluent calls, components and button transformations, even if it is delivered later.

## Typed state identity: breaking storage change

Enum identities now use the assembly's simple name, the **full** type name (including namespace/declaring types), and numeric value. Ordinary enum states and Interaction groups share this identity mechanism with different prefixes. ModuleA.ProfileStep.Age and ModuleB.ProfileStep.Age cannot collide. Undefined enum values/unnamed flag combinations are rejected; explicit string state names are unchanged. Assembly version is not included. Moving/renaming a type/assembly or changing its numeric values requires an explicit storage migration.

Previously, ordinary states stored only `ProfileStep.Age`. This is a **breaking change to persisted enum state names**. There is deliberately no automatic legacy-name fallback: a name which previously collided does not identify which namespace/type the application intended. Existing Interaction keys retain their previous qualified format; this change does not require migrating those bindings.

Before deployment, stop/coordinate old workers and choose an application-owned migration:

- Safest for active conversations: expire/reset their conversation records, let users reopen cards/forms, and retain business data in its normal application storage.
- For known unambiguous plain states, explicitly map every old stored name to the intended enum's new value. Obtain the new serialized name with `new StateAttribute(ModuleA.ProfileStep.Age).States.Single()` rather than reproducing an internal encoding in application code. Persist the replaced ChatState through the application storage's migration tooling.
- Do not rename only ChatState.Current when a record has active Flow/TemporaryInput progress or saved previous/return states: those references also need a consistent, application-specific migration. If such a migration is not provided, reset/expire the active conversation record instead.

Do not deploy mixed old/new workers over the same conversation store during that migration. There is no automatic Aura migration, storage adapter or alias layer in the library.
