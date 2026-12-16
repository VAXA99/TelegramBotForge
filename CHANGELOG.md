# Changelog

All notable changes to TelegramBotForge. The public API of each package is listed in its `PublicAPI.Shipped.txt`.

## 0.7.0

- Add typed `ViewData`: `Set<T>(T)`, `Get<T>()`, `TryGet<T>(out T)` and `Has<T>()`, keyed by the exact type. A missing value names the type and the reading View screen. String keys keep working.
  Before: `ViewData.Set("paidUntil", paidUntil)` and `ViewData.Get<DateTimeOffset?>("paidUntil")`. After: `ViewData.Set(new PaidUntil(paidUntil))` and `ViewData.Get<PaidUntil>().Value`.
- Testing: `TestChat.Buttons`, `Labels`, `Callbacks`, `Press(label)`, `Press(CallbackLink)` and `SendCallback(CallbackLink)`; `UpdateResult.Alert`, `LastScreen` and `Invoice`.
  Before: `await user.SendCallback("subscription:pay:1")` and reading `user.LastMessage.ReplyMarkup` by hand. After: `await user.Press(SubscriptionRoutes.Pay(1))` and `user.Callbacks`.
- Testing: `BotTestHost.CreateFrom(configure, replaceServices, configuration)` runs the bot's own registration method, and `services.Replace<T>(instance)` swaps an external dependency for a fake.
  Before: a test copy of every `AddScoped`, middleware and `AddStars` call from `Program.cs`. After: `BotTestHost.CreateFrom((s, c) => s.AddShopBot(c), s => s.Replace<IProducts>(fake))`.
- Flow: `FlowController<TData>` with `Data` and `Start(data)`: typed data of one opening, saved in `IStateStorage`, removed on completion and cancellation.
  Before: `State.Set(DeviceDraft.StateKey, draft)`, `DeviceDraft.Read(State)` and `State.Clear()`. After: `Start(new DeviceDraft(), ct)` and `Data`.
- Flow: `FlowController<TData, TResult>`: a completing step returns `TResult`, which goes to `Completed(TResult, BotContext, CancellationToken)`.
  Before: `ViewData.Set("creation", result)` in the step and `TryGet` with a thrown error in `Completed`. After: `public Task<Device> SetName(...)` and `Completed(Device device, ...)`.
- Flow: `Flow.OpeningId`, a stable `Guid` of the opening, also passed to `Start(opening => data, ct)`.
  Before: `$"tg:{UserId}:{Update.Id}"`. After: `$"tg:{Flow.OpeningId}"`.
- Flow: `FlowButtons.Choice(label, value)` and `[Step(...), Choice]` with one enum parameter, bound like Back and Next.
  Before: `[Callback("platform:{opening:int}:{platform}")]` with a validator of allowed values. After: `[Step(Step.Platform, Next = Step.Name), Choice] Select(DevicePlatform platform)`.
- Flow: `FlowExpiredException`, `FlowExpiredView`, `TelegramBotConfiguration.FlowExpiredMessage` and `SystemMessages(m => m.FlowExpired(...))`. Outdated flow buttons get an alert in `CallbackAnswerMode.Manual`; in `Immediate` they stay silent as before.
  Before: `throw new VpnServiceException("device_flow_expired")` in seven places. After: nothing; `Data` and the buttons do it.
- Add `[Confirm("Question.Key")]` on a button action: the press sends a separate question with Yes/Cancel; Yes runs the action on the original card, Cancel removes the question. One answer per question, only from the user who pressed, valid for `ConfirmTimeout` (10 minutes). Texts: `ConfirmYesText`, `ConfirmCancelText`; the look: derive from `ConfirmView`.
  Before: a separate `delete:ask:{id}` callback, a confirmation View and a `delete:yes:{id}` callback that checks the device again. After: `[Callback("device:delete:{id:int}"), Confirm("Device.Delete.Question")]`.
- Add `BotButton.Confirm(question)`: the same question with Yes/Cancel, asked only for this button; `[Confirm]` on the action wins. The data can be at most 49 bytes; after a restart an old button asks `ConfirmFallbackQuestion` ("Are you sure?").
  Before: `[Confirm]` asked for every button of the action, or a second route was needed for the asking one. After: `Buttons.Callback("Delete", "device:delete:7").Confirm("Device.Delete.Question")`.
