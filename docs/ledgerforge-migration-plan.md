# LedgerForge migration plan

Date: 2026-10-14. Status: **proposed for review; implementation not authorized by this document**.

LedgerForge should demonstrate payment posting, durable retry safety, financial invariants, and recoverable asynchronous publication. Keep the working .NET/PostgreSQL foundation and reduce the scope of the portfolio story before changing names or removing features. The next implementation phase should be **recoverable outbox leases and worker crash recovery**.

## 1. Scope and evidence

This audit examined only the copied workspace at `/Users/chanduesukula/Developer/GitHub-Projects/ledgerforge`. It inspected the solution, project references and dependencies, API wiring, financial services, persistence configuration and migrations, worker, test fixtures, CI, Compose, and existing audit documents. No original `banking-api` repository was modified or used for new provenance inspection.

The supplied baseline is corroborated by [Phase 1 validation results](audits/phase-1-validation-results.json): 22 unit + 4 architecture + 50 integration cases = **76 passing tests**, with successful build and format verification. Those are recorded results, not a fresh test execution in this planning pass. The historical `test-results.txt` contains an older run and must not replace that baseline. No build, container startup, or test run is needed for this documentation-only change.

The copied root contains no `.git` directory, so current branch, remote, commit history, and Git diff cannot be verified here. Prior reports describe upstream authorship/history; treat them as historical evidence rather than freshly verified metadata. No applicable `AGENTS.md` was found in the workspace or inspected ancestor locations.

This phase creates only this plan. Preserve existing source, tests, schemas, configuration, documentation, generated files, and user logs. No file deletion, project rename, schema migration, dependency upgrade, commit, push, or publication is part of this task. Review and explicit authorization must precede implementation.

## 2. Existing structure and behavior

| Component | Observed responsibility | Assessment |
|---|---|---|
| `Banking.sln`, `src/Banking.Domain` | .NET 8 domain; `Money`, account aggregate, balance/status rules, replayable account events | Keep: financial rules and event history are already tested |
| `src/Banking.Application` | Commands, queries, responses, service interfaces, event-store/outbox ports, integration events | Keep existing dependency boundary; use cases are mostly implemented in Infrastructure |
| `src/Banking.Infrastructure` | EF Core/Npgsql context, migrations, event store, projections, account/deposit/transfer/PIX/auth services, Dapper statements, idempotency and outbox persistence | Keep; group around payment posting and reliability rather than expand banking breadth |
| `src/Banking.Api` | Versioned controllers, validation, JWT/ownership checks, ProblemDetails, rate limiting, correlation, logging, telemetry, health routes | Keep contracts and Phase 1 startup security |
| `src/Banking.Worker` | Separately hosted polling publisher using MassTransit/RabbitMQ | Keep deployment separation; repair claims and recovery next |
| `tests/Banking.UnitTests` | Money, account lifecycle, deposit/debit/transfer invariants | Preserve all cases |
| `tests/Banking.ArchitectureTests` | Four dependency/controller boundary checks | Preserve boundaries; tests do not currently cover Worker dependencies |
| `tests/Banking.IntegrationTests` | API/auth/ownership, transfers, PIX retry safety, concurrent money operations, atomicity, outbox insertion | Preserve; add actual worker and broker failure coverage |
| Compose, Dockerfiles, scripts, CI | API + worker + PostgreSQL + RabbitMQ + Redis; restore/build/format/tests/image build | Preserve current workflows; Redis is a later removal candidate |
| `docs/`, `performance/`, `plano.md` | Architecture/ADRs, audits, runbooks, learning history, HTTP examples, starter k6 scenarios | Retain history and provenance; curate the primary reading path later |

There are five source projects and three test projects. Application references Domain; Infrastructure references Application and Domain; API references Application and Infrastructure; Worker references all three. Eight existing migration steps cover event storage, authentication, accounts, idempotency, transfers, statements, PIX keys, and outbox. Do not squash or replace them.

### Financial and transactional baseline

