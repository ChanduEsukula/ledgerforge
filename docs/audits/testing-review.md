# Testing and performance review

Audit date: 2026-10-14. This report is a source inspection. Execution results belong to [baseline-report.md](baseline-report.md); this reviewer did not execute tests, Docker workflows, or k6. Historical logs and documentation are not current passing evidence. The coordinating reviewer reports a fresh solution run with 22 unit, 4 architecture and 22 integration tests passing, no skipped tests, and build with zero warnings/errors; the captured log is `/tmp/banking-audit-20261014/test.log`. A subsequent coordinated coverage run again passed all 48 cases and format verification exited zero. See the baseline report for commands and environment.

## Existing evidence and its scope

| Suite | Inspected coverage | Limit of evidence |
|---|---|---|
| Unit | 22 cases (21 methods, one two-row theory): Money construction/addition; account lifecycle, deposits/debits; transfer invariants and events | No application-service tests, event replay tests, midpoint/sub-cent/overflow bounds, explicit currency model, subtraction tests, or randomized operation sequences |
| Architecture | 4 rules: Domain dependency direction, Application dependency direction, Domain→Infrastructure prohibition, controllers→DbContext prohibition | Third rule duplicates part of first. Tests protect references rather than use-case placement; indirect persistence access and Worker boundaries are not checked |
| Integration | 22 facts: auth 4, accounts 2, deposits 4, transfers 2, PIX 3, statement 1, health 1, outbox 2, concurrent transfers 3 | Most paths are happy paths. There is no Worker-host test, broker-delivery assertion, failure injection, simultaneous same-key submission, ledger, reconciliation, or reversal test |

The fixture starts PostgreSQL, Redis, and RabbitMQ containers, migrates a shared database, and hosts the API through WebApplicationFactory. It does not host Banking.Worker. Redis/RabbitMQ container startup therefore proves neither cache usage nor message delivery. AssemblyInfo disables parallel test execution and the collection shares one fixture across tests; random users/account IDs reduce ordinary data collisions, but rows persist between tests.

## Coverage measured by the coordinating reviewer

A fresh collector run passed all 48 tests again. Unit Domain coverage was 170/208 lines (81.73%) and 31/38 branches (81.57%). Integration collection covered 4,538/5,441 lines (83.40%) and 162/296 branches (54.72%); generated migrations inflate line coverage. Within the integration collection: Infrastructure 84.72% lines / 47.43% branches, API 76.19% / 62.74%, Domain 74.51% / 63.15%, and Application 82.44% lines with only one branch. Architecture collector zero coverage is expected for metadata/reflection tests. Worker is absent from these collectors entirely. Do not sum overlapping assemblies across collectors or interpret total line coverage as financial guarantee completeness. The baseline report records artifact locations and commands.

## Findings

