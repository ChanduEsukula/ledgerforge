# Local outbox investigation — October 15, 2026

## Scope and existing backlog

Starting checkout: `main`, `e01df4c`. Existing Compose services remained running;
they were not rebuilt, restarted or deployed. All controlled measurements and
fault tests used the existing Testcontainers infrastructure with disposable local
PostgreSQL 16 and RabbitMQ 3 containers. No existing database records were changed.

Read-only snapshots of the existing `banking_api` database:

| Time (America/Chicago, CDT) | Pending | Oldest pending age | Processing | Processed | Failed |
| --- | ---: | --- | ---: | ---: | ---: |
| 13:55:28 | 0 | NULL — no pending messages | 0 | 605 | 0 |
| 14:01:58 | 0 | NULL — no pending messages | 0 | 605 | 0 |

There was no persistent backlog at either snapshot, and the Processed count stayed
605. These snapshots do not measure live publication throughput or prove downstream
processing; publishing throughput was measured in the controlled experiment below.

Snapshot command (read only):

```sh
docker exec ledgerforge-postgres-1 psql -U banking -d banking_api -X -c "SELECT NOW() AS measured_at, count(*) FILTER (WHERE status = 'Pending') AS pending, EXTRACT(EPOCH FROM (NOW() - min(occurred_on) FILTER (WHERE status = 'Pending'))) AS oldest_pending_age_seconds, count(*) FILTER (WHERE status = 'Processing') AS processing, count(*) FILTER (WHERE status = 'Processed') AS processed, count(*) FILTER (WHERE status = 'Failed') AS failed FROM outbox_messages;"
```

## Controlled measurement

Environment: Apple M4, 10 CPU cores, 16 GiB host RAM; Docker Engine 29.4.3,
10 VM CPUs and 8,321,712,128 bytes (~7.75 GiB) VM memory; .NET 10.0.13.
The load generator, receiver and containers shared this local machine.

The integration test inserts **100 synthetic notification intents**, using the
existing TransferCompletedIntegrationEvent contract, into the disposable test DB.
These are not 100 financial transfers and do not move account balances. Their
timestamps are deliberately set about 30 seconds in the past to exercise age
measurement. A dedicated exclusive queue is bound before the worker starts.

The bus host is started before timing the actual OutboxPublisherWorker. Timing
ends only after all 100 stable message IDs have been received from RabbitMQ and
all 100 outbox records are Processed. First-publication costs and receiver/polling
overhead are included; the verification loop polls at 25 ms intervals. No narrow
timing assertion is used in CI. No other test suites ran concurrently with these
two isolated measurement runs.

| Measurement | Unchanged worker | Continuous bounded batches |
| --- | ---: | ---: |
| Initial pending | 100 | 100 |
| Initial oldest pending age | 30.326 s | 30.308 s |
| Notifications received / Processed | 100 / 100 | 100 / 100 |
| Drain time | **20.631 s** | **0.244 s** |
| Drain throughput, count / elapsed | **4.85 messages/s** | **409.31 messages/s** |
| Final Pending / Processing / Failed | 0 / 0 / 0 | 0 / 0 / 0 |
| Final oldest pending age | NULL | NULL |

Broker-receipt milestones, seconds since worker start:

| Received | Unchanged | Changed |
| ---: | ---: | ---: |
| 20 | 0.142 | 0.116 |
| 40 | 5.279 | 0.150 |
| 60 | 10.418 | 0.181 |
| 80 | 15.517 | 0.211 |
| 100 | 20.623 | 0.241 |

The old worker waits five seconds after every 20 attempts, including full batches.
The observed rate after the initial burst was 80 / (20.623 - 0.142) = approximately
3.91 messages/s. The idealized sustained ceiling is below 20 / 5 = 4 messages/s
once processing time is included. The previously measured 9.71 successful
transfers/s can therefore produce intents faster than one such worker drains a
sustained backlog. That comparison explains a risk; it does not retrospectively
measure backlog during the earlier transfer benchmark.

## Targeted implementation

Only OutboxPublisherWorker production code changed. The existing batch still
attempts at most 20 messages. It now reports whether the batch was full; a full
batch immediately starts the next bounded batch. An empty/partial batch or an
iteration exception retains the five-second delay. Cancellation is checked before
each message, so continuous backlog processing remains interruptible.

