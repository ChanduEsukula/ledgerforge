# LedgerForge — Security & Threat Model

**Scope:** Non-Commercial Public Portfolio Financial Simulator (Synthetic USD Units Only)  
**Primary Code References:** [`src/Banking.Api/Program.cs`](../src/Banking.Api/Program.cs), [`src/Banking.Api/Demo/DemoSessionFilter.cs`](../src/Banking.Api/Demo/DemoSessionFilter.cs), [`src/Banking.Infrastructure/Auth/`](../src/Banking.Infrastructure/Auth/), [`ml/src/ledgerforge_ml/service/main.py`](../ml/src/ledgerforge_ml/service/main.py), [`infra/azure/`](../infra/azure/)

---

## 1. Security Boundaries & Synthetic Data Policy

LedgerForge is an educational financial systems simulator. It operates under three absolute safety boundaries:

1. **Zero Real Financial Data or Payment Rails:** No real bank accounts, PCI card numbers (PANs), SSNs, or external payment networks (Banco Central PIX, Stripe, ACH, FedNow) are connected. All training and runtime datasets (`CardSim`, `PaySim`, and demo accounts) are 100% synthetic.
2. **Zero Committed Secrets:** `JwtOptionsValidator` fails startup in Production if `Jwt:SigningKey` is missing, shorter than 32 bytes, or set to a placeholder. All Bicep credentials use `@secure()` parameters injected via Container Apps `secretRef`.
3. **Fail-Closed Privileged Endpoints:** Administrative endpoints (`AdminOnly` policy: transfer reversals, reconciliation runs, outbox inspection/replay, and transfer investigation agent) reject anonymous users (`401`) and customer/demo tokens (`403`).

---

## 2. Authentication & Authorization Architecture

### 2.1 Built-In JWT Bearer + Ephemeral Demo Sessions vs. Microsoft Entra ID