- Add `IViewDataLoader<T>` and `[Needs<T>]` on an action or controller: T is loaded into `ViewData` once per update before the action, loaders run in parallel, a value set by the action wins. A loader class is found in the bot's assembly; `AddViewDataLoader<T>()` registers it explicitly.
  Before: `ViewData.Set(ViewDataKeys.Account, await accounts.GetAccountAsync(ct))` in seven actions. After: `[Needs<BotAccount>]` on the controller.
- Add public `IParameterBinder<T>`: an action parameter of type T is filled by its binder (usually from a route value) or refused with a validation code, reported like `[ValidateWith]` failures.
  Before: `var device = await devices.GetOwnedDeviceAsync(id, ct)` at the start of every device action. After: `Open(int id, OwnedDevice device)`.
- Add `ValidationCheck.Success(value)` and `[FromValidated]`: a validator hands the object it found to the action.
  Before: the validator and the action both read the plans. After: `Buy([ValidateWith(typeof(PlanCheck))] string code, [FromValidated] Plan plan)`.
- Add `Strings` (`BotStrings`) to `View` and `BotController`, also without `UseLocalization`; add `Date`, `DateTime`, `Relative`, `Ago` and `FileSize`, with `DateFormat`, `DateTimeFormat` and `TimeZone` in `BotLocalizationOptions`. Library texts use keys `TelegramBotForge.Relative.*` and `TelegramBotForge.FileSize.*` and fall back to English.
  Before: an injected `ILocalizationService`, private `Size`, `Ago` and `LastSeen` helpers. After: `Strings.FileSize(bytes)`, `Strings.Ago(handshake)`.
- Add `BotEmoji(id, fallback)`, declared once, with `Heading(emoji, text)`, `Paragraph(emoji, text)`, `Button.Icon(emoji)`, `Text.Emoji(emoji)` and an implicit conversion to `Text`. A startup warning lists custom emoji ids declared twice; mark intended ones with `[DuplicateEmoji]` or call `AllowDuplicateEmoji()`.
  Before: `.Icon(CustomEmojis.Back, "⬅️")` with the fallback repeated in every View. After: `.Icon(Emojis.Back)`.
- Add `UseUsers<TUser, TResolver>(options)` with `IBotUserResolver<TUser>`: the sender is found once per update, before routing, with its own `Timeout`; available as `Context.User<TUser>()`, `TryGetUser` and a `TUser` service. `Language` gives the update's culture; `OnNewUser` can answer a first visit (for example, with a language choice). A failure is the standard error, and before a payment it declines the order.
  Before: `EnsureUserMiddleware`, `BotCultureResolver` and a user cache, each skipping the check before payment by hand. After: `bot.UseUsers<BotUser, BotUserResolver>(o => o.Language = user => user.Language)`.
- Add `Context.SetCulture(code)`: the rest of the update, including its answer, uses the new language.
  Before: `using var culture = new CultureScope(...)` twice in `LanguageController`. After: `Context.SetCulture(language)`.
