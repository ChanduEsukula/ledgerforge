# Financial integrity audit

Audit date: 2026-10-14. First-pass source investigation only; no financial records or migrations changed. “Verified” describes inspected implementation, not a successful runtime reproduction. Failure scenarios marked inference require the proposed tests. Baseline execution belongs in [baseline-report.md](baseline-report.md).

## Existing safeguards worth preserving

- **Verified:** money uses `decimal`, rounded to two places with banker’s rounding; negative value-object amounts are rejected (`src/Banking.Domain/ValueObjects/Money.cs:9-16`). Domain operations require positive amounts and active accounts; debit checks available balance and transfer rejects equal account IDs (`src/Banking.Domain/Accounts/Account.cs:75-125`, `:130-143`).
- **Verified:** transfer begins one explicit PostgreSQL transaction and appends both account streams, updates projections, adds two statement entries, transfer record, completion outbox and idempotency response before commit (`src/Banking.Infrastructure/Transfers/TransferService.cs:62-170`). Deposit similarly groups event append and projection/statement/outbox/idempotency persistence in one explicit transaction (`src/Banking.Infrastructure/Deposits/DepositService.cs:69-132`). Intermediate event-store `SaveChanges` calls participate in those caller-owned transactions because DI supplies one scoped context (`src/Banking.Infrastructure/DependencyInjection.cs:35-45`).
- **Verified:** `(aggregate_id, aggregate_version)` uniqueness provides a race backstop and expected-version checks translate stream conflicts to `ConcurrencyConflictException` (`src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs:41-85`; `EventStoreRecordConfiguration.cs:70-72`). Therefore a claim that concurrent transfers inherently lose money would be unsupported.
- **Verified:** deposits and transfers scope idempotency to requester, operation type and key, hash their request, persist their response and reject changed payloads (`DepositService.cs:33-54`, `TransferService.cs:34-55`; `src/Banking.Infrastructure/Idempotency/IdempotencyRecordConfiguration.cs:54-56`). Transfer ownership is checked in the business service, not solely at HTTP routing (`TransferService.cs:236-243`).

## Findings and acceptance tests

### FIN-01 — P0: account commands do not atomically persist events and projections

**Evidence (verified):** account open calls append, then saves the projection (`src/Banking.Infrastructure/Accounts/AccountService.cs:30-40`); status changes do the same (`:131-145`). Append commits its own `SaveChanges` when there is no outer transaction (`src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs:79`). Neither account path starts a transaction.

**Failure (strong inference):** process/database failure between saves leaves a stream without its read model or a status event with stale projection. More seriously, status projection writes balance and version from its previously loaded aggregate (`AccountService.cs:140-143`): a concurrent money operation committed between these saves can be overwritten by the stale projection. The event stream remains a recoverable source but queried balances become wrong.

**Reproduce:** isolated PostgreSQL database, barrier immediately after status-event save, then complete a deposit, release the barrier, compare projected balance/version/status against ordered stream replay. Separately inject projection-save failure during account open.

**Smallest fix:** transaction around each entire account command, following existing transfer/deposit precedent, plus the same consistent account locking/version policy used by all writers. Stage projection and stream together; do not merely wrap two unrelated commands. Add conditional projection version enforcement if using optimistic writes.

**Required tests:** rollback leaves neither open event nor projection; status/deposit and status/transfer interleavings leave projections identical to stream replay; repeated activate/deactivate is a no-op; crash/restart preserves consistency. No runtime reproduction performed by this audit.

### FIN-02 — P0: PIX payment replay creates new logical completions, and completion is outside transfer commit

**Evidence (verified):** `src/Banking.Infrastructure/Pix/PixService.cs:95-104` calls transfer with a prefixed key, then `:106-128` generates a new payment ID and separately persists PIX completion. Transfer has already committed at `TransferService.cs:170`. On replay the transfer returns its stored response, but PIX still constructs another payment ID/outbox event.

**Failure (direct source consequence, not runtime reproduced):** same PIX request/key produces one transfer but multiple payment IDs/completion messages. Failure after transfer commit but before PIX save moves funds while returning failure and omitting PIX completion. Two different keys pointing to one destination account fingerprint as the same transfer payload, so original key identity is absent from payment idempotency. Direct transfer clients can also choose the `pix:` namespace and collide with PIX-derived keys (`PixService.cs:101`, `TransferService.cs:25`, `:37-42`).

**Reproduce:** submit identical PIX request twice; compare payment IDs and PIX outbox row count. Inject failure before PIX `SaveChanges`; verify transfer exists and completion does not. Submit two destination aliases for the same account under one key, and direct transfer with the prefixed key.

