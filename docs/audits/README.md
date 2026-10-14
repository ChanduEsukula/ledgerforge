# Engineering audit: assessment and reading guide

First-pass snapshot at revision `328c9c0`. The subsequent [Phase 1 implementation report](phase-1-implementation-report.md) records completed corrections and current validation.

First-pass investigation completed 2026-10-14 for revision `328c9c0`, with all 198 tracked files inspected. Only new audit/architecture/engineering documents were written. Application source, README, historical documentation, project names, Git history, remote configuration, user `test-results.txt` and existing data remain unchanged. No commit/push was made. Reports are proposals for review, not implemented improvements.

## Executive assessment

This is a credible event-sourced banking laboratory with useful financial safeguards and a passing baseline. It is not yet a production-grade accounting/payment system. Preserve the working aggregate, EF schema/history, transfer/deposit transactions, ownership checks, custom outbox and tests. Prioritize consistency and recovery rather than architecture expansion. Source evidence and failure inferences are distinguished in each report; crash/deadlock scenarios have not been reproduced.

## Verified functionality and baseline

Fresh restore and incremental Debug build succeeded with zero warnings/errors. All 48 cases passed (22 unit, 4 architecture, 22 integration); an additional coverage run passed the same cases. Formatting verification passed. Executed integration coverage includes registration/login/token behavior, account operations, deposits/replay, transfers, PIX routing, statements, outbox insertion and bounded concurrent transfers. This proves the assertions executed, not every possible failure mode. WebApplicationFactory started the API with a fresh PostgreSQL schema and disposable broker/cache containers; the Worker was not hosted. [Baseline](baseline-report.md) and [testing review](testing-review.md) contain exact commands, coverage and limits.

## Critical issues

1. Account open/status commands persist events and projections in separate commits. A failed second save can diverge data; an interleaved status update can overwrite a newer projected balance (strong inference requiring a barrier test).
2. PIX retries reuse the transfer but generate a fresh payment ID and completion event, outside the committed transfer transaction. Payment replay is incomplete.
3. Default public JWT signing material is accepted outside Development; deployment with those defaults would permit forged trusted claims. No exposed deployment/compromise was verified.
4. Worker Processing messages have no recoverable lease, and concurrent workers have no atomic claim. Broker publication can duplicate or remain stranded.

See [financial integrity](financial-integrity-report.md), [security](security-review.md) and [distributed processing](distributed-systems-review.md).

## Financial and architectural trust

Ordinary deposits/transfers explicitly commit stream changes, projected balances, statements, successful idempotency response and outbox together. Aggregate/version uniqueness is a concurrency backstop. Service authorization restricts source-account use. However account-command and PIX boundaries are inconsistent, only transfer sources are locked, concurrent duplicate callers cannot reliably replay the winner, and precision/storage bounds lack a clear contract. No actual double-entry journal, immutable posting enforcement, reconciliation or reversal workflow exists. Statement transfer pairs are not a full accounting ledger. Financial correctness is bounded to implemented safeguards and tested scenarios.

[Current architecture](../architecture/current-architecture.md), [architecture assessment](architecture-review.md), [database review](database-review.md), and [proposed architecture](../architecture/proposed-architecture.md) describe a small-system repair path. Business orchestration lives primarily in Infrastructure; move it incrementally only after behavior is protected. Redis is provisioned but unused by current application paths. Persisted CLR type names make casual renaming risky.

## Identity, branding and cleanup

The remote points to an existing contributor's namespace, and reachable commits preserve that contributor's author identities. Current tracked content contains synthetic seed emails and development defaults, not discovered named institutional affiliations. Raw untracked test output reveals workstation paths. No license file is tracked; rights/attribution and publication destination need review. Keep the Banking name through corrective work and use a descriptive financial-integrity subtitle if desired. A project rename needs explicit approval and historical serialization compatibility work. [Identity audit](identity-and-branding-audit.md) classifies locations/actions without copying secrets.

[Inventory](repository-inventory.md) links a 198-row machine-readable manifest. [Cleanup review](cleanup-candidates.md) recommends correcting outdated claims/examples, strengthening test assertions and reviewing empty placeholders/duplicate planning material. No deletion is yet justified for migrations, domain contracts or Testcontainers support. Preserve user logs until reviewed and retain history/required attribution.

## Security and distributed-system limits

JWT claim validation, salted PBKDF2, random hashed refresh tokens and ownership checks exist. Important next tests cover production-key startup rejection, refresh rotation races, every cross-user financial endpoint and seed normalization. NuGet reports advisory matches in deployed API telemetry and test dependencies; runtime exploitability was not demonstrated.

A saved outbox message does not imply consumed settlement. No consumer/inbox exists, Processing reclaim is absent, correlation metadata is not propagated to publish context, and RabbitMQ lacks persistent Compose storage. Do not claim end-to-end exactly once or real PIX settlement. See [guarantees](../engineering/reliability-guarantees.md), [limitations](../engineering/known-limitations.md) and [operations guide](../engineering/operations-runbook.md).

## Modernization and performance

Recommend a separate tested .NET10 LTS migration soon: .NET8 support ends 2026-11-10 and .NET10 ends 2028-11-14, verified against [Microsoft policy](https://dotnet.microsoft.com/en-us/platform/support/policy). No migration, compatibility test or performance improvement is claimed. Align SDK/CI/images/EF/provider carefully; consider dependency licenses before major upgrades. [Modernization review](modernization-review.md) provides the matrix.

The two k6 scripts are workload starters, not benchmark evidence. No throughput/latency/resource comparison or query-plan measurement was executed. Fix repeat-run key collisions and seed a known workload, then measure after correctness repair. [Engineering opportunities](engineering-opportunities.md) compares 20 concrete candidates, scores value/feasibility, and links public PostgreSQL/RabbitMQ/Stripe patterns without claiming company internals.

## Portfolio assessment and next five tasks

The project already shows .NET layering, domain reasoning, PostgreSQL event persistence and real integration tests. To show stronger backend/platform ability, demonstrate a reproduced invariant failure, a small tested repair, crash recovery and an explainable discrepancy report. Add ledger-backed demonstrations only after a ledger is implemented. The supported current 3–5 minute demo in testing-review uses fresh user/accounts, deposit replay, transfer, statement and outbox insertion; worker recovery and reconciliation are planned.

Recommended next five implementation tasks:

1. R01: reject sample/missing production signing keys and validate auth options before startup.
2. R02: atomically save account events/projections and reproduce status/money interleavings.
3. R03: make PIX completion/payment identity/idempotency atomic with its money movement.
4. R04–05: deterministic concurrent key replay and consistent ordered account locking, with conservation/fan-in/reverse-transfer tests.
5. R07: atomic leased outbox claims, expired-lease recovery and stable publication identity with worker fault tests.

[Prioritized roadmap](prioritized-roadmap.md) records dependencies, acceptance criteria, affected files, effort/risk and later ledger/reconciliation/observability/performance stages. [Technical decisions](../engineering/technical-decisions.md) preserves useful existing ADRs and explains required corrections. The first implementation slice should be R01–03; source changes, deletion, rename, architectural redesign, commits and pushes await the user's approval as requested.