- `Money` uses `decimal`, rounds to two places using `MidpointRounding.ToEven`, rejects negative balances and nonpositive raw operation amounts. Persisted monetary projections use `numeric(18,2)`. Amounts have no currency field. Sub-cent inputs and upper storage bounds need a later explicit contract; preserve current semantics now.
- Account event streams are authoritative for balance replay; projections support reads and row-lock coordination. The unique aggregate/version index backs expected-version checks. Event append-only behavior is an application convention, not database-enforced immutability.
- Phase 1 wraps account opening/status operations and financial writes in explicit Read Committed transactions. `AccountLocks` locks affected projected account rows in ascending GUID order before event replay and reloads already tracked rows.
- `DepositService` commits events, projected balance, statement, response record and outbox intent together. `TransferService.PostAsync` requires a caller-owned transaction and stages both account streams, projections, paired statements, transfer record and completion intent.
- `PixService.PayAsync` owns its outer transaction, serializes the scoped key using a PostgreSQL transaction advisory lock, and saves its stable response plus both transfer/PIX completion intents atomically. Its legacy-key ambiguity guard prevents an unreviewed second debit.
- Direct deposits/transfers replay successful stored responses, but their initial lookup occurs before transaction/serialization. Concurrent identical keys can still produce a losing database error rather than reliable winner replay. Expiration is stored but not enforced or purged. Do not advertise universal concurrent idempotency.
- The current records are account movements and statements, not a complete double-entry ledger. There is no external card processor, PIX settlement, inbox consumer, reconciliation engine, refund or reversal workflow.

See [Phase 1 implementation evidence](audits/phase-1-implementation-report.md) and [current limitations](engineering/known-limitations.md). Earlier audit findings must be read in light of the Phase 1 corrections.

### Outbox and messaging baseline

`OutboxWriter` inserts JSON payload/headers, a row GUID, correlation ID and an assembly-qualified CLR type into `outbox_messages` inside the money transaction. The worker fetches up to 20 Pending rows every five seconds, sets each to Processing with ordinary EF saves, publishes, and saves Processed. Exceptions increment `RetryCount`; five failures produce Failed.

The query and transition are not an atomic competing-worker claim. A crash after saving Processing leaves the row permanently excluded from future polls. Failure while saving an error can have the same result. Publication followed by a crash before acknowledgement persistence can produce duplicates after recovery. Publish does not explicitly set the outbox ID as broker `MessageId`, or propagate stored correlation/headers. Catch-all exception handling also treats cancellation as publication failure.

The Worker registers a RabbitMQ transport but no consumer/receive endpoint. `BankingApiFactory` starts PostgreSQL, Redis and RabbitMQ containers, but hosts only the API. Existing `OutboxTests` check Pending intent insertion, not publisher execution or queue delivery. Broker/container startup alone is not delivery evidence.

## 3. Minimum components for the portfolio

“Stripe-aligned” here means an engineering focus on payment correctness, retry semantics and reliable messaging. It does not imply Stripe API compatibility or an implemented Stripe integration.

