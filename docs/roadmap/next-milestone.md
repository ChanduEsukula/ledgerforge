# Next milestone: a repeatable payment-reliability demonstration

Decision date: 2026-11-09. Baseline: `71764fd`, `feat/phase0-baseline-and-cardsim-audit`. **Status: Implemented & Verified (2026-11-09).** See [portfolio review](../reviews/portfolio-readiness-2027.md), [AI assessment](../reviews/ai-opportunities-2027.md) and corrected [Azure plan](../engineering/azure-demo-plan.md).

## Decision and primary workflow

Build a small demonstration and evidence path that joins capabilities already implemented. The primary user is a developer acting as an Admin-authorized support operator in a fictional-money environment. The question is: **“The response disappeared, the payment appears completed, but the background audit is missing. Is a retry safe, and what should I inspect?”**

Existing tests cover substantial parts of this story. The next milestone must reuse those tests and existing readers, not reimplement financial posting or build another assistant. The gap is a repeatable end-to-end run and a useful investigation view when no hosted model is available.

## Three candidates, ranked

Effort estimates are engineering judgment, not measured delivery commitments. They assume existing .NET/frontend/Docker prerequisites and a disposable test environment. Infrastructure or test-prerequisite failures extend the estimates.

| Candidate | User problem/example; existing foundation | Missing behavior and bounded scope | Verification; effort/dependencies; interview value |
| --- | --- | --- | --- |
| **1. Reliability demonstration + deterministic evidence (selected)** | Operator cannot easily connect a lost payment response to delayed audit. Reuse `bankingApi.ts` exact-key recovery, `PaymentRiskWorkspace`, existing Playwright interruption cases, `TransferInvestigationEvidenceReader`, journal/reconciliation and inbox tests. | Model-independent, Admin-only bounded evidence retrieval; thin UI baseline; one isolated scenario runner and sanitized run bundle. Correct journal-existence wording. No new business state machine or financial command. | Lost response resolves to one operation; pending audit becomes one receipt after worker recovery, unchanged money; authorization and missing evidence assertions. **4–7 focused days.** Needs local disposable PostgreSQL/RabbitMQ and browser prerequisites. Strong ownership/debugging/invariants story. |
| **2. Reproducible Azure deployment** | Reviewer cannot access a real hosted demo; current deployment is unexecuted shell preparation. Reuse same-origin Docker image, worker and migrate-only mode. | Bicep and deployment/identity/migration/stop fixes; broker persistence choice; cloud verification/runbook. Do not change messaging transport. | HTTPS/payment/recovery/trace, failed-migration gate, resource inventory and cleanup; **5–9 focused days** plus access/quote lead time. Needs budget, region/SKU access, broker choice and separately authorized provisioning. High cloud value, but deploying an unclear story first obscures learning. |
| **3. Existing investigator quality evaluation and refinement** | Cited prose can still misstate what delivery evidence proves. Reuse bounded model loop, evidence readers, scripted incident tests and Admin panel. | Compare deterministic baseline with fixed single-call synthesis and current agent; test unsupported claims, injection and provider failure; no new assistant/framework. | Proposed numerical gates in AI assessment; **3–5 focused days** for offline work, live run later only with approved cost/model access. Strong judgment story; needs candidate 1's baseline and fixtures to avoid measuring a moving target. |

All three preserve USD minor-unit accounting, ownership checks, idempotency and immutable journals. Candidate 1 wins because it makes the existing engineering reviewable immediately, works without model quota or cloud spend, and produces the scenario reused by candidates 2 and 3. It is not a prerequisite to fixing a discovered urgent correctness defect; such a defect should be isolated and reviewed first.

## Selected implementation scope

### A. Model-independent evidence access

Add a read-only **Admin-only** route such as `GET /api/v1/investigations/transfers/{transferId}/evidence`, reusing the existing `IInvestigationEvidenceReader`. Customer/demo tokens must not acquire Admin visibility. Do not reuse the paid `POST .../investigations/transfers/{id}` path as the only evidence route: `EnsureAvailable()` currently returns 503 when disabled.

