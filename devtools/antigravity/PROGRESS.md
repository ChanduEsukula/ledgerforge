# LedgerForge agent progress

- Task: Payment-Reliability Milestone, Model-Independent Investigation, and Azure Deployment Hardening.
- Stage: Completed and verified end-to-end.
- Subagent status: Direct execution only (no subagents used).
- Deliverables & Verification Summary:
  1. **Model-Independent Admin Investigation Endpoint (`src/Banking.Application/Investigations/InvestigationContracts.cs`, `src/Banking.Application/Investigations/TransferInvestigator.cs`, `src/Banking.Api/Controllers/InvestigationsController.cs`):**
     - Implemented `GET /api/v1/investigations/transfers/{transferId}/evidence`, protected by `[Authorize(Policy = "AdminOnly")]`.
     - Queries `IInvestigationEvidenceReader` to aggregate 5 deterministic observation tools (`Payment`, `Delivery`, `Journal`, `Idempotency`, `RiskAssessment`).
     - Generates a deterministic structured summary without external LLM dependencies, distinguishes completed payment from pending/processed outbox delivery, reports operation-local debit/credit balance, lists recommended operator checks (`inspect_worker`, `inspect_broker`, `manual_review`, or `none`), and reports the 5 enforced financial invariants.
     - Enforces authorization: Anonymous requests receive 401 Unauthorized; Customer and Demo tokens receive 403 Forbidden.
  2. **Investigation UI Panel Integration (`frontend/src/App.tsx`, `frontend/src/services/bankingApi.ts`):**
     - Added `TransferEvidenceObservation` and `TransferEvidenceBundle` interfaces to `bankingApi.ts` along with `getTransferEvidence(transferId)`.
     - Added "Inspect Deterministic Evidence" action in `AdminInvestigationPanel` in `App.tsx`, rendering structured summary, recommended operator checks, enforced financial invariants, and individual observation telemetry.
  3. **Journal Existence Wording Correction (`src/Banking.Infrastructure/Risk/PaymentRiskAssessmentService.cs`):**
     - Corrected line 412 from `"balanced journal recorded"` to `"journal recorded"` because the check only queries table existence (`AnyAsync`), not double-entry debit/credit equality.
  4. **Repeatable Payment Reliability Demonstration (`scripts/run-payment-reliability-demo.sh`, `tests/Banking.IntegrationTests/PaymentReliabilityDemonstrationTests.cs`):**
     - Executable bash script `scripts/run-payment-reliability-demo.sh` verifies prerequisites (`dotnet`, `docker`) and executes the demonstration suite (`PaymentReliabilityDemonstrationTests` + `OutboxMessageClaimerTests.should_reject_completion_from_old_lease_owner`).
     - Fails immediately if test run fails or if zero matching tests run (`PASSED_COUNT >= 2`).
     - Verifies:
       - Payment A succeeds ($28.50 from $1,000 -> $971.50).
       - Pre-commit dropped Payment B with new key returns 404 (never collides with Payment A).
       - Post-commit lost-response Payment B commits, client drops HTTP 201 response via `DroppedResponseDelegatingHandler`, recovers exact transfer identity via `Idempotency-Key` reconciliation, and leaves checking balance at $943.00.
       - Replay returns identical outcome; changed payload returns 409 Conflict without double-posting.
       - Outbox claim interruption: Payment B claimed by Worker 1 (`leaseToken1`, retry 1), lease expired, reclaimed by Worker 2 (`leaseToken2`, retry 2). Stale Worker 1 completion is rejected by lease fencing (`MarkProcessedAsync` returns false via `WHERE lease_token = @leaseToken`); active Worker 2 succeeds.
       - Support operator retrieves model-independent deterministic evidence bundle with recommended operator checks (`inspect_worker`, `inspect_broker`).
       - Worker dispatches event to RabbitMQ, processes outbox message within deadline, and creates durable audit receipt.
       - Transport duplicate redelivery is observed arriving at consumer via `ConsumerDeliveryProbe : IConsumeObserver` (`ConsumeCount >= 2`), deduplicated by `DurableInbox`, preserving exactly 1 receipt and untouched balances.
       - Global ledger reconciliation passes trial balance and customer liability reconciliation.
       - Standalone outbox lease fencing verified via `OutboxMessageClaimerTests.should_reject_completion_from_old_lease_owner`.
  5. **Azure Deployment Script Hardening (`deploy/azure/deploy-azure-demo.sh`):**
     - Sanitized `run_cmd` logging with `sanitize_cmd` to redact secrets (`--admin-password`, `pg-conn`, `jwt-key`, `rmq-pass`, `openai-key`) in stdout logs.
     - Added polling wait gate for terminal `Succeeded` status on EF Core migration jobs before deploying API and worker.
     - Replaced invalid Container Apps `--max-replicas 0` in `--stop` with revision deactivation (`az containerapp revision deactivate`).
     - Added documentation and console notices regarding RabbitMQ ephemeral container storage versus managed AMQPS, 7-day PostgreSQL Flexible Server auto-restart, and residual disk storage costs.
  6. **Automated Verification Suite:**
     - Reliability Demonstration Script: `./scripts/run-payment-reliability-demo.sh` -> **2 passed in 14.99s**.
     - .NET Unit Tests: `dotnet test tests/Banking.UnitTests` -> **189 passed, 0 failed**.
     - PostgreSQL Integration Tests: `dotnet test tests/Banking.IntegrationTests` -> **238 passed, 0 failed**.
     - Frontend Production Build: `npm --prefix frontend run build` -> **Clean (0 errors, 0 warnings)**.
     - Playwright Browser Tests: `npm --prefix frontend test` -> **37 passed, 0 failed**.
     - Azure Deployment Script: `bash deploy/azure/deploy-azure-demo.sh --dry-run` and `--check-prereqs` -> **Verified**.

