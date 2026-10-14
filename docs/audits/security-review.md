# Security review

Audit date: 2026-10-14. Findings distinguish inspected code from runtime verification. No exploitation, credential validation, production data inspection, or dynamic security testing was performed. The coordinating baseline includes a NuGet advisory metadata scan, summarized below. Build/test results belong in baseline-report.md.

## Existing protections

JWT validation checks issuer, audience, signing key, and lifetime with one minute clock skew (`src/Banking.Api/Program.cs:83-95`). Registration assigns Customer internally rather than trusting a requested role (`src/Banking.Infrastructure/Auth/AuthService.cs:32-39`). Passwords use per-password random salt, PBKDF2-SHA256, and fixed-time comparison (`src/Banking.Infrastructure/Auth/Pbkdf2PasswordHasher.cs:8-49`). Refresh tokens contain 64 random bytes and only their SHA256 hashes are stored (`src/Banking.Infrastructure/Auth/Sha256RefreshTokenProtector.cs:9-18`; `AuthService.cs:140-146`). These mechanisms are implemented; this report does not certify their end-to-end security.

Protected financial controllers require authentication. Account activation/deactivation additionally require Admin (`src/Banking.Api/Controllers/AccountsController.cs:71-86`). Service-side ownership guards exist for account reads (`src/Banking.Infrastructure/Accounts/AccountService.cs:199-206`), deposits (`src/Banking.Infrastructure/Deposits/DepositService.cs:154-161`), source transfers (`src/Banking.Infrastructure/Transfers/TransferService.cs:236-243`), statements (`src/Banking.Infrastructure/Statements/StatementService.cs:23-31`), and PIX key creation (`src/Banking.Infrastructure/Pix/PixService.cs:144-151`). Statement SQL binds parameters (`StatementService.cs:51-65`); transfer row-lock SQL uses interpolation through EF's parameterized API (`TransferService.cs:207`). No SQL-injection defect is asserted.

## Findings and smallest effective next changes

| ID | Priority | Evidence and impact | Proposed acceptance criterion |
| --- | --- | --- | --- |
| SEC-01 | P0 before exposure | Base API config contains a public development signing key (`src/Banking.Api/appsettings.json:5-10`), repeated in Compose (`docker-compose.yml:9-11`); production startup accepts it and options have no startup validation (`DependencyInjection.cs:50-62`). If deployed with these defaults, anyone knowing the key can mint trusted tokens including Admin claims. This is a configuration vulnerability conditional on using the supplied defaults, not evidence of a compromised deployment. | Non-development startup rejects missing/default/weak keys and invalid issuer/audience/lifetimes; private environment config supplies key; tests verify failure before listening. |
| SEC-02 | P1 | Refresh reads active state then revokes/inserts without a concurrency token or conditional write (`AuthService.cs:79-99`; `RefreshTokenRecordConfiguration.cs:35-47`). Two concurrent requests can both read active and issue successors. ReplacedByTokenHash is stored but no family replay revocation is implemented. | Exactly one concurrent rotation succeeds; replay revokes the token family under a documented policy. |
| SEC-03 | P1 | Generic fixed-window limiter allows 1,000 requests/minute per subject/IP (`src/Banking.Api/Program.cs:102-120`); there is no login-specific policy or lockout in `AuthService.cs:53-73`. Limits live in process and do not aggregate across instances. | Add measured auth-specific throttling with concurrency and multi-instance expectations documented; avoid account-enumerating failures. |
| SEC-04 | P1 local | Compose publishes PostgreSQL, Redis, AMQP, and broker management ports without loopback binding (`docker-compose.yml:43-68`). Database defaults and guest broker credentials are tracked local examples. Redis is not authenticated in Compose. Actual reachability depends on host firewall and Docker networking. | Bind developer ports to loopback and use dedicated local credentials; test host reachability expectations. |
| SEC-05 | P1 | `.dockerignore:1-10` omits `.env` and local logs/PID folders while both Dockerfiles copy the entire context (`src/Banking.Api/Dockerfile:13`, `src/Banking.Worker/Dockerfile:12`). An existing ignored .env could enter a build stage/cache; presence of secrets is not established. | Exclude environment/secrets/runtime artifacts from context and verify context listing. |
| SEC-06 | P2 | Logout accepts an authenticated caller but does not pass caller identity; service revokes any matching supplied refresh token (`AuthController.cs:77-84`; `AuthService.cs:104-115`). Token knowledge is required; this is not arbitrary revocation by user ID. Existing access JWTs remain valid until expiry. | Bind logout to caller/token ownership or explicitly document bearer-token revocation semantics; test cross-user and post-logout access expectations. |
| SEC-07 | P2 | PBKDF2 cost is hardcoded 100,000 (`Pbkdf2PasswordHasher.cs:10`) and no rehash-on-login path exists (`AuthService.cs:61-70`). | Benchmark acceptable cost on intended hardware, adopt current policy, preserve old-hash verification with opportunistic upgrade. |
| SEC-08 | P2 | API has no configured HTTPS redirection/HSTS/forwarded headers (`Program.cs:132-145`); Compose uses HTTP (:7). No deployment proxy configuration exists in this scope. | Document TLS termination and trusted proxy configuration before any public deployment; verify external transport. |

