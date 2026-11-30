# LedgerForge Intelligence — Technical Interview Preparation Guide

**Author:** Chandu Esukula  
**Degree:** Master of Science in Computer Science (Graduation: December 2027)  
**Target Roles:** Software Engineer, AI Engineer, Machine Learning Engineer, Payments & Distributed Systems Engineer  
**Companies:** Microsoft, Stripe, and Peer Technology Organizations  
**Repository:** `https://github.com/ChanduEsukula/ledgerforge`

---

## Part 1: Distributed Systems, Banking Architecture & .NET 10

### 1. How does LedgerForge guarantee financial correctness in a distributed environment?
**Answer:** LedgerForge enforces three foundational invariants:
1. **Double-Entry Bookkeeping:** Every monetary transaction produces balanced debit and credit postings in integer minor units (USD cents) stored in `journal_postings`. Floating-point numbers are prohibited. Every journal entry satisfies $\sum \text{Debits} = \sum \text{Credits}$.
2. **Event Sourcing with Optimistic Concurrency:** Financial accounts are event-sourced aggregates. Every balance change appends an immutable domain event (`AccountDebited`, `AccountCredited`, `MoneyDeposited`) to `event_store`. Each append asserts expected event stream version; concurrent writes with stale versions fail immediately.
3. **Ordered Account Locking:** When executing transfers across two accounts, PostgreSQL row locks are acquired in strictly ascending GUID order (`var (first, second) = idA.CompareTo(idB) < 0 ? (idA, idB) : (idB, idA)`). This mathematically eliminates distributed database deadlocks.

---

### 2. What is the Transactional Outbox Pattern, and why is it necessary?
**Answer:** In microservices and distributed systems, updating a database and publishing a message to a broker across two separate network calls is a **dual-write hazard**. If the database commits but the network or broker drops, the message is lost. If the broker accepts the message but the database rolls back, downstream consumers process phantom transactions.

LedgerForge solves this by inserting the integration event into the `outbox_messages` table in the **exact same PostgreSQL ACID transaction** as the financial transfer and journal entries. An independent background worker (`OutboxPublisherWorker`) polls pending rows using `FOR UPDATE SKIP LOCKED`, dispatches them to RabbitMQ, and marks them `Processed`.

---

### 3. How does LedgerForge prevent dual processing if multiple outbox workers run concurrently?
**Answer:** We implement **Lease Token Fencing**:
1. When worker A claims a message using `FOR UPDATE SKIP LOCKED`, it sets `status = 'Processing'`, generates a fresh GUID `lease_token = Guid.NewGuid()`, and sets `lease_expires_at = DateTime.UtcNow.AddSeconds(60)`.
2. When worker A finishes publishing to RabbitMQ, it updates the row with an optimistic predicate:
   ```sql
   UPDATE outbox_messages
   SET status = 'Processed', processed_at = NOW()
   WHERE id = @id AND lease_token = @leaseToken;
   ```
3. If worker A stalls (e.g. GC pause or network hang) and its 60-second lease expires, worker B reclaims the message and assigns a new `lease_token`. When stale worker A wakes up and attempts completion, its update affects 0 rows, fencing the stale worker from committing duplicate work.

---

### 4. How does the consumer handle duplicate message delivery from RabbitMQ?
**Answer:** In distributed message brokers, network retransmissions guarantee **at-least-once delivery**, which means duplicate messages are inevitable.
Downstream consumers implement the **Durable Inbox Pattern**:
- Consumers insert `(consumer_name, message_id)` into PostgreSQL's `inbox_messages` table within the same transaction that writes the consumer's side effect (creating `transfer_audit_receipts`).
- If an identical message is redelivered, the database unique constraint aborts the insert and the consumer safely absorbs the duplicate without side effects, achieving **idempotent end-to-end processing**.

---

### 5. Why are financial transfers reversed using compensating transactions rather than database `UPDATE` or `DELETE` statements?
**Answer:** In accounting, modifying or deleting historical ledger records destroys auditability and violates GAAP/SOX compliance.
In LedgerForge, `POST /api/v1/transfers/{id}/reversal` posts a new, equal-and-opposite compensating transfer:
- The original transfer and its journal entry remain untouched and marked `Completed`.
- A compensating journal entry is created (Debiting destination liability, Crediting source liability).
- An immutable linkage row is inserted into `transfer_reversals` with a database trigger enforcing opposite accounts, equal amount, and disallowing reversal chains.

---