- Remaining Limitations:
  1. *In-Memory Retry Boundary:* In-flight idempotency key and intent state remain in-memory; full page reload or 401 token expiry resets the client session. Cross-reload recovery requires persistent local storage (e.g. IndexedDB).
  2. *Ephemeral RabbitMQ Storage in Demo:* The minimal Azure demo uses an unpersisted `rabbitmq:3-alpine` container to eliminate broker hosting costs. The transactional outbox guarantees database durability, but for HA production, managed AMQPS (e.g. CloudAMQP) is recommended.
  3. *Azure Flexible Server 7-Day Auto-Restart:* Stopped PostgreSQL Flexible Servers automatically restart after 7 days; 32 GiB managed storage charges continue while compute is stopped.

- Five-Minute Interview Walkthrough:
  1. **The Scenario:** A client submits a $28.50 card payment. The server commits the debit and credit in the double-entry journal, saves an idempotency record, and queues an outbox integration event. However, the client's network drops before receiving the HTTP 201 response.
  2. **Authoritative Reconciliation:** The client reconciles using its exact original `Idempotency-Key` (never matching on loose attributes like amount or merchant). The server returns the original transfer outcome. Replaying the exact request is idempotent; submitting a conflicting payload with the same key returns 409 Conflict without double-debiting.
  3. **Worker Interruption:** The background audit worker is paused. The transactional outbox safely retains the pending event in PostgreSQL, ensuring financial settlement is decoupled from asynchronous event delivery.
  4. **Model-Independent Operator Evidence:** An Admin operator accesses `/api/v1/investigations/transfers/{id}/evidence`. Without relying on external LLM availability or quota, the API aggregates read-only observations across payment, delivery, journal, idempotency, and risk tools. It validates operation-local balance, observes the missing audit receipt and pending outbox status, and recommends actionable checks (`inspect_worker`, `inspect_broker`).
  5. **Recovery & Durable Deduplication:** The worker restarts, claims the outbox lease, and dispatches the event. Even if network retransmissions produce duplicate transport messages, the `DurableInbox` handler deduplicates via `(ConsumerName, MessageId)`, guaranteeing exactly one audit receipt and immutable double-entry ledger balance.
