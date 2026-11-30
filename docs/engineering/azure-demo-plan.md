# LedgerForge: zero-spend Azure engineering demonstration

**Decision: 2026-11-10 (America/Chicago). Cloud spending authorization: $0. No live Azure deployment.** Chandu Esukula's non-commercial graduate-student portfolio; graduation December 2027, targeting Microsoft, Stripe and similar roles. No affiliation implied.

This is a local backend demonstration plus an **undeployed Azure infrastructure design**. Do not provision resources, start a trial, attach billing, publish images, use paid APIs or deploy. No credits, student benefit, free tier, model access, subscription or regional quota are assumed. Do not run the preserved Azure helper's mutating modes. There is no remaining budget/broker purchase decision to approve. This supersedes the [historical cost/deployment preflight](azure-deployment-preflight-history.md); its commands are not current instructions.

Local runtime results and source review are the portfolio evidence; a screen recording is scripted but not yet produced. They are not proof that the backend runs in Azure. No static webpage is offered as substitute cloud-runtime evidence.

## Reused work and bounded additions

Verified branch `feat/phase0-baseline-and-cardsim-audit`, HEAD `fa293a0f0fadcc9b7a0256a343760c2cc142ccb6`. The prior preflight's uncommitted modifications and offline test file were present at task start and preserved. Policy and current source/configuration were inspected. No applicable AGENTS.md was found in the earlier preflight; no subagents used.

| Existing artifact | Reuse in this demonstration |
| --- | --- |
| API Dockerfile | React bundle in `/app/wwwroot`, .NET API on 8080, non-root runtime, in-process CardSim CPU evaluator. Same image runs `--migrate-only`. |
| Worker Dockerfile / MassTransit services | Separate outbox publisher and durable-inbox transfer audit consumer. Startup waits for receive topology. |
| PostgreSQL financial services | Atomic transfer/journal/idempotency/outbox transaction, integer minor units, local and global reconciliation. No financial code changes. |
| Evidence GET / health endpoints | Admin-only deterministic transfer investigation; `/health/live`, DB-connectivity `/health/ready`. No LLM required. |
| Existing reliability runner/tests | Historical local evidence for dropped-response recovery, stale-lease fencing and observed duplicate delivery. Not Azure proof. |
| Hardened Azure helper + 8 stub tests | Preserve exact-execution migration gate, secret-output suppression and recorded-revision lifecycle logic. Mutating branches are tested **only with a fake Azure executable**. |

Added four local Bicep modules, a dependency-free offline checker, a dedicated local Compose stack, a loopback HTTP demonstration driver with four synthetic unit tests, and recording/interview guidance. No application features, cloud transport, new packages or deployment workflow added.

## Undeployed Azure design

Source entry point: [main.bicep](../../deploy/azure/bicep/main.bicep). All resources below would be billable if deployed; **none is authorized**. Defaults are candidates, not availability findings.

| Module | Proposed resources and intent |
| --- | --- |
| [platform.bicep](../../deploy/azure/bicep/platform.bicep) | East US 2 candidate; dedicated VNet, separate ACA `/23` and PostgreSQL `/27` delegated subnets, linked private DNS; PostgreSQL Flexible Server 16/B1ms/32 GiB/seven-day backup/no HA, explicit app DB; Consumption ACA environment and 30-day Log Analytics workspace. No public DB access or broad Azure-services firewall rule. |
| [migration.bicep](../../deploy/azure/bicep/migration.bicep) | Manual one-shot job, exact API image, `dotnet Banking.Api.dll --migrate-only`, 300s replica timeout/one retry/completion one/parallelism one. Does not start automatically. |
| [applications.bicep](../../deploy/azure/bicep/applications.bicep) | API/SPA 0.5 vCPU/1 GiB, min 0/max 2, external HTTPS-only ingress to 8080, explicit startup/liveness/readiness HTTP probes; worker 0.25 vCPU/0.5 GiB, one replica/no ingress; single revision mode. Both model switches false. |
| Main phases | Default `migration` includes platform/job only. `application` also describes API/worker. Phase selection is **not a migration success gate**. A separate orchestrator must prove terminal success for the execution it started before permitting writers. No deployment is run to exercise either phase. |

External RabbitMQ is a host/vhost/AMQPS credential dependency in the design, **not an account/resource being purchased or created**. No claim of a free managed broker. Self-hosted local RabbitMQ has a persistent project volume and stable hostname; this validates a local deployment choice only, not a managed broker's durability/HA. There is no broker replacement or cloud message service expansion.