| ID | Priority | Evidence | Failure scenario / required correction |
|---|---|---|---|
| TEST-01 | P1 | `tests/Banking.IntegrationTests/OutboxTests.cs`: queries only by integration event type, then asserts any Pending row exists | A previous test can create the row that satisfies a later test even if its operation wrote no outbox record. Filter by the current account/transfer/event identifier and assert exact count and matching payload; prove rollback leaves neither operation nor outbox row |
| TEST-02 | P1 | `ConcurrentTransfersTests.cs`: checks source balance and status counts; third test checks source statement entries | Lost destination credits or partial rollback could evade these assertions. Assert sum of all account balances, destination balances, both event streams, transfer rows, and statements; run source/destination overlapping and opposite-direction traffic with synchronized starts |
| TEST-03 | P1 | `DepositsApiTests.cs`: sequential replay and changed-payload tests only | Simultaneous identical keys can race before record insertion. Add a barrier-controlled simultaneous same-key test for deposit/transfer/PIX; require one logical mutation, consistent replay, and no 500 response. Add cross-user/operation scope and restart replay tests |
| TEST-04 | P1 | Fixture hosts API; Outbox tests only inspect Pending | Worker crash after persisting Processing, after broker publish, and competing workers are untested. Host Worker against real broker, capture message ID, test restart/recovery and duplicate-delivery policy. Existing worker selects Pending only, so crash after Processing persistence has no automatic recovery path |
| TEST-05 | P1 | `AccountsApiTests.cs` tests one foreign-account GET denial; auth tests have successful refresh only | Add unauthorized requests across writes/queries, foreign-source deposits/transfers/PIX keys/statements/transfer lookup, admin restrictions, invalid login, refresh replay/revocation/logout, expired tokens and simultaneous refresh |
| TEST-06 | P2 | `StatementApiTests.cs` inserts one deposit and reads default first page | Does not validate pagination, ties in timestamps, date boundaries, count/ordering consistency, or projection rebuild. Test multi-page results and event-derived balances |
| TEST-07 | P2 | `HealthApiTests.cs` covers `/health/live`; Program registers no dependency health checks | Ready can return success when database/broker is unavailable. Add dependency-sensitive readiness contract and tests; retain cheap liveness separately |
| TEST-08 | P2 | Projects include coverlet.collector; CI runs tests without collection/export | Instrumentation availability is not coverage evidence. Publish TRX and coverage artifacts, identify critical untested branches, and use branch coverage to guide tests rather than asserting arbitrary percentage sufficiency |

Property-based tests would add value for valid transfer sequences conserving funds, rejected operations preserving aggregate state, event replay reproducing balance/version, and rounding boundaries. Double-entry balancing and reversal properties should be introduced with their implementations; current tests must not imply those features exist.

## Performance validity

`performance/results.md` explicitly says no benchmark has been captured. Both scripts are starter scenarios, not measured performance evidence. The statement workload uses 20 VUs for one minute, the transfer workload 10 VUs for one minute; both sleep one second per iteration. This is a closed workload with pacing, not a demonstrated saturation limit.

Issues to resolve before comparing runs:

- No seed creates the advertised 10,000 statement records. No dataset verification, environment hardware/resource report, warm-up, repeated runs, CPU/memory/DB contention/broker backlog capture, or result artifact exists.
- Transfer keys use VU and iteration only. Running again against the same user/database repeats keys and can benchmark replay responses instead of new financial work. Include a run identifier and record it in results.
- Transfer check accepts 201 or 409, but the default HTTP-failure metric treats 409 as failure. A passing check and failing HTTP threshold can describe the same request. Tag outcomes and report committed transfers, business rejection, concurrency conflicts, and infrastructure failures separately.
- There is no threshold on `checks`, no replay workload, and no post-run balance/event/transfer reconciliation. The targets of zero duplicate transfers and zero negative balances are not verified by these scripts.
- Missing TOKEN/account IDs produce invalid traffic. Validate prerequisites up front. Token expiry and exhausted source balance can distort longer runs.

A valid baseline should record revision, SDK/runtime, OS/CPU/RAM, container limits/image digests, dataset sizes, funds/token setup, duration/VUs, successful posting throughput, p50/p95/p99, classified errors, DB/resource measurements and invariant checks. Run independently funded accounts and a shared-source contention case separately. Preserve raw k6 JSON and report at least repeated comparable runs before optimization claims.

## Supported 3–5 minute demonstration

Preflight outside the timer: start isolated local Compose services using reviewed environment configuration; check API health/Swagger; create a fresh demo identity; prepare a request client and read-only SQL terminal. Rehearse first; this audit has not executed the demo.

