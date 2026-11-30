# LedgerForge portfolio demonstration: local runtime, undeployed Azure design

Chandu Esukula · non-commercial graduate portfolio · graduation December 2027. **2026-11-10 policy: strict $0 cloud spending. No Azure deployment or verified subscription.** No trial, billing, image publication, external model, managed broker account or hosted webpage is required. [Azure design and evidence limits](engineering/azure-demo-plan.md).

## Prepare the isolated local Docker demonstration

**Runtime verified locally on 2026-11-10 at 18:07:27 UTC (12:07:27 America/Chicago)** against current application source at `fa293a0`, with no application source diff. [Sanitized runtime evidence](engineering/evidence/local-portfolio-2026-11-10.json). This is real local Docker/HTTP/PostgreSQL/RabbitMQ evidence, not Azure validation. No video or rendered-browser test was produced.

Docker Desktop is reachable through the approved local execution session: client/server 29.9.2, Linux arm64. Sandboxed socket access remains denied; that is an execution permission boundary, not a stopped daemon. No tools were installed. Bicep and Azure CLI are absent from PATH and standard existing executable locations; templates remain **uncompiled**.

The dedicated [Compose file](../deploy/local/compose.portfolio.yml) reuses the application images, isolates project-scoped PostgreSQL/RabbitMQ volumes, keeps DB/broker/worker unpublished, and binds only the demo API on **127.0.0.1:5088** and opt-in operator API on **127.0.0.1:5089**. Redis is omitted because this workflow does not use it. The project was empty before this task; all migrated/written data was newly created fictional data in this project. Existing application databases and shared containers were not used or stopped.

**Bounded workflow correction:** normal login on the Demo-mode API intentionally returns 401. A localhost-only `operator` profile runs the same API image with `Demo__Enabled=false`, the same task database and signing key, and Production seeding disabled. The demo API uses Development solely to establish the existing local Admin fixture. The driver authenticates at 5089 and tests evidence against 5088; it does not weaken the Demo guard or create a public privileged endpoint. Never expose either local port through a tunnel. Both hosted-model switches were verified false on API/operator/worker/migration containers.

### Run the verified recording workflow with the cached images

The task-created stack is running and the portfolio images are cached. To repeat the demonstration now, no key or build is needed:

```bash
python3 scripts/demo-local-portfolio.py --run
```

The driver supplies a synthetic Compose interpolation placeholder solely for `port`, `stop`, and `start` operations; these retain the existing containers' real environments. It refuses create/delete/build commands. Do not use that placeholder to create or recreate containers.

If the dedicated stack is absent and the verified portfolio images are still cached, from repository root:

```bash
# Check cache first; stop and report missing images rather than downloading.
docker image inspect ledgerforge-local-api:portfolio ledgerforge-local-worker:portfolio postgres:16-alpine rabbitmq:3-management-alpine --format '{{.Id}} {{.Os}}/{{.Architecture}}'
# Generate a new temporary local key privately; never echo it or enable tracing.
export JWT_SIGNING_KEY="$(openssl rand -base64 32)"
docker compose --env-file /dev/null -p ledgerforge-portfolio --profile operator -f deploy/local/compose.portfolio.yml config --quiet
docker compose --env-file /dev/null -p ledgerforge-portfolio --profile operator -f deploy/local/compose.portfolio.yml up -d --no-build --pull never
# Wait for readiness on both ports; do not begin the driver before success.
curl --fail --silent http://127.0.0.1:5088/health/ready
curl --fail --silent http://127.0.0.1:5089/health/ready
python3 scripts/demo-local-portfolio.py --run
```

Do not run `up` on an existing/shared project or existing database without verifying ownership and intent. `--no-build --pull never` prevents automatic builds/pulls. The migration must exit 0 before normal hosts start. `config --quiet` avoids printing resolved secret values. Do not record login payloads/tokens, raw idempotency keys, browser storage or raw logs. Driver output is bounded to fictional operation IDs, accounting facts, timestamps, status and deterministic summaries. No-argument/`--help` does not contact services.