| Mechanism | Role in LedgerForge | Implementation Details |
| :--- | :--- | :--- |
| **JWT Bearer Authentication** | Primary API authentication (`Customer` & `Admin` roles) | HMAC-SHA256 signed JWTs (`JwtOptionsValidator.cs` enforces >= 256-bit key entropy), `ValidateIssuer`, `ValidateAudience`, `ValidateLifetime`, `ClockSkew = 1 min`, `MapInboundClaims = false` ([`Program.cs`](../src/Banking.Api/Program.cs#L147-L174)). |
| **Refresh Token Rotation & Hashing** | Persistent user session renewal | Refresh tokens are never stored in plaintext; `Sha256RefreshTokenProtector.cs` stores only SHA-256 digests in `refresh_tokens`, and `AuthService.cs` rotates tokens atomically on `/api/v1/auth/refresh`. |
| **PBKDF2 Password Hashing** | Registered user credentials | `Pbkdf2PasswordHasher.cs` uses `Rfc2898DeriveBytes.Pbkdf2` with SHA-256, 100,000 iterations, random 128-bit salts, and `CryptographicOperations.FixedTimeEquals`. |
| **Public Demo Session Sandbox (`POST /api/v1/demo/sessions`)** | Zero-friction, isolated public portfolio access | Provisions an ephemeral `Customer` identity with pre-funded checking/savings accounts and a 15-minute `demo_session` JWT claim. [`DemoSessionFilter.cs`](../src/Banking.Api/Demo/DemoSessionFilter.cs) enforces: max 100 sessions/day, max 10 sessions/IP/hour, max 20 financial write attempts/session, max 100 demo units per transfer/deposit, and strict ownership of the session's two accounts. |
| **Microsoft Entra ID (Evaluated)** | Documented Enterprise Extension & Used for GitHub Actions OIDC Deployment | Evaluated for runtime user login and rejected for the public demo because requiring interviewers/recruiters to authenticate with an organizational Microsoft account creates severe review friction. Instead, **Microsoft Entra ID Workload Identity Federation (OIDC)** secures the CI/CD deployment plane ([`.github/workflows/azure-deploy.yml`](../.github/workflows/azure-deploy.yml)). |

### 2.2 Role-Based & Resource-Ownership Access Control (RBAC + ABAC)

- **`Customer` Role:** Can open accounts (`POST /api/v1/accounts`), deposit/transfer from owned accounts (`EnsureCanTransfer`, `EnsureCanDeposit`), view statements and ledger entries involving owned accounts, and interact with the customer-scoped Money Assistant. Attempting to read or debit another customer's account throws `ForbiddenException` → `HTTP 403 ProblemDetails`.
- **`Admin` Role (`AdminOnly` Policy):** Can activate/deactivate accounts, inspect global trial-balance and reconciliation reports (`GET /api/v1/ledger/reconciliation`), trigger persisted reconciliation runs (`POST /api/v1/ledger/reconciliation-runs`), execute compensating transfer reversals (`POST /api/v1/transfers/{id}/reversal`), inspect redacted outbox delivery status (`GET /api/v1/outbox`), and replay quarantined `Failed` outbox messages (`POST /api/v1/outbox/{id}/replay`). **Admins cannot bypass double-entry balance triggers or non-negative account invariants.**

---

## 3. API, Network & Container Security Controls

### 3.1 Rate Limiting & Abuse Protection
Configured in [`src/Banking.Api/Program.cs`](../src/Banking.Api/Program.cs#L189-L283) using `System.Threading.RateLimiting`:
- **Global Partitioned Limiter:** `1,000 requests / minute` per authenticated `sub` claim (or client IP for anonymous requests), returning `HTTP 429 Too Many Requests`.
- **Dedicated Endpoint Limiters:**
  - `InvestigationLimiter`: `10 requests / minute` per principal on `/api/v1/investigations/*`, `/api/v1/ledger/reconciliation-runs`, and `/api/v1/outbox/{messageId}/replay`.
  - **Outbox Dead-Letter Replay Hardening:** `POST /api/v1/outbox/{messageId}/replay` requires `AdminOnly`, logs structured operator audit events (`OperatorUserId`, `MessageId`, `CorrelationId`), executes an atomic PostgreSQL `UPDATE ... RETURNING` guarded by `status = 'Failed'`, and enforces a hard cap of `3` manual replays per message (tracked in internal `jsonb` headers filtered out before RabbitMQ publication) to prevent infinite poison-message replay loops.
- **Container Image Vulnerability Gating (Trivy):** [`.github/workflows/azure-deploy.yml`](../.github/workflows/azure-deploy.yml) runs blocking Trivy scans (`exit-code: '1'`) across all deployed images (`ledgerforge-api`, `ledgerforge-worker`, and `ledgerforge-ml`) for `CRITICAL` and `HIGH` OS and library vulnerabilities. Only unpatched upstream CVEs with no available fix (`ignore-unfixed: true`) are exempted; any fixable `CRITICAL` or `HIGH` vulnerability blocks deployment.
  - `MoneyAssistantLimiter`: `15 requests / minute` per principal on `/api/v1/assistant/*`.
  - `MlProxyLimiter`: `30 requests / minute` per principal on `/api/v1/ml/*`.
- **Python FastAPI ML Service (`ledgerforge-ml`):** Enforces a second layer of defense in [`ml/src/ledgerforge_ml/service/main.py`](../ml/src/ledgerforge_ml/service/main.py): fail-closed `X-API-Key` validation (`hmac.compare_digest`), internal-only Container Apps ingress (`external: false`), and a thread-safe per-IP sliding-window rate limiter (`60 req/min`).

### 3.2 Defensive HTTP Headers, TLS & CORS
- **HTTPS-Only Public Exposure:** [`infra/azure/applications.bicep`](../infra/azure/applications.bicep#L198-L203) sets `allowInsecure: false` on `ledgerforge-api`, forcing TLS 1.2/1.3 termination at the Azure Container Apps ingress proxy.
- **Security Headers Middleware:** Every HTTP response from `Banking.Api` emits:
  - `X-Content-Type-Options: nosniff`
  - `X-Frame-Options: DENY`
  - `Referrer-Policy: strict-origin-when-cross-origin`
  - `Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=()`
  - `Cache-Control: no-store` on sensitive operational, demo-session, reversal, and reconciliation endpoints.
- **CORS Policy:** Single-origin deployment (`Banking.Api` serving `/wwwroot`) requires zero CORS exposure. When split-origin hosting (e.g., Azure Static Web Apps) is enabled, `Cors:AllowedOrigins` restricts cross-origin requests to explicit origins and headers (`Authorization`, `Content-Type`, `Idempotency-Key`, `X-Correlation-ID`, `traceparent`) — never wildcard `*`.

### 3.3 Privacy-Preserving Telemetry & Sanitized Error Handling
- **Global Exception Sanitization:** [`ApiExceptionHandler.cs`](../src/Banking.Api/Diagnostics/ApiExceptionHandler.cs) maps unhandled `500 Internal Server Error` exceptions to a generic RFC 9457 `ProblemDetails` payload (`Detail = null`, `requestId` extension only) and logs only `ExceptionType` + `RequestId`, ensuring raw SQL errors, stack traces, or Npgsql connection strings never leak to clients or log sinks.
- **Span & Header Redaction:** [`CorrelationIdMiddleware.cs`](../src/Banking.Api/Middleware/CorrelationIdMiddleware.cs) and OpenTelemetry ASP.NET Core enrichment strip `url.query`, `url.full`, `user_agent.original`, `tracestate`, and `baggage` from exported spans, and replace raw URL paths with route templates (`/api/v1/accounts/{accountId}`).Verified by [`OperationTracingTests.Should_not_export_private_incoming_header_values_on_server_or_operation_spans`](../tests/Banking.IntegrationTests/OperationTracingTests.cs#L182).
- **Non-Root Containers:**
  - `src/Banking.Api/Dockerfile` and `src/Banking.Worker/Dockerfile` execute as `USER $APP_UID` (non-root `.NET 10` container user).
  - `ml/Dockerfile` creates and runs as `USER appuser` (`UID 1001`, `/usr/sbin/nologin`).