**Smallest fix:** payment-specific idempotency scope and canonical original PIX fingerprint, persist a stable payment response and both completion messages in the same money-operation transaction. Refactor the transfer posting implementation enough to let the outer PIX use case own the transaction; blindly nesting transactions is inappropriate.

**Required tests:** byte-equivalent logical replay/stable payment and transfer IDs; one financial posting and one PIX completion; changed alias conflicts; direct-transfer namespace isolation; failures at each write boundary roll back all effects; concurrent duplicates replay the winner.

### FIN-03 — P1: concurrent idempotent requests do not deterministically replay the winner

**Evidence (verified):** lookup happens before transfer begins its transaction (`TransferService.cs:37-62`) and before deposit begins its transaction (`DepositService.cs:36-69`). There is no second lookup or unique-key conflict recovery; insert occurs after posting. Unique constraint protects committed duplication, but only event-stream uniqueness is explicitly translated (`PostgresEventStore.cs:121-125`).

**Failure (inference):** concurrent identical requests both miss lookup; second transfer waits for source lock, then can execute against the new stream before its duplicate-key insert fails and rolls back. At most one committed effect is expected, but the loser gets an exception rather than the original result. Deposit can instead encounter a stream conflict. Changed payloads concurrently may receive generic DB errors rather than an idempotency conflict. No durable in-progress state or failed outcome exists.

**Smallest fix:** serialize/reserve the scoped key or catch the specific idempotency unique conflict after rolling back and reading the committed winner in a clean context; compare canonical fingerprint before replay. Define unknown-commit recovery and failed-request policy before adding retries.

**Required tests:** simultaneous identical and conflicting payloads on the same account and different accounts; exactly one committed posting, all identical callers receive the same response, conflicts are classified; retry after client timeout/unknown commit safely resolves through lookup.

### FIN-04 — P1: asymmetric locking creates avoidable contention and deadlocks

**Evidence (verified):** only source projection is `FOR UPDATE`; destination is an ordinary read (`TransferService.cs:64-65`, `:195-208`). Deposits and account status operations use no equivalent locks. No explicit deadlock/serialization retry exists in the inspected services.

**Failure (inference):** A→B and B→A can lock different sources and later need each other’s destination row during projection saves. PostgreSQL can abort a participant. Two different sources crediting one destination may race and encounter stream version uniqueness. These aborts should roll back transfers; corruption is not established by this evidence.

**Smallest fix:** choose one policy: deterministic ordered locking of both accounts for every balance/status writer, or validated optimistic conditional writes with bounded whole-transaction retries. Keep ownership validation inside the transaction. Retry only retryable PostgreSQL conditions, with cancellation/backoff and idempotency.

**Required tests:** opposite-direction transfers; fan-in credits; simultaneous deposits/transfers/status; insufficient funds under concurrent debits; conservation of total balances; no partial debit after deadlock abort; bounded retry completion.

### FIN-05 — P1: implicit rounding and persistence bounds lack an explicit monetary contract

**Evidence (verified):** `Money.cs:16` rounds every input to two decimals, `:23-30` validates positivity before rounding; account again rejects a rounded zero (`Account.cs:138-143`). All monetary columns use `numeric(18,2)` (`AccountReadModelConfiguration.cs:27-30`, `TransferReadModelConfiguration.cs:30-33`, `StatementEntryReadModelConfiguration.cs:36-44`). API amount validators only require `> 0` (`src/Banking.Api/Validation/FinancialRequestValidators.cs:13-14`, `:33-34`, `:71-72`). `Money` has no upper bound or currency.

**Failure (source consequence/inference):** 0.005 rounds to zero and fails later; 1.005 rounds to 1.00 without explicit client consent; values within decimal range but outside numeric(18,2) fail at persistence; accumulating a valid deposit can overflow the balance column. Decimal arithmetic overflow throws rather than wraps, but its error mapping is not a financial contract.

**Smallest fix:** declare a single supported currency, reject excess precision at the domain boundary, define operation/balance maximums consistent with storage, and return a validation error before writes. If rounding is intentional, document and test it. Multi-currency is unnecessary until a requirement exists.

**Required tests:** zero/negative/sub-cent/midpoint inputs, maximum accepted amount, one cent beyond storage range, accumulation overflow, decimal overflow, conservation across generated valid transfers.

### FIN-06 — P1 design gap: statement rows are not a double-entry ledger

