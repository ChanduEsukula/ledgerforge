# Isolated public-demo sessions (phase 1)

Demo mode is opt-in: set `Demo__Enabled=true`. Defaults are 100 sessions per UTC
calendar day globally and 5 sessions per client address in a rolling hour.
Override with `Demo__MaxSessionsPerDay` / `Demo__MaxSessionsPerIpPerHour` (positive
integers). These limits are persisted through session records and serialized with
a PostgreSQL transaction advisory lock, including across API instances/restarts.

No frontend or public deployment is included. Use only fictional data. The existing
startup migration mechanism applies the additive `AddDemoSessions` migration on the
next application start. Existing local data is not reset or seeded by this feature.

## API

`POST /api/v1/demo/sessions` accepts no body, credentials or personal information.
It returns HTTP 201 with:

```json
{
  "sessionId": "<synthetic-user-uuid>",
  "accessToken": "<short-lived-bearer-token>",
  "expiresAt": "<UTC timestamp>",
  "accounts": [
    { "accountId": "<uuid>", "name": "Demo Checking", "balance": 1000 },
    { "accountId": "<uuid>", "name": "Demo Savings", "balance": 0 }
  ]
}
```

The response is `Cache-Control: no-store`. No password or refresh token is returned;
no refresh-token record is created. The synthetic `.invalid` email and randomly
generated password are never given to visitors. Names are response labels, not a
new account naming feature. Provisioning creates the user, both accounts, initial
funding, events, projections, idempotency/outbox records and session metadata in
one transaction, reusing account opening and deposit services.

Use `Authorization: Bearer <accessToken>` with the existing routes:

- `GET /api/v1/accounts`
- `GET /api/v1/accounts/{id}`
- `GET /api/v1/accounts/{id}/statement`
- `GET /api/v1/transfers/{id}`
- `POST /api/v1/deposits`
- `POST /api/v1/transfers`

Financial writes retain the existing JSON contracts and required `Idempotency-Key`.
Both transfer endpoints' accounts and the deposit account must belong to this
session. Amounts must be positive and at most 100 demo units. Existing read ownership
checks remain in force. Registration, login, refresh, logout, account creation,
account status changes and all PIX actions are unavailable to demo visitors.
In demo mode, ordinary identities cannot use the banking controllers either.
New controller actions are denied by default until deliberately allowed.

## Lifetime and quotas

JWT signing/validation remains the existing implementation; demo JWTs include a
signed `demo_session` marker and expire 15 minutes after session creation. Every
allowed demo action also checks the persisted expiry with the server clock. There
is no additional minute of session access from JWT validation's existing clock skew.
Requests admitted before expiry may finish after it; expiry does not abort an
already admitted transaction. Keep host clocks synchronized when using replicas.

Each session has 20 financial **attempts**, shared across deposits and transfers.
A conditional PostgreSQL UPDATE atomically increments the counter only below 20
and before expiry. Admission commits separately before the financial transaction.
Validation failures, business conflicts, cross-session writes, missing idempotency
keys and idempotent replays spend an attempt. An operation failure or disconnect
does not refund admission. Invalid bearer authentication and forbidden nonfinancial
routes do not consume a session's budget. Reads do not consume the write budget.

- HTTP 400: invalid financial payload or amount above 100.
- HTTP 401: missing/invalid authentication, expired session, or a signed demo token
  without matching session metadata.
- HTTP 403: forbidden endpoint, ordinary identity in demo mode, or foreign account.
- HTTP 409: existing banking business/idempotency conflict.
- HTTP 429: financial budget exhausted or provisioning limit reached.
- HTTP 404: provisioning while demo mode is disabled.

Disabling demo mode stops provisioning. Already issued demo identities retain all
restrictions until expiry, including in ordinary mode. A signed demo token fails
closed if its metadata is missing. Ordinary banking behavior remains unchanged
when demo mode is disabled.

## Operational limits

This phase does not deploy HTTPS, configure a reverse proxy, provide data cleanup,
or implement bot challenges. Expired session records remain: do not delete them
as a rate-limit reset. A future cleanup policy must retain records covering the
provisioning windows. There is no background database reset or data deletion.

Client buckets use the connection's remote IP, stored only as a SHA-256 hash
(pseudonymous, not guaranteed anonymous). Unknown addresses share one bucket.
Behind a proxy, configure ASP.NET trusted forwarded headers before authentication
and rate limiting; never trust arbitrary client-supplied forwarding headers. This
phase deliberately does not enable untrusted forwarding. Shared NATs share a quota;
attackers can exhaust the global daily allowance. These bounds limit database
creation but are not a DDoS defense. The existing process-local request limiter
also remains active. No tokens or credentials should be logged.

Run tests with Docker available:

```sh
dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj --filter FullyQualifiedName~DemoSessionTests --no-restore --disable-build-servers -m:1
dotnet test Banking.sln --no-restore --disable-build-servers -m:1
dotnet format Banking.sln --verify-no-changes --no-restore
```

Integration tests use disposable real PostgreSQL infrastructure and real JWT bearer
middleware. Expiry uses a controlled application clock, without sleeping. Parallel
requests exercise quota admission and cross-host provisioning limits. A fault at
initial funding verifies rollback of the user, accounts and account events.
