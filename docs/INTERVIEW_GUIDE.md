# LedgerForge — Technical Interview Guide (Stripe & Microsoft 2027–2028)

**Target Roles:** Software Engineer (Backend / Full-Stack / Distributed Systems) & AI/ML / Agentic AI Engineer  
**Target Companies:** Stripe, Microsoft, Google, and top-tier fintech/cloud engineering organizations

---

## 1. Reproducible Engineering Demonstrations (Live Interview Commands)

Run any of these live in a technical interview to prove every claim with executable tests against real PostgreSQL 16, RabbitMQ 3, and Python ML:

| Demonstration | Command | What It Proves |
|---|---|---|
| **Idempotent Transfers & Conflict Rejection** | `dotnet test tests/Banking.IntegrationTests --filter "TransfersApiTests\|PixIdempotencyTests"` | Identical `Idempotency-Key` + payload replays safely; conflicting payload returns `409 Conflict`. |
| **Double-Entry Balancing & Immutability Triggers** | `dotnet test tests/Banking.IntegrationTests --filter "LedgerIntegrityTests\|CoreLedgerWorkflowTests"` | `Σ Debits = Σ Credits` in minor units; PostgreSQL triggers reject `UPDATE`/`DELETE` on journals; reversals post compensating entries. |
| **Concurrent Withdrawals & Deadlock Prevention** | `dotnet test tests/Banking.IntegrationTests --filter "ConcurrentTransfersTests\|AccountAtomicityTests"` | Deterministic `FOR UPDATE` locking by `AccountId` prevents deadlocks and overdrafts under parallel contention. |
| **Repeatable-Read Reconciliation** | `dotnet test tests/Banking.IntegrationTests --filter "LedgerReadAndReconciliationTests"` | Consistent `REPEATABLE READ` snapshot verifies trial balance and event-store/read-model parity. |
| **Outbox, Broker Outage & Durable Inbox Recovery** | `dotnet test tests/Banking.IntegrationTests --filter "PaymentReliabilityDemonstrationTests\|DurableInboxTests\|OutboxRabbitMqDeliveryTests"` | Broker outage leaves ledger unaffected; outbox lease fencing + inbox `(ConsumerName, MessageId)` PK prevent duplicate audit receipts. |
| **Fraud ML, Calibration, SHAP & Fail-Closed Integrity** | `python3 -m pytest ml/tests -v` | Chronological splits, zero leakage, validation permutation importance, per-model SHAP, calibrated thresholds, SHA-256 tamper rejection. |
| **End-to-End Browser & Double-Entry UI** | `cd frontend && npx playwright test` | Real disposable PG-backed API driving React SPA, idempotency retry, Risk AI, and live journal inspector. |
| **Azure Bicep & CI/CD Policy Gate** | `az bicep build --file infra/azure/main.bicep --stdout > /dev/null && python3 deploy/azure/validate-offline.py` | Validated Azure Container Apps Consumption IaC, scale-to-zero probes, and pre-publish Trivy/GHCR policy. |

---

## 2. Stripe-Focused Technical Interview Questions (16 Q&As)

### Q1. How do you guarantee that a network retry never double-charges or double-transfers an account?
**Answer:** Every financial write (`POST /api/v1/deposits`, `/transfers`, `/reversals`, `/pix/payments`) requires an `Idempotency-Key` header. Inside the PostgreSQL transaction, `IdempotencyLocks.cs` acquires a transaction-scoped `pg_advisory_xact_lock` on the hashed `(scope, key)` and checks `idempotency_records`. We hash the canonical request payload with SHA-256: if the key exists with the same hash, we replay the stored response without touching balances; if the hash differs, we reject with `409 Conflict`. Because the lock is transaction-scoped (`pg_advisory_xact_lock`), it is also 100% safe under Neon PgBouncer transaction pooling.

