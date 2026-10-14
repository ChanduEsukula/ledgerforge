# Database and migration review

2026-10-14 first-pass source audit. All eight migration Up/Down implementations, their eight designers, final snapshot, context and entity configurations were inspected. Generated target models were compared in complete entity blocks; repeated identical blocks were checked by exact text equality. No database was queried, migrated or modified by this review. Schema observations describe repository migrations, not verified deployed schema.

## Schema and guarantees

| Table | Verified protection | Important missing protection |
|---|---|---|
| event_store | UUID PK; unique aggregate/version; jsonb payload/metadata; stream/time indexes | Stable type registry; append-only privileges/triggers; positive version checks; validated stream continuity |
| users | UUID PK; unique normalized email | Consistent normalization in seed/service; role-domain check |
| refresh_tokens | UUID PK; unique token hash; user FK with cascade | Concurrent single-use rotation guard; explicit retention policy |
| accounts_read_model | UUID PK; owner index; numeric(18,2) balance | Owner FK; nonnegative balance/status/version checks; EF concurrency token |
| idempotency_records | UUID PK; unique user/operation/key; jsonb response | Concurrent winner replay; expiry cleanup/index; status/retention contract |
| transfers_read_model | UUID PK; source/destination/owner indexes | Account FKs; positive amount and distinct accounts; defined status values |
| statement_entries_read_model | UUID PK; account/time and operation indexes | Account FK; unique operation/account/direction; positive amount/direction checks; immutable journal semantics |
| pix_keys | UUID PK; unique normalized key; account/owner indexes | Account/owner FKs; key type checks |
| outbox_messages | UUID PK; status/time index; jsonb payload/headers | Lease/recovery fields; atomic claim; valid status/retry constraints |

Evidence: `src/Banking.Infrastructure/Persistence/BankingDbContext.cs:15-35`, all corresponding `*Configuration.cs`, and migration review below. Only refresh-token→user FK is present in the final snapshot (`BankingDbContextModelSnapshot.cs:506-512`); no check constraints appear. This absence is verified from definitions, not proof that arbitrary data corruption has occurred.

## Transactions, concurrency and query behavior

Deposit and transfer use explicit transactions (`Deposits/DepositService.cs:69-132`, `Transfers/TransferService.cs:62-170`). Event-store internal saves share the scoped context. Account commands lack the outer transaction, risking orphan streams and stale balance projection overwrites; see FIN-01. `AccountReadModel.Version` is a regular property, not an EF concurrency token (`Accounts/AccountReadModelConfiguration.cs:32-34`). Stream expected-version checks plus uniqueness detect stale event appends; they do not condition every projection update.

Transfer locks only source with parameterized `FromSqlInterpolated` (`Transfers/TransferService.cs:202-208`), while destination and other writers are unlocked. Opposite-direction deadlock and fan-in conflicts are strong inferences requiring concurrent PostgreSQL tests; do not label them proven data loss. No explicit isolation level is passed and no retry policy is configured in `DependencyInjection.cs:35-36`; inspect actual connection/server defaults before claiming deployed isolation. Ordered dual-account locking for all writers plus classified bounded whole-transaction retries is the smallest cohesive proposal.

Event loads retrieve and deserialize the full account stream (`Persistence/EventStore/PostgresEventStore.cs:19-25`); cost grows with history. This is verified behavior; latency degradation is unmeasured. Snapshotting is optional after representative measurement. The single-column aggregate index may be redundant with the unique aggregate/version prefix; retain until EXPLAIN/usage and write costs justify removal.

Account and PIX listings materialize all matching rows (`Accounts/AccountService.cs:51-60`, `Pix/PixService.cs:69-75`). Statements parameterize SQL, clamp page size, and use offset paging (`Statements/StatementService.cs:20-65`). Ordering only by timestamp lacks a deterministic tie-breaker; large page arithmetic can overflow an int (`:63`). Add timestamp plus ID ordering, validate offset arithmetic, and consider cursor pagination only after scale warrants it. Existing account/time index suits filtering; index improvements require actual EXPLAIN plans and workload. There is no demonstrated N+1 loop in these query paths; each transfer performs multiple fixed-count stream/projection queries and event max lookups.

## Migration-by-migration review

All Up implementations add tables/indexes. No existing migration performs financial backfill or destructive column changes. All Down implementations DROP the newly introduced tables and therefore destroy their contents; a successful Down is not financial recovery.

