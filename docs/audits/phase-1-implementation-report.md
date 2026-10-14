# LedgerForge Phase 1 implementation report

Completed 2026-10-14 (America/Chicago), on the working tree based on `328c9c072d280d134313ff6be44f12744bdba7be`. Approved scope: production JWT configuration, atomic account persistence, durable PIX idempotency. Working name: LedgerForge; solution/assemblies/namespaces remain Banking to preserve persisted event compatibility.

**Outcome:** all 48 original tests remain passing; 28 new regression/edge/concurrency cases bring the suite to 76 (22 unit, 4 architecture, 50 integration). Each slice completed its restore/build/suite/format/diff checks before the next implementation began. No dependencies or migrations were added. No existing financial data, Git history, remote, attribution, license notice, or user log was removed or rewritten. No commit/push/publication was performed.

## Confirmed defects and reproduced behavior

| Defect | Reproduction against pre-fix code | Root cause | Corrected behavior |
|---|---|---|---|
| Production signing configuration accepted without validation | Nine original startup cases failed: API attempted unreachable database access rather than raising OptionsValidationException | Public sample key in base/Compose settings; unvalidated JWT options; malformed lifetimes silently defaulted | Invalid configuration fails before database migrations/listening; no base signing fallback; Compose requires injected key |
| Partial account opening commit | Injected projection-save failure; zero projections but one opening event remained | EventStore SaveChanges committed without caller transaction | Opening event/projection commit together; both absent after injected failure |
| Partial account status commit | Injected status-projection failure; stream advanced from one to two events while projection retained prior state/version | Separate event and projection commits | Status event/projection/version/timestamp roll back together |
| Early status-event visibility | Pause before projection save; second connection observed two events instead of one | Status event already independently committed | Second connection sees only prior committed event state until outer commit |
| PIX replay changed payment identity | Same key twice returned different PaymentIds despite same TransferId | Fresh PaymentId generated after replaying underlying transfer | Durable complete PIX response replayed with stable IDs, timestamps and fields |
| PIX concurrency returned duplicate-key errors | Eight gated submissions produced PostgreSQL 23505 on the idempotency unique constraint | Lookup before transfer transaction with no serialized payment key | Scoped advisory transaction lock, lookup after lock, one stored outcome and all identical callers replay winner |
| Changed alias accepted under same key | Two destination aliases for same account: expected 409, observed 201 | Underlying transfer hash omitted original destination-key intent | Canonical PIX fingerprint includes normalized original alias; changed alias conflicts |
| PIX completion failure left committed funds | Inject failure at PIX completion save: expected source 100, observed 60 | Transfer committed before PIX response/event persistence | Streams/projections/statements/transfer/both completion intents/PIX response share one transaction |
| Direct-transfer key collided with PIX key | Direct transfer using prefixed key after PIX returned 409 unexpectedly | PIX reused Transfer scope with a client-visible `pix:` prefix | Independent PixPayment scope; no generated Transfer idempotency record for new PIX; either operation ordering tested |
| Valid 256-character PIX key failed storage | PostgreSQL 22001 varchar(256) error | Hidden prefix expanded valid client key to 260 characters | Original key stored unchanged; 1–256 boundary checked before writes |

The account stale-balance overwrite risk was source-inferred in the first audit; partial commits/early visibility above were reproduced. New deterministic activation/deposit overlap and opposing-transfer tests verify the repaired writer policy and event/projection parity. No historical production corruption, duplicate debit in the old sequential replay path, or deployed credential compromise is claimed.

## Phase 1A — JWT security

Register an environment-aware JwtOptionsValidator and ValidateOnStart in the API, then resolve validated options immediately after host construction, before migrations. Require nonempty issuer/audience and positive integer lifetimes. Outside Development, signing material must be base64 encoding at least 32 bytes; reject obvious repeated-byte keys and development markers, including encoded public sample material. The validator cannot certify entropy: generate random bytes cryptographically and inject them through environment/secret providers.