### Q2. Why did you implement double-entry accounting instead of simply updating a `balance` column?
**Answer:** Updating a single `balance` column loses accounting conservation and makes silent drift impossible to detect. In LedgerForge (`JournalEntry.Create`, `LedgerPoster.cs`), every financial movement writes an immutable `journal_entries` row and balanced `journal_postings` rows where `Σ Debits == Σ Credits` in integer minor units (`UsdMinorUnits`, eliminating IEEE-754 rounding errors). PostgreSQL `BEFORE UPDATE OR DELETE` triggers (`20261019185948_AddDoubleEntryLedger.cs`) enforce append-only immutability at the DB layer, and `accounts_read_model` is reconciled against the journal and event store.

### Q3. How do you prevent deadlocks when Account A transfers to Account B at the exact same millisecond B transfers to A?
**Answer:** `AccountLocks.cs` sorts the involved `AccountId` GUIDs deterministically before executing `SELECT ... FOR UPDATE`. Both transactions acquire locks in the identical canonical order (`min(A, B)` then `max(A, B)`), making circular wait impossible. Verified under contention in `ConcurrentTransfersTests.cs`.

### Q4. Why did you explicitly NOT enable EF Core `EnableRetryOnFailure` on financial writes?
**Answer:** Blindly retrying a database write after a network timeout is dangerous in financial systems: if PostgreSQL committed the transaction right before the socket dropped, an automatic retry without idempotency awareness can cause double posting or break explicit `BeginTransactionAsync` boundaries. Instead, `PostgresConnectionResilience.ExecuteReadWithColdStartRetryAsync` applies bounded retries **only** to strictly read-only `AsNoTracking()` queries (e.g., `AccountService.GetAccountsAsync`), while financial writes fail fast and rely on client-supplied `Idempotency-Key` replay.

### Q5. How do you handle a transfer reversal without violating journal immutability?
**Answer:** `TransferReversalService` never updates or deletes the original `journal_entries` or `journal_postings` rows (PostgreSQL triggers block that anyway). Instead, it posts a new compensating `JournalEntry` with inverted debit/credit legs linked to the original transfer via an immutable `transfer_reversals` record guarded by a unique constraint (`transfer_reversal_structure_guard`), preventing double-reversals.

### Q6. Explain your transactional outbox implementation and how you prevent two worker instances from publishing the same event concurrently.
**Answer:** Financial services stage `OutboxMessageRecord` rows via `OutboxWriter.cs` inside the **same** PostgreSQL transaction as the ledger commit (eliminating dual-write inconsistency). `OutboxMessageClaimer.cs` claims pending work using `SELECT ... FOR UPDATE SKIP LOCKED` and stamps a 60-second `lease_token` and `lease_expires_at`. Only the worker holding the matching `lease_token` can mark the row `Processed` (`OutboxMessageCompletion.cs`), fencing off stalled workers whose lease expired.

### Q7. What happens if RabbitMQ goes down in the middle of peak traffic?
**Answer:** Zero financial impact. `Banking.Api` has **no runtime dependency on RabbitMQ** (we even removed unused MassTransit packages from `Banking.Infrastructure`). Deposits, transfers, and journal commits succeed normally while outbox rows queue durably in PostgreSQL. When RabbitMQ recovers, `OutboxPublisherWorker` drains the backlog using exponential backoff. Demonstrated end-to-end in `PaymentReliabilityDemonstrationTests.cs` (`StopBrokerAsync` → transfers commit → `StartBrokerAsync` → outbox drains).

### Q8. Because the outbox guarantees at-least-once delivery, how do consumers achieve idempotent processing?
**Answer:** `DurableInbox.cs` implements a two-phase durable inbox: it inserts `(ConsumerName, MessageId)` into `inbox_messages` using `INSERT ... ON CONFLICT DO NOTHING` with `clock_timestamp()` lease fencing and `SET LOCAL` timeouts (`lock_timeout=5s`, `statement_timeout=20s`), and writes a semantic receipt (`transfer_audit_receipts`) keyed by the business operation ID. Even if RabbitMQ redelivers a message or a new `MessageId` arrives for the same transfer, duplicate side effects are prevented (`DurableInboxTests.cs`).

