# LedgerForge Double-Entry Ledger — Design v1

Status: Proposed
Scope: USD-only deposits, internal transfers, and PIX-style simulated payments.

## Objective
Add a durable double-entry journal without rewriting account events
or changing existing public API response contracts.

## Ledger accounts
- One customer-liability account per banking account.
- One simulated cash-clearing asset account for deposits.
- Each account has a stable ID, classification and currency.

## Journal identity
- JournalEntryId uniquely identifies the journal.
- OperationType and OperationId identify its originating operation.
- UNIQUE (OperationType, OperationId) prevents duplicate journals.

## Postings
- Every posting references a valid ledger account.
- Amounts are positive, exact to two decimal places, USD-only.
- Every committed journal has at least one debit and one credit.
- Total debits equal total credits.
- Entries and postings are immutable after commitment.
- Corrections require compensating entries.

## Transfer
Debit source customer liability.
Credit destination customer liability.
Reuse TransferId as OperationId.

## Deposit
Debit simulated cash-clearing asset.
Credit customer liability.
Create one durable internal OperationId.
Preserve the existing DepositResponse API contract.

## PIX and demo sessions
PIX shares the underlying transfer posting and must not post twice.
Demo deposits join the caller-owned transaction.

## Transactional correctness
Journal writes share the existing PostgreSQL transaction with:
- Account events
- Read models
- Idempotency records
- Outbox records

## Database protection
Add primary keys, foreign keys, unique operation references,
currency and amount constraints, and account mapping constraints.

Whole-journal balancing and immutability require database-level
enforcement before treating the journal as authoritative.

## Historical compatibility
Do not rewrite account events or invent historical operation IDs.
Existing balances require an explicit reconciliation strategy.

## Acceptance criteria
- One journal per successfully committed operation.
- No journals added on idempotent replay.
- No partial committed journal on rollback.
- PIX and demo workflows preserve accounting consistency.
- Full existing test suite remains passing.

## Journal persistence lifecycle

- A journal is assembled as Draft inside its owning database transaction.
- Only a balanced journal with valid posting references may become Posted.
- A Posted journal is immutable, including its postings.
- A Posted journal must contain at least one debit and one credit.
- Draft records must never be exposed as completed money movement.
- Normal financial operations must create and post their journal within the
  same transaction as account events, read models, idempotency, and outbox.
- The initial design must not allow ordinary application transactions to
  commit a financial operation without its Posted journal.
- PostgreSQL must enforce posting and lifecycle constraints; no EF Core-only
  validation may be treated as sufficient protection.
- Correcting entries must create new journal operations linked to the
  original operation instead of editing prior Posted entries.

## Database integrity verification

Integration tests must attempt direct invalid database writes to verify:
- Duplicate operation references are rejected.
- Duplicate customer account mappings are rejected.
- Zero and negative posting amounts are rejected.
- Unbalanced journals cannot transition to Posted.
- Posted journals and postings cannot be updated or deleted.
- Transaction rollback removes the journal and all its postings.

## V1 implementation clarification

Draft is an in-memory construction concept, not a durable database status.
The first release must not persist incomplete journal entries across
transactions. Complete balanced postings are constructed and saved in the
same database transaction as the originating financial operation.

At transaction commit, PostgreSQL must reject missing or unbalanced
posting groups. The database may temporarily observe incomplete posting
sets within an uncommitted transaction while validating them at commit.

A future durable draft workflow would require a separate design and
explicit authorization, visibility, expiration, and recovery rules.
