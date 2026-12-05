# Durable notifications

Notifications run independently of incoming updates. Applications create business jobs and supply a queue adapter; TelegramBotForge discovers handlers at startup, creates an attempt scope, prepares and executes a deferred result, renews ownership, classifies failures and persists outcomes.

The library contains no Aura likes, tables, EF models or enqueue requirement. Your existing transaction can keep creating notification jobs when it saves a like.

## Controller and View

```csharp
using TelegramBotForge.Notifications;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

public sealed record LikeNotification(Guid Id);
public sealed record PreparedLike(long RecipientTelegramId, string SenderName);

public interface ILikeNotificationPreparation
{
    Task<PreparedLike?> PrepareAsync(Guid notificationId, CancellationToken ct);
}

[Notification(typeof(LikeNotification))]
[DeliveryPolicy("likes")]
public sealed class LikeNotificationController(
    ILikeNotificationPreparation preparation,
    LikeNotificationView view) : NotificationController
{
    public async Task<IBotResult?> Handle(LikeNotification notification, CancellationToken ct)
    {
        var data = await preparation.PrepareAsync(notification.Id, ct);
        if (data is null)
            return null;

        ViewData.Set("like", data);
        return Notify(chatId: data.RecipientTelegramId, screen: view.Like);
    }
}

public sealed class LikeNotificationView : View
{
    public Message Like()
    {
        var data = ViewData.Get<PreparedLike>("like");
        return Message()
            .Heading("You have a new like")
            .Paragraph(Text.Bold(data.SenderName));
    }
}
```

`PrepareAsync` is an application service: check whether the job remains relevant, whether the recipient can be notified and what to display. It is not supplied by TelegramBotForge. Null means skip and complete without sending. Required ViewData keys remain runtime contracts, not compiler-checked keys.

`Notify(long chatId, Func<Message> screen)` returns an `IBotResult` without calling the screen or Telegram. Pass the method, not the result of invoking it. Method groups returning `Task<Message>` and `ValueTask<Message>` are supported by separate overloads:

```csharp
return Notify(recipientId, view.LikeAsync);
```

An asynchronous screen can use `Context.CancellationToken` for cancellable construction. Keep business data retrieval in the controller. Localize through your existing display/localization services; Notify takes no language argument. Incoming-update localization middleware does not run in notification attempts.

One job supports exactly one Notify and one recipient. Existing `OnDelivered`, `Finally` and `DeleteAfter` wrappers are supported through the shared result tree. DeleteInput can also wrap Notify, but its default selection is empty because notifications have no incoming message; explicit foreign input IDs are rejected. Reusing the same Notify twice in a sequence, calling Notify twice, discarding it and returning null, or returning unrelated/direct-send results fails before execution. Create separate durable jobs for separate recipients. Do not send through Context.Bot, an injected Telegram client or IBotMessageSender from preparation or screens.

## Registration

```csharp
using TelegramBotForge;
using TelegramBotForge.Notifications;

var bot = builder.Services.AddTelegramBot(builder.Configuration);
builder.Services.AddScoped<ILikeNotificationPreparation, LikeNotificationPreparation>();
builder.Services.AddScoped<INotificationQueue<LikeNotification>, AuraLikeNotificationQueue>();

bot.Notifications(options =>
{
    options.Policy("likes", policy =>
    {
        policy.PollInterval = TimeSpan.FromSeconds(2);
        policy.BatchSize = 10;
        policy.LeaseDuration = TimeSpan.FromMinutes(5);
        policy.LeaseRenewalInterval = TimeSpan.FromMinutes(1);
        policy.LeaseRenewalTimeout = TimeSpan.FromSeconds(10);
        policy.MaxAttempts = 5;
        policy.InitialRetryDelay = TimeSpan.FromSeconds(5);
        policy.MaxRetryDelay = TimeSpan.FromHours(1);
        policy.UnknownDelivery = UnknownDeliveryPolicy.Retry;
        policy.CompletionTimeout = TimeSpan.FromSeconds(30);
        policy.PersistenceRetryDelay = TimeSpan.FromSeconds(1);
    });
});
```

Use `AddControllersFromAssembly` when handlers and Views live in another assembly. Discovery uses these same assemblies once, prepares invocation metadata and checks a unique handler per payload, the exact public `Task<IBotResult?> Handle(T, CancellationToken)` signature, policy existence and the queue's DI registration. Registered closed queue types without a handler also fail startup. Policies use ordinal names. Repeated `Notifications` calls configure the same options and do not add duplicate workers.