Other limits: Swagger is enabled in every environment (`Program.cs:133-137`); decide intentionally whether to expose it. Correlation header is accepted without a length/format bound (`Middleware/CorrelationIdMiddleware.cs:11-18`), increasing log cardinality. Request logs and console traces exist, but there is no verified financial audit-log policy or retention/redaction policy. JWT payload includes email (`JwtTokenFactory.cs:18`), so clients must treat tokens as personal data. No CORS policy is configured; absence of permissive CORS is not a vulnerability.

Development seeding uses uppercase normalized email (`DevelopmentDataSeeder.cs:38-49`), while registration/login use lowercase (`AuthService.cs:150-157`). Strong inference: seeded users are not found by the normal PostgreSQL case-sensitive login query; a lowercase registration may coexist with the uppercase seed. Development seeding includes a shared sample password (:50), is gated by Development (`Program.cs:127-130`), and must stay isolated. This is a correctness/identity issue, not a proven production admin takeover.

## Verification required

Add actual PostgreSQL tests for refresh races, user ownership across every endpoint, forged/expired/wrong-audience tokens, default-key startup rejection, and seed normalization. Run dependency vulnerability checks and secret scanning without printing secret values. No CVE or live secret is claimed solely from a version or sample configuration.

## Baseline dependency scan evidence

The coordinating baseline audit ran NuGet vulnerability checks; output is `/tmp/banking-audit-20261014/vulnerable.log`. Reported transitive advisories: API OpenTelemetry.Api 1.9.0, Moderate GHSA-g94r-2vxg-569j; test projects System.Net.Http 4.3.0, High GHSA-7jgj-8wvc-jh57, and System.Text.RegularExpressions 4.3.0, High GHSA-cmhx-cq75-c4mj; integration SSH.NET 2025.1.0, High GHSA-q939-rpr3-3284 and GHSA-mggc-4xg6-vcxf. These are verified scan results reported by the baseline audit, not proof of application-level exploitation. Prioritize the deployed API dependency, then trace test-only dependencies and applicable advisory conditions before upgrading. Preserve scan output and rerun after a controlled dependency update.

## Inspection scope shared by these reviews

The following 64 repository files were read in full for the security, distributed systems and modernization reviews. Related file references use full paths on first mention or the uniquely named file thereafter. Generated build outputs were excluded; searches of source/tests established usage but do not count as full test-file inspection. Other agents audit remaining repository files.

