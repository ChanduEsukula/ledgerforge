# LedgerForge frontend

The Figma Make React/TypeScript/Tailwind design, connected to the existing .NET API.
Figma runtime plugins, scaffolding instructions and the mock banking service are
not shipped. No frontend code computes or persists financial balances.

## Verified local preview — Lavender Flow

Use existing Node/npm dependencies and the dedicated **ledgerforge-portfolio** backend already running on `127.0.0.1:5088`. Its opt-in operator service is on `5089`; normal Demo-mode login is intentionally restricted. Current frontend source is served by Vite, since the API container's bundled frontend predates these uncommitted UI changes.

From repository root:

```sh
# Read-only inventory. This placeholder is only for metadata inspection, never up/recreate.
JWT_SIGNING_KEY=COMPOSE_METADATA_ONLY docker compose --env-file /dev/null -p ledgerforge-portfolio --profile operator -f deploy/local/compose.portfolio.yml ps
cd frontend
API_PROXY_TARGET=http://127.0.0.1:5088 npm run dev
```

The verified running preview is **http://127.0.0.1:5173/**. Vite uses `strictPort: true` and proxies `/api` to **http://127.0.0.1:5088**; that is also the default in `vite.config.ts`. No frontend Compose service is needed. Launch a fresh fictional session in the browser; in-tab navigation retains its server expiry. No shared database migrations, container rebuilds or second backend stack are part of this preview. If dependencies/services are missing, report the prerequisite before any download, installation or startup. See the [isolated local guide](../docs/portfolio-demo-guide.md) for owned-stack setup.

Home contains API-backed account selection, contextual assistant entry, recent activity and compact actions. **Payments** opens card simulation or transfer/deposit forms. **More** contains Spending & Budgets, Architecture, FAQ and GitHub. Native disclosure controls support Enter/Space, Tab and Escape back to their summary. Session controls remain outside the menus.

The running dedicated backend has hosted models disabled. General Money Assistant questions truthfully report unavailable (HTTP 503); deterministic assessment explanations and authorized investigation evidence are separate supported paths. No paid API is required.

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

## Verification with existing prerequisites

Run these commands from `frontend/`.

```sh
npm run build
# Existing test-host restore assets only; no dependency restore or installation.
dotnet build tests/BackendHost/BackendHost.csproj --no-restore -p:UseSharedCompilation=false -p:BuildInParallel=false -m:1 -nr:false
# Existing Chromium and cached postgres:16-alpine, redis:7-alpine, rabbitmq:3-management-alpine.
TESTCONTAINERS_RYUK_DISABLED=true npm test -- --reporter=line
```

Playwright starts an independent disposable test API on **15001** and test Vite on **15173**. The configuration directly starts the already-built `BackendHost.dll` with `dotnet`, so SIGTERM reaches its disposal handler; it performs no implicit build or restore. Build the host first when its source changes. It refuses occupied test ports and never connects to the portfolio/shared database. A scripted test assistant replaces external providers in this test host. It is not a live-model evaluation.

For this run the optional cached Ryuk helper image was unavailable; the command above disables only that helper and relies on the fixture's explicit `finally` disposal. No helper image was downloaded. PostgreSQL/Redis/RabbitMQ fixtures were disposed at suite shutdown. This does not disable application authorization or resource isolation. Do not install browsers or pull dependencies as part of this zero-spend review.

`tests/screenshots.spec.ts` writes PNG/video artifacts through `testInfo.outputPath`. Those are **captures for human inspection**, not screenshot-baseline visual assertions. Functional tests separately check header/control visibility, in-bounds hit targets at 320/390/768/1024/1440, keyboard menus/FAQ, reduced motion, motion pause, no invented percentage, stale receipts, and completed payment with unavailable advisory. Existing exact-key recovery, session/quota, malformed-response and partial-coverage tests are retained; locators now navigate through the intended Payments/More menus.

Fresh results, representative composited contrast measurements, screenshots and limits: [Lavender Flow review](../docs/reviews/lavender-flow-ui-review.md). Backend production behavior is unchanged; no backend unit/integration suite rerun is claimed from a frontend build or test-host compilation.

Optional production-artifact serving uses `API_PROXY_TARGET=http://127.0.0.1:5088 npm run preview` on **4173**, after a frontend build. Port 4173 was not started for this review; the verified running URL is 5173. Neither command deploys a website or publishes images. System fonts and existing local assets are used.
