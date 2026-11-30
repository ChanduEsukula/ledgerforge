# LedgerForge core completion audit — November 21, 2026

## Initial assessment

The repository was inspected before source changes. Its working tree already contained unrelated frontend, Azure design, documentation and local-demo edits, plus two untracked AI experiments. Those edits were retained. No commits, pushes, deployment, live-bank connections or AI infrastructure were created. Existing provider code and advisory ML features were preserved; external model providers were disabled in the new local core configuration.

| Area | Existing implementation | Gaps established from source |
|---|---|---|
| Architecture | .NET 10 (`Banking.sln`), Domain/Application/Infrastructure/API/Worker; dependency-direction architecture tests | Extend the existing layers; no rewrite needed |
| Domain/persistence | Event-sourced accounts; PostgreSQL/EF Core/Dapper; USD minor-unit journals; deferred database balance/backing-record guards; immutable journals | Reversal domain primitive lacked an operational workflow; operation amounts could round fractional cents |
| Accounts/API | Account lifecycle, ownership checks, deposit/transfer/PIX commands, statements, journal/balance queries, reconciliation, health/OpenAPI | Missing reversal resource, persisted reconciliation history, paginated global transfer/delivery and account event-history views; unchecked offset arithmetic; generic unhandled-error response gap |
| Idempotency | Persisted saved outcomes, request hashes, unique business key, PostgreSQL advisory locks; ordered account locks and event-version checks | Reuse those mechanisms for reversals and explicitly verify reversal concurrency/rollback/retry |
| Messaging | Independent MassTransit/RabbitMQ publisher, fenced leases, bounded retries, durable inbox and transfer-audit receipts | Retry policy hardcoded; main Compose broker had no durable data volume; packaged outage/recovery proof needed |
| Reconciliation | Trial balance, clearing/liability balance, account projection/event/journal parity; PaySim replay audit | Balanced totals alone could overlook operation/statement mismatches; no saved run/resolution history; per-account event-read N+1 |
| Tests/tooling | Existing xUnit/Testcontainers/architecture, Python research tests, React/Vite/Playwright and release-evidence script | Scientific setup did not declare upstream CardSim; bundled data resolver failed for its installed wheel; current counts needed actual rerun |

Initial `dotnet test Banking.sln --no-restore -m:1` passed 189 unit and 5 architecture tests, while 218 integration tests failed and 20 passed because Docker was stopped. After starting the installed Docker Desktop, the unchanged baseline passed **189 unit + 238 integration + 5 architecture = 432 .NET tests**, with zero failures/skips. This supersedes stale historical README counts for the checkout that was actually inspected. The initial Python environment had 102 passes, 9 failures and 12 setup errors out of 123 tests due to missing upstream CardSim.

No production TODO/NotImplemented endpoint was found. A `NotImplementedException` in a unit-test double is intentionally unused, not a missing production workflow.

## Changes and guarantees

1. Added Admin-only full transfer reversal commands/queries, exact opposite compensating transfers, immutable one-to-one linkage, reason/operator/correlation identity, persisted idempotent replay, and serialization across keys/operators. Existing funds/status/ledger/outbox/inbox rules remain authoritative. Original records are unchanged. Deposit/partial reversals and reversal chains are explicitly unsupported.
2. Added operation-level transfer/deposit comparison rules and immutable reconciliation runs, unresolved discrepancy keys and resolution observations in subsequent complete runs. Reconciliation never repairs finances. Batched account event reads remove the per-account query loop; ledger balance queries aggregate in PostgreSQL.
3. Added paginated transfer history with compensation links, redacted Admin outbox status, and authorized account event audit history. New collections reject invalid/overflowing offsets. Existing statement ordering now includes an ID tie-break, and existing statement/ledger offsets and reversed date ranges are checked.
4. Added sanitized global ProblemDetails handling, explicit rejection of fractional-cent/oversized operation amounts, and balance-capacity checks before database effects.
5. Made attempt budgets, leases and retry caps configurable and validated; defaults preserve the existing five-attempt/60-second policy. Added durable RabbitMQ storage and stable broker hostname to the main Compose stack. Delivery remains at least once, with idempotent non-financial audit consumption.
6. Added an additive EF migration and snapshot; it creates only `transfer_reversals` and `reconciliation_runs`, indexes/FKs, reversal structure validation and immutable-history triggers. It was applied only to fresh disposable test/verification databases. Existing application databases were not migrated or reset.
7. Added a reproducible Testcontainers core demo and actual Compose HTTP/outage/recovery verifier. The core Development overlay uses existing fictional fixture identities and disables external providers. The verifier cleans up only its uniquely named project and disposable volumes.
8. Declared the already-used upstream CardSim revision in research requirements and fixed package-data resolution through the parent package. With explicit user authorization, only the pinned CardSim wheel was installed in a temporary environment; existing global scientific packages were reused and not changed. No synthetic fallback or test skip was introduced.

