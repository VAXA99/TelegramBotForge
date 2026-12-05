# Project structure and review follow-ups

## Existing package boundaries

The existing project split is appropriate; adding packages or moving everything into src/tests folders is not needed
to fix the remaining issues. Folder organization is internal: it does not define extra public abstraction layers.

| Project | Responsibility | Project references |
| --- | --- | --- |
| TelegramBotForge | Public bot API, routing, operation scopes, messages/results, state, flows, notifications and hosting | None |
| TelegramBotForge.AspNetCore | Webhook endpoints and health checks | Core |
| TelegramBotForge.Testing | Fake Telegram transport and application test host | Core |
| TelegramBotForge.Generators | Optional Roslyn callback-route generator, packaged as an analyzer | None |
| TelegramBotForge.Tests | Core/runtime/ASP.NET integration and unit tests | Testing, AspNetCore |
| TelegramBotForge.Generators.Tests | Generator diagnostics/emission and typed-route checks | Core, Generators |

Core does not depend on ASP.NET, Testing or the generator. The generator is optional and targets netstandard2.0; runtime
and test projects target net8.0 and net10.0. Applications provide storage implementations; EF/database/application
entities should not enter the core library. There is no reason to add a View resolver, common-data provider system,
parallel result executor or application-specific notification adapter to improve this structure.

## Core source map

| Area | Owns |
| --- | --- |
| Root API | BotContext, TelegramBotBuilder, registration entry point, lifetime interface, username/system-text helpers |
| Hosting | Incoming queues/dispatcher, receiving, context binding and the shared BotOperation boundary |
| Middleware / Routing / Controllers | Pipeline, startup action metadata, admission, binding and controller helpers |
| Routing/ActionRegistry, ActionFactory, ActionParameterBinding | Registry/discovery, action metadata preparation and parameter binding respectively |
| Routing/ActionDescriptor, FilterSource | Invocation through the existing filters/validation/action pipeline and filter resolution |
| Views | Scoped View/ViewData, immutable Message, formatting, keyboard construction and metadata/defaults |
| Results | Result-tree contract, lifecycle/finalization, delivery/receipts, explicit background sender and delayed deletion |
| State / Input / Flows / Interactions | Existing state store plus distinct conversation/input/flow/card rules |
| Notifications | Handler/policy discovery, queue/lease contracts, worker attempts and durable recovery |
| Broadcasting | Per-recipient batch orchestration/reporting over the existing send paths |
| Payments / Media / DeepLinks | Protocol-specific helpers and contracts |
| Localization / Logging / Telemetry | Culture integration, diagnostics and metrics |

Result wrappers implement one internal child/rewrite/execution contract; new wrappers should not require parallel
lists in Interaction, notification validation and logging. BotOperation creates the scope/Context and existing result
machinery performs delivery. These boundaries are already shared; the follow-ups below should refine them, not add
another public lifecycle or send mechanism.

## Completed review actions

The public IBotOperationLifetime contract remains in the root namespace/file. Its internal
[Hosting/BotOperationLifetime](../TelegramBotForge/Hosting/BotOperationLifetime.cs) only manages activation, reference-based
registration and the awaited, reverse-order, idempotent drain. It has no Context, DI, result-execution or logging dependency.
[Hosting/BotOperation](../TelegramBotForge/Hosting/BotOperation.cs) owns registry activation, execution/finalization,
cleanup diagnostics, confirmed-delivery error policy and scope disposal. Incoming cleanup errors remain diagnostic;
background cleanup errors retain their existing receipt-aware behavior. There is no public completion API.

[CI](../.github/workflows/ci.yml) now uses TRX LogFilePrefix rather than a fixed LogFileName. Target frameworks receive
different report names inside each test project's TestResults directory, and artifact upload includes all matching
reports. Both frameworks and both test projects still run; test results are not combined by overwriting an earlier file.

## Reliability review status

The cleanup, internal-boundary and deletion-capacity changes below are implemented and covered by regressions.
The broadcaster extension and package/fixture work are remaining improvement candidates.

### 1. Complete the bounded-cleanup audit

[StarsMiddleware](../TelegramBotForge/Payments/StarsMiddleware.cs) now uses OperationFinalization for processed-marker
rollback. Cleanup receives an independent token and bounded wait, the original processing exception remains primary and
secondary cleanup errors are attached and logged with the charge ID. A retained marker requires reconciliation.
[Broadcaster OnUnreachable](../TelegramBotForge/Broadcasting/TelegramBotBroadcaster.cs) uses the same budget mechanism
outside a send scope; callback errors preserve the unreachable classification. Overdue callbacks remain observed after
the caller stops waiting, so late failures are logged. Cleanup must own its dependencies until it finishes; result
finalization and DisposeAsync continue to await their operation-owned resources.

