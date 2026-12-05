# Processing, delivery and recovery guarantees

Incoming updates use one action/result pipeline. State persistence and Telegram delivery are separate effects.
Applications own transactional business changes and idempotency keys. Repeating an ordinary update may execute its
action again; conversation locking serializes work but does not deduplicate it. Queue acceptance is not durable job
storage or confirmation that the action completed.

## Failure matrix

The regression tests below are executable examples of the runtime's contracts. The fake transports and storage
adapters test orchestration; an application's external adapters also need integration tests against their real stores.

Test prefixes: **RG** = [RecoveryGuaranteesTests](../TelegramBotForge.Tests/RecoveryGuaranteesTests.cs),
**DR** = [DeliveryRegressionTests](../TelegramBotForge.Tests/DeliveryRegressionTests.cs),
**NT** = [NotificationTests](../TelegramBotForge.Tests/NotificationTests.cs),
**DS** = [DeletionSchedulerTests](../TelegramBotForge.Tests/DeletionSchedulerTests.cs).

| Scenario | Expected stored state | Reprocessing / resend | Result and regression coverage |
| --- | --- | --- | --- |
| Ordinary update repeats | Each successful run can save new conversation state. | Both actions execute; no update-ID deduplication. Application effects need idempotency. | Two answers. RG: `Ordinary_updates_are_not_deduplicated_and_shared_storage_survives_runtime_recreation`. |
| Successful payment repeats | Retained charge marker remains. | Skip the action for the same charge. | No second action/result. RG: `Payment_failure_releases_the_marker_and_allows_one_successful_retry`. |
| Payment action succeeds, but its returned result fails before/after sending | Charge marker remains: payment processing completed before result execution. | Repeated payment skips the action; reconcile missing output separately. | Original delivery error or confirmed receipt with post-delivery error. RG: `Payment_result_delivery_failure_keeps_the_successful_action_marker`. |
| Payment action fails or is cancelled; rollback succeeds | Charge marker removed; failed action state is not saved. External business effects may remain. | Redelivery may run the action; never an automatic transactional rollback of business effects. | Original exception, including the original cancellation. RG: `Payment_rollback_preserves_original_failure_and_has_an_independent_budget`. |
| Payment rollback fails or ignores cancellation | Marker remains or its removal is uncertain; late completion is possible. | Reconcile the charge before deciding to retry/refund; retained marker suppresses duplicates. | Original exception with `Data["TelegramBotForge.PaymentCleanupError"]`; wait ends at the budget. Same RG test, including late failure. |
| Payment marker write throws, before or after commit | Marker absent or already committed; the interface cannot infer which. | Action never runs on the failed write. A retained marker skips the next attempt, requiring reconciliation. | Original store exception. RG: `Payment_marker_write_failure_never_runs_the_action_even_when_the_store_committed`. |
| State load fails | Stored state unchanged. | No action or result; a later redelivery can load again. | Original storage failure. RG: `State_storage_failures_preserve_the_store_outcome_and_prevent_result_delivery` (`load`). |
| Action throws before returning a result | Its state mutations are not saved. External business effects can remain. | No automatic replay; application idempotency is required on redelivery. | No returned action result is delivered. DR: `Action_failure_does_not_persist_its_state_changes`. |
| Initial state save/removal fails, before or after commit | Previous snapshot if rejected before commit; new snapshot/deletion if committed before the exception. | No automatic replay; reload/reconcile before repeating business effects. | Action has run; returned result is not executed. RG: `State_storage_failures_preserve_the_store_outcome_and_prevent_result_delivery` (`save`, `remove`). |
| Initial save is cancelled | Action has run; storage outcome depends on when cancellation was observed. | No automatic replay. | Returned result is not executed. RG: `Failed_initial_state_save_prevents_the_action_result_from_being_delivered`. |
| Delivery fails or is cancelled after initial save | Initial action snapshot remains; reached finalizers' changes are saved again when possible. | No automatic action replay. A started transport request can have an unknown result. | Finalizers use an independent budget. DR: `State_is_saved_after_outer_middleware_finalizers`. |
| Confirmed send, then callback/finalizer fails or is cancelled | Confirmation/receipt retained; final state save is still attempted. | Do not resend a confirmed message because of the secondary error. | `MessageDeliveryException.Delivery` plus original errors. DR: `Sender_preserves_receipt_and_original_post_delivery_errors`. |
| Execution/callback and final state save both fail | Last successful snapshot remains unless the store committed before throwing. | No automatic action replay or resend of a confirmed receipt. | Both failures preserved, plus receipt when available. DR: `Dispatcher_preserves_execution_and_final_storage_errors`. |
| Broadcast succeeds, then OnSent fails/cancels | Delivery exists; the application's delivery log may be incomplete. | Recipient excluded from Remaining; record/reconcile the delivery separately. | Sent + PostDeliveryErrors, once only. DR: `OnSent_errors_do_not_double_count_delivered_chats`. |
| Broadcast recipient unreachable; OnUnreachable fails/times out | Unreachable classification remains; inactive-user storage update may be absent/uncertain. | Recipient excluded from Remaining. | Original send error logged with cleanup error; no hang on an uncooperative callback. RG: `Unreachable_callback_uses_independent_budget_and_never_makes_the_chat_retryable`. |
| Notification partly sent, then another part fails | Sending/unknown outcome with confirmed part IDs; no complete delivery receipt. | Default Hold avoids automatic duplicates. Explicit Retry accepts the duplicate risk. | NT: `Partial_multi_request_message_is_unknown_and_not_a_complete_delivery`. |
| Notification request starts, then cancellation/connection loss | Unknown-delivery outcome persisted with independent completion budget. | Hold by default; Retry only by explicit policy. | NT: `Cancellation_during_a_started_request_persists_the_unknown_outcome`, `Unconfirmed_transport_failures_use_the_selected_unknown_policy`. |
| Restart: notification Sending without receipt | Unknown-delivery policy persisted; store cannot prove whether Telegram accepted it. | Recovery does not invoke the handler. Retry policy can schedule another attempt with duplicate risk. | NT: `Recovered_Sending_without_receipt_never_reinvokes_handler`. |
| Restart: notification with confirmed receipt | Receipt retained; retry completion persistence even beyond send-attempt limit. | No send or handler invocation during recovery. | NT: `Recovered_confirmed_delivery_only_retries_completion_even_after_max_attempts`. |
| Shutdown after confirmed notification delivery | Receipt/completion persistence gets its own policy budget. | No resend within the attempt; later recovery uses persisted receipt or unknown policy. | NT: `Shutdown_does_not_cancel_receipt_persistence_or_completion_immediately`, `Receipt_persistence_has_a_bounded_budget_and_leaves_Sending_for_recovery_if_storage_never_recovers`. |
| Expiry queue exceeds receipt/ID capacity after delivery | Accepted schedules retained; new schedule rejected. | Retry/reconcile deletion; never resend the delivered message. | Receipt + post-delivery error; observers/finalizers still run. DS: `Capacity_failure_preserves_confirmed_delivery_and_broadcast_never_resends_it`, `Message_id_capacity_bounds_large_receipts_and_is_released_after_processing`. |
| Restart with default adapters | New containers have empty state, processed-payment markers and expiry schedules. Shared/durable adapters retain only what they saved. | A repeated payment can execute again after losing its marker; deletion is not restored. | RG: `Default_stores_and_deletion_schedules_are_empty_in_a_new_container` and shared-storage recreation test. |
| Concurrent conversations and graceful shutdown | Accepted updates stay in memory until handled; a crash can lose queued work. | One ordered reader per conversation; no durable automatic replay. | 8192 updates drain within the global concurrency ceiling. [QueueStressTests](../TelegramBotForge.Tests/QueueStressTests.cs). |