Token creation and validation use the same decoded key bytes. Explicit Development preserves the legacy nonsecret raw sample for local compatibility; non-Development rejects it. Base API/worker configuration no longer includes the signing key. Worker does not issue tokens and is not forced to provide API-only JWT startup configuration. Testcontainers creates a new ephemeral random key in memory.

Compose requires JWT_SIGNING_KEY rather than supplying a public default. Git and Docker ignore dotenv files, with only an empty `.env.example` allowed. CI uses an ephemeral generated key for Compose configuration during image builds; nothing is written to repository files or printed as a key value. [Secure configuration](../engineering/jwt-configuration.md) explains local setup and rotation. Existing non-Development raw-key deployments must reconfigure/rotate and clients must reauthenticate.

Final startup tests: twelve cases, including missing/empty/raw sample/encoded sample/short decoded/repeated-byte keys, missing issuer/audience and nonpositive/malformed lifetimes. Failures identify field names without exposing values. Existing authentication and authorized API tests exercise successfully issued base64-key JWTs.

## Phase 1B — account transactions and writer coordination

Account opening, activation and deactivation now have caller-owned transactions encompassing event-store internal saves, projected state, version and timestamps. Activation/deactivation lock the projected row before replay; no-op status changes still generate no event. Deposit begins its transaction and locks before any balance replay. Transfer locks both accounts in the same deterministic ascending GUID order used by other writers.

All account/money transactions explicitly use **Read Committed**. Row locks serialize supported writers; replay reads after lock acquisition see the preceding committed operation. Aggregate/version uniqueness remains a backstop. Already-tracked account instances are reloaded while their lock is held to avoid stale EF identity-map values. This policy avoids the known opposite-source lock inversion without claiming absence of every possible database deadlock. Lock waits respect cancellation and provider command timeouts; no generic retry framework was added.

Regression tests use test-only EF SaveChanges interceptors to inject failure or pause between event append and projection persistence. A separate context observes committed state. The activation/deposit test waits on an actual account-query interceptor, verifies FOR UPDATE and an incomplete competing operation before releasing the status barrier; final balance/version/status match replay. Eight opposing transfers conserve funds and both account projections match replay. No sleeps, production failpoints or data migrations are needed.

## Phase 1C — durable PIX operation

An internal TransferService.PostAsync stages the existing transfer posting work and requires a caller-owned transaction. Public direct transfers retain their contract and transaction; PIX owns the outer transaction and reuses this internal work rather than invoking a separately committed transfer or nesting transactions. DI resolves the same scoped concrete posting service/context through the existing public transfer interface. This is a small extraction, not an architectural replacement.

PIX serializes each `(user, PixPayment, original key)` with a PostgreSQL transaction advisory lock before lookup. A deterministic 64-bit hash identifies the lock; a hash collision only serializes unrelated requests because the full existing unique `(user_id, operation_type, idempotency_key)` constraint and row lookup remain authoritative. No new table/constraint/migration is required.

The request fingerprint contains source account, normalized destination alias, exact monetary value formatted invariantly with equivalent decimal scales canonicalized, and description (null normalized to empty). It preserves the existing amount rounding/domain rules. A changed alias, source, amount or description cannot silently reuse a completed key. Destination resolution and financial authorization/invariants still run for a new operation. A replay returns the saved outcome without re-running transfer posting.

The final transaction commits both account streams, projections, paired statements, transfer record, TransferCompleted intent, PixPaymentCompleted intent and stored full PIX response. Tests inject failure before final save and after SQL persistence but before outer commit: no financial/event/response effect remains; retry succeeds exactly once in the tested database scenario. Eight concurrent identical requests return the same complete response; concurrent differing payloads produce one success and one conflict.

### Legacy data, cutover and recovery

Pre-Phase-1 PIX records only store a Transfer response under `Transfer / pix:<key>`. They do not reliably identify one original payment outcome. New code **fails closed with 409** for an ambiguous legacy row instead of reposting money or inventing a PaymentId. This may also flag an old direct transfer that deliberately used a prefixed key; such cases require review. Do not bypass this conflict with a fresh key until the old financial outcome is reconciled. No legacy row was automatically changed or backfilled.

