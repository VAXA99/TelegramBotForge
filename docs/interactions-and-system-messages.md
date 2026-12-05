# Interactions, temporary input and system messages

These features use the existing Routes, Message results, ViewData, state storage and update queues. They do not introduce a Flow, business session, notification worker or another delivery mechanism.

## Typed card groups and individual openings

```csharp
using TelegramBotForge.Controllers;
using TelegramBotForge.Interactions;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

public enum AuraInteraction
{
    Discovery,
    ProfileEditor
}

public sealed class DiscoveryView : View
{
    public Message Candidate() => Message()
        .Heading(ViewData.Get<string>("candidateName"))
        .Row(
            Buttons.Action("❤️", DiscoveryRoutes.Like()),
            Buttons.Action("👎", DiscoveryRoutes.Dislike()));
}

public sealed class DiscoveryController(DiscoveryView view) : BotController
{
    [Callback("profiles:open")]
    public IBotResult Open()
    {
        ViewData.Set("candidateName", "Prepared candidate name");
        return Edit(view.Candidate()).AsInteraction(AuraInteraction.Discovery);
    }

    [RequireInteraction(AuraInteraction.Discovery)]
    [Callback("profiles:like")]
    public IBotResult Like()
    {
        return Answer("Liked");
    }

    [RequireInteraction(AuraInteraction.Discovery)]
    [Callback("profiles:dislike")]
    public IBotResult Dislike() => Answer("Skipped");
}
```

The optional existing Routes generator creates DiscoveryRoutes. Plain `Buttons.Callback("Like", "profiles:like")` works too. No token parameter or technical placeholder is added to the application's callback templates or action signatures.