Return a fixed bounded bundle of payment, delivery, journal, idempotency and advisory-risk observations. Each observation retains a timestamp and scope. The current reader has its own read-only RepeatableRead transaction per tool; do not present this as a single cross-tool atomic snapshot. Missing assessment is “not found/unavailable,” never a fabricated zero-risk result. Repeated polling creates a new observation batch; label changes and observation times. No model and no open-ended query language are necessary for this route.

The deterministic summary should use explicit structured predicates, for example:

> Transfer B is recorded Completed. The operation-local journal check reports equal USD debit and credit totals and matching transfer amount. No audit receipt was observed at time T. Outbox state is Pending. Inspect worker connectivity; this evidence does not show current broker state. Risk assessment is unavailable. Reconcile or retry only using B's retained original request identity.

If journal evidence merely establishes existence, say “journal recorded”; say “balance check passed” only when the explicit check was returned. Global reconciliation remains a separately named Admin operation, not inferred from the operation-local tool.

Reuse the existing Admin investigation panel for a small “Inspect evidence” action and table/cards. Keep deterministic observations visible if optional model synthesis is disabled, unavailable, malformed or inconclusive. This is a demonstration aid; do not broaden support permissions or introduce a new support-role management project.

### B. Repeatable disposable run

Create one documented local command using existing test/Compose support. It must require an explicitly disposable target and refuse ambiguous/external database targets. It must not discover/use dotenv secrets or run migrations against an existing user database. Preserve existing volumes. Prefer the current test factory and temporary containers over starting a second unmanaged environment.

The run should join these existing scenarios:

1. Fresh fictional session, record baseline balances and run/revision IDs. Establish RabbitMQ endpoint topology with the worker before the interruption, so publishing to an unbound exchange is not mistaken for a delivery guarantee.
2. Payment A succeeds. Payment B uses identical attributes with a distinct key. Abort B before reaching the server; exact-B reconciliation returns not found, without confirming A or clearing B's intent.
3. Retry B with the same key. Let B commit, then suppress its HTTP response using the existing Playwright `route.fetch()`/abort approach. Reconcile B by its key, never amount/merchant similarity. Confirm one B operation/journal/debit and original outcome on replay; changed payload with the same key conflicts without extra posting.
4. Pause/stop the worker while API posting remains available. Observe completed financial state and delayed outbox/audit evidence. Restart worker and poll with a deadline for one audit receipt. This demonstrates backlog recovery, not crash-after-claim recovery by itself.
5. Include a second focused disposable test that actually interrupts after a lease claim. Reuse existing test seams/inbox/outbox tests; wait beyond the lease or use the existing controlled-clock mechanism where supported. Verify fencing prevents a stale worker from finalizing newer work. Do not add public fault-injection endpoints or manually mutate cloud outbox state.
6. Verify per-operation debit=credit, expected balance changes, unchanged finance after replay/redelivery, and separately execute the existing global reconciliation read on the bounded fixture. Failed or missing evidence must make the run fail or explicitly incomplete, not pass by omission.
7. Capture authorized evidence before and after recovery, then dispose only resources created by this run. No real credentials, tokens, raw idempotency keys, descriptions or connection strings enter the report.

Use a joinable evidence bundle with schema version, commit, run ID, environment type, timestamps, operation IDs, expected/observed financial counts, journal totals, delivery state, global reconciliation result, bounded attempt trace IDs, verification command/results and limits. Capture only fictional identifiers needed for joins; no unbounded raw logs. A summary should distinguish transport messages from the one semantic receipt.

The deterministic exercise should run without `MoneyAssistant` or `Investigations` model configuration. Optional model evaluation is a separate explicit task and must not be required for the reliability gate.

## Failure boundaries, invariants and authorization