| Capability | Minimum implementation boundary | Existing foundation and remaining work |
|---|---|---|
| Payment processing | Authenticated create/post operation, stable operation identity, positive amount validation, ownership checks, status/result lookup, one atomic posting transaction | Use transfer posting as the current simulated payment core, deposits as demo funding, and PIX as a retained adapter. Introduce a generic payment contract only in a separately reviewed additive phase |
| Idempotency | Durable principal + operation + key scope, canonical request fingerprint, unique constraint, transactionally stored status/body, serialized same-key callers, changed-payload conflict | Keep `idempotency_records`, `RequestHasher`, `IdempotencyLocks`, and PIX behavior. Extend reliable winner replay to deposits/transfers later; define retention before cleanup |
| Transactional outbox | Same-transaction intent, stable message identity, atomic claim, expiring lease, ownership-guarded completion/failure, retry schedule, retained terminal failures | Keep custom outbox; add recoverable leases next. Do not introduce a second independent outbox implementation |
| RabbitMQ messaging | One publisher transport, explicit identity/correlation, verified confirms, durable bound destination for delivery tests; consumers must tolerate duplicates | Keep MassTransit 8.2.5 and existing contracts. Add an isolated test receiver next; production inbox/deduplication is a later consumer phase |
| PostgreSQL persistence | One context/database, preserved migrations, events/projections, operation records, idempotency and outbox tables, row locks and unique constraints | Keep EF Core/Npgsql for writes and Dapper statement reads. Redis is unnecessary for correctness |
| Financial correctness | Decimal arithmetic, documented amount/currency contract, sufficient-funds checks, conservation, atomic multi-account writes, replay/projection parity, concurrency tests | Preserve safeguards. Later address rounding/storage bounds, read-only reconciliation, and an immutable balanced journal before claiming ledger accounting |
| Integration testing | Real PostgreSQL for transactions/locks/migrations, API host, RabbitMQ for publication tests, independently scoped workers, deterministic synchronization and failure injection | Preserve all 76 baseline cases. Separate database/API tests from broker/worker fixtures later; no SQLite/in-memory substitute for PostgreSQL lock behavior |

The minimal deployed topology is **API + worker + PostgreSQL + RabbitMQ**. Existing authentication remains necessary to preserve working endpoints and principal-scoped idempotency. Basic logs, correlation, bounded polling/timeouts and documented failure states remain necessary operational support.

## 4. Banking breadth to stop expanding

These are candidates for narrowing the portfolio presentation, not deletion instructions:

| Feature | Why it exceeds the minimum payment/reliability story | Preservation decision |
|---|---|---|
| PIX key registration/listing; Email/FakeCpf/Phone/Random aliases | Country-specific discovery/alias management adds breadth without external settlement | Retain routes, records, contracts and all Phase 1 tests; describe as a simulated compatibility adapter |
| Customer account opening/listing and admin activation/deactivation | Retail banking administration is broader than payment posting | Retain backing accounts, ownership and status safety. Keep admin operations available but outside the primary demo |
| Deposit endpoint | Useful for funding the laboratory, not external payment acquisition | Retain as simulated funding; no external settlement claim |
| User registration, login, refresh/logout and role administration | Full identity lifecycle is not the portfolio's main contribution | Retain security/ownership contracts; do not replace JWT or weaken authentication during simplification |
| Customer statement browsing | A useful audit projection rather than the core payment API | Retain endpoint and Dapper reads; present as inspection evidence |
| Redis service, dependency gating and test container | Source search found no runtime Redis client/cache/idempotency implementation | Plan a later isolated removal of provisioning only after scripts/config/docs and full tests are checked; leave untouched now |
| MFA/provider integrations, real PIX/Open Banking, fraud, admin dashboard | README lists future banking breadth that is not implemented | Defer; no need to build these for this goal |
| Kafka, sagas, Kubernetes, extra microservices | Additional distributed topology is unnecessary for the current consistency boundary | Defer; keep one database and two hosts |

Account status rules, event history, authorization and statement pairs are safety dependencies even when banking workflows leave the main demo. “Unnecessary for the portfolio focus” does not mean safe to remove from the running application.

## 5. Recommended simpler structure

Keep the five existing source projects and three test projects for the next reliability phase. They already provide a small useful boundary; merging them now would create avoidable regression and serialization risk. Simplify by grouping responsibilities and documentation, without adding projects or frameworks.

The following is a **future logical layout**, not a file-move instruction. Keep current project/assembly names and current CLR event namespaces until historical deserialization is proven compatible.

