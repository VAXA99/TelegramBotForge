# Operation-owned resources

`IBotOperationLifetime` is included in TelegramBotForge and registered as scoped. It owns explicitly registered resources until the **whole operation** finishes, including awaited message delivery and result callbacks. It is available before application middleware construction.

```csharp
using TelegramBotForge;

var lease = await sessions.AcquireAsync(userId, ct);
Context.RegisterForDispose(lease);
```

Inside an application service, inject the lifetime directly. BotContext and IServiceProvider are not needed:

```csharp
public sealed class DiscoveryService(
    IProfilesSessionStore sessions,
    IBotOperationLifetime lifetime)
{
    public async Task<BrowsingResult> ExecuteAsync(long userId, CancellationToken ct)
    {
        var lease = await sessions.AcquireAsync(userId, ct);
        lifetime.RegisterForDispose(lease);
        return await BuildResultAsync(lease.Session, ct);
    }
}
```

IProfilesSessionStore, BrowsingResult, lease.Session and BuildResultAsync are application-owned business contracts in this illustrative example. TelegramBotForge does not implement those services or add Aura entities. A controller can put the returned data in ViewData, call a View and return Reply/Edit normally. A resource needed during rendering, delivery or OnDelivered stays alive after ExecuteAsync and the controller method have returned.

## Registration and ownership

The public contract is:

```csharp
public interface IBotOperationLifetime
{
    void RegisterForDispose(object resource);
}
```

Context.RegisterForDispose and the injected interface use the **same registry** of the current operation.

- The object must implement IDisposable, IAsyncDisposable or both. Null throws ArgumentNullException; unsupported objects throw ArgumentException immediately.
- Successful registration transfers responsibility for disposal to the library. Register immediately after acquisition. Do not also use using/await using, attach a disposing Finally, dispose manually or repeat disposal in a catch after successful registration.
- If registration itself fails, ownership has not transferred; the caller must release its resource.
- Registering the same instance again is a no-op while the operation is active. Deduplication uses reference identity and never invokes the object's Equals or GetHashCode. Different equal instances are separate owned resources.
- If both disposal interfaces are implemented, only DisposeAsync is called.
- Once disposal starts, registration fails with a clear InvalidOperationException. The late resource remains caller-owned. Registries cannot be reused after completion.

Register resources only within active library operations. Resolving the service from an arbitrary manually created DI scope does not create an operation or arrange automatic completion. Do not replace the library registry with a singleton/transient service or an independent implementation.

## When resources are released

For an incoming update, the operation encompasses middleware, routing and admission checks, controller execution, View construction, result execution, media delivery, OnDelivered, Finally, final state persistence and any final callback acknowledgment. The registry drains in the root operation's finally, **before its DI scope is disposed**. This also happens when there is no result, or an exception/cancellation occurs before a result exists.

Resources are released on success, middleware/action/View errors, delivery failure, callback/finalizer failure and cancellation. A MultiResult, Then or nested result finalizer does not close the shared registry. OnDelivered and all awaited result finalizers can still use its resources. Ordinary awaits retain the same registry.

Resources are disposed in reverse registration order: A → B → C registers, then C → B → A disposes. Disposal is sequential, each asynchronous DisposeAsync is awaited, and each instance is attempted at most once even if disposal fails. Repeated completion does not dispose again; concurrent completion waits for the existing drain. There is no Task.Run or detached cleanup task.

| Mechanism | Appropriate use |
| --- | --- |
| using / await using | Resources whose useful lifetime ends in that lexical method/block. In a controller, this usually ends before the framework delivers the returned result. |
| IBotOperationLifetime | Application-acquired resources that must survive until the complete bot operation finishes. |
| OnDelivered | Business work that requires a confirmed MessageDelivery. |
| Finally | Result-specific completion logic, including failure/cancellation. Nested results retain their existing individual finalizers. |
| DI scope disposal | Ordinary services constructed/owned by the container. |