**Evidence (verified):** context exposes event streams and mutable read models but no journal/ledger entities (`src/Banking.Infrastructure/Persistence/BankingDbContext.cs:15-31`). Transfer creates two statement rows with a shared operation ID (`TransferService.cs:118-142`); deposit creates only a credit and a random operation ID (`DepositService.cs:105-116`). Statement configuration has indexes but no uniqueness, balancing constraint or immutable posting enforcement (`StatementEntryReadModelConfiguration.cs:55-59`). Transfers use the constant `Completed` and mutable string status rather than a state machine (`TransferService.cs:26`, `TransferReadModel.cs:15`).

**Implication:** internal transfer conservation exists in domain arithmetic, but there is no real accounting journal, funding counterparty for deposits, reversal model, settlement accounting or independently enforced posting balance. This is a portfolio enhancement prerequisite, not proof that current internal transfers are incorrect.

**Incremental proposal:** after FIN-01–05, add immutable journal transactions and positive debit/credit entries per declared currency; fund simulated deposits from an explicit system account; uniquely link operation IDs. A row `CHECK` cannot ensure sums across rows. Restrict write privileges and use one posting transaction/routine that validates currency-specific equality and finalizes atomically; consider deferred database enforcement as defense in depth. Reversals add compensating journals rather than mutating originals. Keep event sourcing initially and explicitly decide which record is authoritative before dual-writing.

**Tests:** incomplete/unbalanced/mixed-currency/duplicate journals rejected; every internal transfer conserves funds; reversals preserve originals and balance; crash during posting leaves no finalized partial journal; direct restricted-role UPDATE/DELETE denied. States beyond Completed should be added only for a real workflow, with explicit transition tests.

### FIN-07 — P2: audit correlation and event compatibility are fragile

**Evidence (verified):** transfer creates different metadata correlation IDs for each append (`TransferService.cs:84`, `:92`, `:220-225`) and another for outbox (`:107`). Deposit metadata and outbox similarly differ (`DepositService.cs:76`, `:95`, `:138-143`). Causation is always null. Domain events have their own `EventId` (`src/Banking.Domain/Events/DomainEvent.cs:7`), but stored envelope ID is a separate GUID (`PostgresEventStore.cs:60`). Event type is assembly-qualified, version fixed to 1 and resolution uses `Type.GetType` (`:63-64`, `:91-97`). Aggregate replay applies persisted BalanceAfter without validation and increments version even for unrecognized events (`Account.cs:152-193`).

**Failure (inference):** request logs cannot directly join both stream append batches and outbox by one ID; namespace/assembly renames can make historical events unreadable; unknown event implementations can advance version without changing state. Event-store mutability is not prevented by repository schema, so auditability relies on trusted writes.

**Smallest fix:** one validated operation/correlation ID propagated to both account streams, journal/statement/transfer and outbox; explicit stable event type registry/version handling; reject unsupported replay events and validate stream sequencing. Retain backward compatibility rather than rewriting old payloads casually.

**Tests:** trace one operation across all records; historical fixture replay after refactor; unknown type/version rejection; malformed sequence/BalanceAfter discrepancy detection; deterministic timestamps with an injected clock.

### FIN-08 — P2: expiration is recorded but retention/reconciliation are absent

**Evidence (verified):** idempotency response records set 24-hour `ExpiresAt` (`TransferService.cs:165-166`, `DepositService.cs:127-128`), but lookup never filters it. Repository search finds no expiration cleanup or reconciliation implementation; all inspected context sets are listed above.

**Failure (inference):** records grow without bound and expired keys remain reserved, contrary to any assumption of 24-hour reuse. Missing/stale projections, statement duplicates and PIX completion gaps cannot be found automatically.

**Smallest fix:** explicitly document current indefinite replay first. Add retention only after deciding safe key reuse/recovery semantics; do not delete evidence merely to match an unused timestamp. Build a read-only reconciliation run comparing ordered stream replay with account projections, paired transfer statements and expected outbox completions, recording discrepancies and a stable input watermark. It must never silently repair balances.

**Tests:** fake-clock retention boundaries and replay after unknown outcome; intentional projection/statement/outbox discrepancies; deterministic repeated reconciliation output; concurrent writes use a consistent snapshot/watermark; remediation requires an explicit reviewed operation.

## Recovery stance and scope

Event replay can support diagnosis, but there is no inspected automated projection rebuild or reconciliation worker. Do not claim end-to-end exactly-once processing, real PIX settlement, production accounting, automatic recovery or tested concurrency from these source safeguards. Worker delivery defects are covered in [distributed-systems-review.md](distributed-systems-review.md). Database constraint/migration proposals are in [database-review.md](database-review.md). All reproduction methods above are plans; no failure injection was executed during this source audit.