```text
Banking.sln
src/
  Banking.Domain/             # money, posting/account invariants, existing events
  Banking.Application/
    Payments/                # future facade over posting; keep existing DTOs
    Messaging/               # existing integration contracts and outbox port
    Abstractions/            # persistence and clock ports
    Compatibility/           # retained banking contracts, if regrouped later
  Banking.Infrastructure/
    Payments/                # posting orchestration, if extracted later
    Persistence/             # DbContext, preserved migrations, event store
    Idempotency/
    Outbox/                  # writer plus lease/claim persistence
    Auth/
    Compatibility/           # retained account/PIX/statement adapters
  Banking.Api/               # existing routes plus future additive payment API
  Banking.Worker/            # bounded outbox dispatcher and transport wiring
tests/
  Banking.UnitTests/
  Banking.ArchitectureTests/
  Banking.IntegrationTests/  # API/persistence and worker/broker fixture groups
docs/
  ledgerforge-migration-plan.md
  architecture/ adr/ engineering/ audits/  # retained evidence and provenance
```

Prefer a small future posting service extraction over moving every use case at once. Keep one PostgreSQL transaction/context for financial records, idempotency and outbox. Preserve event sourcing for this migration even though payment systems need not universally use it. Replacing it would require a separate source-of-truth and data-migration decision.

Both `PostgresEventStore` and `OutboxWriter` persist assembly-qualified types and resolve them with `Type.GetType`. Renaming `Banking.Domain`, `Banking.Application` or their event namespaces can break replay/publication. Before any rename, add stable versioned type identifiers with legacy resolution, representative old-row fixtures, and tests for historical events and pending outbox records. Preserve existing integration event shapes and RabbitMQ topology names during the lease phase. Do not globally replace “Banking” text or rewrite persisted JSON.

## 6. Preservation and attribution

Keep all routes, responses/status codes, auth/ownership checks, idempotency scopes and payloads, legacy PIX guards, money semantics, event metadata, migrations, existing data and tests. New behavior must be additive and covered by regression evidence. Do not reset databases to make a migration pass.

The copy contains no root LICENSE or NOTICE file in the inspected inventory. The [prior identity audit](audits/identity-and-branding-audit.md) also reports their absence and upstream contributor history. Do not invent a license, assume ownership, or strip attribution. Preserve source comments, learning documents, source links (including upstream GitHub ignore-list references in `.gitignore`), dependency notices, and all existing licensing text wherever present. Record verified upstream repository/revision and contributor attribution in a later documentation phase using retained provenance; do not fabricate missing names or inspect/modify the original repository as part of this task. Future publication requires a resolved provenance/license decision, outside this plan's implementation scope.

Retain `test-results.txt`, generated `bin/obj`, duplicate planning documents and placeholders for review. They are not required runtime components, but this pass authorizes no cleanup. Preserve history if Git metadata is restored later; no authorship rewriting or remote changes are proposed.

## 7. Next phase: recoverable outbox leases and worker crash recovery

### Objective and bounded guarantee

A committed intent must remain eligible for another attempt after its worker dies. Competing workers must acquire disjoint active claims, and a worker that loses ownership must be unable to change the new owner's state. Use **at-least-once publication attempts**, with observable terminal failures; do not claim exactly-once delivery, settlement, universal eventual success, or global message ordering.

Database fencing protects outbox state. It cannot prevent an already in-flight stale publisher from sending after lease expiry. Stable broker IDs and future consumer inbox deduplication are therefore still required. No worker path may repost money or execute financial commands.

### Proposed additive data model

Retain row IDs, payloads, type names, status strings, correlation, existing timestamps and retry counts. Add nullable `lease_token` (fresh GUID per claim), `lease_expires_at` (UTC), and `next_attempt_at`. Use `lease_token` as the ownership fence; a diagnostic worker label can stay in logs. Add indexes suitable for due Pending rows and expired Processing rows, based on the actual claim query. Add bounded settings for lease duration, publish timeout, poll interval and claim capacity.

Keep `RetryCount` as the failed/abandoned-attempt count and the current five-failure terminal threshold initially. A claim alone does not increment it. An expired abandoned claim counts once when atomically reclaimed; ordinary host shutdown cancellation does not immediately count as a business failure. If expiry reaches the threshold, retain Failed and do not claim it again automatically. This policy is bounded and inspectable; it does not equate a missing acknowledgement with no broker delivery.

### Claim, publish and complete protocol

