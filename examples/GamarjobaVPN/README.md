# GamarjobaVPN integration pattern

This compiled example demonstrates the library API, not a migration of the separate GamarjobaVPN repository.
Register the example assembly with `AddControllersFromAssembly`, call `services.AddDeviceRename()` and supply
the application's `IDevices` adapter. Its contracts intentionally retain the existing business safeguards:

- `GetCurrentCardAsync` checks ownership and the current card opening/message ID; old-card buttons return null.
- Ordered declarative validators check admission/version before `ClearState`, preserving an existing attempt on rejection.
- `RenameOnceAsync` atomically checks owner/version and deduplicates by the saved operation ID. Reusing that ID must return the same committed outcome, including retries after an uncertain application/storage failure.
- The rename action runs only at the active Flow step. Flow navigation/cancel buttons are bound to the actual prompt receipt and opening; old cancellation cannot clean a new prompt.

The adapter owns these guarantees; replacing existing business/storage code is outside this example. Cancellation
discards Flow progress and the prompt without calling rename; any application-owned attempt data is overwritten by
the next admitted `ClearState` opening. A name write followed by delivery failure must be reconciled by the
application's existing durable retry policy, without generating a new operation ID for the same operation.

The controller contains no manual prompt/card IDs, no `OnDelivered`, no repeated `DeleteInput`, and no
command-vs-callback screen ternary. `EditOrigin(view.Card(updated))` updates the source card and Flow removes
the prompt. Keep intentional VPN-key issuance as `Reply(keyView.Key())`.

Use `BotStrings` and the en/ru/ka resource examples in [navigation and cleanup](../../docs/en/06-flows.md#prompts-as-separate-messages)
to replace the example's literal UI text. The sample does not add billing, subscription or VPN-key business rules.