### Q9. How does your reconciliation engine avoid reading torn balances during live traffic?
**Answer:** `LedgerQueryService.VerifyReconciliationAsync` and `ReconciliationHistoryService` execute inside a PostgreSQL `IsolationLevel.RepeatableRead` transaction (`LOCK TABLE reconciliation_runs IN EXCLUSIVE MODE` for persisted runs). Every query in the reconciliation sees a single consistent MVCC snapshot, verifying zero trial balance sum, clearing-asset vs. customer-liability conservation, and event-store/read-model parity without blocking normal `ReadCommitted` customer writes.

### Q10. How did you prevent outbox pruning in `$0` worker-less demo mode from compromising eventual delivery?
**Answer:** In `DemoSessionService.cs`, pruning is opt-in (`Demo:PruneExpiredPendingOutboxHours`, set to `0` whenever `deployWorker=true`) and strictly restricted using PostgreSQL JSONB field extraction (`om.payload ->> 'accountId'`, `'sourceAccountId'`, `'destinationAccountId'`) joined against expired `demo_sessions` (`expires_at < cutoff`). Non-demo customer or admin outbox rows can never be pruned, and ledger tables are never touched (`DemoSessionTests.cs`).

### Q11. Why is fraud scoring strictly post-transaction and fail-open in LedgerForge?
**Answer:** Payment availability must not be held hostage by a cold-starting Python ML container or third-party LLM. `PaymentRiskAssessmentService` commits the double-entry ledger transfer first, then evaluates risk asynchronously/advisory (`is_advisory_only: true`, `authoritative_accounting_impact: "NONE"`). If the ML service times out (`504`) or is unreachable (`503`), `MlProxyClient` fails open and records the unavailability without rolling back or blocking settlement.

### Q12. How do you prevent data leakage in your PaySim and CardSim fraud ML pipelines?
**Answer:** Two hard guards: (1) Feature-level leakage guards (`features.py:98-120`) raise `FeatureLeakageError` if post-outcome columns (`isFraud`, `isFlaggedFraud`, `newbalanceOrig`, `newbalanceDest`) enter scoring; (2) Chronological splits (`splits.py`, `cardsim/splits.py`) enforce strict temporal non-overlap (`max(train.t) < min(cal.t) < min(val.t) < min(test.t)`), and velocity features (`cardsim/features.py`) strictly compute causal history (`t' < t`).

### Q13. Why do you calibrate fraud probabilities instead of using raw tree scores, and what are your actual synthetic evaluation numbers?
**Answer:** Tree ensembles like `HistGradientBoostingClassifier` with `class_weight='balanced'` produce uncalibrated pseudo-probabilities that over-predict rare fraud events. We fit post-hoc Platt sigmoid calibration (`CalibratedCardSimPredictor`) on a dedicated chronological calibration fold (15%) and tune operating thresholds strictly on the validation fold (15%, never on test). On the reproducible synthetic CardSim stream (`seed=42`, `n_payers=1000`, `n_days=60`, `59,754` total transactions, `8,964` held-out test rows with `90` fraud positives at `1.0%` prevalence):
- **HistGradientBoosting (Primary):** `PR-AUC = 0.754` (95% bootstrap CI `[0.679, 0.823]`), `ROC-AUC = 0.995`, `Precision = 0.698`, `Recall = 0.667` @ `threshold = 0.46`, `Brier = 0.0049`, `ECE = 0.0031`.
- **Random Forest:** `PR-AUC = 0.601` (`[0.515, 0.690]`), `Brier = 0.0064`, `ECE = 0.0034`.
- **Logistic Regression:** `PR-AUC = 0.280` (`[0.206, 0.384]`), `Brier = 0.0091`, `ECE = 0.0026`.
- **Deterministic Rule Baseline:** `PR-AUC = 0.207` (`[0.151, 0.291]`), `Brier = 0.0540`, `ECE = 0.1496`.
*Explicit Limitation:* CardSim is a synthetic simulator, not real banking data; these metrics demonstrate methodological rigor (chronological splits, leakage prevention, calibration, uncertainty intervals), **not** real-world fraud detection efficacy.