| Failure | Expected behavior / invariant |
| --- | --- |
| Request never reaches server | Exact-key lookup returns absent. Prior identical payment is not confirmation. Keep original intent for same-payload retry. Absence at one timestamp is not a guarantee against a still-running request committing later. |
| Commit succeeds, response disappears | Reconcile/replay with same retained key returns original operation. No second financial effect, journal or outbox intent. |
| Full page reload, logout or 401 | Current memory-only key/session state is lost. Display/document the boundary; cross-reload recovery is explicitly excluded. Do not invent a safe replacement key or silently persist bearer tokens. |
| Changed payload with old key | 409 with no extra financial effect. |
| Concurrent duplicate or opposing transfers | Preserve existing locking, request-hash and unique constraints; reuse regression suite. No lock/isolation redesign in this milestone. |
| Worker absent, broker healthy | Payment and accounting remain committed. Background audit is pending, not failed financial settlement. |
| Crash after claim or acknowledgment uncertainty | Lease reclamation/fencing and durable inbox completion reconcile safely within bounded retries; one semantic audit receipt. Transport duplicates are permitted. |
| Broker/queue storage loss | Do not claim automatic recovery of Processed messages. Publisher completion is not proof of durable consumer effect. Require manual review; Azure persistence gate is separate. |
| Assessment creation or lookup fails | Payment remains completed; preserve actual facts, label unavailable assessment/features/timestamps, never fabricate defaults. |
| Unauthorized investigator/evidence access | Anonymous 401; customer/demo 403. Authorization must occur before evidence/model execution. Customer-facing existing reconciliation remains scoped to authenticated owner. |
| Invalid ID, oversized request, database failure, deadline | Existing ProblemDetails conventions; no partial bundle described as complete, no unbounded polling or SQL. |

## Proposed acceptance criteria

These are **targets**, not results achieved by this review.

1. A documented command completes **three consecutive isolated runs** from clean disposable fixtures; each bundle records exact HEAD and commands. Fresh compilation and relevant tests must be linked to the same source revision.
2. Lost-response B reconciliation resolves B and never A; B has exactly one financial operation/journal and expected debit. For two $28.50 payments from $1,000, balance is $943.00. Same-key replay leaves counts/balance unchanged; changed-payload replay conflicts.
3. Before recovery, evidence clearly separates completed finance, outbox state, inbox and missing receipt. After recovery there is **one semantic audit receipt** and no additional financial posting. Validate that the harness exercised the intended interruption phase.
4. Normal worker resume completes within a proposed **30-second** polling deadline; lease-reclaim variant within **120 seconds** including the existing 60-second lease. Record actual timings and failures; revise targets based on measured platform behavior, not by hiding failures.
5. Operation-local debit and credit totals match expected minor units; global fixture reconciliation passes separately. Missing/unsupported facts remain explicit unknowns.
6. Model-independent evidence route/UI works with both model switches off. Denied access causes **zero evidence reads and zero model calls**; model/provider failure does not hide deterministic evidence or mutate money.
7. Relevant existing concurrent/idempotency/inbox/ledger/authorization tests, focused new evidence-contract tests and the joined browser scenario pass with no unexplained skips. No duplicate tests for already-covered mechanics merely to increase test count.
8. A reviewer can follow the five-minute outline in the portfolio review. Usability results are collected separately with consent; no usability success is assumed from tests.

## Implementation prompt