- Add `UseErrors(options)`: `Map<TException>(e => code)`, `KeyTemplate` ("Error.{code}"), `FallbackCode` and `PaymentCode`. A button press gets an alert (cut to Telegram's 200 characters), a message gets `ErrorView` (with `ErrorCode`), a check before payment a declined order with the text. Mapped errors are logged as warnings.
  Before: `BotErrorMiddleware` with its own code lookup, alert trimming and `BotErrorView.Describe`. After: `bot.UseErrors(e => e.Map<VpnServiceException>(x => x.Code))`.
- Add `Context.Deadline` (set for the check before payment), `[Timeout(seconds)]` on an action or controller (running out throws `TimeoutException`, which `UseErrors` can map) and `ct.WithBudget(time, work)`, which returns `TimedOut` instead of throwing.
  Before: `CancelAfter` with `catch (OperationCanceledException) when (!ct.IsCancellationRequested)` in four places. After: `[Timeout(6)]` and `await ct.WithBudget(TimeSpan.FromSeconds(2), token => plans.GetAsync(token))`.
- Add `InvoicePayload`, `Currency` and `TotalAmount` to `StarsOrder` and `StarsPayment`.
  Before: `Context.Update.PreCheckoutQuery!.InvoicePayload`. After: `order.InvoicePayload`.
- The check before payment declines with the `UseErrors` text when the action throws, also when its own timeout runs out; an exception before the Stars middleware declines the order too, instead of leaving it unanswered.
  Before: `try/catch` around the check in `StarsController.Checkout`. After: only the successful path.
- Add `Ask(prompt, answer, values, cancel)` in `BotController` and `[Answer("id")]` on the action that takes the reply: the next text message of the user goes to that action with the saved values. The question gets a Cancel button; after a valid answer the question and the reply are deleted, after an invalid one the question stays.
  Before: `RenameDraft` with message ids in state, an `OnDelivered` hook and `DeliverMessage.Then(DeleteMessage)`. After: `return Ask(view.Prompt(), nameof(SetName), new { id })` and `[Answer("id")] SetName(int id, [FromInput] string name)`.
- Add `BotLocalizationOptions.ValidationMessageKey`: a template that turns a validation code into a key for `Translate`, for example "Error.{code}". Unset, errors show their codes as before.
  Before: a custom `IValidationMessageFormatter` that adds the prefix. After: `o.ValidationMessageKey = "Error.{code}"`.
- Add `OnValidationFailure(..., DeleteInput = true)` and `TelegramBotConfiguration.DeleteInvalidInput`: the user's wrong message is deleted together with the error feedback.
  Before: `[DeleteInput(DeleteInputOn.Always)]` on the whole action. After: `[OnValidationFailure(ValidationFeedback.Message, DeleteInput = true)]`.
- Add `StarsProduct.Revision` (up to 24 characters of `A-Z a-z 0-9 _ . -`): it is written into the invoice payload, and an invoice made for another revision is declined before payment. Products without `Revision` behave as before.
  Before: a plan price change could charge the old price from an old invoice. After: `Revision = plan.Version` on the product.
- Add `[PriceChanged]` / `[PriceChanged("code")]` with a `StarsPriceChange` parameter (`OldPrice`, `NewPrice`, `OldRevision`, `NewRevision`): an old invoice paid after the price or revision changed still gets declined, and the action can explain and send a new invoice to the buyer. Without the action nothing changes.
  Before: the user only saw the decline text in the payment form and had to find the buy button again. After: `[PriceChanged] public IBotResult Changed(StarsPriceChange c) => Reply("New price").Then(Invoice(c.Product.Code));`.
- Generators: analyzer `BOTF001` reports `Message()` called outside a public screen method of a View at build time (the runtime check stays).
  Before: `InvalidOperationException` on the first screen open. After: a build error with the method name.
- Generators: `.resx` files added as `AdditionalFiles` produce an internal `Str` class with a constant per key (`Str.Command.Devices.Rename` = "Command.Devices.Rename"); `BOTF002` warns about a key missing from a culture file, `BOTF003` about an unreadable file.
  Before: string keys typed by hand. After: `Strings[Str.Common.Back]`.
- Generators: analyzers `BOTF004`/`BOTF005` check `Ask`: the answer names a public `[Answer]` method of the controller, and `new { ... }` passes every value it lists.
  Before: `InvalidOperationException` when the user answered. After: a build error at `Ask(view.Prompt(), "SetNmae")`.
- Generators: flow analyzers. `BOTF006`: `EditOrigin` without `ManageMessages = true`. `BOTF007`: `FlowController` without `[Flow]` or the reverse. `BOTF008`: a `Start`, `[Step]`, `Next`, `Previous` or `[OnEdited]` value of another enum. `BOTF009` (warning): a step without `[StepScreen]`. `BOTF010`: two screens for one step.
  Before: the bot stopped at startup, and `EditOrigin` failed when the button was pressed. After: build errors with the flow and step names.
- Generators: `BOTF011` (warning) for two `IViewDataLoader<T>` or `IParameterBinder<T>` classes of one type, which are then not found automatically; `BOTF012` (warning) for `[Needs<T>]` without a loader.
  Before: "needs a registered IViewDataLoader" at startup while a loader class exists. After: a warning that names both classes and the `AddViewDataLoader` fix.
- Documentation: every C# block of README and `docs/` compiles in the `TelegramBotForge.Docs.Tests` project, which is part of the solution, so an example can't drift from the API. `examples/GamarjobaVPN` is in the solution too.
  Before: examples checked by reading. After: `dotnet test` fails on `FlowButtons.Abort` in a doc.

## 0.6.0

- Add opt-in method/controller `ClearState`, method `KeepState`, and outcome-based `DeleteInput` with deduplicated, best-effort user-input deletion after feedback.
- Support empty local root callbacks under a valid mapping with shared runtime/generator composition and effective-route validation.
- Add stable `Command.Order`, rich-button `EmojiPosition`, and scoped `BotStrings` with extensible en/ru/ka cardinal rules over existing resource stores.
- Add opt-in `Flow.ManageMessages`, source-card `EditOrigin` and opening-bound `FlowButtons.Cancel`, using serializable delivery receipts for prompt cleanup.
- Document Edit as the standard screen operation; callbacks without a message can send to the callback sender's private chat. Add a compiled GamarjobaVPN rename integration example and compatibility tests.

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
- **Breaking:** persisted enum state names now include the full type and assembly identity. Explicit string states and existing Interaction identities are unchanged. Migrate/reset saved conversations before deployment; see [manual states](docs/en/05-conversations.md#manual-states).

- Add scoped `IBotOperationLifetime` and `Context.RegisterForDispose` for explicit resource ownership through the whole operation, including result callbacks and finalization. Await reverse-order disposal before DI scope disposal, deduplicate by reference and preserve original processing errors and confirmed receipts on cleanup failures.
- Apply the same registry to background sends, broadcaster deliveries and individual notification attempts, without automatically owning DI services or changing job/business outcomes. See [operation lifetime](docs/en/08-pipeline.md#resources-that-live-until-the-answer-is-sent) for ownership rules and an illustrative Aura migration; Aura itself is unchanged.

- Add enum-typed `AsInteraction` and `RequireInteraction` for ordinary structured callback cards, using confirmed-delivery bindings in existing conversation state and checking opening/owner/chat/message before actions and filters.
- Add a separate Preserve/Cancel callback policy to TemporaryInputOptions (Preserve by default) and inherited method/controller `PreserveTemporaryInput`. Use existing cancellation/cleanup after admission; preserve replacement prompts/keyboards.
- Add runtime `SystemMessages<TService>` configuration for error, unknown command, rate limit, payment decline and support texts. Resolve only the selected scoped service/function, preserve system-View priority and plain-text payment requirements, and log/fall back without recursive Error evaluation. See [Interactions and system messages](docs/en/05-conversations.md#protect-a-card-from-old-buttons).

- Add declarative `[Notification]` / `[DeliveryPolicy]` controllers and deferred single-recipient `Notify` screens, with scoped ViewData/Context and the existing Message result lifecycle.
- Add replaceable `INotificationQueue<T>` / ownership-checked durable leases, hosted workers, renewal, bounded receipt persistence, recovery, RetryAfter-aware schedules and explicit Retry/Hold policies for unknown and partial deliveries. Share delivery error classification with broadcaster recipient checks. See [notifications](docs/en/11-background.md#durable-notifications); storage adapters and Aura migrations remain application-owned.

- Add `TelegramUsername.NormalizeUsername` and `GetGreetingName` in the main namespace for culture-independent username normalization and plain `@username` display. Empty input and strings consisting only of `@` return null; no Telegram validation or Aura migration is performed. See [Telegram usernames](docs/en/09-localization.md#usernames).

- Breaking: replace `View<T>`, Build/Render, ViewBase and old View interfaces with a scoped `View` exposing initialized protected `Context` and `ViewData`. Controllers prepare data and call Message-returning methods directly; no compatibility adapters or screen resolvers.
- Add ordinal-keyed, reference-preserving `ViewData.Set/Get/TryGet`, shared through scoped DI with middleware/controllers/Views. Reject singleton contextual Views; preserve operation scopes through awaited result lifecycle callbacks and initialize Flow StepScreens identically. System-view overrides now return `Message` from `Content()`. See [ViewData](docs/en/03-views.md#viewdata).

- Add inherited `[RequirePrivateChat]` on controllers/actions, checked after selection and before action filters, validation and Flow execution. Unknown chat types and inline callbacks fail closed without changing `BotContext.Validation` or Flow state.
- Add global `RequirePrivateChat` notification settings and scoped `IPrivateChatRejectionHandler` customization for localized ordinary results. Defer eligible arrival-time callback acknowledgments to preserve a single refusal notification. See [private-chat requirements](docs/en/02-routing.md#only-in-a-private-chat).

- Add the optional `TelegramBotForge.Generators` incremental source generator: controller callback annotations produce typed, namespace-local `*Routes` methods with prefix support, optional-variant selection and source-located configuration diagnostics.
- Add immutable `CallbackLink` and `Buttons.Action`, sharing the router's template and conversion rules, invariant formatting and UTF-8 callback limits. Manual callbacks and built-in flow buttons remain unchanged. See [typed callback routes](docs/en/13-generators.md#typed-callback-links) for installation and migration.

- Add deferred `IBotResult?.DeleteInput(messageIds: ..., when: ...)` and `InputDeletionTiming` for deleting original input before a response or after its complete success. Default album selection deletes all source messages; partial acceptance requires explicit, validated source IDs.
- Compose input deletion with sequences, delivery observers, finalizers and expiry without synthetic receipts. Preserve confirmed delivery details on deletion errors and ignore only Telegram's specific already-missing-message error. See [input deletion](docs/en/04-results.md#delete-the-users-message).

- Add `FlowController`, enum-owned `[Flow]`/`[Step]` navigation, automatic `[StepScreen]` delivery, Started/Completed lifecycle and prioritized `[OnEdited]` handlers for separate editors.
- Add `FlowButtons.Back/Next/Edit`, optional OnNext/OnBack actions, receipt-based progress commits, associated-media cleanup and conversation/opening-scoped stale-button protection.
- Add controller `[UpdateMapping]` callback prefixes without changing commands or manual state APIs. Document full-flow and field-edit examples in [flows](docs/en/06-flows.md).

- Add read-only, per-update `BotContext.Validation` with typed status, error codes, arguments and prepared messages; `IBotValidationMessageFormatter` supports application localization in the update's culture.
- Add immutable `Message.ValidationErrors(...)` paragraphs with safe `Text` escaping and optional formatting; rendering does not run validators or navigate flows. See [validation results](docs/en/07-validation.md#show-errors-on-your-own-screen).

- Add `UseStarsProducts<T>(ServiceLifetime)` with singleton, scoped and transient registrations; the existing overload remains singleton.
- Make `StarsMiddleware` scoped so invoice, checkout and payment product lookups use their existing operation scope without captive scoped dependencies. Startup skips scoped/transient providers while retaining static catalog and payment-route checks.
- Add non-positional `BotMedia.SourceMessageId` for every incoming media type and album element; preserve the constructor and deconstruction. Source IDs participate in record equality/hashing and survive `with` copies.
- See [scoped Stars providers and media sources](docs/en/10-payments-and-media.md) for lifetime semantics, application-controlled album deletion and compatibility notes.

- Support annotated asynchronous screens returning `Task<Message>` and `ValueTask<Message>`, with inherited modes, unique-name validation and compiler-supplied screen identity.
- Inject `BotContext` directly into scoped services before user middleware construction, isolating update/background-delivery scopes and rejecting resolution outside operations.
- Add `[UsersShared]`, original Telegram parameter binding and `BotContext.UsersShared`, compatible with state, filters and chat constraints.
- Add scoped `ITemporaryInput` begin/match/complete/cancel operations, receipt-tracked prompts, previous-state restoration, stale-response protection and opt-in command interruption.
- Document lazy expiry, second-request rejection and explicit location reply correlation in [temporary input](docs/en/05-conversations.md#temporary-input).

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
- See [annotated views and migration](docs/en/03-views.md). Public API additions/removals are recorded in `PublicAPI.Unshipped.txt`.

### Documentation

- Expand the English README with feature selection, a complete quick start, execution and delivery guarantees, webhook setup, monitoring and troubleshooting.
- Add a complete [Russian README](README.ru.md), with matching examples, section navigation and language links.
- Document the [processing and delivery failure matrix](docs/en/14-production.md#delivery-guarantees), including cancellation, storage failures, partial delivery and restart recovery.
- Add [load-test instructions and measurements](docs/en/14-production.md#metrics-and-traces) for deletion capacity, overload behavior, latency and memory usage.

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