| Migration (under src/Banking.Infrastructure/Persistence/Migrations/) | Evidence and purpose | Compatibility/data requirements | Recovery and required validation |
|---|---|---|---|
| 20260529004247_InitialEventStore.cs | :14-50 creates event stream, JSONB, unique aggregate/version | Requires PostgreSQL JSONB/timestamptz. Empty initial schema; no historical import. Stream identity tied to CLR serialization. | Down :54-57 loses event history. Preserve/export first; restore backup or roll forward. Test append/replay, unique races, malformed stream handling. |
| 20260529123816_AddAuthTables.cs | :14-68 users/tokens, normalized-email/hash uniqueness, cascade FK | No user import. Existing differently normalized addresses require review before future normalization. | Down :72-78 drops tokens/users. Test duplicate normalization, FK/cascade under explicit deletion policy, concurrent refresh. |
| 20260529125240_AddAccountsReadModel.cs | :14-34 numeric balance and owner index | Adding to a populated event store does not populate existing account projections. If streams predate this migration, a validated replay backfill is needed (conditional inference). | Down :38-41 drops projected accounts. Test replay backfill parity and rejected invalid balances once checks are added. |
| 20260529125540_AddIdempotencyRecords.cs | :14-37 composite key and saved JSON response | Existing operations have no retroactive keys; never invent them from incomplete data. | Down :41-44 removes duplicate protection evidence. Test unique races, response replay, unknown commit resolution. |
| 20260529125847_AddTransfersReadModel.cs | :14-45 numeric amounts, account and owner indexes | No history backfill. Domain TransferCompleted lacks response TransferId, making reconstruction of historical transfer IDs ambiguous. | Down :49-52 loses transfer query history. Test positive/distinct constraints before future validation; retain mappings. |
| 20260529130149_AddStatementEntriesReadModel.cs | :14-41 statement data and indexes | No historical backfill. Random deposit operation IDs are not persisted in domain events; reconstruction may require explicit deterministic new identity mapping. | Down :45-48 removes customer statement history. Test transfer pair uniqueness, deterministic paging and rebuild equivalence. |
| 20260529130622_AddPixKeys.cs | :14-45 key normalization uniqueness | No keys imported. Future key normalization changes require collision scan before unique constraint alteration. | Down :49-52 removes routing keys. Test concurrent creation and translated unique violations, valid references. |
| 20260529130948_AddOutboxMessages.cs | :14-37 status/time index and JSON payload | No completion backfill. Existing operations cannot be assumed already published or safe to publish retroactively. | Down :41-44 loses pending delivery/retry evidence. Test atomic business/outbox commit, claim races, crash recovery. |

The designers progressively add exactly these entity models; final designer and snapshot preserve the same nine tables and one relationship. They are EF migration metadata and must be retained, not classified as disposable generated build output. Future metadata changes should be generated with EF tooling and checked for unintended diffs.

## Smallest justified schema changes

1. **P0 transaction fixes before migration:** repair account and PIX boundaries. No new ledger schema compensates for split commits.
2. **P1 defensive checks:** add nonnegative projected balance, positive transfer/statement amount, allowed status/direction, distinct transfer endpoints, positive versions/retry counts as appropriate. Scan historical rows and report violations before constraint validation; never silently round or discard data. Test constraints using direct SQL in an isolated database.
3. **P1 referential integrity:** add account/owner FKs where those are stable entities, using restrictive deletion for financial history. Event-stream references need an account identity root if projections are rebuildable; do not attach immutable history blindly to a disposable projection. Preflight orphan scans and document treatment. Validate gradually on real datasets. Test deletion restrictions and replay/backfill compatibility.
4. **P1 outbox lease and atomic claim:** add lease owner/expiry plus claim/recovery index only alongside worker implementation. Deploy schema compatible with old readers, then new worker, then enforce stricter invariants. Test competing workers and expired lease reclamation.
5. **P2 ledger/reconciliation:** additive immutable journal/entry schema with operation uniqueness and currency; cross-row balancing enforced through atomic finalization, controlled writes and possibly deferred DB enforcement. A normal row CHECK cannot enforce total debits=credits. Establish authority/legacy cutover before backfill.

For each change: generate/review SQL; rehearse on disposable restored data; capture preflight discrepancy counts; test forward migration and application compatibility; prefer roll-forward recovery. Dropping new constraints may restore compatibility but does not repair invalid historical rows. Never execute Down on valuable financial data as an automatic rollback.

## Backup, retention and operational evidence

No backup/PITR verification was performed. Define RPO/RTO, encrypted backups, retention and a restore drill that proves replay/projection/statement/outbox consistency; backup existence alone is insufficient. Keep event/journal evidence longer than transient auth tokens and operational errors according to a stated project policy. No jurisdictional compliance claim is made. Current idempotency expiry is unused, and purging keys changes unknown-outcome guarantees. Record schema version, operation watermark and discrepancy results in restore drills. Measure locks, slow queries, bloat and outbox lag before tuning or removing indexes.