1. (0:00–0:45) Explain the educational scope and event-sourced account model; open two accounts with the authenticated API.
2. (0:45–1:30) Deposit 100 using a unique idempotency key. Repeat the identical request and show the same response and unchanged account balance.
3. (1:30–2:15) Transfer 40 to the other account; query both balances (60 and 40), the transfer and source/destination statements.
4. (2:15–3:15) Repeat the deposit key with a changed amount and show 409. Attempt a transfer exceeding available funds and show rejection with balances unchanged.
5. (3:15–4:30) Use read-only SQL to inspect this run's event streams and corresponding outbox records; show Worker logs/status if publication succeeds. Explain that Processed reflects publisher completion, not proof of downstream settlement.
6. (4:30–5:00) Show the test command/results from the current baseline and the known limits: no accounting ledger/reconciliation, no proven Worker crash recovery, no benchmark yet.

Do not demonstrate ledger postings, reconciliation, exactly-once delivery, failover, or distributed tracing dashboards as implemented capabilities. A broker interruption demo should wait for recovery fixes and automated evidence.

## Exact tracked paths inspected

All contents read for this assignment (empty placeholders inspected as entries):

- `tests/Banking.UnitTests/Banking.UnitTests.csproj`
- `tests/Banking.UnitTests/Accounts/AccountTests.cs`
- `tests/Banking.UnitTests/Accounts/TransferTests.cs`
- `tests/Banking.UnitTests/ValueObjects/MoneyTests.cs`
- `tests/Banking.ArchitectureTests/Banking.ArchitectureTests.csproj`
- `tests/Banking.ArchitectureTests/CleanArchitectureTests.cs`
- `tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj`
- `tests/Banking.IntegrationTests/AssemblyInfo.cs`
- `tests/Banking.IntegrationTests/AccountsApiTests.cs`
- `tests/Banking.IntegrationTests/AuthApiTests.cs`
- `tests/Banking.IntegrationTests/ConcurrentTransfersTests.cs`
- `tests/Banking.IntegrationTests/DepositsApiTests.cs`
- `tests/Banking.IntegrationTests/HealthApiTests.cs`
- `tests/Banking.IntegrationTests/OutboxTests.cs`
- `tests/Banking.IntegrationTests/PixApiTests.cs`
- `tests/Banking.IntegrationTests/StatementApiTests.cs`
- `tests/Banking.IntegrationTests/TransfersApiTests.cs`
- `tests/Banking.IntegrationTests/Support/BankingApiClient.cs`
- `tests/Banking.IntegrationTests/Support/BankingApiFactory.cs`
- `tests/Banking.IntegrationTests/Support/IntegrationTestCollection.cs`
- `performance/k6-statement-test.js`
- `performance/k6-transfer-test.js`
- `performance/results.md`
- `docs/adr/.gitkeep`
- `docs/adr/0001-use-clean-architecture.md`
- `docs/adr/0002-use-event-sourcing-for-account-movements.md`
- `docs/adr/0003-use-cqrs-with-dapper-read-models.md`
- `docs/adr/0004-use-transactional-outbox.md`
- `docs/adr/0005-use-postgresql-as-source-of-truth.md`
- `docs/adr/0006-use-redis-only-for-cache-idempotency-and-optimization.md`
- `docs/adr/0007-use-testcontainers-for-integration-tests.md`
- `docs/adr/0008-use-optimistic-concurrency-for-financial-consistency.md`
- `docs/diagrams/.gitkeep`
- `docs/api/banking-api.http`
- `docs/learning-journal.md`
- `docs/local-run-evidence.md`
- `README.md`
- `plano.md`

Additional corroboration: `.github/workflows/ci.yml`, `.gitignore`, `src/Banking.Worker/OutboxPublisherWorker.cs`, `src/Banking.Infrastructure/DependencyInjection.cs`, `src/Banking.Api/Controllers/AccountsController.cs`, `src/Banking.Application/Accounts/OpenAccountCommand.cs`, and `src/Banking.Domain/ValueObjects/Money.cs` were read fully; `src/Banking.Infrastructure/Transfers/TransferService.cs` and `src/Banking.Api/Program.cs` were inspected at relevant lines. Untracked `test-results.txt` was sampled for header and result/error summaries, not independently executed or fully audited for publication.