### Q14. How do you guarantee bit-exact parity between offline Python training and in-process C# inference?
**Answer:** `CardSimJsonModelEvaluator.cs` loads an embedded 491 KB JSON export (`cardsim_hgb_baseline_sigmoid_v1.json`) of the trained HistGradientBoosting trees + Platt sigmoid parameters. `ml/tests/test_cardsim_artifact_inference.py` verifies SHA-256 integrity and bit-exact numerical parity between the portable JSON artifact and the sklearn `.joblib` model.

### Q15. How do you protect against compromised or mismatched ML model artifacts in production?
**Answer:** `ml/src/ledgerforge_ml/service/registry.py` verifies every `.joblib` file against `artifacts/manifest.json` using constant-time `hmac.compare_digest` SHA-256 checks **before** calling `joblib.load()` (mitigating pickle deserialization tampering). In `LEDGERFORGE_ML_ENV=production`, missing or tampered artifacts fail closed immediately instead of retraining on startup, and `ml/Dockerfile` pins `torch==2.15.0`, `pydantic==2.13.3`, `scikit-learn==1.8.0`, `joblib==1.5.2`, and `shap==0.54.1`.

### Q16. How do you mitigate prompt injection and tool misuse in the AI Money Assistant and Transfer Investigator, and what are the real limits of those defenses?
**Answer:** Both OpenAI Responses API clients (`OpenAiMoneyAssistantModel.cs`, `OpenAiInvestigationModel.cs`) are strictly **read-only advisory tools** — they have zero tools capable of mutating balances, approving transfers, or altering ledger records (deterministic application code controls all money movement). Mitigations include: `<untrusted_*>` XML delimiters, strict JSON schema outputs (`strict: true`), server-side JWT customer/transfer scoping, `RepeatableRead` + `SET TRANSACTION READ ONLY` database evidence readers, `store: false`, bounded turns/calls (`MaxTurns=6`, `MaxCalls=8`, `MaxOutputTokens=1200`), deterministic fallback on risk explanations, and outcome/trajectory unit evaluation suites (`MoneyAssistantEvaluationSuiteTests.cs`, `InvestigationIncidentEvaluationTests.cs`).
*Honest Security Boundary:* Prompt delimiters reduce injection risk but **do not guarantee immunity** against every prompt injection attack; the real security boundary is that the LLM has **no write tools**, **no cross-tenant DB access**, and is **disabled by default in cloud (`Enabled=false`)**.

---

## 3. Microsoft-Focused Technical Interview Questions (16 Q&As)

### Q17. How do you enforce Clean Architecture boundaries in your .NET 10 solution so they don't erode over time?
**Answer:** `tests/Banking.ArchitectureTests/CleanArchitectureTests.cs` runs automated reflection/dependency assertions in CI verifying that `Banking.Domain` has zero references to EF Core, ASP.NET Core, or Infrastructure, and `Banking.Application` never depends on `Banking.Infrastructure` or `Banking.Api`. Any accidental boundary violation breaks the build in ~100ms.

### Q18. Why did you choose Azure Container Apps (Consumption) over AKS or Azure App Service?
**Answer:** AKS imposes $70–$150+/mo in node-pool overhead plus Kubernetes upgrade/CNI maintenance. App Service bills per-hour even at zero traffic. ACA Consumption gives serverless Kubernetes-backed Envoy ingress, KEDA scale-to-zero (`minReplicas: 0`), internal-only service-to-service networking (`ledgerforge-ml`), manual one-shot jobs (`ledgerforge-migrate`), and a permanent monthly free grant (`180k vCPU-s`, `360k GiB-s`, `2M HTTP reqs`).

### Q19. Why did you choose Neon PostgreSQL over Azure Database for PostgreSQL Flexible Server?
**Answer:** Azure PostgreSQL Flexible Server (`Standard_B1ms`) bills ~$3.68/mo for 32 GiB SSD + ~$0.50/mo Private DNS even while stopped, **and** Azure automatically restarts stopped servers after 7 days (~$16–$20/mo). Neon Free provides PostgreSQL 16 with automatic 5-minute scale-to-zero (`100 CU-h/mo`, `1 GB` storage, `$0/mo`), while our Bicep (`databaseMode = 'external-neon' | 'azure-postgres'`) retains full Azure-native VNet + Private DNS parity as an option.

