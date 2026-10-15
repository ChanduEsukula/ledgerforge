# LedgerForge frontend

The Figma Make React/TypeScript/Tailwind design, connected to the existing .NET API.
Figma runtime plugins, scaffolding instructions and the mock banking service are
not shipped. No frontend code computes or persists financial balances.

## Run locally

Requirements: .NET 10, Docker Desktop, Node.js 22.12+ (or a supported newer Node), npm.
From the repository root:

```sh
export JWT_SIGNING_KEY="$(openssl rand -base64 48)"
API_PORT=5001 docker compose -f docker-compose.yml -f frontend/compose.demo.yml up -d --build --wait
cd frontend
npm ci
npm run dev
```

Open **http://127.0.0.1:5173** and click **Launch Interactive Demo**. Vite proxies
`/api` to **http://localhost:5001**. To use another local API, start Vite with
`API_PROXY_TARGET=http://localhost:<port> npm run dev`. The API must have demo mode
enabled. The override changes only `Demo__Enabled`; production/default limits
remain 100 sessions/day globally and 5/address/hour. Existing PostgreSQL volumes
are preserved. No reset or volume deletion command is required.

The existing backend startup mechanism applies any pending migrations. Keep the
same JWT signing key when restarting if you want active tokens to remain usable.
These commands run locally; they do not deploy a public website.

## API integration

- `POST /api/v1/demo/sessions`: Launch Demo and Start Fresh.
- `GET /api/v1/accounts`: authoritative balances and account identifiers.
- `POST /api/v1/deposits`: existing deposit contract.
- `POST /api/v1/transfers`: existing transfer contract.
- `GET /api/v1/accounts/{id}/statement?page=1&pageSize=100`: both accounts' statements.

The statement limit is sufficient for the backend's 20-attempt session budget plus
initial funding. Transfer debit/credit entries are grouped by `operationId` into
one table row. The initial 1,000-unit funding is a real backend statement entry.

JWTs live only in module memory. Reloading the tab loses the session; navigating
between app pages does not renew it. The countdown derives from the server's
`expiresAt` timestamp and continues while viewing architecture. HTTP 401 and local
expiry end the client session. Start Fresh provisions new accounts; it does not
delete or reset the previous backend records or extend an existing token.

Both forms have a 100-unit maximum; all isolation, amount and quota enforcement
remains on the server. HTTP 400/401/403/409/429 produce actionable messages. A
rejected operation never creates a local transaction or success notice. The transfer
destination excludes the selected source and automatically switches when needed.
Submission is disabled when no other account is available; the submit handler
also rejects that state. Partial account responses never fabricate balances.
Known ProblemDetails titles and validation fields distinguish invalid amounts,
identical accounts, insufficient funds, session expiry and exhausted write quotas.
Unknown or non-JSON responses retain a safe status-based fallback; server details
are never displayed verbatim.

Financial operations generate UUID idempotency keys. An ambiguous network/server
failure retains the same key for a retry of the same intent. Every HTTP attempt
has a new correlation ID. A confirmed write followed by failed balance refresh
retries only reads, avoiding another financial POST. No automatic write retries
are performed. Failed/replayed requests still consume backend attempt quotas.

## Verification

```sh
npm run typecheck
npm run build
npx playwright install chromium
npm test
```

Playwright starts Vite and the real API on **loopback port 15001** using the existing
`BankingApiFactory` and disposable PostgreSQL, Redis and RabbitMQ containers. Docker
must be running. Ports 15001 and 15173 must be free; tests deliberately refuse to
reuse an existing server. The harness raises provisioning limits only in its
disposable test host so repeatable tests do not depend on public throttles.
It does not connect to the existing Compose database. Shutdown disposes the test
fixture; session tokens are not persisted in browser storage or Playwright traces.

The browser suite includes real provisioning, deposits, transfers, statements,
balance verification, fresh sessions and a committed transfer whose response is
lost. Additional intercepted HTTP responses exercise error handling; browser clock
control tests countdown expiry. Backend expiry/isolation/concurrent quotas remain
covered by the existing PostgreSQL-backed .NET integration tests.

Run the backend suite from the repository root:

```sh
dotnet test Banking.sln --no-restore --disable-build-servers -m:1
```

`npm run preview` serves the production build at http://127.0.0.1:4173 and uses the
same local API proxy configuration. A future public deployment needs a same-origin
reverse proxy; this change does not add a cloud deployment or open CORS policy.
The exported Google Fonts imports remain, with local fallback fonts when offline.

## Verified results — October 15, 2026

- `npm run typecheck`: passed.
- `npm run build`: passed (Vite 8.3.4 production output).
- `npm test -- --reporter=line`: 27 passed, 0 failed, 0 skipped in Chromium.
- Complete .NET suite: 140 passed, 0 failed, 0 skipped (114 integration, 22 unit,
  4 architecture).
- Solution-wide .NET formatting verification and `git diff --check`: passed.
- Desktop and 390px mobile screenshots were inspected locally.

The final browser run used the real API and disposable PostgreSQL for the main
workflow, idempotency recovery and financial quota checks. Explicitly intercepted
responses cover additional HTTP error paths; browser clock control covers the
countdown. These are functional checks, not performance benchmarks.