DI remains responsible for its normal objects. The library does not automatically register all DI services or objects in ViewData. **Explicitly registering a resource already owned by the DI container (or another framework owner) risks double disposal**, once by the operation registry and again by that owner. Register newly acquired application leases/resources, rather than a scoped service merely because it implements IDisposable. Existing queue leases, controllers and other framework-owned objects also retain their existing owners.

## Failures and cancellation

See [bounded finalization](runtime-consistency.md#bounded-finalization) for the independent, configurable completion tokens used by result callbacks and protocol/state cleanup. These cooperative deadlines never forcibly interrupt registered DisposeAsync calls.

One disposal error does not stop later resources from being attempted. The library collects all errors and logs them, with confirmed delivery information when available. An existing processing exception remains the primary exception; cleanup errors are diagnostic additions rather than a replacement with the first Dispose error.

Incoming update cleanup errors are logged and mark failure diagnostics. They do not run the Error middleware again, send an extra fallback or invalidate an existing receipt. Background delivery APIs report a cleanup-only failure after delivery through the existing MessageDeliveryException with its confirmed receipt. Broadcaster counts that chat in Sent/PostDeliveryErrors, not Remaining; it must not be resent. If execution already failed, that original failure remains primary, including an existing MessageDeliveryException.

The main operation CancellationToken never skips disposal. An OperationCanceledException thrown by a disposer is collected like other disposal errors, and remaining resources are still attempted. The standard IAsyncDisposable contract has no CancellationToken: the library cannot forcibly stop arbitrary DisposeAsync implementations. A disposer that never finishes can delay operation completion and shutdown. Notification persistence/finalizer budgets do not turn into a forced timeout for registered resource disposal.

## Background operations and isolation

Library background sends/edits and both structured and legacy broadcaster deliveries have their own registry and result lifecycle. A notification registry belongs to its individual claim/processing attempt and covers preparation, deferred rendering, result callbacks and outcome persistence. Empty or cancelled claims also release anything acquired during their scoped work.

Notification queue completion, retry/hold and receipt persistence still belong to the notification subsystem. A resource cleanup failure after a completed, confirmed notification is reported after processing; it does not call Notify again or requeue the completed job. RegisterForDispose does not acknowledge jobs.

A nested IBotMessageSender operation creates a separate scope and registry; its completion does not close the outer update's registry. Different updates, including concurrent updates from the same user, have separate registries. Resources are held only in the scoped operation registry, never in ChatState, IStateStorage, ViewData or static collections.

Broadcaster per-chat factories run before the sender's operation and BroadcastOptions.OnSent runs after it has closed.
Those are not result-lifecycle callbacks and must not use resources from that completed per-send scope. Use
Message.OnDelivered for business work that needs its scoped resources. See [operation boundaries](runtime-consistency.md#one-operation-boundary).

Do not retain Context, the registry or its scoped services in fire-and-forget work or long-lived background jobs. Registration into a completed registry is rejected, and its resources are already being released or have been released. A separately owned background job must acquire resources inside its own operation.

## Aura migration example

Previously, an application might capture a session lease, pass `OnFinished = lease.Dispose` through BrowsingResult, attach that callback in DiscoveryView with Finally and duplicate disposal in a failure catch.

After updating the library:

```csharp
public sealed class DiscoveryService(
    IProfilesSessionStore sessions,
    IBotOperationLifetime lifetime)
{
    public async Task<BrowsingResult> ExecuteAsync(long userId, CancellationToken ct)
    {
        var lease = await sessions.AcquireAsync(userId, ct);
        lifetime.RegisterForDispose(lease);
        return await BuildResultAsync(lease.Session, ct);
    }
}
```

Remove the DTO's OnFinished field **if its only purpose was disposal**, the corresponding disposing Finally in the View, and the duplicated catch disposal for that successfully registered lease. The View now only builds Message from prepared data. Preserve OnDelivered that records the business outcome of a confirmed delivery, and preserve Finally callbacks used for other work.

The lifetime performs only disposal. It never commits or rolls back business transactions, records a profile view, acknowledges a job or invokes application delivery handlers automatically. Aura is not changed or migrated by this library update.