### Q20. What subtle cloud-cost trap did you catch with health probes and background workers on Neon + ACA?
**Answer:** Initially, `ledgerforge-worker` ran 24/7 (`minReplicas: 1`) polling PostgreSQL every 5 seconds, and `ledgerforge-api`'s ACA `Readiness` probe hit `/health/ready` (`CanConnectAsync`) every 5 seconds. Together, they prevented Neon's 5-minute auto-suspend (burning ~180 CU-h/mo > 100 CU-h Free cap) and exceeded ACA's 180k vCPU-s free grant. We fixed both by making `deployWorker=false` by default and moving `/health/ready` to the **Startup** probe (verifying DB connectivity once on boot/rollout) while `Liveness`/`Readiness` hit `/health/live`.

### Q21. How do you safely run EF Core database migrations in Azure without letting web containers execute DDL?
**Answer:** Runtime containers set `Database__ApplyMigrationsOnStartup=false` and connect using the least-privilege DML role `ledgerforge_runtime` (`deploy/neon/bootstrap-roles.sql`). CI/CD deploys a manual ACA Job (`ledgerforge-migrate`) configured with the direct DDL connection (`neondb_owner`) and runs `dotnet Banking.Api.dll --migrate-only`. `deploy/azure/migration-gate.sh` polls the exact job execution and fails closed unless terminal status is `Succeeded`.

### Q22. How does your ASP.NET Core `ForwardedHeaders` configuration prevent IP spoofing behind Azure Container Apps?
**Answer:** We never clear `KnownProxies`/`KnownIPNetworks` to `0.0.0.0/0`. `ForwardedHeadersConfiguration.cs` enforces `ForwardLimit=1`, rejects `/0` wildcard CIDRs fail-closed, and trusts only private RFC1918/RFC6598 subnets (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `100.64.0.0/10`, `fc00::/7`) when `TrustPrivateNetworkProxies=true` in ACA. Verified by `ForwardedHeadersConfigurationTests.cs` against both direct public spoofing and chained `X-Forwarded-For` headers.

### Q23. How does your CI/CD pipeline achieve passwordless Azure authentication, RG-scoped least privilege, and supply-chain security?
**Answer:** `.github/workflows/azure-deploy.yml` uses GitHub Actions OIDC (`azure/login@v2`, `id-token: write`) backed by a **User-Assigned Managed Identity** (`ledgerforge-github-deploy`, bypassing university Entra app-registration restrictions) with `Contributor` scoped strictly to `rg-ledgerforge-prod` (no subscription-wide write rights; workflow verifies the existing RG read-only via `az group show` and passes all workflow inputs via `env:` variables). Images are built locally, scanned with blocking `aquasecurity/trivy-action` (`CRITICAL,HIGH`) **before** pushing to GHCR, and deployed using immutable `@sha256:...` digests.

### Q24. Explain your JWT, password hashing, and refresh token rotation design in ASP.NET Core.
**Answer:** Passwords use PBKDF2-HMAC-SHA256 (100k iterations, 16-byte random salt, constant-time `FixedTimeEquals`). `JwtOptionsValidator` fails fast on startup if `Jwt:SigningKey` is missing, <32 bytes, or contains placeholder text. Refresh tokens are SHA-256 hashed at rest and rotated atomically inside a `ReadCommitted` transaction via `ExecuteUpdateAsync` (`RevokedOn == null && ExpiresOn > now`), preventing token replay races (`RefreshTokenRotationTests.cs`).

### Q25. How do you allow Admin authentication in public Demo mode without opening a public authorization bypass?
**Answer:** `Demo:AllowAdminLogin` is opt-in. When enabled alongside `Demo:Enabled=true`, `DemoSessionFilter` still blocks `POST /api/v1/auth/register` (`401`) and blocks demo visitors (`403`) on all auth routes, while `AuthService` rejects all non-`Admin` credentials before minting any token. `AuthController` is guarded by a dedicated `AuthLimiter` (`10 req/min/IP`).