### How current images were built without downloads

The cached `ledgerforge-api:latest` / `ledgerforge-worker:latest` images predated the payment-reliability milestone and were **not** accepted as current binaries. The original multi-stage Dockerfiles contain `npm ci` and `dotnet restore`, so they were not run under this no-download boundary. Instead:

- Installed .NET SDK **10.0.402** published API and worker using existing restore assets with `-c Release --no-restore --no-self-contained -p:UseAppHost=false -p:UseSharedCompilation=false -p:BuildInParallel=false -m:1 -nr:false`, into a fresh temporary directory. An initial shared-compiler invocation stalled and was cancelled (130); disabling shared compilation passed. No restore/install was invoked.
- Existing TypeScript `tsc --noEmit -p frontend/tsconfig.json` passed; existing Vite **8.3.4** built the frontend into the API's temporary `wwwroot`. Vite warned that this external output directory would not be emptied; it was a newly created task directory, with no old frontend assets.
- Temporary packaging Dockerfiles used the already-cached API/worker images only as .NET runtimes, cleared `/app` **inside the new image layer**, copied the fresh published output, restored UID 1654, and labeled source revision. Both builds used `--pull=false --network=none` and new `ledgerforge-local-*:portfolio` tags. Original images/shared containers were not modified. No images were pulled or published. This is an offline packaging fallback, **not verification of the canonical multi-stage Docker build**.
- Running API/worker assembly hashes matched those fresh outputs. Root HTML bytes matched the fresh Vite build. Image IDs/hashes are recorded in the evidence artifact. Native arm64 is correct locally; the Azure design's linux/amd64 images remain unbuilt/untested.

If any cached runtime/image, NuGet asset/package, or frontend dependency is missing in a future run, stop and report the exact required prerequisite before installing/downloading. Do not use a trial or paid service as a workaround. This run needed none.

The driver verifies:

1. Payment A $28.50 completes and gets a worker audit receipt. B has identical attributes with a new retained key; reconciling B before submission returns 404, never A.
2. The driver stops the actual local worker, submits B and **discards the HTTP response after receiving it**. This controlled seam simulates an unavailable response body; it is not a physically lost packet. Recovery calls the exact-key reconciliation endpoint without receiving B's transfer ID from the POST.
3. B resolves to a distinct Completed operation; replay returns the same ID; changed amount/same key yields 409. Checking is $943 after A+B, savings $0; the fictional counterparty is a separate account, so the customer's displayed total is not $1,000. B has one journal entry and equal 2,850-cent debit/credit totals.
4. With worker stopped, Admin evidence reports no receipt and one Pending outbox row. Anonymous evidence access returns 401; Demo returns 403. Worker starts again; a receipt arrives within a bounded 45s local deadline without changing balances/journal; separate global reconciliation must pass. Failure is incomplete, never silently successful. The driver restores the worker on assertion failure when possible.

A receipt reader uses a unique transfer receipt; this drill does not force duplicate transport delivery or a crash after a persisted lease claim. For those isolated failure boundaries, reuse `scripts/run-payment-reliability-demo.sh` once local .NET/Docker prerequisites are available. That existing runner may restore dependencies and start disposable Testcontainers; do not run it against a user database. Its historical pass is not a fresh result today. No unverified full-suite totals should appear in the new recording.

## Observed runtime results

Two successful fresh-session runs used the same newly created isolated project database; they were not two database resets. The first attempt had stopped at the expected Demo-mode login restriction before any payment; the operator-profile correction resolved it.

