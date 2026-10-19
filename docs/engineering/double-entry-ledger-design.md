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