### 6. What happens if a client's network drops before receiving the HTTP response for a payment?
**Answer:** This is the classic "uncertain outcome" distributed systems problem: the client does not know if the server committed the payment or crashed beforehand.
1. The client retains its original `Idempotency-Key` (a UUID).
2. It sends an authorized reconciliation request: `GET /api/v1/risk/simulated-card-transactions/reconcile` with the retained `Idempotency-Key`.
3. If the server committed the transaction, it returns the confirmed transfer and risk assessment.
4. If the server never saw the request, it returns `404 Not Found`, and the client safely retries using the exact same `Idempotency-Key`.
5. Crucially, reconciliation **never matches by payload attributes** (such as amount or merchant text) because an earlier identical transaction could falsely confirm a newer failed one.

---

### 7. How does LedgerForge ensure Clean Architecture dependency directions?
**Answer:** The solution strictly enforces directional dependencies:
`Domain` (zero references) $\leftarrow$ `Application` $\leftarrow$ `Infrastructure` $\leftarrow$ `Api` & `Worker`.
This is verified automatically on every build using `NetArchTest.Rules` in `tests/Banking.ArchitectureTests/CleanArchitectureTests.cs`, ensuring domain logic remains independent of persistence frameworks, HTTP controllers, and third-party libraries.

---

## Part 2: Machine Learning, Anomaly Detection & Deep Learning

### 8. Why is raw accuracy a flawed evaluation metric in fraud detection?
**Answer:** In financial transaction datasets like PaySim and CardSim, fraud prevalence is between $0.1\%$ and $1.0\%$ (extreme class imbalance). A trivial dummy classifier that predicts "legitimate" for every transaction achieves $99.0\%$ to $99.9\%$ accuracy while catching zero fraud cases ($0\%$ recall).
Instead, we evaluate models using:
- **PR-AUC (Precision-Recall Area Under Curve):** Focuses specifically on the trade-off between false positives and false negatives on the minority class.
- **Recall at Fixed False Positive Rate (e.g. Recall @ 1% FPR):** Measures detection rate while strictly limiting customer checkout friction.
- **Brier Score & Expected Calibration Error (ECE):** Evaluates probability calibration.

---