## Tests added and preserved

New domain/comparison tests exercise matching operations, missing/duplicate records, posting/statement mismatches, fractional cents, database amount/balance capacity, and invalid delivery policy configuration. New integration tests exercise reversal replay after a discarded outcome, same/different-key concurrency including competing administrators, database-failure rollback of events/journals/balances/outbox/idempotency, funds/status rejection, database structural/immutability guards, authorization/redaction/pagination, persisted unresolved/resolved reconciliation observations, and configured retry exhaustion.

The end-to-end test uses actual PostgreSQL and RabbitMQ and verifies the complete account/post/replay/outage/recovery/discrepancy/compensation/audit sequence. Existing tests and assertions remain in place. One provisioning failure test now expects HTTP 500 ProblemDetails instead of an exception escaping the HTTP server; every original rollback assertion is retained, and response content/type assertions were added.

During verification, two import-order findings and a test-harness broker-restart lifetime error were found and fixed. The demo explicitly recreates the worker after broker recovery and declares receive topology before publication. It does not claim to prove continuous-worker recovery against an erased broker or unlimited outage. A subsequent full run passed 462/464 tests and exposed two existing outbox simulations that used host UTC time to expire leases/backoff evaluated by database time. The outbox/inbox lease fixture updates and lease assertions now consistently use PostgreSQL time, preserving every original fencing/retry/financial assertion and avoiding Docker VM/host clock dependencies. Focused worker/migration/configuration verification passed all ten tests after that correction. Earlier failed runs remain in local `TestResults` evidence rather than being represented as passing results.

## Actual verification

Sanitized consolidated evidence: [core-ledger-completion-2026-11-21.json](../engineering/evidence/core-ledger-completion-2026-11-21.json).

Final release verification passed: **464 .NET tests (201 unit, 258 integration, 5 architecture), zero failures/skips**. This is 32 additional test cases over the unchanged 432-test baseline. Restore, Release build (zero warnings/errors), formatting verification and all test stages passed. [Machine-readable release summary](../../TestResults/release-core-20261121-clock-verified/summary.json) and TRX files are preserved locally under that evidence directory.

| Check | Actual result |
|---|---|
| `bash scripts/verify-release.sh core-20261121-clock-verified` | Passed all stages and 464 tests |
| Populated PostgreSQL additive migration | Existing event payloads/postings retained; no pending model changes; new reversal and reconciliation history succeeded |
| `npm run build` | Passed |
| `dotnet build frontend/tests/BackendHost/BackendHost.csproj --no-restore ...` then `npm test -- --reporter=line` | Host built cleanly; 58 Playwright tests passed |
| Approved isolated `python -m pytest ml/tests ...` | 123 passed, zero failures/errors/skips |
| `bash scripts/verify-core-compose.sh` | Final images built; all three HTTP workflows and actual broker/worker outage/backlog recovery passed; disposable resources cleaned up |
| NuGet / npm advisory checks | No known vulnerabilities reported by configured sources |
| `python3 scripts/test_verify_release.py` | 9 passed |
| `bash scripts/run-core-demo.sh` | Passed exactly one complete end-to-end demonstration and its TRX evidence guard |
| `git diff --check` and new-script syntax checks | Passed |