All intervals and sizes must be positive; MaxAttempts starts at one and MaxRetryDelay must be at least InitialRetryDelay. Timer-based intervals must fit .NET timers (at most 4294967294 milliseconds). The sum of LeaseRenewalInterval and LeaseRenewalTimeout must be strictly less than LeaseDuration. PersistenceRetryDelay must be less than CompletionTimeout. InitialRetryDelay and MaxRetryDelay can exceed the timer range because they schedule durable timestamps, rather than worker sleeps. Exponential delays saturate without overflow. Telegram RetryAfter overrides a smaller calculated cap: a retry is never scheduled earlier than Telegram permits. Extremely large timestamps saturate at DateTimeOffset.MaxValue.

UnknownDelivery defaults to **Hold**; choose Retry explicitly when duplicate risk is acceptable. There is one independent loop per payload handler. Each loop processes up to BatchSize sequential jobs before yielding. A full batch can continue immediately. A null TakeAsync triggers PollInterval; a queue which awaits a broker message is awaited directly and is never polled concurrently. Queue/attempt exceptions are logged and do not terminate the worker. A claim failure uses PollInterval before another claim.

## Scope and background context

Each TakeAsync and its resulting attempt share a new DI scope. The queue, lease, controller, all Views and result callbacks stay alive until work and finalization finish; then the lease, queue and scoped services are disposed. Empty claims and cancelled waits also dispose their scope. The library serializes lease mutations and renewal calls so they never use a scoped adapter concurrently with each other. Application preparation services using the same DbContext must still account for concurrent lease renewal: a storage adapter can use a context factory or short independent units of work. Do not keep a database transaction open during rendering or Telegram requests.

There is one original BotContext and one ViewData per attempt. Properties on DI-resolved Views are initialized before first use, and prepared ViewData survives ordinary awaits, deferred rendering and awaited result finalizers. The container is not carried between jobs or saved in ChatState. Values remain references, without cloning or ownership/disposal by ViewData. Do not retain scoped objects in work that outlives the attempt.

The background context contains an empty Update: Message, Chat, From, UserId and State are null. At deferred execution, ChatId exposes the explicit Notify recipient, including to the View; From never becomes that recipient. No command/callback routing or incoming-update middleware is invoked. NotificationQueueContext is injectable into an adapter before its constructor runs, exposing PolicyName and a per-claim copy of Policy (including LeaseDuration).

Only the Notify delivery path should create messages. The existing result executor still handles safe Text, formatting, media, receipts and lifecycle composition. A custom result executor should delegate structured DeliverMessage execution to the standard executor so the durable confirmation hook runs before optional callbacks; replacing delivery with opaque out-of-band sends bypasses the guarantees.

## Lease contract

`INotificationQueue<T>.TakeAsync(ct)` returns a claimed `INotificationLease<T>` or null. The adapter chooses its storage, claim token type, transaction mechanism and identifier encoding. NotificationId is a stable string for diagnostics and storage correlation, not a deduplication guarantee. AttemptCount is the processing attempt number, starting at **1**; it is not Telegram client's internal request retry count. Claiming a recovery attempt must retain durable State and Delivery, even if the adapter increments AttemptCount on reclaim.

The lease exposes Payload, AttemptCount, State and a full saved MessageDelivery when known. It supplies these operations:

| Operation | Durable meaning |
| --- | --- |
| MarkSendingAsync | Persist Sending before the first request that creates a Telegram message. |
| SaveDeliveryAsync | Independently persist the complete confirmed receipt, entering Delivered. |
| CompleteAsync | Complete a skipped or delivered job, preserving a saved receipt. |
| RetryAsync | Persist diagnostic and next availability; the next fresh processing attempt starts in Preparing. |
| HoldAsync | Suspend for investigation without automatic sending. |
| FailAsync | Retain an inspectable terminal failure, including exhausted attempts. |
| RenewAsync | Extend ownership for the supplied duration; do not change processing progress. |
| DisposeAsync | Release resources; never imply successful processing. |

Every mutation must atomically verify the current claim token/fence and expiry. If ownership is lost, throw `NotificationLeaseLostException(NotificationId)`; returning normally for an update that affected zero rows is incorrect. Renewals and transitions must be durable before returning. Receipt persistence, completion and outcome transitions must support idempotent replay under the same claim, including an ambiguous storage response after the mutation committed. Preserve enough claim/fencing information to recognize such replays safely; a later owner's claim must never be overwritten.

The worker renews throughout preparation, delivery, receipt persistence and finalization, including the bounded completion period at shutdown. A failed or timed-out renewal is treated as loss of assured ownership: cancel further work and send requests as far as possible, await ongoing work, and leave durable progress for adapter recovery. An already in-flight Telegram request can still succeed. The adapter must recover expired unfinished leases; DisposeAsync is not a recovery mechanism by itself.