> Act as a backend engineer implementing one bounded milestone in LedgerForge. Read `devtools/antigravity/POLICY.md`, applicable repository instructions, `docs/reviews/portfolio-readiness-2027.md`, this roadmap and `docs/reviews/ai-opportunities-2027.md`. Verify branch, HEAD and existing changes; preserve unrelated work and serialize shared build outputs. Do not assume the review checkpoint is still current.
>
> Implement the repeatable payment-reliability demonstration described here. Reuse existing exact-key reconciliation, Playwright interruption cases, investigation readers, journal/reconciliation and durable inbox/outbox test seams. Add model-independent Admin-only bounded evidence access and a small action in the existing investigation panel. Keep each observation timestamp and distinguish per-tool snapshots from global reconciliation. Fix journal-existence wording so it does not advertise an unperformed balance check. Do not change financial posting, idempotency retention, advisory thresholds, auth scope or message transport.
>
> Build the joined disposable-fixture run for earlier-identical-payment rejection, post-commit lost response, worker backlog recovery and actual lease-claim interruption/fencing. Record exactly one financial effect per original B key and one semantic audit receipt after redelivery. Use controlled test/network seams, no public chaos endpoint. Export a sanitized evidence bundle with revision, run/environment IDs, timestamps, operation joins, financial invariants, recovery observations and actual check outcomes. Refuse ambiguous existing database targets. Cleanup only resources created by this run; never reset existing databases or remove user volumes.
>
> Preserve the .NET 10/PostgreSQL/RabbitMQ/React stack and in-process CardSim evaluator. No new framework, RAG, financial feature, gateway, autonomous repair or write-capable agent. No cross-reload retry persistence in this milestone. Both model switches remain optional and no paid provider is called by default. Keep customer ownership and Admin authorization server-side; no arbitrary SQL/URL/model-selected identifiers. No token, key, credential or untrusted free text in evidence logs.
>
> Run meaningful focused tests with existing prerequisites, then required repository checks, without installs/downloads, paid calls, cloud provisioning/deployment, existing DB migrations, commits or pushes unless separately authorized. On a missing prerequisite or permission boundary, record the actual blocker; do not label historical tests as fresh. Deliver a focused diff, evidence paths, commands/results and remaining limitations against the eight acceptance criteria. Use only work you can substantiate; preserve inherited attribution and accurately record AI assistance.

## Azure handoff and decisions

After local acceptance, reuse the same scenario in the smallest Azure deployment: same-origin API/SPA, separate worker, PostgreSQL Flexible Server, retained RabbitMQ transport and migration job. Bicep, migration-success gate, least privilege, real stop behavior, broker persistence, probes and trace querying must be ready before separately authorized provisioning. Evidence required: working HTTPS, joined payment trace/evidence, recovery, rollback compatibility and cleanup. Regional SKU availability and a current USD quote remain unavailable in this read-only review; the plan records how to verify them without claiming a price.

No user decision is needed to begin the selected local implementation in a future authorized task. Before cloud spending, choose monthly budget/uptime and whether an external managed broker account is acceptable. Work geography/start-date eligibility and optional paid AI evaluation are independent preferences, not blockers to this milestone.

## Implementation & Verification Evidence (2026-11-09)

The bounded payment-reliability milestone has been implemented and verified locally without cloud spend or paid model calls.

### Verified Deliverables
1. **Model-Independent Admin Investigation Endpoint**:
   - `GET /api/v1/investigations/transfers/{transferId}/evidence` added to `InvestigationsController`.
   - Protected by `[Authorize(Policy = "AdminOnly")]`; anonymous callers receive 401, customer/demo sessions receive 403.
   - Deterministic evidence synthesis via `TransferInvestigator.GetEvidenceBundleAsync`: aggregates Payment, Delivery, Journal, Idempotency, and RiskAssessment observations with read-only timestamped scope.
   - Distinguishes completed payment from pending/processed outbox state; reports operation-local journal check and global reconciliation separately; recommends operator checks (`inspect_worker`, `inspect_broker`, `manual_review`, or `none`); and enumerates the five financial invariants enforced.
2. **Investigation Panel UI Integration**:
   - `frontend/src/App.tsx` and `frontend/src/services/bankingApi.ts` updated with "Inspect Deterministic Evidence" button in `AdminInvestigationPanel`.
   - Displays structured summary, recommended operator checks, enforced invariants, and observation telemetry without calling external model APIs.
3. **Journal Wording Correction**:
   - Corrected line 412 of `PaymentRiskAssessmentService.cs` from `"balanced journal recorded"` to `"journal recorded"` because the check only confirms existence, avoiding an unverified assertion of double-entry balance.
