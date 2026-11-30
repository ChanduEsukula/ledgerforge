# LedgerForge portfolio review for December 2027 graduation

Review date and public-source access date: **2026-11-09 (America/Chicago)**. Educational project, fictional USD and simulated payment data. Microsoft and Stripe are target employers, with no sponsorship or affiliation implied.

## Verdict

LedgerForge has enough substance for a credible early-career backend portfolio discussion: transactional financial posting, database-enforced accounting, exact-key retry handling, leased delivery, bounded read-only AI tools, and a payment journey that distinguishes completed money movement from unavailable advisory evidence. The next investment should make these mechanisms reproducible and understandable to another developer. **Select a repeatable payment-reliability demonstration with model-independent investigation evidence.** Then deploy that same scenario to Azure after correcting the deployment gaps below. Do not rebuild the stack or add another payment product.

This is a source-backed assessment, not production certification or a prediction of interview success. No usability study, live cloud demonstration, fresh full-suite pass, or live-model quality result was established today. Detailed AI assessment: [AI opportunities](ai-opportunities-2027.md). Implementation scope: [next milestone](../roadmap/next-milestone.md). Infrastructure corrections: [Azure plan](../engineering/azure-demo-plan.md).

## Evidence and review method

The actual branch is `feat/phase0-baseline-and-cardsim-audit`; HEAD is `71764fd`. The working tree was clean before these documents. Reviewed repository policy, README, progress, architecture/ADRs, guarantees, limitations, learning journal, research plans, demo/runbooks, CI, deployment files, application paths and relevant test source. No applicable `AGENTS.md` was found in the repository; role profiles under `.agents/agents/` are not instructions to launch agents. No dependencies, secrets, dotenv files, raw private logs, databases, or paid providers were accessed. Only the four authorized planning/review documents are changed; the narrower user boundary takes precedence over the policy's general progress-file update guidance.

Evidence labels used here:

| Label | Meaning |
| --- | --- |
| Source verified | Mechanism inspected in current source, including test source where linked; runtime success is a separate claim. |
| Rerun today | A command completed during this review, with its outcome below. |
| Historical | A checked-in report or recorded metric, not independently rerun today. |
| Proposed / unavailable | Future work or evidence that could not be obtained. |

Commands and outcomes:

| Command/check | Outcome |
| --- | --- |
| `git status --short`, `git branch --show-current`, `git log -8 --oneline`; reverse/history author inspection | Clean initial tree; branch and HEAD confirmed. Commit display names are variants of Chandu Esukula. This does not establish sole original authorship. |
| `rg --files`, targeted `rg -n`, `cat`/`sed` source and document reads; parsed embedded model JSON metadata using Python standard library | Source inspection completed. Read failures for a guessed `PaymentRiskExplanationService.cs` path were resolved by locating the explanation inside `PaymentRiskAssessmentService.cs`. |
| `dotnet --version` | `10.0.402`; no SDK installation. |
| `./frontend/node_modules/.bin/tsc --noEmit -p frontend/tsconfig.json` | Passed, exit 0. Type checking only; no browser run or production build. |
| `bash -n deploy/azure/deploy-azure-demo.sh` | Passed, exit 0. Syntax only; no Azure commands executed. |
| `RUN_LIVE_MONEY_ASSISTANT_EVAL=false dotnet vstest tests/Banking.UnitTests/bin/Release/net10.0/Banking.UnitTests.dll --TestCaseFilter:'Category!=LiveModelEvaluation&Category!=OptInGate' --logger:'trx;LogFileName=portfolio-unit.trx' --ResultsDirectory:/private/tmp/ledgerforge-portfolio-review` | **Aborted before tests:** sandbox denied the runner's local TCP socket (`SocketException (13)`). No tests passed in this attempt. Existing binary was not rebuilt or certified as matching HEAD. No escalation requested. |
| Integration, RabbitMQ, ML retraining, Playwright, Docker image build, GitHub CI execution, cloud/model calls | Not run today. Existing database changes and paid calls were outside scope. |

The latest `devtools/antigravity/PROGRESS.md` reports 186 unit, 236 integration and 37 browser tests passing. README/guarantees record an older October 31 checkpoint of 333 .NET and 95 Python tests; Azure's older checklist records 234 integration, 123 Python and 32 browser tests. These are different historical checkpoints, not one current verified total. No remote CI success was checked. A fake-model evaluation is not a live-model evaluation. Final document verification checked whitespace with `git diff --check`, local Markdown link targets and balanced code fences; application code was unchanged.