Official Microsoft references checked 2026-11-10: [Container Apps ARM/Bicep schema](https://learn.microsoft.com/en-us/azure/templates/microsoft.app/2025-01-01/containerapps), [jobs schema](https://learn.microsoft.com/en-us/azure/templates/microsoft.app/2025-01-01/jobs), [managed environments schema](https://learn.microsoft.com/en-us/azure/templates/microsoft.app/2025-01-01/managedenvironments), [PostgreSQL schema](https://learn.microsoft.com/en-us/azure/templates/microsoft.dbforpostgresql/2024-08-01/flexibleservers). Pinned API versions are deliberate review surfaces; documentation review is not compiler or service validation.

## Engineering controls and unimplemented cloud gates

| Concern | Design / evidence / limitation |
| --- | --- |
| Identity | Apps/job declare system-assigned identities with no Azure roles by default. No subscription Owner grant. A hypothetical deployer would need scoped resource permissions; role assignments need separate bootstrap rights. No login, role assignment, subscription or quota check performed. Managed identity declaration alone does not authenticate Npgsql, RabbitMQ or private GHCR. |
| Secret delivery | `@secure()` parameters for DB administrator password, separate migration/runtime connections, JWT and broker/pull credentials; native ACA secrets + `secretRef`; no secret outputs. No filled parameter files generated. Deployment would need protected secret injection without history/debug/resource dumps; this path is not executed. Key Vault/OIDC are possible follow-up designs, not configured features. Runtime DB DML roles must be created/granted separately; no automatic passwordless DB support claimed. |
| Image access | API/worker/job support optional private-registry server/user/password secret references; empty server means public images. Actual image existence, digest/architecture and registry permissions remain unchecked. Use immutable `linux/amd64` images for a hypothetical ACA deployment; current host is arm64. **No images published or cloud pulls attempted.** |
| Network | API alone has public HTTPS ingress; worker/job no ingress. DB has private VNet access and DNS link, no public endpoint. AMQPS 5671 outbound to an external broker; DB connections require `SslMode=VerifyFull`. Native DNS, egress, certificate chains, subnet delegations and SKU capacity have not been tested. [VNet integration](https://learn.microsoft.com/en-us/azure/container-apps/vnet-custom), [private PostgreSQL](https://learn.microsoft.com/en-us/azure/postgresql/network/concepts-networking-private). No assumption that the old public-firewall helper implements this Bicep network. |
| Probes | Startup/live use `/health/live`; readiness `/health/ready`. Readiness proves connectivity, **not schema version**. Worker has no HTTP listener; process restart/progress evidence replaces invented HTTP probes. Timings are proposals, not measured ACA cold starts. [Probe guidance](https://learn.microsoft.com/en-us/azure/container-apps/health-probes). |
| Migration gate | Startup migration disabled for normal hosts. Same API image used for the migration job; valid JWT configuration still required. Preserved shell gate captures returned execution name and polls that exact execution; failure/timeout/unknown/error refuses rollout. Timeout may leave the job running; retries require inspection. One job's parallelism does not serialize all deployments. Bicep dependencies only order resource creation; they cannot establish job success. [Jobs](https://learn.microsoft.com/en-us/azure/container-apps/jobs). |
| Startup/scale | Local Compose enforces successful migration before worker/API, worker service started before API; actual topology verified by receipt polling. Bicep application resources can be created concurrently; an orchestrator must hold public acceptance until worker topology and API health succeed. Single revision mode simplifies traffic but is not a coordinated API/worker transaction. No live autoscaling result claimed. |
| Observability | Existing operation/correlation/trace propagation and JSON/console telemetry reused. Bicep wires ACA logs to a small workspace (0.1 GB/day quota, 30-day retention). Neither quota nor a budget is a spending cap. Proposed queries join operation IDs across API/worker/outbox/receipt; ingestion/query joins untested. Do not record bearer tokens, raw keys, passwords, private logs or prompt bodies. No cloud exporter/APM validation claimed. |
| Operator access | Local stack intentionally uses existing Development-only Admin fixture on loopback. Public Demo/Customer tokens must remain denied to Admin evidence. Cloud Production seeding would be off; controlled private Admin bootstrap and distinct runtime DB grants remain unimplemented cloud prerequisites. No privileged public-demo credential. |
| Rollback | Retain paired API/worker digest+revision+schema manifests. Verify old-writer/schema/event compatibility on disposable data before coordinated rollback; quiesce writers, switch paired worker/API, rerun acceptance. Single revision mode may require redeploying prior digests rather than traffic-weight switching. Prefer roll-forward for incompatible schema; no automatic down-migration. Existing helper refuses unsafe API-only rollback. All cloud rollback behavior untested. |
| Stop/start/teardown | Preserved helper deactivates all active API/worker revisions and requires explicit revision names on restart; stub-tested only. Hypothetical teardown must inventory dedicated group, external broker/images/identities/logs/backups and verify completed deletion, not just request it. **Do not run any of these cloud operations under zero spending.** Local cleanup is separate below. |

No resource inventory of an existing Azure account is claimed; none was accessed. No Azure lab, trial or free learning environment is assumed or activated. Official documentation and local source study are sufficient for this deliverable. Existing Azure services would not become free by stopping them: storage/backup/registry/log/network costs can remain, and [PostgreSQL restarts after seven days](https://learn.microsoft.com/en-us/azure/postgresql/configure-maintain/how-to-stop-server). That is why this plan creates none.

## Local demonstration and recording

Follow the [portfolio guide](../portfolio-demo-guide.md) for exact local preparation, the five-minute recording script, cleanup and approved résumé wording. The local stack maps to the design as follows:

| Local evidence | Azure design analog | Cloud behavior still untested |
| --- | --- | --- |
| Combined API/React Docker image at localhost:5088 | ACA API app / managed HTTPS ingress | Public TLS/proxy behavior, DNS, cold starts, real revisions/autoscaling |
| Separate local worker, actual stop/start and receipt checks when run | ACA worker revision lifecycle | Platform termination/grace periods, instance restarts, cloud transport/network |
| One-shot Compose migrate service | Manual ACA migration job | RBAC, exact Azure execution response schema, job scheduling/timeouts |
| Project-scoped PostgreSQL 16 volume | Flexible Server/private VNet/DNS | Service TLS, grants, maintenance, backups/PITR, quotas/SKU availability |
| RabbitMQ volume + stable hostname | External managed RabbitMQ AMQPS dependency | Provider account/retention/TLS/quota/HA and broker-loss recovery |
| JSON result and Admin evidence | Authorized observations plus Log Analytics joins | Log ingestion/retention/access/cost, distributed cloud timing |

An existing local Testcontainers suite additionally covers controlled lease expiration/stale-owner fencing and observed transport redelivery/deduplication; the new loopback driver covers a real process stop/start and HTTP API checks when run. Do not describe either as Azure validation. The local Docker/HTTP scenario is now **runtime-verified on 2026-11-10**; see [sanitized evidence](evidence/local-portfolio-2026-11-10.json) and the guide. Docker is reachable through the approved local session. The opt-in localhost operator profile authenticates Admin outside public Demo mode; it is a local test aid, not an additional deployed Azure service. No browser/video or cloud validation is claimed.

## Validation evidence for this change

All checks are local, using existing prerequisites; no tools installed or account operations run.

| Check | Result / precise meaning |
| --- | --- |
| `command -v az`, `command -v bicep` | Both unavailable. No install, login, extension install or compiler download. |
| `python3 deploy/azure/validate-offline.py` | Passed bounded text/structure checks for four Bicep files: balanced delimiters, secure parameter annotations, local module links, non-secret outputs, expected topology/phase/probe/job/AI settings. **Not a Bicep parser/type checker.** |
| Bicep build/lint | **Not performed**: standalone CLI absent. Checker only calls an already-installed standalone `bicep build --no-restore` into a temporary directory if available; never invokes `az`. [Compiler build semantics](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/bicep-cli). Templates remain uncompiled. |
| Azure validate/what-if/provider/schema/subscription/quota operations | **Not performed.** Compilation/static checks would not prove these either. No cloud deployment or operational Azure experience established. |
| `JWT_SIGNING_KEY=OFFLINE_PLACEHOLDER docker compose --env-file /dev/null -p ledgerforge-portfolio --profile operator -f deploy/local/compose.portfolio.yml config --quiet` | Passed Compose configuration parsing/interpolation only. Resolved JSON assertions also passed for the six-service inventory including the opt-in operator profile, loopback-only API/operator ports, no DB/broker/worker/job published ports, migration completion dependencies, disabled model switches, and persistent PostgreSQL/RabbitMQ volumes. This check itself uses no daemon, build or container run. Placeholder is synthetic and never used to start the app. Compose CLI v5.6.1. |
| `PYTHONDONTWRITEBYTECODE=1 python3 deploy/local/test-demo-local-portfolio.py` | **4 synthetic tests passed**: response suppression, scenario pause/recovery sequencing, failed assertion restores worker. These synthetic tests alone establish no HTTP/DB/container behavior; the separately recorded local runtime run does. |
| `bash -n deploy/azure/deploy-azure-demo.sh`; `shellcheck deploy/azure/deploy-azure-demo.sh` | Passed syntax/lint of preserved helper. |
| `python3 deploy/azure/test-deploy-azure-demo.py` | **8 stub tests passed**, including exact-run polling/failure/timeout, secret-output and revision lifecycle scenarios. Fake Azure only. |
| Python source compilation, Markdown links/fences, `git diff --check` | Checked without bytecode output; results recorded in progress. |
| Docker runtime | Docker client/server 29.9.2 reachable in approved local session (sandbox socket denied). No-download local publish/packaging and isolated stack startup passed; migration exit 0, payment/replay/conflict, balanced journal, actual worker recovery/receipt and authorization verified. Canonical multi-stage Docker build/full application suite not rerun. [Runtime evidence](evidence/local-portfolio-2026-11-10.json). |

The completed deliverable is an offline engineering package. The isolated stack is running locally; repeat the verified loopback scenario and record its actual results using the guide. No video has been recorded. No cloud spend, billing activation, publication, deployment, commit or push is needed.
