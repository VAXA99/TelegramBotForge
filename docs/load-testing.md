# Load tests and delayed-deletion capacity

The test suite includes a production update-queue burst and a configurable delayed-deletion soak. They use local fake
Telegram transports. They exercise ordering, concurrency, retained task capacity and draining; they do not measure
Telegram throughput, network latency, a real database or distributed locking.

## Capacity and overflow

```json
{
  "TelegramBotConfiguration": {
    "MaxGlobalConcurrency": 32,
    "PerChatQueueCapacity": 200,
    "MaxPendingDeletions": 100000,
    "MaxPendingDeletionMessageIds": 1000000,
    "FinalizationTimeout": "00:00:30"
  }
}
```

`MaxPendingDeletions` is a positive count of receipts, including the deletion currently executing. A single synchronized
priority queue and one-slot wake-up signal cover all producers; moving an item into execution does not free capacity
until the attempt finishes. The oldest-age index is released when its receipt finishes. The default is a guardrail,
not a universal capacity recommendation. `MaxPendingDeletionMessageIds` also limits the total number of supplied IDs
(primary and associated, counting repeats) to 1,000,000 by default. Both limits include active work and are checked
atomically before admission. The scheduler retains only chat/message IDs and timestamps; it does not retain the full
receipt or its media descriptions. These limits bound scheduler-owned object count and variable-sized ID data.

Overflow rejects the new schedule explicitly. Because expiry is registered after delivery confirmation, callers receive
`MessageDeliveryException` with the actual receipt. Structured message delivery continues its observers and cleanup and
aggregates their errors. Broadcasts count this recipient as Sent with PostDeliveryErrors, outside Remaining. The message
is already delivered and is **not scheduled for automatic deletion**; reconcile its cleanup without resending it.
Accepted schedules are not evicted to make space for new ones.

Stopping closes admission, cancels cooperative deletion attempts and releases queued references. Unfinished schedules
are counted as abandoned and logged. Schedules are in memory and are not restored after process restart. Failed deletion
requests are logged without retry; an already missing Telegram message is treated as deleted.

## Metrics

All instruments use the existing `TelegramBotForge` meter. Gauges are registered per live scheduler and removed on
disposal; separate bot containers do not replace each other's observations.

| Instrument | Meaning |
| --- | --- |
| `telegrambot.deletions.pending` | Current receipt count, including the active attempt. |
| `telegrambot.deletions.oldest.age` | Age in seconds since the oldest pending receipt was scheduled. |
| `telegrambot.deletions.delay` | Histogram in seconds from the requested due time to the start of deletion. |
| `telegrambot.deletions` | Counter by outcome: scheduled, completed, failed, cancelled, rejected or abandoned. |
| `telegrambot.deletions.message_ids.pending` | Retained primary and associated IDs, including repeated IDs and active work. |
| `telegrambot.deletions.payload.bytes` | Message-ID payload bytes (`4 * message_ids.pending`), excluding queue/object overhead. |
| `telegrambot.memory.managed` | Process managed heap size in bytes; includes all application components. |
| `telegrambot.memory.working_set` | Process resident memory in bytes; includes all application components. |
| `telegrambot.queue.length` | Incoming updates waiting in the existing conversation queues. |
| `telegrambot.update.duration` | Incoming processing and result-delivery duration. |

Alert on sustained pending growth, rising due-time delay and any rejected schedules. Correlate these with process
memory and GC measurements. Select the capacity using representative receipt sizes, expected expiry horizons and
real deletion throughput. Increasing the limit alone does not improve the consumer's throughput.

## Reproduce

Run the regular regression cases, including the short soak, on both target frameworks:

```powershell
dotnet test TelegramBotForge.Tests/TelegramBotForge.Tests.csproj --configuration Release --filter "FullyQualifiedName~DeletionSchedulerTests|FullyQualifiedName~QueueStressTests"
```

The queue test submits 8192 updates across 16 conversations, with capacity 32 per conversation and global concurrency 8.
It checks every per-chat sequence, the concurrency ceiling and completion of all accepted work during graceful stop.

The deletion soak defaults to one second for CI. To run it for five minutes per framework after building Release:

```powershell
$env:TBF_DELETION_STRESS_SECONDS = '300'
$env:TBF_DELETION_STRESS_DELETE_MS = '0'
dotnet test TelegramBotForge.Tests/TelegramBotForge.Tests.csproj --no-build --no-restore --configuration Release --filter "FullyQualifiedName~DeletionSchedulerTests|FullyQualifiedName~QueueStressTests" --results-directory artifacts/reliability/fast-soak --logger "trx;LogFilePrefix=deletion-soak"
Remove-Item Env:TBF_DELETION_STRESS_SECONDS
Remove-Item Env:TBF_DELETION_STRESS_DELETE_MS
```

Four producers use a capacity of 1024 receipts while the consumer drains immediate deletions. Test output records
accepted/rejected counts, peak retained receipts, mean/maximum due-time delay, duration, allocated bytes, sampled
managed/working-set peaks, and managed-memory change after collection. Samples every five seconds expose memory trends.
It asserts that capacity is respected and every accepted receipt reaches exactly one deletion attempt before shutdown.
Allocation/retention figures describe this synthetic workload and include test-process overhead; they are observations,
not timing or byte limits enforced by the test. The counting transport does not retain request history during the soak.