[RecoveryGuaranteesTests](../TelegramBotForge.Tests/RecoveryGuaranteesTests.cs) cover cancellation, timeout, a second
storage exception, retry markers and an application callback ignoring cancellation. The
[failure matrix](delivery-guarantees.md) records state/delivery/restart guarantees and links existing coverage for
partial messages, confirmed receipts, final state failures and durable notification recovery.

### 2. Keep broadcaster preparation/completion boundaries explicit

Priority: scope safety; the documentation now makes the existing boundary explicit.

[SendCoreAsync](../TelegramBotForge/Broadcasting/TelegramBotBroadcaster.cs#L57) builds a per-chat Message before invoking
the sender. [OnSent](../TelegramBotForge/Broadcasting/TelegramBotBroadcaster.cs#L136) runs after that send has completed
and its DI scope/registered resources are disposed. A broadcaster factory is therefore not equivalent to the deferred
IBotMessageSender factory, and OnSent is not Message.OnDelivered.

If applications need scoped per-recipient preparation, route that capability through the existing deferred sender and
operation boundary, rather than capturing update-scoped Views or creating a second send pipeline. Keep message-level
business delivery callbacks inside OnDelivered. Do not silently change OnSent ownership/cancellation semantics.

### 3. Keep discovery and processing files focused

Priority: maintainability. Resource registration and operation orchestration are already separated as described above.

[NotificationWorker](../TelegramBotForge/Notifications/NotificationWorker.cs) now owns the hosted polling loop;
[NotificationProcessor](../TelegramBotForge/Notifications/NotificationProcessor.cs) owns a single leased attempt and
recovery; [NotificationResultValidation](../TelegramBotForge/Notifications/NotificationResultValidation.cs) checks
the returned result tree. They retain the existing operation, lease and delivery mechanisms.

[ActionRegistry](../TelegramBotForge/Routing/ActionRegistry.cs) owns discovery, duplicate checks and callback-answer
selection. [ActionFactory](../TelegramBotForge/Routing/ActionFactory.cs) prepares action metadata;
[ActionParameterBinding](../TelegramBotForge/Routing/ActionParameterBinding.cs) prepares sources and typed checks;
[ActionDescriptor](../TelegramBotForge/Routing/ActionDescriptor.cs) executes the existing pipeline. Filter resolution
and the state-only route have their own source files. Public contracts and namespaces remain unchanged.

### 4. Observe delayed-deletion capacity before increasing load

Priority: load-dependent reliability, not an immediate correctness claim for every bot.

[MessageDeletionScheduler](../TelegramBotForge/Results/MessageDeletionScheduler.cs) uses one synchronized priority queue,
a bounded wake-up signal and a pending-receipt limit including in-flight work. Overflow is an explicit post-delivery
failure, preserving receipts, observers and finalizers; accepted schedules are not evicted. Pending count, oldest age,
due-time delay, retained ID payload, process memory and outcome metrics expose overload and shutdown loss. Default
limits are 100000 receipts (MaxPendingDeletions) and 1000000 message IDs (MaxPendingDeletionMessageIds). Only deletion
metadata is retained; queue/object overhead is additional to the measured ID payload.

[DeletionSchedulerTests](../TelegramBotForge.Tests/DeletionSchedulerTests.cs) cover concurrent producers, capacity,
deadlines, shutdown and a configurable soak with allocation/retention output. [QueueStressTests](../TelegramBotForge.Tests/QueueStressTests.cs)
exercise 8192 production-queue updates across 16 conversations with a global concurrency cap. See
[load-testing instructions](load-testing.md) for workload boundaries and longer runs. In-memory schedules remain volatile.

### 5. Strengthen test/package boundaries

Priority: validation quality.

- Generator tests exercise Roslyn directly. Add a disposable consumer smoke test of the actual packed analyzer package
  in CI, so analyzer placement and emitted Routes compile together. Do not depend on an ignored artifacts directory
  or a manually maintained local consumer as the only package check.
- [TestBot.Create](../TelegramBotForge.Tests/TestBot.cs#L153) discovers the whole test assembly. Route names and startup
  metadata of unrelated fixtures can interact. Group tests by feature and use isolated fixture assemblies where startup
  discovery/invalid configurations need isolation; avoid growing one global fake application to satisfy every test.

## Validation from the solution root

```text
dotnet restore TelegramBotForge.sln
dotnet build TelegramBotForge.sln --no-restore --configuration Release -warnaserror
dotnet test TelegramBotForge.sln --no-build --no-restore --configuration Release
```

All runtime tests use fake Telegram transports; no real Telegram bot/token is needed. Public API changes must update
PublicAPI.Unshipped.txt and relevant examples/migration notes. Documentation-only edits need link/anchor checks; runtime
changes need focused regression tests followed by the solution suite. Review folder moves separately from behavior
changes to keep diffs readable. Moving files need not change their public namespaces.
