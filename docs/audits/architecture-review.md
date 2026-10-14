# Architecture review

The repository has five runtime projects and three test projects. Source-verified diagrams and transaction sequences are in [current architecture](../architecture/current-architecture.md); proposed incremental boundaries are in [proposed architecture](../architecture/proposed-architecture.md). These documents contain the substantive architecture review rather than repeating it here.

## Assessment

The domain has actual invariants and event replay. Application exposes contracts and command/query records; most business orchestration is implemented in Infrastructure service classes alongside EF and Dapper. CQRS is a read/write technique here, not independently deployed systems. No repository/Unit-of-Work wrapper is necessary: the scoped DbContext and explicit transactions already provide useful mechanics. The observed dependency graph is acyclic; four executed architecture tests validate selected forbidden dependency rules, not every runtime behavior.

The custom PostgreSQL outbox is valuable existing work but needs recoverable leasing and stable identities. Event streams are authoritative for account history while read models serve queries; lack of atomic account status writes and a rebuild/reconciliation path weakens that authority in practice. Redis is provisioned without an active cache/idempotency implementation. Statement rows and completed transfer records are not a double-entry accounting ledger. There is no external PIX settlement integration, inbox consumer, reconciliation engine, reversal workflow or tested cloud deployment.

Keep the modular single-API architecture. Repair transaction ownership and shared writer concurrency, isolate payment posting orchestration just enough for atomic PIX processing, and retain current names because persisted assembly-qualified event types make renaming consequential. After repair, introduce journal posting and read-only reconciliation with an explicit source-of-truth decision. Do not add microservices, Kubernetes, distributed transactions, artificial generic repositories or a second broker.

Evidence and acceptance criteria are in [financial integrity](financial-integrity-report.md), [database](database-review.md), [distributed systems](distributed-systems-review.md), and [roadmap](prioritized-roadmap.md). Current coding decisions and ADR corrections are in [technical decisions](../engineering/technical-decisions.md).