Unchanged: atomic SKIP LOCKED claiming, 60-second leases, lease-owner/expiry
fencing, stable MessageId, 30-second publication timeout, retry scheduling,
five-attempt quarantine, and per-message scopes. No parallel publisher, new
configuration framework, schema migration, dependency or service was introduced.

## Verification and recovery evidence

Four new cases in OutboxWorkerTests:

1. Five batches of 20 real broker publications drain and become Processed.
2. A controlled shutdown after publication but before completion leaves a leased
   record. An active lease cannot be reclaimed. The test expires only that fixture
   record's lease, rejects completion using the expired lease, then restarts the
   worker and observes recovery on attempt two.
3. A one-time exception before the completion UPDATE exercises the actual worker
   failure/retry path and completes on attempt two.
4. Real PostgreSQL claim/completion calls preserve scheduled retries, increment
   attempts once, and quarantine after attempt five. Eligibility timestamps are
   advanced only on that disposable test record to avoid waiting through backoff.

Both publication-interruption/failure cases observe **two broker publications with
the same MessageId**. They create one real 40-unit transfer from a 100-unit funded
account and verify unchanged 60/40 balances, six account events, three statement
rows, one transfer and two idempotency records after notification retries.
The worker does not repost money. This is not evidence of consumer deduplication;
no financial business consumer is registered.

| Run | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: |
| Baseline isolated measurement | 1 | 0 | 0 |
| Changed isolated measurement | 1 | 0 | 0 |
| Focused outbox tests, including existing lease/fencing tests | 15 | 0 | 0 |
| Complete .NET suite | **102** | **0** | **0** |

Complete suite breakdown: 76 integration, 22 unit, 4 architecture.
Targeted dotnet format verification and git diff whitespace checks also passed.

## Reproduce

From the repository root, with Docker available:

```sh
# Baseline was run before editing production code, with the new test present:
dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj --filter FullyQualifiedName~OutboxWorkerTests.should_drain_multiple_batches_to_rabbitmq --logger 'console;verbosity=normal' --logger trx --results-directory artifacts/outbox-worker/baseline

# Same workload after the worker edit:
dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj --filter FullyQualifiedName~OutboxWorkerTests.should_drain_multiple_batches_to_rabbitmq --logger trx --results-directory artifacts/outbox-worker/after

dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj --filter 'FullyQualifiedName~OutboxWorkerTests|FullyQualifiedName~OutboxMessageClaimerTests|FullyQualifiedName~OutboxRabbitMqDeliveryTests|FullyQualifiedName~OutboxTests' --logger trx --results-directory artifacts/outbox-worker/focused

dotnet test Banking.sln --logger trx --results-directory artifacts/outbox-worker/full

dotnet format Banking.sln --verify-no-changes --no-restore --include src/Banking.Worker/OutboxPublisherWorker.cs tests/Banking.IntegrationTests/OutboxWorkerTests.cs
git diff --check
```

The baseline command on the changed checkout measures the changed worker; it does
not select the old implementation. To reproduce the old result, use a separate
disposable checkout at e01df4c with only the new test file copied in, then run the
baseline command. Do not overwrite current work or revert existing database data.
TRX artifacts retain the measurement lines under ignored artifacts/outbox-worker/.

## Limits

- One small local run per version; 409.31/s is a short backlog-drain result, not a
  sustained service-capacity claim, SLA, or financial-transfer throughput result.
- This investigation did not rerun or improve the prior HTTP transfer benchmark.
- Broker receipt and Processed status are separately checked, but no downstream
  business processing, settlement or end-to-end latency was measured.
- Duplicate publication is expected in the tested crash window. Future consumers
  must handle duplicates; exactly-once delivery is not claimed.
- Shutdown/completion failure is controlled by a test interceptor, and lease expiry
  is simulated by updating only disposable test data. No OS process-kill, broker
  partition, prolonged database outage or multi-worker capacity test was performed.
- No global message-order guarantee, failed-message replay interface or new
  monitoring service was added. Per-message database overhead remains unchanged.
- The existing Compose worker still uses its original image. The changed worker
  ran in local integration-test hosts; no deployment or Compose modification occurred.