All async storage operations and preparation must honor cancellation. CompletionTimeout supplies an independent bounded token for persistence even if the host stopping token was cancelled. Storage errors retry **persistence**, with PersistenceRetryDelay, without invoking the screen or Telegram again. Each bounded persistence operation can be followed by one bounded receipt/completion recovery pass in the same attempt. After the budgets expire, release the attempt and rely on durable recovery. No infinite CancellationToken.None persistence loop is used. Result finalizers receive a separate bounded token; callbacks and adapters that ignore cancellation can still delay shutdown because the library awaits them before releasing their scoped dependencies.

Message/result OnDelivered callbacks use the bounded finalization token as well, independent of the stopped main worker.
The attempt's CompletionTimeout overrides the general FinalizationTimeout for these phases; it is not a forced timeout
for registered resources or DI disposal. See [finalization budgets](runtime-consistency.md#bounded-finalization) and
[operation-owned resources](operation-lifetime.md) for the boundaries. A persistence timeout after locally confirmed
delivery surfaces as MessageDeliveryException with that receipt; durable Sending/Delivery progress still determines recovery.

## Delivery and recovery

The screen and Message evaluation must succeed before MarkSendingAsync runs. The actual transport boundary marks Sending before the first message-creating request. A multi-part Message remains Sending until **all** required requests return and a complete MessageDelivery exists. The receipt is saved before optional Message/result OnDelivered callbacks, expiry scheduling and result finalizers. Completion happens after the existing lifecycle finishes. An optional callback failure after confirmation is logged and does not make the job eligible for sending again.

| Durable progress / failure | Worker action |
| --- | --- |
| Preparing without a receipt | Prepare and render a fresh attempt, subject to MaxAttempts. |
| Null from Handle | Complete without calling View or Telegram. |
| Known rejection before any successful part | Fail invalid/unreachable requests, or schedule retry for transient/rate-limited failures. |
| Complete MessageDelivery obtained | Retry saving the receipt and completion; never re-execute Notify in that attempt. |
| Saved Delivery after restart | Only retry CompleteAsync, even if AttemptCount now exceeds MaxAttempts; do not construct the controller or render again. |
| Sending without a receipt after restart | Apply UnknownDeliveryPolicy before invoking the handler. |
| Transport timeout/cancellation after request starts | Unknown outcome; apply Retry or Hold. |
| Some media accepted but a later part fails | Unknown, partial outcome; do not call it a complete delivery. |
| MaxAttempts exhausted | FailAsync with a persisted, inspectable diagnostic, preserving the original failure kind. |
| Lease lost | Stop further work; adapter recovers preserved durable progress. |

`DeliveryErrors.Classify` supplies the shared classification used by notifications and broadcaster recipient checks: UnreachableRecipient, InvalidRequest, Transient, RateLimited, UnknownDelivery and PostDelivery. Not every HTTP 400 means the recipient is unreachable: malformed entities and other bad requests are invalid messages. A started request without a definite rejection is conservative UnknownDelivery, including server failures. A partial accepted Message overrides a subsequent definite rejection: other parts might already exist. Diagnostic DeliveryFailure contains PartialDelivery and the IDs confirmed in this process; these are not a full receipt. Best-effort cleanup can fail or have an uncertain outcome and does not turn a partial send into a known unsent Message. Retry can duplicate individual parts; logs and stored diagnostics explicitly identify this risk.

## Aura adapter example

The following is an **illustrative application facade**, not a claim about the current signatures or schema in Aura. Keep it in the application and adapt it to your actual store. The existing claim token maps to LeaseId, and its expiration to LockedUntil. Current ClaimNextAsync / CompleteAsync / RetryAsync alone do **not** provide all the recovery guarantees.

```csharp
public sealed record AuraClaim(
    LikeNotification Payload,
    Guid LeaseId,
    DateTimeOffset LockedUntil,
    int AttemptCount,
    NotificationAttemptState State,
    MessageDelivery? Delivery);

public interface IAuraNotificationStore
{
    Task<AuraClaim?> ClaimNextAsync(TimeSpan leaseDuration, CancellationToken ct);
    Task<bool> MarkSendingAsync(Guid id, Guid leaseId, CancellationToken ct);
    Task<bool> SaveDeliveryAsync(Guid id, Guid leaseId, MessageDelivery delivery, CancellationToken ct);
    Task<bool> CompleteAsync(Guid id, Guid leaseId, CancellationToken ct);
    Task<bool> RetryAsync(Guid id, Guid leaseId, DateTimeOffset at, DeliveryFailure error, CancellationToken ct);
    Task<bool> HoldAsync(Guid id, Guid leaseId, DeliveryFailure error, CancellationToken ct);
    Task<bool> FailAsync(Guid id, Guid leaseId, DeliveryFailure error, CancellationToken ct);
    Task<bool> RenewAsync(Guid id, Guid leaseId, TimeSpan duration, CancellationToken ct);
}

public sealed class AuraLikeNotificationQueue(
    IAuraNotificationStore store,
    NotificationQueueContext settings) : INotificationQueue<LikeNotification>
{
    public async Task<INotificationLease<LikeNotification>?> TakeAsync(CancellationToken ct)
    {
        var claim = await store.ClaimNextAsync(settings.Policy.LeaseDuration, ct);
        return claim is null ? null : new AuraLease(store, claim);
    }
}

public sealed class AuraLease(IAuraNotificationStore store, AuraClaim claim)
    : INotificationLease<LikeNotification>
{
    public string NotificationId => claim.Payload.Id.ToString("N");
    public LikeNotification Payload => claim.Payload;
    public int AttemptCount => claim.AttemptCount;
    public NotificationAttemptState State { get; private set; } = claim.State;
    public MessageDelivery? Delivery { get; private set; } = claim.Delivery;

    private async Task Owned(Task<bool> update)
    {
        if (!await update)
            throw new NotificationLeaseLostException(NotificationId);
    }

    public async Task MarkSendingAsync(CancellationToken ct)
    {
        await Owned(store.MarkSendingAsync(Payload.Id, claim.LeaseId, ct));
        State = NotificationAttemptState.Sending;
    }
    public async Task SaveDeliveryAsync(MessageDelivery delivery, CancellationToken ct)
    {
        await Owned(store.SaveDeliveryAsync(Payload.Id, claim.LeaseId, delivery, ct));
        Delivery = delivery;
        State = NotificationAttemptState.Delivered;
    }
    public Task CompleteAsync(CancellationToken ct) =>
        Owned(store.CompleteAsync(Payload.Id, claim.LeaseId, ct));
    public Task RetryAsync(DateTimeOffset at, DeliveryFailure error, CancellationToken ct) =>
        Owned(store.RetryAsync(Payload.Id, claim.LeaseId, at, error, ct));
    public Task HoldAsync(DeliveryFailure error, CancellationToken ct) =>
        Owned(store.HoldAsync(Payload.Id, claim.LeaseId, error, ct));
    public Task FailAsync(DeliveryFailure error, CancellationToken ct) =>
        Owned(store.FailAsync(Payload.Id, claim.LeaseId, error, ct));
    public Task RenewAsync(TimeSpan duration, CancellationToken ct) =>
        Owned(store.RenewAsync(Payload.Id, claim.LeaseId, duration, ct));
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
```

The store must implement expiry and ownership checks, short atomic transitions, terminal replay and reclaim. New durable fields/operations are needed for the sending marker, the separately saved receipt, held unknown outcomes, inspectable terminal failures and renewal/loss detection. Renew updates LockedUntil; each mutation checks LeaseId and valid ownership. Claiming again must not erase Sending or a saved receipt. The application chooses how to persist the public receipt fields (ChatId, PrimaryMessageId, AssociatedMessageIds and Rich) and preserve them across restarts. Any LastError length restriction, including Aura's 2000-character limit, belongs to that adapter; the library does not truncate diagnostics. There is no required EnqueueAsync call: job creation remains in Aura's like transaction. Aura source and migrations are not changed by enabling this feature.

## Guarantees and responsibilities

| Concern | Guarantee / responsibility |
| --- | --- |
| Exactly-once Telegram delivery | **Not guaranteed.** NotificationId and lease fencing do not deduplicate external Telegram sends. |
| UnknownDeliveryPolicy.Retry | Accepts duplicate risk, including duplicated individual media parts; retries stop at MaxAttempts. |
| UnknownDeliveryPolicy.Hold | No automatic repeat; the message may not have arrived. Application/operator investigation is required. |
| Confirmed and durably saved receipt | Recovery completes without sending again. |
| Confirmed but receipt could never be persisted | The current attempt only retries persistence; after a process loss the store may still show Sending, so unknown policy applies. |
| Crash between Telegram acceptance and receipt persistence | An unavoidable unknown window; neither a broker nor a DB transaction alone closes it. |
| Reliability across restarts | Depends on the adapter durably retaining progress, receipts, retries and expired claims. |
| In-memory storage | Does not preserve jobs/progress across process restart. No durable adapter is bundled or selected automatically. |
| Business relevance, recipient and data | Application preparation service. |
| Formatting and localization | Application View using prepared ViewData and display information from Context. |
| Attempt scope, renewal, classification, retry schedule and result lifecycle | TelegramBotForge. |

Monitor worker logs and terminal/held jobs. Do not erase unknown jobs or resend saved deliveries merely because an optional callback failed.