## What the implementation demonstrates

Paths below are relative to the repository. They identify inspectable evidence, not a claim that every path was executed today.

| Area | Current source evidence | Honest boundary |
| --- | --- | --- |
| Financial transaction | `src/Banking.Infrastructure/Transfers/TransferService.cs`: transaction begins before scoped idempotency lookup; advisory lock, semantic hash, sorted account locks, event appends, synchronous projections, journal, outbox and saved response share commit. Also reviewed `Deposits/DepositService.cs`, `Pix/PixService.cs`, `Accounts/AccountLocks.cs`. | USD simulation, no real card authorization, bank settlement or external PIX network. Keys' expiration metadata is informational; do not introduce purging casually. |
| Double-entry accounting | `Ledger/LedgerPoster.cs`, domain `JournalEntry`, `UsdMinorUnits`, migrations `20261019185948_*`, `20261021190000_*`, `20261021200000_*`; `LedgerQueryService.cs`. Test source: `LedgerIntegrityTests.cs`, `TransferAndPixLedgerIntegrationTests.cs`, `LedgerReadAndReconciliationTests.cs`. | Global reconciliation materializes bounded tables and event streams. Operation-local balance checks do not prove global event/projection parity. Reversal domain primitive has no supported operational API. |
| Concurrent retry safety | `Idempotency/IdempotencyLocks.cs`, `IdempotencyRecordConfiguration.cs`, `AccountLocks.cs`; `ConcurrentTransfersTests.cs`, `PixIdempotencyTests.cs`, `AccountAtomicityTests.cs`. | At-most-one financial effect for the same retained user/operation/key and payload; this is not exactly-once network delivery. A different key represents a different request. |
| Outbox and consumer recovery | `OutboxMessageClaimer.cs` uses `SKIP LOCKED`, 60-second leases, fencing and five-attempt quarantine; `Banking.Worker/OutboxPublisherWorker.cs`, `TransferAuditConsumer.cs`, `Inbox/DurableInbox.cs`, `TransferAuditHandler.cs`. Test source: `OutboxRabbitMqDeliveryTests.cs`, `DurableInboxTests.cs`, `InboxRabbitMqTests.cs`. | Publish/DB acknowledgment gap allows redelivery. Inbox/receipt makes transfer-audit effects idempotent. Processed outbox means publisher completion, not consumer completion. Other event types lack downstream business consumers. Broker data loss is separate from worker restart. |
| Authorization | Customer ownership checks in service/evidence readers; Admin-only investigator and global reconciliation; Customer-only assistant. Endpoint tests include anonymous/customer/demo denial. Refresh rotation uses conditional update. | A developer/support user currently needs Admin privileges; no dedicated support role. Full refresh-family revocation and shared distributed request throttling are absent. Read-only SQL transactions reuse the application DbContext; a separate SELECT-only deployment role is planned, not implemented. |
| Customer payment journey | `frontend/src/components/PaymentRiskWorkspace.tsx`, `services/bankingApi.ts`, `App.tsx`: review, receipt, risk evidence, transaction inspector, provenance badges. Backend `RiskController` and `PaymentRiskAssessmentService.ReconcileSimulatedCardTransactionAsync` query exact `(UserId, Transfer, IdempotencyKey)`. | `riskIntent` and session tokens are memory-only. Reload/session expiry clears recovery identity. The UI cannot honestly promise cross-reload recovery. No real-user usability measurement exists. |
| Financial uncertainty | `frontend/tests/demo.spec.ts` contains pre-server interruption, post-commit lost-response and earlier-identical-payment regression scenarios. Backend integration tests cover missing assessment and retained committed payment. | These valuable scenarios already exist individually. Missing value is a repeatable, joined customer-to-worker investigation demonstration, not another retry implementation. |
| CardSim | Python `cardsim/{simulator,splits,features,calibration,experiment,inference}.py`; embedded JSON and C# `CardSimJsonModelEvaluator.cs`. Runtime uses five features and calibrated trees in-process, with deterministic feature-replacement deltas. | Synthetic simulator labels, not confirmed fraud. Deltas are model sensitivity relative to a reference, not causal explanations or additive SHAP values. No need for Python serving, ONNX, GPU or Azure ML endpoint. |
| AI | `CustomerMoneyAssistant.cs`, `TransferInvestigator.cs`, HTTP Responses adapters and read-only evidence readers; schema/citation/budget tests and frontend views exist. | Model inference occurs only when enabled/configured. Citation existence is checked, not general claim entailment. Disabled general assistant/investigator returns 503; only the assessment explanation has a deterministic synthesis fallback. See separate AI inventory. |
| CI and containers | `.github/workflows/ci.yml` defines Release checks, frontend/browser work, Docker smoke and ML verification; API Dockerfile builds SPA and .NET into one origin; worker is separate. | Defined workflow is not evidence of a green hosted run today. A CI message calling the no-key explanation “AI verified” establishes deterministic fallback, not hosted LLM quality. |
| Observability | Operation/correlation/request/trace IDs, privacy filtering, producer/consumer propagation and console exporter; `OperationTracingTests.cs`. | PostgreSQL readiness exists; worker has no HTTP health probe. Metrics and cloud trace exporter are not wired. Console traces need a demonstrated query/join to be useful operating evidence. |

