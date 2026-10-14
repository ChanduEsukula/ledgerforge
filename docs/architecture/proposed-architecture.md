# Proposed incremental architecture

First-pass snapshot at revision `328c9c0`. The subsequent [Phase 1 implementation report](../audits/phase-1-implementation-report.md) records completed corrections and current validation.

Proposal only, 2026-10-14. No implementation or migration is included in this audit. Keep the current API and worker with one PostgreSQL database; neither microservices nor another broker is justified by the observed defects.

```mermaid
flowchart LR
    API[API authentication and validation] --> UseCase[Account / Deposit / Transfer / PIX use cases]
    UseCase --> Domain[Financial invariants]
    UseCase --> Posting[One atomic posting boundary]
    Posting --> DB[(Events + projections + idempotency + outbox)]
    DB --> Dispatch[Leased outbox dispatch]
    Dispatch --> Broker[RabbitMQ]
    DB --> Reconcile[Read-only reconciliation]
    Reconcile --> Findings[Persisted discrepancies]
```

## Stage 1: unify existing write boundaries

Address FIN-01 and FIN-02 before architectural rearrangement. Each financial/account use case owns one transaction containing every authoritative record, query projection, successful idempotency response and completion outbox message. Event store should stage appends or explicitly participate in a documented caller transaction, avoiding hidden commits. Refactor only enough transfer posting logic to allow PIX to invoke it within its own boundary; retain both public service contracts. A generic UnitOfWork abstraction is unnecessary unless provider isolation actually requires it.

Use one consistent concurrency policy across transfer, deposit and account status: deterministic ascending account-ID locks on every affected account, or conditional optimistic writes with bounded whole-transaction retries. For the current PostgreSQL design, ordered locks are a small, understandable next step. Atomic event/projection persistence and stream version checks remain mandatory. Acceptance: all interleaving/failure tests in FIN-01–04 pass against disposable PostgreSQL and projections equal replay after every committed operation.

Define operation IDs before posting, propagate a single correlation/causation context to both streams, projections and outbox, and make PIX payment identity durable. Payment idempotency must fingerprint original key/routing intent and use its own scope. Same-key concurrency must read/replay the winning committed response; unknown commit must be resolvable by that key. Specify retention before implementing deletion. Validate supported currency, precision and storage bounds in the domain.

## Stage 2: recoverable asynchronous delivery

Implement atomic outbox claim with lease expiry/reclamation and stable broker MessageId/correlation headers from the durable outbox identity. Publication and database acknowledgment cannot be one PostgreSQL transaction; duplicate delivery remains possible. Retry classified failures with backoff, preserve poison-message evidence, and expose reviewed replay operations. Add inbox deduplication only when a consumer with durable effects exists; dedupe and effect must commit together. Acceptance: crashes before claim, after claim, after publish and before acknowledgment all recover without losing the business completion; consumers tolerate duplicates. See [distributed-systems-review](../audits/distributed-systems-review.md).

## Stage 3: accounting and reconciliation, with an explicit authority decision

Do not call statements a ledger. Add journal transaction and entries with currency, posting time, operation ID, positive amounts and debit/credit directions; fund simulated deposits from an explicit system ledger account. Use one transaction to validate sums per currency and finalize all entries atomically, with restricted database writes and database enforcement where practical. A row CHECK does not enforce cross-row balance. Posted journals are immutable; reversals create linked compensating transactions. State transitions belong in the domain only when a real multi-stage workflow requires them.

Initially preserve event history. Before dual-writing a ledger, record an ADR identifying the authority for balances and how events, postings and projections are reconciled. A practical migration can introduce journals for new operations at a cutover watermark, reconcile them against events, then backfill historical operations with validated identity mapping. Historical transfer/payment IDs and deposit operation IDs are not all present in domain events; never claim perfect reconstruction without addressing that gap. Test direct write permissions, posting balance, crash rollback and historical compatibility. Avoid destroying/replacing old events.

Reconciliation compares an explicitly consistent snapshot/watermark of journal totals, replayed balances, projected balances, transfer/statement pairs and expected outbox completions. Persist discrepancy type, evidence, run version and input watermark. Re-running on the same input is deterministic. It performs no silent repair; remediation uses reviewed compensating postings or an audited projection rebuild.

## Stage 4: clarify application ownership once behavior is protected

Move use-case orchestration and business policy to Application incrementally; keep PostgreSQL locks, EF mappings, token crypto and broker delivery in Infrastructure. Add only narrow ports required by use cases; avoid a generic repository explosion. Keep the Account aggregate’s current invariant code and extend monetary rules. Centralize duplicated error translation and authorization policy only after existing role semantics are documented (customers transfer from owned sources; administrator deposits/status management are different capabilities).

Retain API auth/validation/HTTP mapping as transport concerns. Propagate cancellation/validated trace context. Inject a clock consistently for deterministic financial timestamps instead of mixed direct UtcNow calls. Replace assembly-qualified event names with a stable registry and explicit version compatibility while retaining aliases/readers for historical data. Acceptance: no HTTP/provider types in domain, no changed external response contract without migration notes, historical event fixtures still replay.

## Stage 5: operational evidence before expansion

Dependency-aware readiness, worker lease/lag/retry metrics, correlated operation traces and restore/reconciliation drills make guarantees reviewable. Move production migration execution to an explicit reviewed deployment step; keep convenient dev setup separately documented. Benchmark representative transfer contention, fan-in, repeated idempotency, stream growth and backlog recovery before optimizing indexes or adding snapshots. Cloud deployment follows a reproducible local system and verified restore path.

## Decisions intentionally left for approval

This first pass recommends no rename, history rewrite, source replacement, paid infrastructure or destructive migration. Architecture changes require the user’s next-stage approval. The highest-value sequence is transaction fixes → complete PIX idempotency → concurrency/recovery tests → schema defenses/outbox recovery → ledger and deterministic reconciliation. Each stage should remain separately reviewable and preserve working routes and history.