- Baseline: 432 .NET tests passed after Docker startup.
- Focused first workflow run: 11 integration tests passed.
- Corrected broker/worker restart demo and provisioning failure contract: 2 integration tests passed.
- First fresh Compose build/startup and full core HTTP smoke: passed, including fresh migrations and non-root API/worker images.
- Extended fresh Compose outage/recovery verification: passed; three HTTP smoke workflows succeeded, including one with broker/worker stopped, and all transfer audit receipts were observed after restart.
- Python research suite after approved CardSim setup and resource fix: **123 passed, zero failures/errors/skips**, recorded in `TestResults/core-completion/ml-final.xml`. One joblib physical-core-detection warning fell back to logical cores; no test was skipped or weakened.
- Frontend production build: passed (`npm run build`).
- Existing Playwright suite: **58 passed**, including the user's uncommitted frontend work; its isolated host built with zero warnings/errors. Existing scripted-provider tests remain scripted-provider tests, not a live-model evaluation or new AI implementation.
- NuGet transitive advisory check: no vulnerable packages reported for all eight solution projects using the configured NuGet source.
- npm lockfile advisory check: zero known vulnerabilities, including development dependencies. These checks do not certify future advisories or container base images.
- Verification-script regressions: 9 tests passed; new shell/Python scripts passed syntax validation.

## Files and architectural impact

New production files are `TransferReversalsController`, `ReconciliationRunsController`, `OperationalReadsController`, `ApiExceptionHandler`; application reversal/history/read/comparison/page contracts; infrastructure reversal/history/read services and record configurations; `OutboxDeliveryOptions`; and the `CompleteCoreLedgerWorkflows` migration/designer. Existing `Money`, `TransferService`, `LedgerQueryService`, `PostgresEventStore`, `StatementService`, outbox claimer/completion, DI, DbContext and API middleware registration have focused changes. The EF snapshot includes the two additive entities.

Verification files are `CoreLedgerWorkflowTests`, `CoreWorkflowDemonstrationTests`, `OperationReconciliationTests`, `OutboxDeliveryPolicyTests`, the isolated factory broker stop/start helpers, `run-core-demo.sh`, `verify-core-compose.sh`, `smoke-core-http.py` and the local core Compose overlay. Main Compose now persists broker data. Research setup changes are limited to `ml/requirements.txt`, the CardSim resource resolver and relevant setup documentation. README/guarantees/limitations documentation was edited surgically to retain the user's existing work.

## Running locally and remaining limits

Exact setup/API/test/demo commands and the architecture diagram are in [core ledger workflows](../engineering/core-ledger-workflows.md). Primary reproduction commands are:

```bash
export JWT_SIGNING_KEY="$(openssl rand -base64 48)"
export API_PORT=5001 POSTGRES_PORT=15432 REDIS_PORT=16379
export RABBITMQ_PORT=15672 RABBITMQ_MANAGEMENT_PORT=15673
docker compose -p ledgerforge-core -f docker-compose.yml -f deploy/local/compose.core.yml up --build -d --wait
bash scripts/run-core-demo.sh
bash scripts/verify-core-compose.sh
```

Swagger: `http://127.0.0.1:5001/swagger`. The new project name isolates its state. This Development-only setup seeds fictional fixtures and must remain local. Stop with the same Compose options and `down` to preserve data; do not use `--volumes` on a database you intend to retain.

Remaining boundaries: full/partial deposit reversals, FX, external bank statement/rail reconciliation, audited terminal-outbox remediation, full security-event auditing, token-family revocation, distributed rate limiting, worker health/metrics and production backup/security/load certification. Reconciliation is correct for supported bounded internal datasets, not a multi-million-row batch engine. `Processed` outbox state does not prove consumption. Development fixture credentials are not production secret management. No production deployment or image-vulnerability scan is claimed.

The core phase meets the definition of done for the supported local USD internal-payment domain: financial invariants, idempotency, full-transfer compensation, outbox/inbox recovery, internal reconciliation/history, authorization, fresh/populated migrations, packaged startup, automated regressions and demonstration are verified. No critical correctness defect remains identified in those reviewed/tested flows. The production boundaries listed above remain explicit; this is not certification for real funds or external settlement. Existing user data/history and unrelated edits were preserved, and no commits/pushes were made. AI integration remains deliberately postponed; no local Python AI service or new provider/agent was added.

