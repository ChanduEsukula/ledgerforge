# Verified baseline

Date: 2026-10-14 (America/Chicago). Revision: `328c9c0`, branch `main`. Repository root is the banking-api working directory. Initial state: no tracked modifications; existing untracked `test-results.txt` preserved. All application files remained unchanged. A feature branch was not needed for additive audit-only reports; no commit/push performed.

## Environment and commands

macOS 27.0, Darwin arm64. Installed SDKs: 8.0.426 and 10.0.402. Selected SDK: 10.0.402 (no global.json); all eight projects target net8.0. Installed .NET/ASP.NET runtimes: 8.0.32 and 10.0.13. Docker Desktop 4.74.0, engine 29.4.3, linux/arm64.

| Command | Observed result |
|---|---|
| `git status`, `git branch --show-current`, `git log --oneline -15`, `git ls-files`, `git ls-files --others --exclude-standard` | Initial state and 198 tracked files recorded; 47 reachable commits inspected for metadata/content patterns |
| `dotnet --info` | SDK/runtime details above |
| `docker version` | Sandbox socket access denied; access-enabled run verified client/server |
| `dotnet restore Banking.sln` | Access-enabled run successful, all projects up to date |
| `dotnet build Banking.sln` | Successful, 0 warnings, 0 errors; elapsed 1.03s, incremental Debug build |
| `dotnet test Banking.sln --logger "console;verbosity=normal" --results-directory /tmp/banking-audit-20261014/test-results --logger trx` | 22 unit, 4 architecture, 22 integration passed; zero failed/skipped |
| `dotnet test Banking.sln --no-build --no-restore --collect:"XPlat Code Coverage" --results-directory /tmp/banking-audit-20261014/coverage` | Same 48 cases passed; three Cobertura files produced |
| `dotnet format Banking.sln --verify-no-changes --no-restore` | Exit 0; no formatting changes made |
| `dotnet list Banking.sln package --vulnerable --include-transitive` | Completed against NuGet; advisory matches below |
| `dotnet list Banking.sln package --outdated` | Completed; newer versions available, not necessarily compatible replacements |

Initial sandbox restore/build attempts produced no usable result before access-enabled reruns; their empty logs are not passing evidence. Socket restrictions required access-enabled execution for Testcontainers. The fixture created fresh PostgreSQL, Redis and RabbitMQ containers, applied its migrations to the disposable test database and disposed those containers. Existing Compose databases/volumes were not touched. This is API startup evidence through WebApplicationFactory, not a fresh Compose deployment or worker delivery verification. The normal integration run reported 10.09s including fixture overhead; this is test duration, not a throughput benchmark.

## Dependency advisory matches

| Package | Resolved | Severity reported | Affected projects | Advisory |
|---|---|---|---|---|
| OpenTelemetry.Api | 1.9.0 | Moderate | API, integration, architecture | [GHSA-g94r-2vxg-569j](https://github.com/advisories/GHSA-g94r-2vxg-569j) |
| System.Net.Http | 4.3.0 | High | All test projects | [GHSA-7jgj-8wvc-jh57](https://github.com/advisories/GHSA-7jgj-8wvc-jh57) |
| System.Text.RegularExpressions | 4.3.0 | High | All test projects | [GHSA-cmhx-cq75-c4mj](https://github.com/advisories/GHSA-cmhx-cq75-c4mj) |
| SSH.NET | 2025.1.0 | High (two advisories) | Integration | [GHSA-q939-rpr3-3284](https://github.com/advisories/GHSA-q939-rpr3-3284), [GHSA-mggc-4xg6-vcxf](https://github.com/advisories/GHSA-mggc-4xg6-vcxf) |

No matches were reported for Domain, Application, Infrastructure, or Worker by this command. These are resolved dependency metadata findings; affected code loading/exploitability on net8.0 has not been demonstrated. Review transitive parents/runtime assets before override pins. Successful restore did not establish dependency safety.

The outdated scan found newer EF/JWT/ASP.NET 10.x, OpenTelemetry 1.19.x, Dapper 2.1.89, MassTransit 9.2.3, Npgsql EF 10.0.3, Testcontainers 4.16.0 and test tooling releases. Do not bulk-upgrade: framework/provider coupling, breaking APIs and license changes need evaluation. Exact output remains in the local audit logs.

## Coverage and limits

Unit collector: Domain 170/208 lines (81.73%), 31/38 branches (81.57%). Integration collector: 4538/5441 lines (83.40%), 162/296 branches (54.72%). Architecture collector: 0% behavioral coverage because rules inspect type dependencies. Integration assembly line/branch rates: Infrastructure 84.72%/47.43%, API 76.19%/62.74%, Domain 74.51%/63.15%, Application 82.44%/100% (few branches). Generated EF migration code is included; these numbers exaggerate meaningful financial behavior coverage. Overlapping collectors were not summed. Worker is absent from collected coverage.

No clean Release build, coverage threshold, container image build, dependency outage, forced crash, reverse-transfer deadlock, seed login test, production-auth deployment, benchmark, cloud deployment or backup restore was executed. Existing concurrency tests have narrow workloads and passing counts do not certify comprehensive coverage. See testing-review and financial-integrity-report.

## Evidence retention

Raw logs and XML are in `/tmp/banking-audit-20261014/` on this machine; these temporary artifacts are not committed and may expire. They can contain workstation paths or request telemetry, so publish a reviewed/redacted summary instead. `test-results.txt` was read as historical input only and left unchanged. A redacted machine-readable baseline summary is provided with the proposed reports as `baseline-results.json` (new untracked audit artifact until user commits).
