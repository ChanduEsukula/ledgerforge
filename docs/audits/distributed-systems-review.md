# Distributed systems review

Audit date: 2026-10-14. Static source findings; failure scenarios below are reasoned from explicit control flow and require fault-injection tests.

## Current delivery path

Deposit/transfer commands write integration events into the same EF context as their database changes (`src/Banking.Infrastructure/Deposits/DepositService.cs:69-132`; `src/Banking.Infrastructure/Transfers/TransferService.cs:62-170`). `OutboxWriter.cs:17-25` stores serialized payload, CLR assembly-qualified type, headers, and correlation ID. Worker polls 20 Pending records ordered by occurrence time, sequentially, then delays five seconds (`src/Banking.Worker/OutboxPublisherWorker.cs:13-47`). This is a custom outbox publisher, not MassTransit's EF transactional outbox integration.

| Failure window | Verified evidence | Strong inference / required correction |
| --- | --- | --- |
| Crash after claim | Processing status is committed before publish (:57-58); query selects only Pending (:40). Record has no lease timestamp/owner (`OutboxMessageRecord.cs:3-23`). | Message can remain Processing indefinitely. Add bounded leases and expired-lease reclaim. |
| Two workers | Plain select (:39-43) followed by unconditional tracked update (:57-58); configuration has no concurrency token (`OutboxMessageRecordConfiguration.cs:14-26`). | Both may publish the same row. Claim atomically with row locking/skip-locked or conditional updates and owner token; complete only owned lease. |
| Broker accepts, DB update fails | Publish precedes Processed save (:68-74); catch can reset Pending (:76-90). | Duplicate delivery is possible. Use stable message ID from outbox row and consumer inbox deduplication; do not promise exactly once. |
| Bad type/payload | `Type.GetType` and deserialization (:62-66); exceptions increment count to Failed after five (:78-82). | Poison data is quarantined in the database, but no review/replay command or alert exists. Add bounded errors, next-attempt time, jitter, operational visibility and explicit replay policy. |
| DB unavailable while handling failure | Error state uses another SaveChanges (:90). Outer loop logs (:24-26). | Original attempt may remain Processing; lease recovery is still necessary. Cancellation also enters broad exception handling; shutdown should avoid treating cancellation as a business failure. |
| No subscription queue | Worker Program only configures host (`src/Banking.Worker/Program.cs:8-19`); no consumer/receive endpoint registration found by source search. | Publishing to exchanges is not demonstrated end-to-end consumption. Specify durable destination/subscriber topology and prove route behavior. |
| PIX commit gap/replay | Transfer service commits before returning (`TransferService.cs:169-175`); PIX then creates a new PaymentId and separately writes PIX event (`PixService.cs:95-128`). | Crash can leave committed transfer without PIX completion event; retry can emit another event/new PaymentId despite reusing transfer response. Persist payment response/outbox in the transfer transaction and replay it. |
| Broker recreation | Compose persists only PostgreSQL (`docker-compose.yml:45-46,75-76`); RabbitMQ service has no data volume (:64-73). | Broker topology/queued messages can disappear on container recreation even after outbox is marked Processed. Define broker persistence and recovery; database outbox is not a broker backup. |

## Confirmation is not consumption

Do not infer that publisher confirms are disabled because repository code omits an explicit setting. [MassTransit RabbitMQ documentation](https://masstransit.io/documentation/configuration/transports/rabbitmq) documents publisher confirmation as enabled by default; the repository uses 8.2.5 (`src/Banking.Worker/Banking.Worker.csproj:11-12`). Runtime broker acknowledgement and queue delivery were not tested. Broker confirmation does not certify business processing, queue routing, replica durability, or database marking atomicity. The official documentation also describes loss when an event exchange has no bound subscriber queue. These are distinct guarantees.

Stored Headers/CorrelationId/Id are not assigned to the MassTransit publish context (`OutboxPublisherWorker.cs:68`). Thus HTTP correlation, operation metadata, and broker identity are not joined end-to-end. API middleware generates/accepts an HTTP string (`CorrelationIdMiddleware.cs:11-18`), while financial services generate independent GUIDs (`DepositService.cs:95`, `TransferService.cs:107`). Current record timestamps do not provide strict per-account delivery order under retries/multiple publishers. Assembly-qualified CLR type persistence couples old messages to namespace/assembly changes; use stable versioned contracts and migration/upcast tests before renaming.

## Proposed bounded improvement

Retain PostgreSQL and the existing worker. First repair PIX atomicity, then atomically claim leases, preserve stable message identity/headers, define durable routing, add backoff/quarantine/replay, and demonstrate consumer deduplication only when a real consumer exists. Add failure tests at each publish/save boundary, dual-worker tests, malformed payload tests, broker outage/recreation tests, and cancellation tests. Monitor oldest Pending age, expired Processing leases, Failed count, attempts and confirm latency. No throughput or recovery-time target is measured yet.