1. Claim only available work capacity. For the initial sequential dispatcher, claim one row immediately before publishing rather than lease 20 rows that may expire while waiting in memory. Use deterministic `(occurred_on, id)` selection.
2. In a short PostgreSQL transaction, atomically select/update a due Pending row or recover an expired Processing row using `FOR UPDATE SKIP LOCKED` and return its new lease token and payload. Skip valid leases, future retries, Processed and Failed rows. Expired attempts reaching the limit transition to Failed within the same coordination policy. Preserve a fair polling path for expired rows.
3. Compute and compare lease expiry using database time so host clock skew cannot create competing owners. Commit the claim before network I/O. If claim commit is ambiguous, confirm token ownership using a fresh database read before sending; otherwise leave recovery to expiry.
4. Deserialize the existing type/payload and publish outside the claim transaction. Explicitly set MassTransit `MessageId` to outbox `Id`, set `CorrelationId`, and propagate validated stored headers without allowing reserved identity headers to override them. Ensure the actual pinned transport observes publisher confirms.
5. On confirmed publish, perform a conditional database update for `id + Processing + lease_token + unexpired lease`. Set Processed/ProcessedOn, clear lease/error, and check exactly one affected row. A stale completion must report lost ownership and change nothing.
6. On publish/deserialization failure, conditionally record a sanitized, length-bounded error, increment RetryCount, clear the lease, and schedule capped backoff or mark Failed. Apply the same ownership/expiry guard. A database failure leaves the lease recoverable; never mark Processed merely because an attempt started.
7. On shutdown, stop claiming and cancel bounded network work. Avoid the current catch-all cancellation/failure path. Leave uncertain in-flight work under its lease for recovery rather than blindly release it for immediate duplicate sending.