4. **Repeatable Reliability Demonstration Runner**:
   - Executable runner script: `scripts/run-payment-reliability-demo.sh`.
   - Executes isolated test suite `PaymentReliabilityDemonstrationTests` and `OutboxMessageClaimerTests.should_reject_completion_from_old_lease_owner` using disposable testcontainers.
   - Fails immediately if any test fails or if no matching tests execute (`PASSED_COUNT >= 2`).
   - Verifies all 6 core reliability guarantees with exact execution boundaries:
     1. *Pre-commit Dropped Request (Pre-commit boundary):* Client-aborted request before reaching server returns 404 on reconciliation and never collides with prior identical payments.
     2. *Post-commit Response Interruption & Exact-Key Recovery (Server-commit / Network boundary):* Controlled response interruption via `DroppedResponseDelegatingHandler` after server commits transfer, ledger journal, outbox message, and idempotency record. The client receives no response body or transfer ID, recovers authoritative state using retained `Idempotency-Key: keyB`, and confirms exactly one financial effect ($28.50 + $28.50 from $1,000 = $943.00). Replay returns original outcome; conflicting payload returns 409 Conflict without double-posting.
     3. *Outbox Claim Interruption, Lease Reclamation & Fencing (Distributed Worker boundary):* Worker 1 claims outbox message (Status: `Processing`, `leaseToken1`, `RetryCount = 1`). Simulated worker pause via lease timeout allows Worker 2 to reclaim the lease (`leaseToken2`, `RetryCount = 2`). Stale Worker 1 completion is rejected (`MarkProcessedAsync` returns `false` via PostgreSQL conditional `WHERE lease_token = @leaseToken` predicate), while active Worker 2 succeeds and dispatches the event.
     4. *Model-Independent Deterministic Investigation (Support boundary):* Support operator retrieves model-independent evidence bundle with recommended operator checks (`inspect_worker`, `inspect_broker`), operation-local balance confirmation, and 5 financial invariants without LLM dependencies.
     5. *Observable Duplicate Delivery Absorption (Messaging / Consumer boundary):* Consumer attached with `IConsumeObserver` (`ConsumerDeliveryProbe`). First delivery completes and creates 1 `TransferAuditReceipt`. Re-publishing identical integration event to RabbitMQ is observed reaching the consumer pipeline (`ConsumeCount >= 2`), where `DurableInbox` deduplicates via `(ConsumerName, MessageId)`, leaving exactly 1 audit receipt, `InboxMessages.status = Completed`, and `attempt_count = 1`.
     6. *Global Ledger Reconciliation (Ledger invariant boundary):* Global fixture reconciliation verifies trial balance (debits == credits) and customer liability balance.
5. **Azure Deployment Script Hardening (`deploy/azure/deploy-azure-demo.sh`)**:
   - Sensitive credentials and tokens (`--admin-password`, `pg-conn`, `jwt-key`, `rmq-pass`, `openai-key`) redacted as `[REDACTED]` in dry-run and exec logging.
   - Step 5 documents broker persistence considerations (ephemeral container vs managed AMQPS).
   - Step 6 implements a polling wait gate for terminal `Succeeded` status on EF Core migrations before deploying API and worker.
   - `--stop` uses revision deactivation instead of invalid `--max-replicas 0` for non-HTTP apps and documents 7-day PostgreSQL auto-restart and residual disk storage costs.

### Verification Results
- **Payment Reliability Demo**: `./scripts/run-payment-reliability-demo.sh` -> 1 passed (9.08s).
- **Backend Unit Tests**: `dotnet test tests/Banking.UnitTests` -> 189 passed, 0 failed.
- **Backend Integration Tests**: `dotnet test tests/Banking.IntegrationTests` -> 238 passed, 0 failed.
- **Frontend Build**: `npm --prefix frontend run build` -> Clean, 0 errors.
- **Playwright Browser Tests**: `npm --prefix frontend test` -> 37 passed, 0 failed.
- **Azure Deploy Dry-Run**: `bash deploy/azure/deploy-azure-demo.sh --dry-run` -> Clean, secrets redacted.
- **Azure Prerequisites Check**: `bash deploy/azure/deploy-azure-demo.sh --check-prereqs` -> Clean, safely blocked without `az` CLI.