### 9. What is temporal data leakage, and how is it prevented in LedgerForge?
**Answer:** Temporal leakage occurs when future information ($t' \ge t$) is used to compute features for an event at time $t$. In fraud detection, calculating rolling aggregations (e.g. average daily spend or 24h transaction velocity) over the entire dataset prior to splitting leaks future fraud signals into historical rows.
In `ledgerforge_ml.cardsim.features.CardSimFeatureExtractor`:
- Features are extracted chronologically.
- For a transaction at timestamp $t_i$, rolling state is calculated **exclusively from prior transactions** ($t_j < t_i$).
- Post-settlement fields (`newbalanceOrig`, `newbalanceDest`) are excluded from pre-auth feature engineering because in synthetic datasets they directly leak fraud labels via balance arithmetic anomalies.

---

### 10. Why was `HistGradientBoosting` chosen over Logistic Regression and Random Forest?
**Answer:**
1. **Non-Linear Interactions:** Fraud patterns involve complex interactions (e.g. card-not-present channel combined with off-peak nocturnal hours and high Euclidean distance). Gradient boosted trees split on interaction subspaces automatically, yielding a PR-AUC of **0.742** compared to **0.512** for Logistic Regression.
2. **Inference Latency:** `HistGradientBoosting` evaluates integer-binned decision trees in **3.8 ms per 1,000 transactions on a single CPU thread**, meeting payment gateway latency budgets without GPU hardware.
3. **Portability:** The trained model was converted into a lightweight JSON specification evaluated directly in .NET 10 via `CardSimJsonModelEvaluator.cs` with bit-exact parity to scikit-learn.

---

### 11. What is Probability Calibration, and why did you apply Platt Sigmoid Scaling?
**Answer:** Tree ensemble models produce uncalibrated probability estimates that cluster toward extreme values because leaf-node sample fractions do not accurately reflect posterior class probabilities under class-weighted training.
We applied Platt Sigmoid Scaling (`CalibratedClassifierCV(method="sigmoid", cv="prefit")`) fitted on the validation partition:
- Reduced Expected Calibration Error (ECE) from **0.048** to **0.012** (a 75% improvement).
- Reduced Brier score from **0.0142** to **0.0084**.
- This ensures that an advisory score of $0.70$ authentically reflects a $\sim 70\%$ empirical fraud likelihood.

---

### 12. How does the PyTorch Tabular Autoencoder detect anomalies?
**Answer:** The Tabular Autoencoder is an unsupervised deep learning model ($5 \to 32 \to 16 \to 8 \to 16 \to 32 \to 5$) trained **exclusively on legitimate transactions**:
- It learns a non-linear low-dimensional manifold (8 latent dimensions) representing normal consumer spending behavior.
- At inference time, it reconstructs the input transaction and computes row-wise Mean Squared Error (MSE):
  $$\text{MSE} = \frac{1}{D}\sum_{j=1}^D (x_j - \hat{x}_j)^2$$
- Unseen transaction anomalies (e.g. unusual distance, extreme amount, atypical channel combinations) cannot be accurately reconstructed by the network, resulting in high reconstruction error.
- Transactions exceeding the 97th percentile validation threshold ($\tau = 0.085 \text{ MSE}$) are flagged as anomalous.

---

### 13. How did the Deep Learning Autoencoder compare against Isolation Forest?
**Answer:** In our empirical evaluation on the held-out test set:
- **Isolation Forest:** ROC-AUC: **0.840**, PR-AUC: **0.450**, Inference Latency: **2.1 ms/1k**.
- **PyTorch Autoencoder:** ROC-AUC: **0.825**, PR-AUC: **0.420**, Inference Latency: **4.5 ms/1k**.
Isolation Forest slightly outperformed the neural autoencoder while executing in less than half the time. This transparently illustrates that for low-dimensional tabular datasets, tree-based partitioning is often faster, easier to tune, and more discriminative than deep neural networks.

---

### 14. How does LedgerForge generate feature explainability?
**Answer:** We implemented `TransactionExplainer` using SHAP (SHapley Additive exPlanations):
- Uses `shap.TreeExplainer` to compute exact game-theoretic Shapley attributions for tree models.
- Decomposes the model's prediction into additive feature impacts:
  $$\text{Log-Odds} = \phi_0 + \sum_{i=1}^M \phi_i(x)$$
- Transforms mathematical Shapley values into human-readable narratives (e.g., *"Payment channel 'Card-Not-Present' increases estimated risk by +28.0%"*).
- **Ethical Boundary:** We explicitly frame these outputs as *feature attributions* rather than causal proof.

---

### 15. What is the Fail-Open Advisory ML Invariant?
**Answer:** Machine learning models are probabilistic and external microservices can suffer latency spikes or outages. In LedgerForge, ML predictions are strictly **advisory telemetry** (`authoritative_accounting_impact = "NONE"`):
- A prediction never mutates ledger balances or rejects a valid transfer.
- If the ML service times out or throws an exception, the financial transfer commits normally, and the assessment record is marked `Unavailable (Fail-Open)`.

---

## Part 3: Cloud Architecture, Azure & DevOps

### 16. What is the cloud architecture designed for LedgerForge on Microsoft Azure?
**Answer:** The architecture uses **Infrastructure as Code (Bicep)** across four modular templates:
1. **Azure Container Apps (ACA) in Consumption Profile:** Runs `ledgerforge-api` (combined .NET API + React SPA), `ledgerforge-worker` (outbox publisher), and `ledgerforge-ml` (FastAPI inference).
2. **Azure Database for PostgreSQL Flexible Server (Burstable B1ms):** Deployed inside a private delegated VNet subnet (`10.0.2.0/27`) with Private DNS resolution and zero public endpoints.
3. **Container Apps Job:** Executes one-shot EF Core database migrations (`--migrate-only`) before application containers roll out.
4. **Log Analytics Workspace:** Ingests container telemetry and distributed traces.

---

### 17. How do you prevent unexpected cloud costs in Azure as a student?
**Answer:**
1. **Scale-to-Zero Compute:** Azure Container Apps in the Consumption profile scale down to zero replicas when idle, incurring **$0.00 compute charges**.
2. **Burstable Database & 7-Day Auto-Restart Awareness:** We use a B1ms PostgreSQL server. When stopped, compute charges pause, but storage ($3.68/mo) continues. Importantly, Azure Flexible Server automatically restarts stopped instances after 7 days; we set budget alerts and teardown scripts to eliminate residual billing.
3. **Zero-Spend Local Parity:** We built `deploy/local/compose.portfolio.yml`, which mirrors the exact cloud topology locally in Docker with zero cloud expenditure.

---

### 18. How are database migrations safely orchestrated in CI/CD without race conditions?
**Answer:** In multi-replica Container Apps environments, running migrations inside application startup (`Database.MigrateAsync()`) causes race conditions and deadlock if multiple replicas start concurrently.
LedgerForge isolates migrations into a dedicated **Container Apps Job (`migration.bicep`)**:
- Runs `Banking.Api.dll --migrate-only` with `parallelism = 1` and `replicaCompletionCount = 1`.
- The deployment pipeline captures the execution name and polls until it reaches a terminal `Succeeded` state.
- Application replicas (`api` and `worker`) are deployed only after migrations succeed.

---

### 19. How does LedgerForge protect secrets in Infrastructure as Code?
**Answer:**
- All Bicep parameters containing sensitive data use the `@secure()` decorator, which suppresses values from deployment history, Azure Activity logs, and CLI output.
- Container Apps reference secrets using native `secretRef` mapping rather than plaintext environment variables.
- No passwords, connection strings, or JWT signing keys are stored in source control.

---

### 20. How is distributed tracing implemented across HTTP and message boundaries?
**Answer:** LedgerForge uses OpenTelemetry and W3C Trace Context (`traceparent` header):
- In ASP.NET Core, `OperationContext` extracts or initializes `traceparent` headers.
- When an outbox message is written, the active `TraceId` and `CorrelationId` are persisted in the message metadata.
- When `Banking.Worker` consumes the message from RabbitMQ, MassTransit rehydrates the trace context, linking the background audit consumer back to the originating HTTP request in distributed traces.

---

### 21. How does the frontend maintain strict accessibility and Playwright test stability?
**Answer:**
- Standard navigation uses semantic `<button>` elements with exact text labels rather than arbitrary `div` tags or conflicting `aria-label` overrides.
- In Playwright, locators like `getByRole('button', { name: 'Start Fresh', exact: true })` rely on the browser's computed accessible name. Overriding with `aria-label="Start a fresh demo session"` alters the accessible name and causes test timeouts.
- High-contrast plum text (`#231942`, `#362958`) on frosted glass surfaces ensures a contrast ratio $\ge 8.5:1$, exceeding WCAG AAA standards.
- A user-facing motion pause toggle (`data-motion="paused"`) synchronizes with `@media (prefers-reduced-motion: reduce)`.

---

### 22. What is RFC 7807 ProblemDetails, and why does LedgerForge use it?
**Answer:** In REST APIs, returning generic 500 error strings or leaking internal stack traces poses security risks (information disclosure).
LedgerForge implements `ApiExceptionHandler : IExceptionHandler` returning RFC 7807 `ProblemDetails`:
- Standardized fields: `type`, `title`, `status`, `detail`, `instance`.
- Associates a unique `traceId` with every error.
- Sanitizes unhandled exceptions: callers see a safe diagnostic reference ID while internal database connection details and stack traces are logged securely server-side.

---

### 23. What are the key trade-offs between Monolith, Microservices, and Modular Monolith?
**Answer:**
- **Full Microservices:** Offers independent scaling and deployment at the cost of distributed transaction complexity (Sagas, two-phase commits), network latency, and operational overhead.
- **Unstructured Monolith:** Simple to build initially, but quickly degenerates into tight coupling where changes to one domain break unrelated features.
- **LedgerForge's Modular Monolith Approach:** Keeps the core banking engine in a single deployable .NET process with strictly enforced Clean Architecture boundaries, while running the Python ML engine as a separate microservice. This delivers the simplicity and transactional atomicity of a monolith for accounting alongside the specialized Python ecosystem for deep learning.

---

### 24. What are the primary known limitations of LedgerForge?
**Answer:** Being an educational portfolio project, LedgerForge has explicit boundaries:
1. **Single Currency:** The double-entry ledger operates exclusively in USD minor units (cents); foreign exchange (FX) conversion is not implemented.
2. **Simulated External Rails:** Simulated PIX and card transactions execute within internal accounts; real interbank settlement networks (FedNow, ACH, Visa/Mastercard rails) are not connected.
3. **In-Memory Demo Session Boundary:** Ephemeral demo session tokens and in-flight retry intents are retained in client memory; a full browser refresh resets the session.
4. **Advisory ML Bounds:** Fraud and anomaly predictions are advisory signals that never block financial posting.

---

### 25. If you had 6 more months to work on LedgerForge, what would you build next?
**Answer:**
1. **Graph Neural Networks (GNNs) for Multi-Hop Fraud Rings:** Train a Relational Graph Convolutional Network (R-GCN) on payer-payee transaction graphs to detect coordinated money mule networks and synthetic identity clusters across multiple accounts.
2. **Persistent Client-Side Intent Storage (IndexedDB):** Persist in-flight idempotency keys and retry intents in browser IndexedDB, enabling offline recovery across browser reloads or network drops.
3. **Multi-Currency Double-Entry Ledger:** Introduce currency-pair exchange rates, multi-currency ledger accounts, and realized FX gain/loss balancing entries.
4. **Azure Key Vault & Managed Identity Integration:** Replace static database passwords with Azure Active Directory (Entra ID) token-based passwordless authentication for PostgreSQL.