New direct-transfer stored JSON carries `operationOrigin=DirectTransfer`; it is ignored when deserializing the existing public response and prevents false legacy classification for newly created direct keys. Tests verify both direct-before-PIX and PIX-before-direct ordering. A test removes only this marker in its disposable database to simulate a legacy row and confirms no additional posting occurs.

Before any future deployment, drain old API writers and client requests; do not run old/new payment writers simultaneously. Once new PixPayment records exist, reverting to old binaries can bypass the new PIX scope and duplicate a retry. Prefer roll-forward; any old-binary rollback needs blocked financial writes and an explicitly reviewed compatibility/reconciliation plan. There is no schema rollback to execute in this phase. No deployment was performed.

PIX expiration metadata remains informational like the existing idempotency strategy: successful keys stay reserved because no cleanup policy exists. Never purge them casually; retention changes affect unknown-outcome recovery. Lock/resource failures can still cause retryable request errors; reuse the same key after uncertain outcomes. Failed transactions store no successful response and may be retried.

## Tests added

| File | Cases | Evidence |
|---|---:|---|
| JwtStartupTests.cs | 12 | Actual API startup rejection before unreachable DB access, field-only diagnostics, encoded default and key length |
| AccountAtomicityTests.cs | 5 | Opening/status rollback, uncommitted visibility, status/deposit serialization, opposing transfers and replay parity |
| PixIdempotencyTests.cs | 11 | Stable replay, eight concurrent duplicates, alias conflict, two rollback windows, both namespace orderings, full key length, canonical decimal/key replay, concurrent payload conflict, safe legacy conflict |
| Support/PersistenceTestScope.cs | Helper only | Isolated provider/interceptor scopes against fixture PostgreSQL; failpoints confined to tests |

Assertions correlate outbox/transfer/statement rows to this test's source account and TransferId, avoiding the pre-existing shared-fixture outbox assertion weakness. Existing 48 tests were retained unchanged except fixture signing material now generated at runtime. No unit/architecture cases were removed.

## Files changed or added

| Area | Files |
|---|---|
| Host/security | `src/Banking.Api/Program.cs`; Infrastructure `Auth/JwtOptions.cs`, `Auth/JwtOptionsValidator.cs` (new), `Auth/JwtTokenFactory.cs`, `DependencyInjection.cs`; API/Worker base appsettings |
| Account persistence | Infrastructure `Accounts/AccountService.cs`, `Accounts/AccountLocks.cs` (new), `Deposits/DepositService.cs` |
| PIX/transfer posting | Infrastructure `Pix/PixService.cs`, `Transfers/TransferService.cs`, `Idempotency/IdempotencyLocks.cs` (new) |
| Regression support | Integration `Support/BankingApiFactory.cs`; `JwtStartupTests.cs`, `AccountAtomicityTests.cs`, `PixIdempotencyTests.cs`, `Support/PersistenceTestScope.cs` (new) |
| Local/CI configuration | `.gitignore`, `.dockerignore`, `.env.example` (new empty template), `docker-compose.yml`, `.github/workflows/ci.yml`, README setup/correctness notes |
| Documentation | This report; [validation results](phase-1-validation-results.json); JWT setup; current guarantees/limitations/runbook/decision notes and snapshot status links |

No csproj, solution, domain monetary rule, EF model/migration, contributor notice or remote changed. The new lock helpers are narrow PostgreSQL mechanics solving demonstrated transaction/key races; no new public abstraction layer or dependency was added.

## Executed validation

Each slice ran these exact checks (test paths expanded below):

```sh
dotnet restore Banking.sln
dotnet build Banking.sln
dotnet test tests/Banking.UnitTests/Banking.UnitTests.csproj --no-build --no-restore
dotnet test tests/Banking.ArchitectureTests/Banking.ArchitectureTests.csproj --no-build --no-restore
dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj --no-build --no-restore
dotnet format Banking.sln --verify-no-changes --no-restore
git diff --check
```

