# Documentation map

Start with the [quick start](../README.md#quick-start). Examples use application-owned service/model types unless a
library namespace is specified. Views build Message; controllers and background preparation choose data and delivery.

## Application guides

| Need | Guide |
| --- | --- |
| Prepare screen data, use Context and resolve scoped Views | [ViewData and scoped Views](view-data.md) |
| Compose messages, media, pagination, receipts and result callbacks | [Messages and Views](views.md) |
| Generate typed callback routes | [Routes](routes.md) |
| Bind and validate action input with annotations | [Input validation](validation.md) |
| Restrict selected actions to admins or add auditing | [Action filters](../README.md#filters) |
| Model a multi-step conversation with explicit transitions | [Flow](flows.md) |
| Guard the current opening of an ordinary interactive card | [Interactions](interactions-and-system-messages.md#typed-card-groups-and-individual-openings) |
| Request correlated users/location input | [TemporaryInput](temporary-input.md) |
| Preserve temporary input on selected callbacks | [Callback policy and PreserveTemporaryInput](temporary-input.md#callback-transitions) |
| Localize simple system replies through scoped services | [SystemMessages](interactions-and-system-messages.md#runtime-system-texts-through-di) |
| Process durable notification jobs with replaceable queues/leases | [Notifications](notifications.md) |
| Keep an acquired resource alive through delivery and completion | [Operation lifetime](operation-lifetime.md) |
| Understand retries, partial delivery, cancellation and restart boundaries | [Delivery guarantees](delivery-guarantees.md) |
| Size delayed-deletion capacity and run queue/load tests | [Load tests and metrics](load-testing.md) |
| Prepare a contextual View inside a background send scope | [Deferred background screens](runtime-consistency.md#deferred-background-screens) |
| Deny a selected action outside a known private chat | [RequirePrivateChat](private-chats.md) |
| Normalize a username or produce a plain @username | [TelegramUsername](telegram-username.md) |
| Handle Stars payments and media source IDs | [Stars and media](stars-and-media.md) |

## Runtime rules and migration

- [Operation boundaries](runtime-consistency.md#one-operation-boundary): incoming vs background Context and independent scopes.
- [Finalization budgets](runtime-consistency.md#bounded-finalization): cooperative deadlines independent of main cancellation; not a forced DisposeAsync timeout.
- [View defaults](views.md#view-defaults): configuration is container-local and frozen, with explicit defaults for independent factories.
- [Enum-state migration](runtime-consistency.md#typed-state-identity-breaking-storage-change): **breaking persisted-state change**; migrate/reset active records before deployment.
- [Old View migration](views.md#migration): removed Build/Render/View interfaces, without compatibility adapters.
- [Input validation migration](validation.md#replacing-a-manual-filter): move value checks from a manual filter to a typed validator and choose feedback separately.
- [Resource ownership migration](operation-lifetime.md#aura-migration-example): register the lease instead of sending Dispose through DTO/View/Finally.
- [Notification recovery](notifications.md#delivery-and-recovery): confirmed receipts, uncertain/partial delivery and explicit Retry/Hold trade-offs.

Aura is not migrated automatically. The library does not own application business rules, storage schemas or transactions.

## Library contributors

See [architecture and structural review](architecture.md) for project dependencies, source responsibilities, validation
commands and remaining improvement candidates. Runtime behavior is described in the guides above; review follow-ups
are not additional guarantees or features already implemented.
