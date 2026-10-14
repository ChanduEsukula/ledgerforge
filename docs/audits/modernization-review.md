# Modernization review

Audit date: 2026-10-14. No framework/package/source upgrade performed. Baseline-report.md owns executed build/test results; compatibility with .NET 10 has not been tested.

## Recommendation

Plan a focused .NET 10 LTS migration soon after recording the .NET 8 baseline. On the user's current date, .NET 8 reaches end of support on **2026-11-10**, while .NET 10 is supported through **2028-11-14**. This is a lifecycle reason to migrate, not a performance claim. Sources: [Microsoft support policy](https://dotnet.microsoft.com/en-us/platform/support/policy), [official end-of-support announcement](https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/).

Current API/domain/application/infrastructure/worker projects target net8.0 (`src/Banking.Api/Banking.Api.csproj:24`; `src/Banking.Worker/Banking.Worker.csproj:4`; the three library project files' TargetFramework properties). CI installs 8.0.x (`.github/workflows/ci.yml:22`); API/worker build and runtime images use 8.0 (`src/Banking.Api/Dockerfile:1-5`; `src/Banking.Worker/Dockerfile:1-4`). No global.json or package lock file was found in the repository search. SDK and transitive resolution reproducibility merit explicit decisions.

| Component | Inspected version/configuration | Proposed evaluation |
| --- | --- | --- |
| ASP.NET authentication / EF | 8.0.11 (`Banking.Api.csproj:10-11`; `Banking.Infrastructure.csproj:12-18`) | Align supported framework and EF/Npgsql major versions together; verify migrations against a disposable database and existing serialization. |
| Telemetry | 1.9.0 API packages (`Banking.Api.csproj:15-18`) | Baseline NuGet scan reports OpenTelemetry.Api Moderate advisory; select patched compatible packages and verify trace export behavior. |
| MassTransit | 8.2.5 worker/infrastructure | Evaluate supported 8.x fixes and compatibility; do not blindly adopt major version. Official [MassTransit docs](https://masstransit.io/documentation/configuration/transports/rabbitmq) now advertise v9 commercial licensing, which needs an explicit ownership/cost decision before migration. |
| Validation / OpenAPI | FluentValidation.AspNetCore 11.3.1 and Swashbuckle 6.9.0 (`Banking.Api.csproj:9,20`) | Check maintained integration options and .NET 10 compatibility; preserve response contracts and validation behavior. No unsupported-package claim solely from age. |
| Images | postgres:16-alpine, redis:7-alpine, rabbitmq:3-management-alpine (`docker-compose.yml:38,55,65`) | Verify current support, pin tested image versions/digests with an update policy, and assess PostgreSQL/broker upgrade separately from code migration. No latest-version claim is made here. |
| CI | Build, format, unit, architecture, integration, Compose build (`ci.yml:24-43`) | Preserve checks; add dependency audit, test artifacts, least-privilege permissions, timeout/concurrency and action pinning under a documented update policy. |

NuGet baseline advisories also include transitive legacy System.Net.Http/regex packages in tests and SSH.NET in integration tests (details in security-review.md). Scan output: `/tmp/banking-audit-20261014/vulnerable.log`; outdated package metadata: `/tmp/banking-audit-20261014/outdated.log`. An outdated report is an evaluation input, not permission to update every package.

## Smallest migration sequence

1. Fix deployed dependency advisories in an isolated reviewed package change; rerun relevant checks.
2. Add a tested SDK selection policy, update all project targets and SDK/runtime images together, and align EF/provider packages.
3. Run clean restore/build/format/unit/architecture/integration checks and both container builds. Test JWT claims, request validation, HTTP contract/error shapes, database migration on disposable storage, event/outbox compatibility and worker publish failure paths.
4. Compare migration SQL before applying anywhere; preserve old event serialization and assembly identity. Document breaking changes and roll-forward/rollback constraints. Renaming is separate work requiring approval.
5. Keep application correctness fixes independently reviewable. No framework upgrade can supply missing lease recovery, ledger invariants or atomic PIX persistence.

## Local operations findings

Dockerfiles already use multistage builds and project-only restore before full context copy. Neither specifies USER (`src/Banking.Api/Dockerfile:16-19`; `src/Banking.Worker/Dockerfile:15-18`); explicitly choose and validate a non-root runtime identity. Image healthchecks and API/worker Compose healthchecks are absent; dependency checks exist. Worker depends on PostgreSQL health, but not API schema migration completion (`docker-compose.yml:31-35`), so a fresh startup can race schema creation. API migrates on every start (`Program.cs:125`; `DatabaseMigrationExtensions.cs:13`); define a single deployment migration phase with separate privileges instead of relying on concurrent replicas.

Both API health endpoints use the same empty health-check registration (`Program.cs:34,144-145`), so readiness does not prove database/broker reachability. Start script runs `docker compose up -d` without a readiness wait (`scripts/project-local.sh:87`); wrapper then prints a fixed localhost:5000 even if API_PORT differs (`scripts/start-local.sh:6`). Optional host-service readiness treats any HTTP response as ready (`project-local.sh:20` has no curl --fail); PID stop only verifies existence, risking stale PID reuse (:64-74). Stop uses compose down without volume deletion (:110), which preserves the named PostgreSQL volume. RabbitMQ has no persistent volume.

Redis is declared as an API startup dependency (`docker-compose.yml:17-18`), but no application Redis integration was found by source search; assess removal only after reviewing tests/documentation. Infrastructure references MassTransit packages but its inspected code does not use them; check dependency graph before cleanup. `.gitignore` is broad conventional generated-file policy; retain its provenance comments. `.editorconfig` defines consistent LF and indentation and is actively used by CI formatting. `.dockerignore` needs environment/runtime-artifact exclusions (security-review.md).
