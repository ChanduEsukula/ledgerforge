# Engineering opportunities and external comparison

Date: 2026-10-14. Scores are reviewer judgments (1–5), not measured hiring outcomes. Depth / differentiation / usefulness / feasibility / demonstrability are abbreviated D/F/U/I/M. Effort assumes one maintainer familiar with the repository and includes focused tests; it is not a delivery promise. Existing implementation is source-verified unless labeled planned. This repository does not replicate any employer's internal platform.

| Opportunity / problem | Existing evidence and status | Complexity; effort | D/F/U/I/M | Dependencies and risk | Test and demonstration; role alignment |
|---|---|---|---|---|---|
| Atomic account commands / stale balances | Event and projection saves split in AccountService; FIN-01 | Medium; 2–4 days | 5/4/5/5/5 | First fix; all writers must share concurrency policy | Interleave status/deposit, compare replay and projection; backend/database |
| PIX idempotency / duplicated payment completion | PixService creates PaymentId after committed TransferAsync; FIN-02 | Medium; 3–5 days | 5/5/5/4/5 | Atomic posting boundary; API replay behavior changes | Same key twice yields stable IDs and one event; financial infrastructure |
| Concurrent request replay / unknown outcome | PostgreSQL unique scope exists, winner replay absent; FIN-03 | Medium; 2–4 days | 5/4/5/4/5 | Clean rollback/context and canonical hash; expiry policy | Barrier duplicate requests and timeout retry; payments/distributed |
| Ordered locks / deadlocks and fan-in | Source FOR UPDATE only; FIN-04 | Medium; 2–4 days | 5/4/5/4/4 | Apply to all account writers; contention tradeoff | A↔B/fan-in/conservation under concurrency; database/platform |
| Money contract / fractional cent and overflow errors | Decimal and two-place rounding, numeric(18,2); FIN-05 | Low–medium; 1–2 days | 4/3/5/5/5 | Explicit single currency and rounding policy | Boundary cases and generated conservation checks; financial backend |
| Double-entry journal / accounting accountability | Statements exist, journals absent; FIN-06 | High; 1–2 weeks | 5/5/5/3/5 | Correct posting first; authoritative-record decision and legacy provenance | Reject unbalanced journal, explain funding counterparty; financial systems |
| Immutable postings / unauthorized modification | No ledger or DB immutable role policy | Medium; 3–5 days after ledger | 5/5/5/3/4 | Migration roles and audited posting routine | Restricted role cannot edit/delete finalized entries; security/database |
| Read-only reconciliation / detect drift | No reconciliation implementation; FIN-08 | Medium; 4–7 days initially | 5/5/5/4/5 | Consistent snapshot/watermark; avoid false alarms during writes | Inject a discrepancy in test DB and produce deterministic report; data reliability |
| Transaction reversals / corrections without erasure | No reversal workflow | Medium; 3–5 days after ledger | 5/5/4/3/5 | Posting uniqueness, ownership, original linkage | Compensating journal preserves original; finance/backend |
| Explicit workflow states / invalid transitions | Transfers only Completed string | Medium; 2–4 days when workflow exists | 4/3/3/3/4 | Add only for real pending/reversal workflow | Reject invalid transitions; backend modeling |
| Leased outbox / crash and multiworker recovery | Worker persists Processing without reclaim; distributed review | Medium; 3–5 days | 5/5/5/4/5 | Lease-owner completion and stable IDs; delivery duplicates remain | Kill after claim, start two workers, recover safely; distributed/SRE |
| Consumer inbox / duplicate effect prevention | No consumer implementation | Medium; 3–5 days when a useful consumer exists | 5/4/4/3/5 | Durable route and transactional consumer side effect | Deliver one message twice, one side effect; distributed |
| Backoff/quarantine/replay / poison messages | Five attempts then Failed, no operator tool | Medium; 2–4 days | 4/4/5/4/5 | Lease worker first; retry must not alter money | Poison payload quarantine and approved replay; SRE |
| Failure injection / unverified recovery | Narrow concurrency tests, no worker fault suite | Medium; 3–5 days | 5/5/5/4/5 | Hook failpoints only in tests, deterministic barriers | Crash across every commit/publish boundary; reliability |
| Shared operation timeline / disconnected metadata | Separate correlation IDs and ignored outbox headers; FIN-07 | Medium; 2–4 days | 4/4/5/4/5 | Stable contracts; bound input and PII | Trace request→streams→outbox→consumer; backend/AI infrastructure |
| Financial metrics / invisible lag and errors | HTTP logs/traces, no business metrics | Medium; 2–4 days | 4/4/4/4/5 | Low cardinality, no account/key labels | See retry/conflict/lease lag metrics in fault test; platform/SRE |
| Correctness dashboard / incident visibility | No dashboard | Medium; 3–5 days | 3/4/3/4/5 | Useful metrics and read-only reconciliation first | Show real fault and recovery signals; operations |
| Contention analysis and reproducible load / no measured performance | Two k6 scripts; results explicitly unmeasured | Medium; 3–5 days | 5/4/5/4/5 | Correctness fixes, unique run IDs, conservation assertions | Report dataset/concurrency/p50/p95/p99/errors/locks; database/scalability |
| Property-based finance tests / rare boundary coverage | Example-based tests only | Medium; 2–3 days | 5/4/4/4/4 | Explicit amount contract; shrink failures | Generated sequences conserve funds and replay equivalence; backend |
| Cloud deployment / reproducibility and operations | Compose and CI, no cloud IaC | High; 1–2 weeks | 4/3/3/3/4 | Secrets/TLS/backups/durable worker first; paid resources need approval | Single-region managed PostgreSQL + container service smoke/restore drill; platform |

## External technical comparison

These are established public patterns, distinct from source findings:

- [PostgreSQL explicit locking](https://www.postgresql.org/docs/16/explicit-locking.html) recommends consistent acquisition ordering to reduce deadlocks. Repository inference: asymmetric source locks justify ordered-lock and reverse-transfer tests; no deadlock was reproduced in this audit.
- [RabbitMQ reliability guidance](https://www.rabbitmq.com/docs/reliability) explains duplicate delivery after uncertain confirmation and consumer deduplication. Repository gap: custom worker has neither a recoverable lease nor a consumer inbox. A broker confirm is not a database-plus-consumer exactly-once guarantee.
- [RabbitMQ confirmation guide](https://www.rabbitmq.com/docs/confirms) distinguishes producer confirmation from consumer acknowledgment. Repository implication: an outbox Processed row is evidence of publisher completion, not downstream financial settlement.
- [Stripe API idempotent requests](https://docs.stripe.com/api/idempotent_requests) describes result replay and parameter comparison for retries. Repository already scopes/hash-checks transfer/deposit requests but lacks deterministic concurrent winner replay and PIX-specific stored outcomes. Its behavior should be explicitly defined; this is a public API comparison, not an assertion about Stripe internals.

## Best portfolio return

Repair transaction boundaries, PIX replay and worker leases before adding features. Then combine an immutable journal with deterministic read-only reconciliation and failure tests. That sequence demonstrates financial reasoning, database consistency and recoverability with a small system. Cloud, dashboard and workflow states should follow concrete operational needs. Real measurements and preserved limitations are stronger evidence than additional architecture labels.

For AWS/Azure later, compare managed PostgreSQL plus a single API container and worker container; evaluate service connectivity, broker durability, least-privilege secrets, TLS, backups and cost. No cloud resource was created or priced, and no provider deployment compatibility was tested.