| Slice checkpoint | Restore / build | Unit | Architecture | Integration | Format / diff |
|---|---|---:|---:|---:|---|
| 1A | Exit 0; zero warnings/errors | 22 passed | 4 passed | 32 passed | Exit 0 |
| 1B | Exit 0; zero warnings/errors | 22 passed | 4 passed | 37 passed | Exit 0 |
| 1C final | Exit 0; zero warnings/errors | 22 passed | 4 passed | 50 passed | Exit 0 |

No failures/skips at these final checkpoints. Final 1C includes two additional JWT edge cases and explicit isolation choices in all writer paths. Focused pre-fix commands filtered `FullyQualifiedName~JwtStartupTests`, `~AccountAtomicityTests` and `~PixIdempotencyTests`: 9, 3 and 6 failures respectively demonstrated the defects above. Post-fix focused account cases passed 3/3 initially; PIX passed 6/6 then 11/11 after extended tests. Final full suites include all expanded cases.

Environment: macOS arm64; selected local SDK 10.0.402 targeting net8.0, with .NET8 runtime 8.0.32. Docker Desktop fixture containers are disposable PostgreSQL16/Redis7/RabbitMQ3; no existing Compose volume was accessed. API startup/migrations were exercised only through the test fixture. Test databases intentionally receive test records and migrations; existing databases do not.

Supplemental checks: Compose config without JWT_SIGNING_KEY exited 1 as expected; with an in-memory generated key exited 0. `docker compose build` with an ephemeral key built API and Worker images successfully using the existing .NET8 image SDK. No services were started by this image check and no images were pushed. No warning/error matches appeared in the captured container build log. Git ignore checks confirm `.env` and `.env.production` excluded. Git diff reviewed after each slice; HEAD remained the starting revision and no project/migration diff exists. Hosted GitHub Actions itself was not executed.

Validation results with command exits/times are in [phase-1-validation-results.json](phase-1-validation-results.json). Raw logs remain local in `/tmp/ledgerforge-validation/` and `/tmp/ledgerforge-{jwt,accounts,pix}-*.log`; do not publish these unreviewed logs. Formatting was applied only to changed source/test files before the read-only verification. Test time is not a performance benchmark.

Two implementation/test setup issues were corrected before accepting results: an unavailable OptionsBuilder.Bind extension was replaced with existing APIs rather than adding a package; duplicate DbContext registration initially bypassed injected interceptors, so test options were explicitly overridden and the before-fix failures rerun to confirm actual persisted orphan events. These initial errors are not counted as defect reproduction or passing verification.

## Remaining risks and next phase

- Existing pre-fix projection/payment inconsistencies are not automatically repaired. Legacy PIX conflicts require read-only investigation; no ledger/reconciliation/remediation tool exists yet.
- Direct deposit/transfer concurrent identical-key requests still lack deterministic winner replay. Their unique constraint protects committed duplication, but losers can return database errors. This phase hardens PIX specifically.
- Outbox lease/claim/recovery, stable broker identity and consumer deduplication remain unimplemented; stored completion intent does not certify delivery or settlement. Worker fault tolerance is the next high-value corrective phase.
- Amount precision/storage bounds, real double-entry journals, immutable financial records, reconciliation and reversals remain separate work. Original monetary semantics were preserved.
- Refresh rotation races, seed normalization mismatch, dependency advisories, empty readiness checks, startup migration policy, local dependency-port exposure and backup/restore verification remain audit findings.
- Production randomness/secret custody, rollout draining, multi-instance load, forced process/DB crash, network commit-ambiguity and disaster recovery were not independently certified by these tests. Failure injection proves selected persistence windows, not all failures.

Recommend next approval for recoverable leased outbox processing and worker fault tests, followed by general scoped idempotency replay for deposits/direct transfers and read-only reconciliation. Plan the .NET10 migration separately due the approaching .NET8 support deadline. Phase 1 is complete; no additional architecture phase or paid cloud work has begun. LedgerForge remains an engineering laboratory with documented guarantees and limitations, not a production-readiness claim.