### CardSim provenance and evaluation cautions

The wrapper records upstream revision `eb8b73cf78a6f3267c219417a79b9d1e4d8c9c5e`, resolves external simulator resources, and disables silent synthetic fallback unless explicitly opted in. The upstream research is [Allen, CardSim, FEDS 2025-017](https://www.federalreserve.gov/econres/feds/files/2025017pap.pdf), with [simulator source](https://github.com/jeffallen13/cardsim). Preserve Allen, Federal Reserve/DCPC sources and existing notices; no institutional endorsement is implied. The repository's public-domain statement was not independently resolved from license text in this browsing session.

The committed portable artifact records a test set of 8,964 rows / 90 positives, average precision about 0.75365, 60 true positives, 26 false positives and 30 false negatives at threshold 0.46. These are **artifact-recorded historical metrics**, not rerun results or production fraud performance. `average_precision_score` supplies the metric labeled PR-AUC. Three C# fixtures use approximately `1e-6` tolerances after rounding; that does not justify an unrestricted “bit-exact” claim for all floating-point inputs.

The chronological train/calibration/validation/test split and exclusion of target/posterior fields are useful controls. However, `experiment.py` consumes upstream labels generated before splitting; the documented whole-simulation percentile labeling coupling is not removed simply by chronological splitting. The older plan's training-frozen label threshold remains a proposal. Its cost-optimal threshold calculation uses test labels: treat that as exploratory test analysis, never a validation-selected deployable threshold. Selecting a model after comparing test reports also consumes the holdout. Keep the fixed artifact for the demo and qualify the research claims before further experiments.

## Ranked gaps and contradictions

1. **Reproducible evidence:** connect already implemented browser recovery, background interruption, receipt deduplication and ledger verification into one bounded run. Persist a sanitized evidence bundle with revision and observation times. This is the selected milestone, not a financial rewrite.
2. **Cloud readiness:** deployment script is preparation, not a working Azure deployment. It starts migrations without awaiting success, uses a broad Azure-services PostgreSQL firewall option and an administrative DB credential for runtime, omits explicit probes/managed identity/budgets/Bicep, deploys RabbitMQ without storage, prints secret-bearing command arguments and defaults to an incomplete model endpoint. Its `--max-replicas 0` stop commands conflict with the documented minimum maximum of 1. Public API min=0 can wake on traffic. Correct before provisioning.
3. **Claim grounding:** investigator accepts claims with any existing citation; it does not enforce semantic agreement. Its “payment first” rule is prompt guidance, whereas final payment evidence presence is checked in code. In the deterministic risk explanation, `hasDoubleEntryJournal` is an existence query but the wording says “verified ... balanced journal.” Database guarantees help, but the reader has not performed that advertised check. Refine wording or expose an explicit check; do not describe this as observed accounting corruption.
4. **Documentation and provenance:** `current-architecture.md` and `operations-runbook.md` still say no journal, consumer, readiness dependency or lease recovery, contradicting current code. `cardsim-and-agentic-ai-plan.md` mixes proposed dedicated DB role/label changes with historical findings. The Azure plan confuses general assistant and investigator switches. This review establishes precedence; out-of-scope historical files were preserved.
5. **User validation and application readiness:** there is no measured operator comprehension or independent ownership assessment. More screens or more AI would not resolve this. Add consent-based feedback, practice explanations, and obtain real peer review/collaboration evidence.

## Employer evidence: explicit requirements vs portfolio interpretation

All links accessed **2026-11-09**. Postings can disappear or change; visible Apply links do not establish that an application will be accepted. Eligibility and work authorization must be checked for the actual cycle and location.

| Official source / level / location | Explicit source evidence and eligibility | Interpretation for LedgerForge |
| --- | --- | --- |
| [Microsoft recent-graduate guidance](https://careers.microsoft.com/v2/global/en/recentgraduate), graduate pathway, global; [technical interviewing](https://careers.microsoft.com/v2/global/en/hiring-tips/technical-interviewing.html) | Guidance describes engineering, collaboration and troubleshooting; interviews assess problem solving, design, coding and testing. Role-specific CS preparation includes algorithms/data structures. **No verified current graduate SWE requisition or December 2027 window was retrievable.** [Official application search](https://apply.careers.microsoft.com/careers?query=software%20engineer&experience=Students%20and%20graduates) was inaccessible to the research tool. | Explain a customer failure scenario, test boundaries and operating decisions. .NET/Azure are relevant experiences but neither is established here as a universal graduate requirement. |
| [Stripe Software Engineer, New Grad, 8130876](https://stripe.com/careers/listing/software-engineer-new-grad/8130876), University, Bengaluru | Degree by **summer 2027**, at most 18 months professional experience excluding internships; programming fundamentals, collaborative work, learning unfamiliar systems, written communication and critically validating AI-assisted output. Listed languages are Java, Ruby, JavaScript, Scala and Go; fundamentals are transferable. Apply link visible. **December 2027 falls outside this degree window**, absent equivalent-experience eligibility confirmed by recruiting. | Payment correctness, integration/debugging, tests and written decisions fit well. Do not claim C# is Stripe's preferred language or that solo project work substitutes for explicit collaboration evidence. |
| [Amazon SDE – 2026 (US), 3177934](https://www.amazon.jobs/en/jobs/3177934/software-development-engineer-2026-us), SDE-I, Seattle plus possible US locations | General-purpose programming (including C#), data structures/algorithms or OOD, relevant degree in progress/obtained. Project/internship experience is preferred; lifecycle ownership, testing, operations and communication appear in the role. 2026 cohort; no precise graduation-date interval in retrieved text. **December 2027 start eligibility unknown**, not assumed. Apply link visible. | Show lifecycle ownership through a reproducible failure drill and deployment/runbook. Azure demonstrates transferable cloud skills; posting prefers AWS, so do not claim direct platform alignment. |
| [Atlassian Software Engineer, 2027 Graduate U.S., 25813](https://www.atlassian.com/company/careers/details/25813), graduate, hybrid Seattle | Full-time degree enrollment, graduation by **August 2027**, programming and ML fundamentals, development evidence, APIs/cloud and data structures. Agentic exposure is preferred. Posting says no work sponsorship and not eligible for F1/J1 students. Apply link visible. **December 2027 is outside the graduation window**; personal immigration status was not inferred. | Existing APIs, scikit-learn and bounded tool orchestration already give relevant examples. Adding frameworks to collect keywords is unnecessary. |

Research quality notes: a Microsoft IC2 Redmond result was found on a [third-party listing](https://earlyvia.com/microsoft/software-engineering-ic2-11e2c409), which explicitly says unavailable; its supposed official apply redirect returned 404. It is not treated as verified employer requirements. A [Google 2026 graduate URL](https://www.google.com/about/careers/applications/jobs/results/111007517923779270-software-engineer-university-graduate-2026) returned “Job not found”; an early-career URL also returned no role. Neither supplies current qualifications. Amazon and Atlassian are the two additional employers with usable official postings. Future 2028-start/late-2027 graduate windows, team needs and visa policies remain unknown.

No framework, cloud deployment or portfolio project guarantees an interview. Preserve C#/.NET, PostgreSQL, RabbitMQ and React. Strengthen transferable reasoning; practice a second interview language only if an actual role/process needs it.

## Small interview-discussion sample

These are **unverified public anecdotes**, subject to selection bias and changing processes. Summaries deliberately omit specific interview questions. Dates below are publication dates surfaced by search; event dates are only as described by authors. No confidential question collection was used.

| Source | Date; role; region; evidence type | Useful preparation theme |
| --- | --- | --- |
| [Microsoft onsite account](https://www.reddit.com/r/leetcode/comments/1no3uiz/microsoft_new_grad_swe_1_final_onsite_interview/) | 2025-09-23; author uncertain whether new grad/SWE1; USA; purported firsthand, deleted author | Mix of behavioral discussion, algorithms, adapting an approach, explaining debugging and test cases. |
| [Stripe post-HM account](https://www.reddit.com/r/csMajors/comments/1pfcvb9/stripe_posthm_round_interview_response_also/) | 2025-12-06; new grad; US; purported firsthand with later offer update | Practical programming, integration, bug investigation, maintainability and explaining decisions. |
| [Stripe new-grad account](https://www.reddit.com/r/leetcode/comments/1tkb1iw/stripe_new_grad_interview_experience/) | 2026-05-22; new grad SWE; region not established; purported firsthand, includes networking link | Debugging unfamiliar systems and identifying preparation gaps. Lower confidence in representativeness; networking/self-promotion does not validate the story. |

Across this small sample, code reading/debugging, communication and project explanation matter alongside algorithms. Microsoft's official guidance separately supports coding/testing/DSA preparation; anecdotes do not establish mandatory round structures or grading rules. Upcoming-interview advice requests, generic speculation, senior-only stories, and interview-tool promotional communities were not used to select features.

Outside LedgerForge: practice timed arrays/maps/graphs/trees and complexity; read unfamiliar small codebases; integrate a public mock API with retries/error handling; conduct mock interviews and behavioral discussions. Do not turn this application into a repository of interview exercises. A solo AI-assisted repository cannot demonstrate actual multi-person collaboration without peer work or review evidence.

## Primary user and problem hypothesis

The strongest honest positioning is **a payment reliability and investigation workspace for a developer acting as a support operator in a simulated environment**. Current Admin authorization fits a technical operator, not a public support product. One workflow: a customer submits a fictional card payment, the server commits but the response disappears, then a stopped worker delays the background audit. The developer must answer: did money move, can the original request be retried, and what evidence is missing?

CRUD cannot answer that safely: a transfer row alone neither identifies an uncertain request nor proves balanced accounting or consumer completion. LedgerForge already supplies retained idempotent outcomes, journals, outbox/inbox observations, audit receipts and advisory risk evidence. The customer UI now prevents an earlier identical payment from confirming a different uncertain request. The operator workflow still requires manually joining views and, today, an enabled LLM for the investigator endpoint. Faster diagnosis, lower confusion and usefulness for others remain **hypotheses**, not measured savings or demand.

Usability exercise: invite **3–5 consenting classmates/developers**, using only fictional sessions. Give each the same lost-response/delayed-audit scenario with no implementation briefing. Ask them to identify payment status, safe retry action, pending background work and risk limitations. Observe time, task completion, mistaken second-key retries and payment/audit conflation. Compare the deterministic evidence view with optional narrative, counterbalancing order. Proposed target: at least 4 of 5 correctly answer all four questions within five minutes, with zero unsafe retry recommendations. Report raw counts/quotes with consent, not significance or customer demand. No participants were recruited during this review.

## Next milestone and sequence to graduation

The [roadmap](../roadmap/next-milestone.md) compares exactly three implementation candidates. Choose the reliability evidence demonstration (approximately **4–7 focused engineering days**, estimate with test prerequisites present). Azure deployment follows; AI evaluation uses the same fixtures and evidence contract rather than a new assistant.

| Period | Concrete outcome |
| --- | --- |
| Nov–Dec 2026 | Deliver joined reliability drill; refine claim wording, collect fresh disposable-suite evidence, invite consent-based feedback. Prepare resume with accurate attribution and identify summer-2027 internship eligibility now. |
| Jan–Feb 2027 | Correct infrastructure/runbook gaps, capture region-specific quote, then separately authorize Azure provisioning. Achieve HTTPS demo, recovery evidence, operating/cleanup procedure by the existing February 28 target if feasible. |
| Mar–May 2027 | Evaluate existing investigator against deterministic baseline; optional paid evaluation only with a separately approved limit. Improve only demonstrated failures. Obtain peer code review and real collaboration evidence. |
| Jun–Aug 2027 | Freeze scope unless feedback exposes a material gap. Practice independent coding/debugging and three evidence-backed stories. Recheck late-2027/2028-start graduate postings weekly during active application windows; do not wait for graduation. |
| Sep–Dec 2027 | Apply to roles whose exact dates, region and authorization fit. Maintain a small working demo and offline recording; tailor CV explanations and practice mock interviews. Recheck postings, SDK/model lifecycle and costs before every live session. |

This sequence is a planning recommendation, not an assertion about unpublished employer recruiting calendars. Internship availability, permitted work locations and start-date flexibility need Chandu's input.

## Five-minute demonstration

1. **0:00–0:40:** state fictional-money scope and operator's question; show commit/schema/run IDs and a fresh customer session.
2. **0:40–1:40:** submit payment B with a controlled post-commit response interruption; reconcile using B's original key. Show B's receipt, one debit/journal, and separate advisory status. Optional pre-server variant must not identify earlier identical payment A as B.
3. **1:40–2:40:** show stopped/interrupted worker and pending delivery evidence. Payment remains completed. Explain publisher confirmation vs consumer receipt; show a claimed-lease recovery variant in the saved full evidence if timing exceeds this slot.
4. **2:40–3:40:** resume worker, observe eventual one semantic receipt and unchanged financial balances; show balanced postings and separately named global reconciliation.
5. **3:40–4:30:** inspect timestamped evidence. Optional existing agent selects allowlisted tools; demonstrate customer denial and model-unavailable deterministic view. Model narrative must not claim bank settlement, fraud certainty or live broker inspection.
6. **4:30–5:00:** show HTTPS Azure journey/trace when actually deployed, otherwise label the local recording clearly; state limits and cleanup/cost procedure.

## Three interview stories grounded in repository evidence

These are technical story outlines to rehearse and verify, **not manufactured first-person employment or sole-authorship claims**.

| Challenge and evidence | Decision/trade-off to explain | Defensible outcome and limit |
| --- | --- | --- |
| Unknown response matched an earlier identical payment; `bankingApi.ts`, risk reconciliation service, `demo.spec.ts` earlier-identical scenario; learning journal challenge 21 | Use original request identity plus user/operation scope; preserve key on 404; separate committed payment from assessment. Why payload matching and a new key are unsafe. | Source/test scenario now distinguishes A/B; recorded browser results are historical. Memory-only state does not survive reload. No real production incident claimed. |
| Worker can crash between publish, effect commit and acknowledgment; `OutboxMessageClaimer`, `DurableInbox`, `DurableInboxTests` commit-confirmation/lease cases | At-least-once delivery, stable IDs, lease fencing, durable dedupe and a permanent semantic receipt. Why duplicate transport messages cannot be eliminated with one database transaction. | One audit receipt is the intended durable effect; finance is already committed. Broker storage loss and global reconciliation are separate concerns. |
| Advisory evidence can fail after a successful financial commit; risk service, nullable features, evaluator and missing-assessment integration/browser scenarios | Keep inference after posting, fail open with explicit Unavailable, avoid invented noon/zero-distance defaults, distinguish deterministic explanation from model execution. Explain synthetic labels and calibration limits. | Source preserves confirmed payment and unavailable risk facts. No measured production accuracy, cost savings or live-model reliability established. |

## Authorship and maintenance

Git history attributes reviewed changes to Chandu Esukula display-name variants. Existing Portuguese material, source structure and historical audit provenance must remain intact. No root LICENSE/NOTICE was found; `ml/pyproject.toml` declares MIT, which is not proof of licensing for the entire inherited repository. Public visibility and commit metadata do not establish all rights or original authorship. Obtain source/rights provenance before advertising the whole project as licensed open source; do not rewrite history.

A defensible portfolio description: “I developed and reviewed LedgerForge's payment reliability demonstration, building on the repository's existing banking implementation and acknowledged simulator sources, with AI assistance for implementation/review.” Refine that sentence to actual work Chandu can explain and contribution history; do not claim independent implementation of every line. This assessment was AI-assisted source review and public research, not personal hiring/production experience.

Keep the working stack. A notable maintenance constraint is [MassTransit v9 licensing](https://masstransit.massient.com/configuration/license): it requires a license, while this repository pins 8.2.5. No major upgrade or replacement is recommended here; version-specific maintenance/security and license review must precede a future upgrade. No full dependency vulnerability audit was performed.

## Implementation handoff and decisions

Use the complete bounded [implementation prompt](../roadmap/next-milestone.md#implementation-prompt) for the next task and the [AI refinement prompt](ai-opportunities-2027.md#bounded-implementation-prompt) after the deterministic baseline exists. Neither document authorizes spending, installation or deployment.

Only a few preferences remain: monthly Azure budget and demo uptime; whether a separate managed RabbitMQ account is acceptable; target work regions/start dates/work-authorization constraints; and whether to authorize a small hosted-model evaluation later. No missing preference prevents the selected local reliability milestone.