## Cancellation and cleanup

`FinalizationTimeout` defaults to 30 seconds. Main cancellation does not immediately cancel cleanup. Payment rollback
and broadcast `OnUnreachable` run on the thread pool with an independent token and a separate timed wait. At the deadline
the caller proceeds even if cleanup blocks or ignores cancellation. The outstanding task remains observed; late faults
are logged and its token source is disposed after it finishes. A timeout does not prove that storage stayed unchanged.

The singleton payment store and broadcast callback own their dependencies for the full cleanup duration. A callback
must observe its token and must not capture resources that its caller disposes as soon as the broadcast returns.
Result finalizers and state persistence retain their cooperative budget to preserve their operation scope until they
finish; nested result completion shares its active budget. DI/resource disposal remains awaited. See
[bounded finalization](runtime-consistency.md#bounded-finalization).

## Adapter responsibilities

- Make `IProcessedPayments.TryAddAsync` atomic across all instances sharing payments. Reconcile a retained marker after
  rollback failure before deciding to retry or refund. A marker and an external business transaction are not atomic.
- Store `IStateStorage` snapshots and TTLs durably when restart recovery is required. Use conversation locking across
  instances; the state interface does not supply optimistic concurrency or automatic replay.
- Persist notification lease ownership, progress and receipts as described in the [notification guide](notifications.md).
  A transport failure after a request starts can remain ambiguous even with durable storage.
- Use an application-owned durable deletion job when expiry must survive restart. Observe capacity rejections and
  post-delivery errors; retry cleanup or reconcile output without resending the original message.

See [load tests and capacity](load-testing.md) for metrics, limits and repeatable stress commands.