| Check | Final observed result |
| --- | --- |
| One-shot migration / local HTTP | Migration container exited **0**; `/`, `/health/live`, `/health/ready` returned **200**. Root HTML matched the fresh frontend artifact. No rendered-browser claim. |
| Payment A / absent B | A $28.50 delivered with receipt; B's distinct original key before submission returned **404**, never A. |
| B recovery / replay / conflict | Response deliberately suppressed after receipt by the driver; exact B key resolved a distinct Completed transfer; replay retained its ID; changed payload returned **409**. |
| Balances / journal | Checking **$943.00**, savings **$0.00** after two $28.50 payments; B has **one journal**, debit **2,850** = credit **2,850** cents. |
| Worker outage / recovery | Actual dedicated worker stop/start; B initially had one **Pending** outbox and **no receipt**. Receipt observed in **2.742s including Compose start** on the final run; balances and journal unchanged. This timing is one local sample, not a performance guarantee. |
| Independent read-only DB counts | Final B: **one transfer, one journal, one audit receipt**. No outbox/lease/financial rows were manually edited. |
| Investigation / authorization | All five timestamped read-only observations and deterministic summary present; anonymous **401**, Demo **403**, Admin **200**. Customer-token access was not separately exercised by this driver. Both model switches false. |
| Global fixture reconciliation | **Fully reconciled**, **6 journals / 12 postings**, **0 unbalanced journals**, total debit=credit **211,400 cents** across both run sessions. This is separate from B's operation-local check. |

Final B transfer ID: `19a88b49-e3ae-46c4-adc0-2adcd91bb7c4`. Final source/image/runtime evidence is in the [JSON artifact](engineering/evidence/local-portfolio-2026-11-10.json); no tokens, credentials or raw keys are included. Future runs create new IDs and increase this dedicated fixture's global totals; do not expect the historical totals/IDs/timing to remain constant.

## Final five-minute recording sequence — verified behaviors only

Use an existing screen recorder and a pre-started stack; no recorder installation/upload was performed. Label cuts and keep **“Local Docker/HTTP demonstration · Azure design only · no cloud deployment”** visible. Run the driver live; do not narrate expected output as observed output on failure. This sequence uses terminal HTTP evidence and source review. The UI was not browser-verified in this task, so a UI click-through is excluded from the verified sequence.

| Time | Screen/action | Narration |
| --- | --- | --- |
| 0:00–0:30 | `git rev-parse --short HEAD`; local `/health/live` and `/health/ready` responses | “This is fictional money on my local Docker stack. I have not deployed it to Azure.” Show actual revision and date. |
| 0:30–1:30 | `python3 scripts/demo-local-portfolio.py --run`; point to A, B-absent, recovery/replay/conflict PASS lines | Explain distinct original keys and controlled response suppression. This is not a physical packet-loss experiment. The driver creates its own fresh session. |
| 1:30–2:25 | Driver JSON: $943 checking, one journal, 2,850-cent debit/credit; `globalReconciliation` | Distinguish per-operation accounting from separately observed global fixture reconciliation. New runs add fixture rows, not duplicate B posting. |
| 2:25–3:20 | Pending-before/receipt-after results, recorded recovery seconds and receipt ID | Explain actual worker process stop/start. Financial completion precedes audit. The worker is running again by the time the driver returns; do not pretend it remains paused. No forced transport duplicate/lease-crash drill is claimed here. |
| 3:20–4:05 | Driver's before/after deterministic summaries, five observation timestamps, authorization statuses | “Admin authentication uses a private loopback operator profile because public Demo mode intentionally blocks login. Anonymous/Demo are denied to investigation; no external model is enabled.” Do not show credentials, tokens or raw keys. |
| 4:05–4:45 | `main.bicep`, private network and probe definitions; `python3 deploy/azure/validate-offline.py` | “These four modules are an undeployed design. Compiler is absent, so this output is limited source consistency checking. An external exact-execution gate would still be required for migrations.” |
| 4:45–5:00 | Evidence limitations | “Local behavior was verified. Azure networking, TLS, identity, quotas, jobs, autoscaling, backups, rollback and teardown were not. I have spent nothing on cloud resources.” |

No recording/video was created by this task. This is the finalized script grounded in the observed local checks. An old recording must retain its own date/revision.

## Stop and clean up locally