`Answer("Liked")` returns a callback-answer result: it acknowledges the button and shows a short notification, not a
chat message. It does not save a like; the application must call its own business service and check permissions. An
Interaction-protected callback defers its acknowledgment even in the default Immediate mode, so its action can show
that text. See [callback answers](../README.md#answers-to-button-presses) for alerts and the Manual mode used by ordinary
callbacks.

A **group** identifies a family of cards using the enum type and defined numeric value. Discovery and ProfileEditor are independent; two different enum types with the same value are independent too. Aliases of the same value within one enum identify the same group. Undefined enum values and strings are rejected. An **opening** is one particular confirmed delivery of a card in a group. Each execution creates a fresh random technical ID, including edits that retain the same Telegram messageId.

`Reply(view.Candidate()).AsInteraction(...)` opens a new message. `Edit(...).AsInteraction(...)` edits or uses the existing Edit fallback behavior. The latest confirmed opening replaces the previous opening only for this user/chat/group. Other groups remain active. Buttons are not one-shot: repeated actions on the current card remain valid.

## Binding and admission

AsInteraction copies the structured message's callback buttons and adds a reserved `tbf:i:` envelope. It leaves the original immutable Message and reusable BotButton instances untouched, including URL/copy buttons. The router extracts the envelope and matches the original route. Inside an action Context.CallbackData is that logical route; Context.CallbackQuery.Data remains the original Telegram payload. Unprotected actions keep their usual behavior; protect every operation that requires card freshness with RequireInteraction.

The full callback must fit Telegram's **64 UTF-8 bytes after binding**. The current envelope adds 29 ASCII bytes, leaving at most 35 UTF-8 bytes for the original route. A long generated or manual callback fails before sending. The library does not silently truncate data, replace Routes or introduce a lookup table for longer callbacks.

RequireInteraction runs after action selection and before action filters, controller construction, validators and business logic. It checks the required group, current opening, owner, chat and primary message. An unbound original route does not bypass it. Missing callback message/chat metadata (including inline-message callbacks), missing/expired state, another user's press and mismatched IDs fail closed. The rejected action is not invoked and neither the active interaction nor active temporary input is replaced or closed. This technical check does **not** grant permission for the business operation: application authorization and domain checks remain necessary.

RequireInteraction can also annotate a controller containing ordinary callback actions. Commands, non-callback routes and Flow actions cannot be combined with this guard. AsInteraction supports exactly one structured `Reply(Message)` / `Edit(Message)`, with optional existing OnDelivered, Finally, DeleteAfter or DeleteInput wrappers. Both `result.DeleteInput().AsInteraction(group)` and `result.AsInteraction(group).DeleteInput()` are supported without mutating the source. Sequences, nested interactions, legacy text/media results, reply-keyboard requests, Flow navigation buttons and cards without callback buttons are rejected. Notifications and other background deliveries have no update owner/state and cannot open interactions in this version. Flow protection and TemporaryInput response correlation remain separate.

## Confirmation, state and concurrency

The binding is activated from the full MessageDelivery receipt **before optional message/result callbacks**. It stores the group opening, user, chat and primary message ID in the existing ChatState. A failed or partially delivered message does not activate its new token. An optional callback/finalizer failure after confirmed delivery does not roll the binding back; the normal final state persistence still runs.

Interaction uses the same IStateStorage, TTL, queue partition and optional IConversationLock as the rest of update processing. The queue/lock encompasses loading state, checking the guard, delivery and final state persistence. There is no separate static interactions dictionary. Losing or expiring state rejects old buttons. Do not enable parallel processing of the same stateful conversation without suitable serialization. Separate bot processes require an appropriate shared storage and distributed conversation lock; this mechanism offers no stronger distributed or crash guarantees than those components. In particular, failure to persist a confirmed binding can leave a delivered card unusable.

## Stale-card response

```csharp
using TelegramBotForge.Interactions;

bot.Interactions(options =>
{
    options.Message = "This card is out of date. Open it again.";
    options.ShowAlert = true;
});
```

The default handler returns a plain callback notification. Null/empty Message performs an empty acknowledgment. Eligible protected callbacks defer the immediate empty acknowledgment so the refusal can display its text even with the normal Immediate callback-ack mode. Ordinary unprotected callbacks retain their existing acknowledgment behavior.

For runtime localization, register an application handler in scoped DI:

```csharp
public sealed class LocalizedInteractionRejection(ILocalizationService localization)
    : IInteractionRejectionHandler
{
    public Task<IBotResult?> CreateResultAsync(
        BotContext context, InteractionOptions options, CancellationToken ct) =>
        Task.FromResult<IBotResult?>(new AnswerCallback(
            localization.Get("Bot.StaleInteraction"), options.ShowAlert));
}

builder.Services.AddScoped<IInteractionRejectionHandler, LocalizedInteractionRejection>();
```

The rejection factory describes a result; it should not send directly or change conversation/input state. It can use existing application localization and the currently established culture. No business authorization is delegated to this factory.

## Temporary input callback policy

```csharp
using TelegramBotForge.Input;

var options = new TemporaryInputOptions(
    lifetime: TimeSpan.FromMinutes(15),
    cleanupText: doneText,
    commands: TemporaryInputCommandPolicy.Cancel,
    callbacks: TemporaryInputCallbackPolicy.Cancel);
```

The callbacks parameter defaults to **Preserve**, keeping the behavior of existing requests, including state records without that field. Commands are an independent policy, also Preserve by default.

After an ordinary callback action is selected and passes built-in guards and all filters that admit execution:

| Current request / policy | Behavior before the user action |
| --- | --- |
| No active request | No change. |
| Callback Preserve | Keep the request. |
| Callback Cancel with PreserveTemporaryInput | Keep the request. |
| Callback Cancel without PreserveTemporaryInput | Cancel through the existing TemporaryInput implementation and restore the previous state. |

Unknown callbacks and rejected Interaction/private-chat/filter checks do not cancel a valid active request. Expected UsersShared/Location responses continue through the existing correlation and expiry checks; they are not callback transitions. PreserveTemporaryInput neither starts input nor extends its expiration, relaxes ownership/correlation, or overrides the command policy.

Replace callback-string exception filters with a method or controller annotation:

```csharp
[PreserveTemporaryInput]
[Callback("profile:hide-from-contacts:{page:int}")]
public Task<IBotResult?> ContactsPage(int page)
{
    return Task.FromResult<IBotResult?>(null);
}
```

A closing action can have the annotation too: it then chooses the order of explicit `input.Cancel(...)` itself. Explicit Complete and Cancel still work and closing the same request twice is a no-op. The callback policy uses these same operations, including previous-state restoration, prompt deletion and keyboard cleanup; there is no second input engine.

Cancellation updates state before the user action. Its cleanup result runs through the ordinary result pipeline. If the action begins another request, the old cleanup deletes only the old prompt. It removes an old reply keyboard before the new prompt is sent, or skips keyboard removal if the replacement prompt has already been confirmed. It never clears the replacement session. Action failures retain the existing state middleware rollback behavior. See [temporary input](temporary-input.md) for lazy expiry, request IDs and location reply correlation.

## Runtime system texts through DI

```csharp
using TelegramBotForge;

bot.SystemMessages<ILocalizationService>(messages =>
{
    messages.Error(localization => localization.Get("Bot.Error"));
    messages.UnknownCommand(localization => localization.Get("Bot.UnknownCommand"));
    messages.RateLimit(localization => localization.Get("Bot.RateLimit"));
    messages.PaymentDeclined(localization => localization.Get("Bot.PaymentError"));
    messages.PaySupport(localization => localization.Get("Payment.Stars.Support"));
});

builder.Services.AddScoped<ILocalizationService, ApplicationLocalizationService>();
```

ILocalizationService and those keys belong to the application. TelegramBotForge does not interpret the returned strings as keys and has no dependency on a localization implementation. SystemMessages registers only functions. It does not resolve services or compute text during registration/startup, and it does not capture a scoped service in singleton settings.

When a particular response is built, only that function runs, resolving TService from the current processing scope. It uses the culture already established by the application's existing localization mechanism and never selects or changes language itself. A later update resolves its own scoped service. Configuring PaySupport satisfies the Stars startup support requirement without evaluating its text or requiring a duplicate static PaySupportMessage.

Precedence is:

1. An explicit application subclass of the corresponding system View.
2. The function registered through SystemMessages.
3. The existing standard/configuration text.

Full system Views remain available for complex content with buttons and media, where that protocol permits them. Overridden Views retain their existing rendering semantics. A plain localized string needs no custom View class. Repeated configuration of one response replaces only that response's function.

Returned strings are **plain text**, escaped through the existing Text/Message formatting for messages. Rate-limit callback notifications and payment-decline error_message stay ordinary plain text, without HTML, Markdown, media or buttons.

| Function returns null, empty or whitespace | Result |
| --- | --- |
| Error | Suppress the optional error message, as with an empty ErrorView. |
| UnknownCommand | Suppress the optional unknown-command message. |
| RateLimit | Suppress chat text; a callback still receives an empty acknowledgment. |
| PaymentDeclined | Use the standard configured decline text; if a custom View cannot provide usable plain text, the existing nonempty protocol fallback remains mandatory. |
| PaySupport | Use configured support text; if that static text is absent while a function is configured, use a nonempty standard support notice. |

An explicit empty system View retains the library's existing suppression behavior, except a declined payment always gets its required nonempty plain-text reason. An error obtaining a configured text (including a missing TService registration) is logged and falls back directly to the corresponding standard text. It never recursively calls the configured Error function. When Error is responding to an action failure, diagnostics retain both the original action exception and the secondary localization exception. Applications should monitor these logs; fallback is not a replacement for correctly registering their localization service.

Aura is not migrated automatically. Explicit resource ownership is covered separately by [IBotOperationLifetime](operation-lifetime.md).