PostgreSQL documents `SKIP LOCKED` as useful for competing consumers of queue-like tables; it is not a general consistency mechanism for financial reads. This claim design is an application proposal based on that capability. [PostgreSQL 16 locking documentation](https://www.postgresql.org/docs/16/sql-select.html#SQL-FOR-UPDATE-SHARE).

Use a publish timeout shorter than the lease with margin for database completion. Cancellation may not instantly abort transport activity; test that boundary. Initial bounded one-at-a-time work avoids heartbeat complexity. If long operations or larger concurrent claims become necessary, add conditional lease renewal and stop work on failed renewal in a separately justified increment.

### Publication meaning and tests

RabbitMQ confirms broker acceptance independently of consumer processing. An unroutable publication can be confirmed, so Processed must mean confirmed publication, not successful consumption or settlement. Delivery tests must establish a durable bound queue before publishing. [RabbitMQ confirms documentation](https://www.rabbitmq.com/docs/confirms).

Current MassTransit documentation describes publisher confirmations as enabled by default. Verify behavior against installed **8.2.5**, including reconnect/timeouts and explicit send-context identity, instead of assuming current documentation certifies the pinned version. Wire mapped RabbitMQ host **and port** in worker test configuration. [MassTransit RabbitMQ configuration](https://masstransit.massient.com/configuration/transports/rabbitmq).

### Rollout and existing stranded rows

Use an additive migration and retain all eight historical migrations. Stop/drain old workers before enabling leased workers: old code ignores lease tokens and cannot safely overlap new claims. API writers may remain compatible with nullable additions, subject to migration verification.

After confirming no old worker is active, treat legacy Processing rows with null lease as abandoned: record that prior delivery is unknown, increment the recovery failure count once, and make them eligible or terminal according to the threshold. Do this through a reviewed guarded recovery step, not an indiscriminate reset of every Processing row on every startup. Existing Pending/Processed/Failed IDs and payloads stay intact. Existing Failed rows remain available for inspection; supported manual replay is deferred.

Back up and inspect the local database before any later data-changing rollout. Prefer rollback by stopping new workers and leaving the additive schema; restarting the old publisher would reintroduce unsafe claims and ignore scheduled retries. Do not drop lease columns or reset published states as a rollback shortcut.

### Required acceptance evidence

| Scenario | Required assertion |
|---|---|
| Two workers claim concurrently | No row has two active lease owners; independent DB connections exercise real PostgreSQL locks |
| Crash after claim, before send | Unexpired lease is skipped; after expiry another worker processes the same row ID |
| Publish succeeds, completion persistence fails/crashes | Retry uses the same MessageId; duplicate delivery is permitted and visible; no financial operation repeats |
| Stale worker resumes after takeover | Old completion/failure update affects zero rows and cannot overwrite the new lease/outcome |
| Broker disconnect/unavailable or timeout | No premature Processed state; bounded failure handling, due-time backoff and eventual retry/terminal state |
| Database unavailable during completion/error save | Processing remains recoverable after expiry; fresh context can reclaim |
| Bad type or malformed payload | Bounded retries reach Failed; row/payload retained; another valid row still progresses |
| Host cancellation | No new claim; no immediate erroneous retry-count increment; restart can recover abandoned work |
| Legacy Processing without lease | Recovery occurs only after old-worker drain; retained identity and unknown prior-delivery warning |
| Real broker happy path | Durable test receiver obtains expected payload, stable MessageId, correlation and allowed headers; guarded Processed save follows confirmed publish |
| Migration compatibility | Existing populated data survives migration; historical CLR event/outbox payloads remain readable |
| Financial regression | All existing 76 cases still pass; outbox retries change no balances, streams, statements or idempotency outcomes |

Use barriers/interceptors and controlled database lease timestamps for deterministic window tests, not arbitrary sleeps. Also run at least one child-worker process termination/restart test against isolated containers to prove recovery without exception handlers or graceful cleanup. A simulated exception alone does not certify process crash recovery. Test fake-publisher failure windows and real RabbitMQ delivery separately.

### Expected implementation touch points after approval

- `src/Banking.Infrastructure/Outbox/OutboxMessageRecord.cs` and configuration: additive lease/schedule fields.
- A small outbox claim/complete/fail persistence component in Infrastructure; Application port only if needed by the dispatcher boundary.
- One new EF migration and updated model snapshot; preserve historical migrations.
- `src/Banking.Worker/OutboxPublisherWorker.cs`, `Program.cs` and worker settings: bounded dispatch, guarded updates, transport identity and cancellation handling.
- Worker/broker integration fixtures and crash tests; a Worker test reference where needed.
- Runbook/reliability documentation: recovery steps, legacy-row handling, failure counters, lease loss, terminal failures and publication semantics.

Keep logs scoped to outbox ID, lease token, correlation, outcome and retry count; avoid payload/secrets in error logs. Record backlog, oldest due intent and expired-lease/failure counts where feasible without adding a monitoring platform.

The phase is complete only after restore/build/format checks, all existing tests, new PostgreSQL/worker/RabbitMQ failure tests, migration-on-existing-data validation and local image builds pass. Record measured outcomes and limitations. No deployment, commit, push or publication is implied by approval to implement locally.

## 8. Sequencing after review

1. **Review this plan, then authorize the outbox lease/crash-recovery phase.** No rename, feature removal, payment facade or ledger redesign in that phase.
2. Extend scoped same-key serialization and deterministic response replay to deposits/direct transfers with concurrency and payload-conflict tests.
3. Define amount precision, range and currency semantics; add read-only event/projection/statement reconciliation before any repairs. Plan a balanced immutable journal separately if the portfolio will claim accounting guarantees.
4. Add a narrow generic payment API and, only when there is an actual consumer, transactional inbox/deduplication. Keep banking endpoints as compatibility adapters.
5. Curate portfolio docs and provenance, then consider Redis provisioning removal and project branding with historical type compatibility tests. Any deletion requires a separately reviewed inventory and dependency/test evidence.

Runtime/dependency modernization and existing auth/readiness/seed findings remain separate tracked work in the prior audits. Do not mix broad package upgrades or banking cleanup into worker crash recovery. The proposed structure prioritizes a small demonstrable payment reliability system while preserving every working capability until a reviewed change explicitly supersedes it.