Set `TBF_DELETION_STRESS_DELETE_MS=1` for a slow consumer and run for 60 seconds to exercise sustained overload. The
producer keeps the same rate while deletion awaits a local timer; rejection is expected. The test allows bounded time
to drain all accepted receipts after producers stop. `Default_capacity_has_bounded_retention_during_repeated_far_future_overload`
also fills the default 100,000-receipt capacity, rejects 10,000 more schedules, and records retained bytes before/after
overflow and disposal. This separates queue retention from the allocation pressure of repeatedly rejected inputs.

## Measurements and operating limits

Measured on 2026-12-05, Windows x64, .NET 8.0.14 and 10.0.14, Release. Frameworks ran in separate concurrent test
processes on the same computer. These are local transport tests, not Telegram/network capacity estimates. TRX output
and five-second memory samples are under `artifacts/reliability/` (ignored generated artifacts).

The first five-minute run completed 26,238,056 accepted receipts on .NET 8 and 33,575,882 on .NET 10. Both reached the
1024-receipt ceiling, rejected excess schedules, drained to zero, and attempted each accepted ID exactly once. Mean
due-time delay was 11.306/8.827 ms (.NET 8/10); maximum delay was 238.121/79.873 ms. The 8192-update queue tests also
completed in order with a peak concurrency of eight.

A second five-minute run of the final scheduler implementation produced:

| Immediate-deletion soak, 300 s | .NET 8 | .NET 10 |
| --- | ---: | ---: |
| Accepted receipts | 18,491,022 | 33,460,847 |
| Rejected schedules | 14,631,282 | 34,229,649 |
| Peak / final pending receipts | 1,024 / 0 | 1,024 / 0 |
| Mean / maximum lateness, ms | 13.819 / 112.808 | 8.375 / 271.231 |
| Sampled managed heap peak, MiB | 11.89 | 11.64 |
| Managed heap delta after collection, MiB | 0.12 | 0.12 |

Every accepted receipt again reached exactly one deletion attempt. The second default-capacity experiment retained
19.74 MiB for 100,000 three-ID receipts on each runtime, remained bounded after 10,000 overflow rejections, and had
zero measured retained-byte delta after disposal with queue backing storage trimmed.

| Slow-consumer overload, 60 s production + drain | .NET 8 | .NET 10 |
| --- | ---: | ---: |
| Accepted receipts | 5,021 | 5,024 |
| Rejected schedules | 3,911,779 | 10,017,888 |
| Peak pending receipts | 1,024 | 1,024 |
| Mean / maximum lateness, s | 13.830 / 15.863 | 13.810 / 15.866 |
| Total time including drain, s | 75.84 | 75.79 |
| Sampled managed heap peak, MiB | 9.86 | 10.11 |
| Managed heap delta after collection, MiB | 0.47 | 0.48 |

The fake consumer awaited a requested 1 ms timer per deletion. Its observed service time on this Windows host was
about 15 ms, so the backlog took about 16 seconds to drain. This demonstrates that a bounded queue can still have
unacceptable lateness: increasing capacity increases that delay under a sustained consumer deficit.

The default-capacity experiment retained about 19.4-19.8 MiB for 100,000 receipts with three IDs each. Another 10,000
rejections did not grow the accepted backlog (post-collection retention changed by under 0.06 MiB). Queue backing
storage is trimmed on stop/disposal as well as clearing the pending metadata. The defaults of 100,000 receipts and
1,000,000 IDs therefore bound both object count and variable ID payload; the latter payload is at most 4,000,000 bytes.
Object/runtime overhead is additional, so these limits are not a process-memory quota.

One initial .NET 8 run showed a process-heap outlier: 779.5 MiB sampled peak and a 512.5 MiB post-collection delta,
despite a 1024-receipt backlog. A separate 180-second run ended at a 0.19 MiB delta, with an approximately 10.8 MiB peak.
Two diagnostic heap captures in that isolated run each reported about 5.42 MB of live objects; its queue backing array
was 24,600 bytes. The tool uses lossy buffering on .NET 8, so these snapshots can be incomplete under allocation pressure.
The second five-minute run above also did not reproduce the growth. These observations do not establish the cause of
the first outlier. Keep process-memory alerts enabled;
the queue admission limits alone cannot guarantee a bound on the whole runtime or application heap.

Choose a lower receipt/ID limit if required by the application's memory budget. Size the ordinary scheduled backlog as
arrival rate multiplied by expiry horizon, plus bursts. Separately, constrain the **due** backlog by measured deletion
throughput multiplied by acceptable lateness. If either bound is exceeded, new schedules fail explicitly and leave the
already delivered message unscheduled; accepted jobs remain intact. Alert on rejected schedules and rising lateness,
and reconcile deletion from the confirmed receipt. Use a durable external scheduler when the required horizon or
restart guarantees exceed these in-memory limits.