Before a future AI integration, define a dedicated read-only operator identity/policy or a narrowly scoped gateway: current global operational evidence endpoints intentionally require Admin, and an Admin token also authorizes compensating reversals. A future assistant must not receive that broad credential. Its tool allowlist, identifier scope, structured-output validation and offline-model behavior also require a separate integration/security review. These are explicit next-phase prerequisites, not AI infrastructure implemented in this phase.

## Complete source/documentation change manifest

Only task-related edits are listed; unrelated pre-existing frontend/deployment files are excluded. README and progress-log edits preserve existing uncommitted content. Generated build/test/browser artifacts are excluded.

- [README.md](../../README.md)
- [deploy/local/compose.core.yml](../../deploy/local/compose.core.yml)
- [devtools/antigravity/PROGRESS.md](../../devtools/antigravity/PROGRESS.md)
- [docker-compose.yml](../../docker-compose.yml)
- [docs/audits/core-completion-2026-11-21.md](core-completion-2026-11-21.md)
- [docs/engineering/core-ledger-workflows.md](../engineering/core-ledger-workflows.md)
- [docs/engineering/evidence/core-ledger-completion-2026-11-21.json](../engineering/evidence/core-ledger-completion-2026-11-21.json)
- [docs/engineering/known-limitations.md](../engineering/known-limitations.md)
- [docs/engineering/reliability-guarantees.md](../engineering/reliability-guarantees.md)
- [ml/README.md](../../ml/README.md)
- [ml/requirements.txt](../../ml/requirements.txt)
- [ml/src/ledgerforge_ml/cardsim/simulator.py](../../ml/src/ledgerforge_ml/cardsim/simulator.py)
- [scripts/run-core-demo.sh](../../scripts/run-core-demo.sh)
- [scripts/smoke-core-http.py](../../scripts/smoke-core-http.py)
- [scripts/verify-core-compose.sh](../../scripts/verify-core-compose.sh)
- [src/Banking.Api/Controllers/OperationalReadsController.cs](../../src/Banking.Api/Controllers/OperationalReadsController.cs)
- [src/Banking.Api/Controllers/ReconciliationRunsController.cs](../../src/Banking.Api/Controllers/ReconciliationRunsController.cs)
- [src/Banking.Api/Controllers/TransferReversalsController.cs](../../src/Banking.Api/Controllers/TransferReversalsController.cs)
- [src/Banking.Api/Diagnostics/ApiExceptionHandler.cs](../../src/Banking.Api/Diagnostics/ApiExceptionHandler.cs)
- [src/Banking.Api/Program.cs](../../src/Banking.Api/Program.cs)
- [src/Banking.Application/Ledger/LedgerReconciliationReport.cs](../../src/Banking.Application/Ledger/LedgerReconciliationReport.cs)
- [src/Banking.Application/Ledger/OperationReconciliation.cs](../../src/Banking.Application/Ledger/OperationReconciliation.cs)
- [src/Banking.Application/Ledger/ReconciliationHistoryContracts.cs](../../src/Banking.Application/Ledger/ReconciliationHistoryContracts.cs)
- [src/Banking.Application/Observability/OperationalReadContracts.cs](../../src/Banking.Application/Observability/OperationalReadContracts.cs)
- [src/Banking.Application/Observability/PageRequest.cs](../../src/Banking.Application/Observability/PageRequest.cs)
- [src/Banking.Application/Transfers/ReversalContracts.cs](../../src/Banking.Application/Transfers/ReversalContracts.cs)
- [src/Banking.Domain/ValueObjects/Money.cs](../../src/Banking.Domain/ValueObjects/Money.cs)
- [src/Banking.Infrastructure/DependencyInjection.cs](../../src/Banking.Infrastructure/DependencyInjection.cs)
- [src/Banking.Infrastructure/Ledger/LedgerQueryService.cs](../../src/Banking.Infrastructure/Ledger/LedgerQueryService.cs)
- [src/Banking.Infrastructure/Ledger/ReconciliationHistoryService.cs](../../src/Banking.Infrastructure/Ledger/ReconciliationHistoryService.cs)
- [src/Banking.Infrastructure/Ledger/ReconciliationRunRecord.cs](../../src/Banking.Infrastructure/Ledger/ReconciliationRunRecord.cs)
- [src/Banking.Infrastructure/Observability/OperationalReadService.cs](../../src/Banking.Infrastructure/Observability/OperationalReadService.cs)
- [src/Banking.Infrastructure/Outbox/OutboxDeliveryOptions.cs](../../src/Banking.Infrastructure/Outbox/OutboxDeliveryOptions.cs)
- [src/Banking.Infrastructure/Outbox/OutboxMessageClaimer.cs](../../src/Banking.Infrastructure/Outbox/OutboxMessageClaimer.cs)
- [src/Banking.Infrastructure/Outbox/OutboxMessageCompletion.cs](../../src/Banking.Infrastructure/Outbox/OutboxMessageCompletion.cs)
- [src/Banking.Infrastructure/Persistence/BankingDbContext.cs](../../src/Banking.Infrastructure/Persistence/BankingDbContext.cs)
- [src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs](../../src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs)
- [src/Banking.Infrastructure/Persistence/Migrations/20261121231435_CompleteCoreLedgerWorkflows.Designer.cs](../../src/Banking.Infrastructure/Persistence/Migrations/20261121231435_CompleteCoreLedgerWorkflows.Designer.cs)
- [src/Banking.Infrastructure/Persistence/Migrations/20261121231435_CompleteCoreLedgerWorkflows.cs](../../src/Banking.Infrastructure/Persistence/Migrations/20261121231435_CompleteCoreLedgerWorkflows.cs)
- [src/Banking.Infrastructure/Persistence/Migrations/BankingDbContextModelSnapshot.cs](../../src/Banking.Infrastructure/Persistence/Migrations/BankingDbContextModelSnapshot.cs)
- [src/Banking.Infrastructure/Statements/StatementService.cs](../../src/Banking.Infrastructure/Statements/StatementService.cs)
- [src/Banking.Infrastructure/Transfers/TransferReversalRecord.cs](../../src/Banking.Infrastructure/Transfers/TransferReversalRecord.cs)
- [src/Banking.Infrastructure/Transfers/TransferReversalService.cs](../../src/Banking.Infrastructure/Transfers/TransferReversalService.cs)
- [src/Banking.Infrastructure/Transfers/TransferService.cs](../../src/Banking.Infrastructure/Transfers/TransferService.cs)
- [tests/Banking.IntegrationTests/CoreLedgerWorkflowTests.cs](../../tests/Banking.IntegrationTests/CoreLedgerWorkflowTests.cs)
- [tests/Banking.IntegrationTests/CoreMigrationTests.cs](../../tests/Banking.IntegrationTests/CoreMigrationTests.cs)
- [tests/Banking.IntegrationTests/CoreWorkflowDemonstrationTests.cs](../../tests/Banking.IntegrationTests/CoreWorkflowDemonstrationTests.cs)
- [tests/Banking.IntegrationTests/DemoSessionTests.cs](../../tests/Banking.IntegrationTests/DemoSessionTests.cs)
- [tests/Banking.IntegrationTests/DurableInboxTests.cs](../../tests/Banking.IntegrationTests/DurableInboxTests.cs)
- [tests/Banking.IntegrationTests/OutboxDeliveryPolicyTests.cs](../../tests/Banking.IntegrationTests/OutboxDeliveryPolicyTests.cs)
- [tests/Banking.IntegrationTests/OutboxMessageClaimerTests.cs](../../tests/Banking.IntegrationTests/OutboxMessageClaimerTests.cs)
- [tests/Banking.IntegrationTests/OutboxWorkerTests.cs](../../tests/Banking.IntegrationTests/OutboxWorkerTests.cs)
- [tests/Banking.IntegrationTests/PaymentReliabilityDemonstrationTests.cs](../../tests/Banking.IntegrationTests/PaymentReliabilityDemonstrationTests.cs)
- [tests/Banking.IntegrationTests/Support/BankingApiFactory.cs](../../tests/Banking.IntegrationTests/Support/BankingApiFactory.cs)
- [tests/Banking.UnitTests/Ledger/OperationReconciliationTests.cs](../../tests/Banking.UnitTests/Ledger/OperationReconciliationTests.cs)
