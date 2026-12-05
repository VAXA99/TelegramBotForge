# Changelog

All notable changes to TelegramBotForge. The public API of each package is listed in its `PublicAPI.Shipped.txt`.

## 0.6.0

- Add declarative typed input binding and validation with `FromInput`, `ValidateWith`, localized errors and configurable message, alert, Flow screen or custom View feedback.

- **Breaking:** rename `CallbackAckMode` to `CallbackAnswerMode` and `AckCallbacks(...)` to `AnswerModeCallbacks(...)`. Callback answer behavior is unchanged.

- **Breaking:** rename the terminal StepAttribute flag to `Complete`, without a compatibility alias. Update flow navigation metadata, diagnostics, examples and tests; persisted flow session format is unchanged by this flag rename.

- Separate the operation resource registry from lifecycle orchestration: keep IBotOperationLifetime public, move its internal registry to Hosting, and centralize activation/drain/error reporting in BotOperation without changing disposal ownership or confirmed-delivery behavior.
- Keep distinct TRX reports for each target framework in CI and upload reports from both test projects instead of overwriting them.

- Unify internal result-wrapper traversal/execution, including DeleteInput with AsInteraction in either order, notification validation and logging.
- Share operation creation across updates, sends, notifications and legacy broadcasts; add scoped deferred Message factories to IBotMessageSender without fabricating incoming background messages.
- Add validated FinalizationTimeout (30 seconds by default), independent completion tokens and stage diagnostics; use them for temporary-input/output cleanup, delivery callbacks and final state persistence.
- Bound payment rollback and broadcast OnUnreachable waits even when cancellation is ignored; preserve original failures and observe late cleanup errors.
- Bound delayed deletion by receipt and message-ID counts, retain only deletion metadata, and expose backlog, delay and process-memory metrics. Add failure/recovery contracts and repeatable overload/soak tests.
- Isolate and freeze View defaults per container. Independent factories can pass injected defaults to Message.Create.
- **Breaking:** persisted enum state names now include the full type and assembly identity. Explicit string states and existing Interaction identities are unchanged. Migrate/reset saved conversations before deployment; see [runtime consistency](docs/runtime-consistency.md#typed-state-identity-breaking-storage-change).

- Add scoped `IBotOperationLifetime` and `Context.RegisterForDispose` for explicit resource ownership through the whole operation, including result callbacks and finalization. Await reverse-order disposal before DI scope disposal, deduplicate by reference and preserve original processing errors and confirmed receipts on cleanup failures.
- Apply the same registry to background sends, broadcaster deliveries and individual notification attempts, without automatically owning DI services or changing job/business outcomes. See [operation lifetime](docs/operation-lifetime.md) for ownership rules and an illustrative Aura migration; Aura itself is unchanged.

- Add enum-typed `AsInteraction` and `RequireInteraction` for ordinary structured callback cards, using confirmed-delivery bindings in existing conversation state and checking opening/owner/chat/message before actions and filters.
- Add a separate Preserve/Cancel callback policy to TemporaryInputOptions (Preserve by default) and inherited method/controller `PreserveTemporaryInput`. Use existing cancellation/cleanup after admission; preserve replacement prompts/keyboards.
- Add runtime `SystemMessages<TService>` configuration for error, unknown command, rate limit, payment decline and support texts. Resolve only the selected scoped service/function, preserve system-View priority and plain-text payment requirements, and log/fall back without recursive Error evaluation. See [Interactions and system messages](docs/interactions-and-system-messages.md).

- Add declarative `[Notification]` / `[DeliveryPolicy]` controllers and deferred single-recipient `Notify` screens, with scoped ViewData/Context and the existing Message result lifecycle.
- Add replaceable `INotificationQueue<T>` / ownership-checked durable leases, hosted workers, renewal, bounded receipt persistence, recovery, RetryAfter-aware schedules and explicit Retry/Hold policies for unknown and partial deliveries. Share delivery error classification with broadcaster recipient checks. See [notifications](docs/notifications.md); storage adapters and Aura migrations remain application-owned.

- Add `TelegramUsername.NormalizeUsername` and `GetGreetingName` in the main namespace for culture-independent username normalization and plain `@username` display. Empty input and strings consisting only of `@` return null; no Telegram validation or Aura migration is performed. See [Telegram usernames](docs/telegram-username.md).

- Breaking: replace `View<T>`, Build/Render, ViewBase and old View interfaces with a scoped `View` exposing initialized protected `Context` and `ViewData`. Controllers prepare data and call Message-returning methods directly; no compatibility adapters or screen resolvers.
- Add ordinal-keyed, reference-preserving `ViewData.Set/Get/TryGet`, shared through scoped DI with middleware/controllers/Views. Reject singleton contextual Views; preserve operation scopes through awaited result lifecycle callbacks and initialize Flow StepScreens identically. System-view overrides now return `Message` from `Content()`. See [ViewData](docs/view-data.md).

- Add inherited `[RequirePrivateChat]` on controllers/actions, checked after selection and before action filters, validation and Flow execution. Unknown chat types and inline callbacks fail closed without changing `BotContext.Validation` or Flow state.
- Add global `RequirePrivateChat` notification settings and scoped `IPrivateChatRejectionHandler` customization for localized ordinary results. Defer eligible arrival-time callback acknowledgments to preserve a single refusal notification. See [private-chat requirements](docs/private-chats.md).

- Add the optional `TelegramBotForge.Generators` incremental source generator: controller callback annotations produce typed, namespace-local `*Routes` methods with prefix support, optional-variant selection and source-located configuration diagnostics.
- Add immutable `CallbackLink` and `Buttons.Action`, sharing the router's template and conversion rules, invariant formatting and UTF-8 callback limits. Manual callbacks and built-in flow buttons remain unchanged. See [typed callback routes](docs/routes.md) for installation and migration.

- Add deferred `IBotResult?.DeleteInput(messageIds: ..., when: ...)` and `InputDeletionTiming` for deleting original input before a response or after its complete success. Default album selection deletes all source messages; partial acceptance requires explicit, validated source IDs.
- Compose input deletion with sequences, delivery observers, finalizers and expiry without synthetic receipts. Preserve confirmed delivery details on deletion errors and ignore only Telegram's specific already-missing-message error. See [input deletion](docs/views.md#deleting-processed-input).

- Add `FlowController`, enum-owned `[Flow]`/`[Step]` navigation, automatic `[StepScreen]` delivery, Started/Completed lifecycle and prioritized `[OnEdited]` handlers for separate editors.
- Add `FlowButtons.Back/Next/Edit`, optional OnNext/OnBack actions, receipt-based progress commits, associated-media cleanup and conversation/opening-scoped stale-button protection.
- Add controller `[UpdateMapping]` callback prefixes without changing commands or manual state APIs. Document full-flow and field-edit examples in [flows](docs/flows.md).

- Add read-only, per-update `BotContext.Validation` with typed status, error codes, arguments and prepared messages; `IBotValidationMessageFormatter` supports application localization in the update's culture.
- Add immutable `Message.ValidationErrors(...)` paragraphs with safe `Text` escaping and optional formatting; rendering does not run validators or navigate flows. See [validation results](docs/views.md#validation-results-in-a-screen).

- Add `UseStarsProducts<T>(ServiceLifetime)` with singleton, scoped and transient registrations; the existing overload remains singleton.
- Make `StarsMiddleware` scoped so invoice, checkout and payment product lookups use their existing operation scope without captive scoped dependencies. Startup skips scoped/transient providers while retaining static catalog and payment-route checks.
- Add non-positional `BotMedia.SourceMessageId` for every incoming media type and album element; preserve the constructor and deconstruction. Source IDs participate in record equality/hashing and survive `with` copies.
- See [scoped Stars providers and media sources](docs/stars-and-media.md) for lifetime semantics, application-controlled album deletion and compatibility notes.

- Support annotated asynchronous screens returning `Task<Message>` and `ValueTask<Message>`, with inherited modes, unique-name validation and compiler-supplied screen identity.
- Inject `BotContext` directly into scoped services before user middleware construction, isolating update/background-delivery scopes and rejecting resolution outside operations.
- Add `[UsersShared]`, original Telegram parameter binding and `BotContext.UsersShared`, compatible with state, filters and chat constraints.
- Add scoped `ITemporaryInput` begin/match/complete/cancel operations, receipt-tracked prompts, previous-state restoration, stale-response protection and opt-in command interruption.
- Document lazy expiry, second-request rejection and explicit location reply correlation in [temporary input](docs/temporary-input.md).

- Keep the selected update culture through result execution, delivery/finalization callbacks, final state persistence and scope disposal, restoring it on success and failure.
- Add `IBotResult.OnDelivered` for actual receipts from sends, edits and replacements; sequences notify per confirmed receipt in order.
- Add structured and legacy `RequestUsers` buttons with complete option snapshots and existing reply-keyboard validation.

- Confirmed deliveries now expose post-delivery failures as `MessageDeliveryException` with the receipt and original errors.
- Broadcasts report callback, finalizer, cleanup and `OnSent` errors in `PostDeliveryErrors`, counting delivered chats only in `Sent` and excluding them from retries even after cancellation.
- Final state persistence runs in the update dispatcher after all result finalizers, including those added by outer middleware, using a token independent of delivery cancellation.

- Public `IBotMessageSender` for structured background sends/edits; `IBotBroadcaster` gains `Message` and per-chat factory overloads using that sender.
- `Finally` on results and messages, including cancellation; receipt-based `DeleteAfter` for primary and associated media through a hosted in-memory scheduler.
- State changes in delivery/finalization callbacks are saved after execution, including failed/cancelled deliveries; action failure behavior is unchanged.
- Automatic bot-identity deep-link building (`start` / `startgroup`), immediate payload validation, typed `[DeepLink]` routes and startup checks.
- Canonical 22-character base64url GUID helpers (`ShortId`) with typed GUID binding in deep links and callbacks.

- Annotated, immutable message factories: public screen methods return `Views.Message` directly; `View` requires no override.
- Cached method/view mode resolution with `[Rich]` and `[Standard]`, inherited annotations, and startup ambiguity checks.
- Escaped inline content, headings, tables, details, components, ordered button rows and registered photo/video slideshows.
- Structured standard/rich delivery through `Reply`/`Edit`, actual delivery receipts, associated media cleanup and callbacks.
- Explicit `RawHtml` insertion with mode-aware structure, length, reference and keyboard validation.
- Existing callback/URL/copy factories now serialize all three actions in rich messages; composed labels support text and emoji.
- Low-level `MessageBuilder`, `BotMessage`, escaped interpolation and result factories remain; View contracts follow the breaking migration above.
- Source compatibility: importing both message namespaces may require a `Message` alias; `[View]` now inherits mode and lifetime.
- Edit errors: only known missing/uneditable targets trigger replacement. Invalid payloads and unrelated 400 errors propagate.
- Corrected the SDK feature-band version in `global.json` so repository builds can run.
- See [annotated views and migration](docs/views.md). Public API additions/removals are recorded in `PublicAPI.Unshipped.txt`.

### Documentation

- Expand the English README with feature selection, a complete quick start, execution and delivery guarantees, webhook setup, monitoring and troubleshooting.
- Add a complete [Russian README](README.ru.md), with matching examples, section navigation and language links.
- Document the [processing and delivery failure matrix](docs/delivery-guarantees.md), including cancellation, storage failures, partial delivery and restart recovery.
- Add [load-test instructions and measurements](docs/load-testing.md) for deletion capacity, overload behavior, latency and memory usage.

## 0.2.0

### New packages

- **TelegramBotForge.Testing**: `BotTestHost` runs a bot against a fake Telegram client. A `TestChat` sends text, contacts,
  locations, photos and albums, edits messages, presses buttons, types inline queries, pays invoices, and blocks or unblocks the bot.

### Added

- Targets .NET 10 as well as .NET 8.
- **Flood control** for outgoing messages: limits per chat and overall, with retries after `429 Too Many Requests`
  (`FloodControl` in the configuration, on by default).
- **Command arguments**: `string args` / `string[] args` after a command, which is also how deep links arrive.
  Commands for another bot (`/start@OtherBot`) are ignored.
- **The `/` menu**: `RegisterCommands()` sets it from `[Command(Description = ...)]`, per chat type and language.
- **Filters**: `IBotActionFilter`, `BotFilterAttribute`, `[UseFilter<T>]`, `AddFilter<T>()` for every action, and constraints
  such as `[ChatType]` (`BotConstraintAttribute`).
- **Localization**: `UseLocalization()` takes the language of the user's Telegram app, or yours from `IBotCultureResolver`,
  and sets `CultureInfo.CurrentUICulture` for the update.
- **More routes**: `[ButtonText]`, `[Regex]`, `[Contact]`, `[Edited]`, `[EditedText]`, `[InlineQuery]` with `AnswerInline`
  and `InlineResults.Article`, `[Album]`, `[BotBlocked]`, `[BotUnblocked]`, `[AddedToChat]`, `[RemovedFromChat]`.
- **Your own routes**: derive from `RouteAttribute`.
- **Broadcasts**: `IBotBroadcaster` sends to many users at a safe rate and reports who is unreachable.
- **Monitoring**: metrics and traces (`BotTelemetry`, meter and activity source `TelegramBotForge`), and a health check
  in TelegramBotForge.AspNetCore (`AddHealthChecks().AddTelegramBot()`).
- **Several instances**: `UseConversationLock<T>()` keeps the updates of one conversation in order across instances.
- `DelegatingBotClient`, a base class to wrap the Telegram client.
- Actions can take registered services as parameters, optionally marked `[FromServices]`.
- A warning, logged once, when `Answer(...)` can't be shown because buttons are answered on arrival.
- Each package lists its public API in `PublicAPI.Shipped.txt`, checked on every build.
- `Page(items, page, pageSize, renderPage, route, configure)`: a page of a list with any content (text, several buttons
  per item, a table in rich views), with the pagination row after it. `PageInfo` now has `TotalItems`, `PageSize`,
  `FirstItemNumber` and `LastItemNumber`. The existing `Page(..., item, ...)` works as before.

### Changed

- Inline queries and membership changes don't count against the rate limit.
- The `Message` parameter of an action also receives an edited message.
- `BotTestHost` sets `Stars:PaySupportMessage` for you.

## 0.1.0

- First preview: controllers with attribute routes, views, results, middleware, conversation state, Telegram Stars payments,
  long polling and webhooks.