- `.dockerignore`
- `.editorconfig`
- `.github/workflows/ci.yml`
- `.gitignore`
- `docker-compose.yml`
- `scripts/project-local.sh`
- `scripts/start-local.sh`
- `scripts/stop-local.sh`
- `src/Banking.Api/Banking.Api.csproj`
- `src/Banking.Api/Controllers/AccountsController.cs`
- `src/Banking.Api/Controllers/AuthController.cs`
- `src/Banking.Api/Controllers/AuthResponse.cs`
- `src/Banking.Api/Controllers/CreatePixKeyRequest.cs`
- `src/Banking.Api/Controllers/DepositRequest.cs`
- `src/Banking.Api/Controllers/DepositsController.cs`
- `src/Banking.Api/Controllers/PayPixRequest.cs`
- `src/Banking.Api/Controllers/PixController.cs`
- `src/Banking.Api/Controllers/StatementController.cs`
- `src/Banking.Api/Controllers/TransferRequest.cs`
- `src/Banking.Api/Controllers/TransfersController.cs`
- `src/Banking.Api/Dockerfile`
- `src/Banking.Api/Middleware/CorrelationIdMiddleware.cs`
- `src/Banking.Api/Program.cs`
- `src/Banking.Api/Properties/launchSettings.json`
- `src/Banking.Api/Validation/AuthRequestValidators.cs`
- `src/Banking.Api/Validation/FinancialRequestValidators.cs`
- `src/Banking.Api/appsettings.Development.json`
- `src/Banking.Api/appsettings.json`
- `src/Banking.Application/Banking.Application.csproj`
- `src/Banking.Domain/Banking.Domain.csproj`
- `src/Banking.Infrastructure/Accounts/AccountService.cs`
- `src/Banking.Infrastructure/Auth/AuthService.cs`
- `src/Banking.Infrastructure/Auth/IPasswordHasher.cs`
- `src/Banking.Infrastructure/Auth/IRefreshTokenProtector.cs`
- `src/Banking.Infrastructure/Auth/JwtOptions.cs`
- `src/Banking.Infrastructure/Auth/JwtTokenFactory.cs`
- `src/Banking.Infrastructure/Auth/Pbkdf2PasswordHasher.cs`
- `src/Banking.Infrastructure/Auth/RefreshTokenRecord.cs`
- `src/Banking.Infrastructure/Auth/RefreshTokenRecordConfiguration.cs`
- `src/Banking.Infrastructure/Auth/Sha256RefreshTokenProtector.cs`
- `src/Banking.Infrastructure/Auth/UserRecord.cs`
- `src/Banking.Infrastructure/Auth/UserRecordConfiguration.cs`
- `src/Banking.Infrastructure/Banking.Infrastructure.csproj`
- `src/Banking.Infrastructure/DependencyInjection.cs`
- `src/Banking.Infrastructure/Deposits/DepositService.cs`
- `src/Banking.Infrastructure/Outbox/OutboxMessageRecord.cs`
- `src/Banking.Infrastructure/Outbox/OutboxMessageRecordConfiguration.cs`
- `src/Banking.Infrastructure/Outbox/OutboxStatus.cs`
- `src/Banking.Infrastructure/Outbox/OutboxWriter.cs`
- `src/Banking.Infrastructure/Persistence/BankingDbContext.cs`
- `src/Banking.Infrastructure/Persistence/DatabaseMigrationExtensions.cs`
- `src/Banking.Infrastructure/Persistence/EventStore/EventStoreRecordConfiguration.cs`
- `src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs`
- `src/Banking.Infrastructure/Pix/PixService.cs`
- `src/Banking.Infrastructure/Seed/DevelopmentDataSeeder.cs`
- `src/Banking.Infrastructure/Statements/StatementService.cs`
- `src/Banking.Infrastructure/Transfers/TransferService.cs`
- `src/Banking.Worker/Banking.Worker.csproj`
- `src/Banking.Worker/Dockerfile`
- `src/Banking.Worker/OutboxPublisherWorker.cs`
- `src/Banking.Worker/Program.cs`
- `src/Banking.Worker/Properties/launchSettings.json`
- `src/Banking.Worker/appsettings.Development.json`
- `src/Banking.Worker/appsettings.json`