```bash
# Metadata-only interpolation for existing-container lifecycle commands, not up/recreate.
export JWT_SIGNING_KEY=COMPOSE_METADATA_ONLY
# Preserve fictional data for another rehearsal:
docker compose --env-file /dev/null -p ledgerforge-portfolio --profile operator -f deploy/local/compose.portfolio.yml stop
# Resume the same isolated stack:
docker compose --env-file /dev/null -p ledgerforge-portfolio --profile operator -f deploy/local/compose.portfolio.yml start
# Remove only this project's containers/network; keep its volumes:
docker compose --env-file /dev/null -p ledgerforge-portfolio --profile operator -f deploy/local/compose.portfolio.yml down
unset JWT_SIGNING_KEY
```

Retain the same local key privately for a resume in another shell, or recreate containers with a new key and new sessions; `start` keeps their original environment. These commands do not operate on Azure. For a fully disposable reset, first inspect the dedicated project/volume names; **only if you want to erase its fictional data**, run the same `down` command with `--volumes`. Never run global prune or delete existing user database volumes. No cleanup is needed in Azure because this task created no cloud resources; that is not an account-wide inventory claim.

## Résumé wording supported by completed work

Choose two or three bullets and adapt to your actual ownership. The bounded Docker/HTTP scenario now has fresh runtime evidence; broader application-suite totals remain historical. Do not add a hosted URL or Azure uptime/performance metric.

- Built a .NET/PostgreSQL payment simulation with transactional double-entry posting, exact-key idempotency, and outbox/inbox-based audit delivery; added an Admin-only deterministic investigation endpoint independent of external LLMs.
- Authored a modular, undeployed Azure Bicep design mapping a combined React/API image, background worker and migration job to Container Apps with private PostgreSQL networking, secret references and explicit health probes.
- Hardened deployment orchestration with exact-execution migration polling and failure gates; verified secret-output and revision lifecycle behavior using eight offline Azure CLI stub tests.

Optional supporting detail: “Demonstrated exact-key payment recovery, balanced ledger posting, worker backlog recovery and authorized deterministic evidence locally with Docker/PostgreSQL/RabbitMQ; added four synthetic driver safety/control-flow tests. Bicep remains uncompiled.” Do not call the templates “Azure-validated,” “production-ready” or “deployed.” You may say “Demonstrated locally…” with the sanitized run evidence/date/revision; a video has not yet been recorded. Compiler availability alone would only permit “compiled/linted,” not live validation.

## Interview talking points and boundaries

- **Why no live Azure demo?** “I chose a strict zero-cloud-spend constraint. I separated testable local reliability behavior from an inspectable Azure design rather than imply that IaC proves a deployment.”
- **Why transaction + outbox?** “Payment, journal, retained response and outbox intent commit together. Delivery can repeat; inbox/receipt deduplication protects the audit side effect. A Processed outbox row is not a broker-loss replay mechanism.”
- **Why exact-key recovery?** “An identical earlier payment is not evidence that a new request committed. Replay must retain original request identity. Current browser intent state is lost on reload/session expiry.”
- **Why deterministic investigation?** “An operator can inspect timestamped facts without model quota or paid inference. Equal debit/credit is checked explicitly; global reconciliation is separate. Evidence reads are per-tool snapshots, not a single cross-tool atomic snapshot.”
- **What does Bicep prove?** “Resource intent is reviewable and modular. My static checks are limited; Bicep CLI is unavailable here. Neither text checks nor compilation establish regional quota, network/TLS, job success, permissions or running application behavior.”
- **What would you validate in a cloud environment?** “Scoped identity and pulls, private DNS/TLS/grants, exact migration execution, probe/startup behavior, worker recovery, authorized evidence, paired schema-compatible rollback and completed teardown. I have not performed those operations.”
- **What is not an AI guarantee?** “CardSim is synthetic post-transaction advisory scoring. Citation IDs do not prove prose entailment. The optional general assistant/investigator is disabled; the deterministic evidence GET is a separate implemented path.”