### Q26. How did you handle Npgsql compatibility with Neon's `postgresql://` URIs and PgBouncer transaction pooling?
**Answer:** `PostgresConnectionResilience.cs` parses both `postgresql://` URIs (with URL-decoded special-character passwords and query params like `sslmode=verify-full`, `channel_binding=require`, `options`) and ADO.NET key-value strings without leaking credentials in exception messages. For `-pooler.` hosts, it sets `NoResetOnClose=true` and `MaxAutoPrepare=0`; we verified zero runtime code mutates PostgreSQL session state.

### Q27. How is OpenTelemetry observability wired without blowing past Azure Log Analytics' free tier?
**Answer:** Both `Banking.Api` and `Banking.Worker` emit structured JSON logs (`Serilog` / `JsonConsole`) enriched with `CorrelationId`, `RequestId`, `OperationId`, `TraceId`, and sanitized route templates (never logging raw account IDs or secrets). In Azure Bicep, `Observability__EnableConsoleExporter=false` suppresses raw span dumps, and Log Analytics sets `dailyQuotaGb: 0.1` (~3 GB/mo max, safely inside the 5 GB/mo free grant), with optional `OTEL_EXPORTER_OTLP_ENDPOINT` support.

### Q28. How does `Banking.Api` integrate with the internal Python FastAPI ML service safely?
**Answer:** `MlProxyController` requires JWT `[Authorize]`, applies `MlProxyLimiter` (`30 req/min/user`), caps payloads at `32 KB`, and proxies only 3 allow-listed paths via typed `HttpClient` (`MlProxyClient`). `MlProxyClient` injects `X-API-Key` over ACA's internal-only Envoy HTTPS (`external: false`), retries transient `502/503/504` scale-to-zero cold starts up to 2 times, and fails open without affecting core banking.

### Q29. Why do you serve the React SPA from `Banking.Api/wwwroot` instead of a separate frontend server?
**Answer:** `src/Banking.Api/Dockerfile` uses a multi-stage build (`node:22-alpine` → `dotnet/sdk:10.0` → `dotnet/aspnet:10.0`, non-root `$APP_UID`) copying Vite's `dist/` into `./wwwroot`. Single-origin serving eliminates CORS preflight overhead, simplifies relative `/api/v1/*` calls, and costs `$0/mo`, while `applications.bicep` retains optional Azure Static Web Apps (`Free` SKU) if split-origin CDN hosting is ever needed.

### Q30. What ML engineering bugs did your own audit catch and fix before v1.0?
**Answer:** Four concrete defects: (1) `train_and_export_artifacts.py` fell back to hardcoded rule weights for `HistGradientBoostingClassifier` because it lacks `.feature_importances_` — replaced with real validation-fold `permutation_importance`; (2) `registry.py` fell back to HGB's SHAP explainer for other models — replaced with per-model explainers; (3) inference hardcoded `threshold=0.50` — replaced with calibrated model-specific thresholds; (4) `payer_prior_tx_count_24h` was silently dropped — now explicitly surfaced in `ignored_optional_features` alongside `features_used`.

### Q31. How does your testing pyramid validate both financial invariants and browser UX without flakiness?
**Answer:** Five layers: 224 fast .NET unit tests (~1s), 5 Clean Architecture boundary tests (~100ms), 274 Testcontainers integration tests against real PostgreSQL 16 / RabbitMQ 3 / Redis 7, 144 Python ML tests (including adversarial tamper/leakage checks), and 68 Playwright E2E browser tests running against a disposable PostgreSQL-backed Kestrel API (`BackendHost`).

### Q32. What would you change first if LedgerForge scaled from a student portfolio to 10,000 TPS in production?
**Answer:** (1) Move from Neon Free to dedicated HA PostgreSQL (or CockroachDB/Citus sharded by account/tenant) with read replicas for statements and reconciliation; (2) decouple outbox polling via PostgreSQL logical replication (Debezium/CDC) into Kafka/Azure Event Hubs instead of 5-second `SKIP LOCKED` polling; (3) export ONNX/Triton ML models with GPU/batching and a Redis/Feast online feature store for real-time velocity features (`payer_prior_tx_count_24h`); (4) add Azure Front Door + WAF and Key Vault HSM-backed signing keys with JWKS rotation.
