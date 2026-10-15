# Current architecture

First-pass snapshot at revision `328c9c0`. The subsequent [Phase 1 implementation report](../audits/phase-1-implementation-report.md) records completed corrections and current validation.

Verified source map, 2026-10-14. This describes implemented paths; runtime build/tests are recorded separately in the baseline report. Financial guarantees and exceptions are in [financial-integrity-report](../audits/financial-integrity-report.md).

```mermaid
flowchart LR
    Client --> API[ASP.NET Core API]
    API --> Contracts[Application contracts]
    API --> Services[Infrastructure services]
    Services --> Domain[Account aggregate and events]
    Services --> DB[(PostgreSQL)]
    DB --> Worker[Outbox publisher worker]
    Worker --> MQ[RabbitMQ via MassTransit]
```

## Boundaries and dependencies

- Domain: independent net10.0 project with Account aggregate, Money/AccountId/UserId value objects, domain events and exceptions. It has actual business invariants rather than only DTOs (`src/Banking.Domain/Accounts/Account.cs:75-143`).
- Application: references Domain, contains command/query/request/response records and service/event-store/outbox/clock interfaces. It contains no concrete command handlers or use-case orchestration (`src/Banking.Application/Banking.Application.csproj:4`).
- Infrastructure: references Application and Domain; implements auth/account/deposit/transfer/PIX/statement services, EF context/event store and outbox persistence (`src/Banking.Infrastructure/Banking.Infrastructure.csproj:4-18`, `DependencyInjection.cs:35-48`). Business orchestration and policy checks reside here alongside provider details. Scoped service implementations share one scoped EF context.
- API: references Application and Infrastructure; composes services, JWT validation/role policies, FluentValidation, Serilog, OpenTelemetry, rate limiter, Swagger and controllers (`src/Banking.Api/Program.cs:29-120`, `Banking.Api.csproj:4-5`). Startup always applies migrations and development conditionally seeds users (`Program.cs:125-129`). Readiness and liveness register the same generic health framework without dependency checks (`:34`, `:144-145`).
- Worker: references Application/Infrastructure/Domain; independently composes RabbitMQ MassTransit and a hosted outbox publisher (`src/Banking.Worker/Program.cs:7-20`). There are no registered business consumers in this host. Worker publishes completed-operation notifications; it does not execute financial transactions.

No circular project reference appears among these inspected project files. There is no generic repository pattern; `IEventStore` abstracts append/replay, while services directly use DbContext as persistence and transaction unit. Avoid claiming that an additional repository layer is needed merely for architectural purity.

## Actual patterns

**Event sourcing:** commands load complete ordered stream and rehydrate Account, which applies events and increments version (`Persistence/EventStore/PostgresEventStore.cs:19-25`; `Account.cs:41-52`, `:152-193`). Persisted `BalanceAfter` is authoritative during replay. Version check and database unique aggregate/version protect appends. There are no snapshots, stable event name registry or upcasters; event version is fixed to 1 and types use assembly-qualified names (`PostgresEventStore.cs:63-64`, `:91`).

**CQRS-style separation:** writes use aggregate streams and synchronous projections; read APIs query account/transfer/statement/PIX rows. Statements use parameterized Dapper through a separate Npgsql connection (`Statements/StatementService.cs:36-65`). This is not a mediator command bus or asynchronously rebuilt projection system.

**Transactional outbox:** deposit and transfer add completion messages in their business transaction. PIX completion is added after its underlying transfer has committed; account commands have a split event/projection boundary. These exceptions prevent describing all use cases as atomically persisted. Worker polls Pending rows, saves Processing before publish, then saves Processed. It has no claim lease/reclamation and concurrent polling is unprotected (`src/Banking.Worker/OutboxPublisherWorker.cs:39-58`, `:68-90`).

**Idempotency:** deposit/transfer persist successful response keyed by user/operation/key and compare hashes. Concurrent winner recovery and expiration enforcement are absent. PIX relies only on prefixed underlying transfer idempotency and generates a new payment completion on replay.

**Accounting:** transfer projects paired statement entries, deposit a credit only. There is no ledger journal, reconciliation, reversal or external settlement. PIX is an internal key-routing simulation, not evidence of real network participation (`src/Banking.Infrastructure/Pix/PixService.cs:89-104`). Payment/transfer outcomes are synchronous Completed strings rather than persistent workflow state machines.

## Transfer sequence and boundary

```mermaid
sequenceDiagram
    participant API
    participant Service as TransferService
    participant DB as PostgreSQL
    API->>Service: Transfer command and idempotency key
    Service->>DB: Look up saved idempotency response
    Service->>DB: Begin transaction; lock source projection
    Service->>DB: Read destination and both event streams
    Service->>Service: Rehydrate, validate ownership and funds, transfer
    Service->>DB: Append both streams with version checks
    Service->>DB: Save balances, statements, transfer, outbox, response
    Service->>DB: Commit
    Service-->>API: Completed transfer response
```

The source-only lock can cause deadlocks or version conflicts under concurrent cross-account writes; optimistic stream uniqueness remains a backstop. Requests/logs, account event batches and outbox messages generate separate correlation IDs, so a unified financial investigation timeline is absent (`TransferService.cs:107`, `:220-225`; `src/Banking.Api/Middleware/CorrelationIdMiddleware.cs:10-21`).

## Architectural assessment

Preserve the aggregate, typed values, versioned stream, explicit transfer/deposit transactions, authorization checks and existing host separation. First repair transaction ownership and idempotency behavior. Moving orchestration to Application can subsequently clarify responsibilities but has lower value than financial correctness. EF model types and raw SQL need not leak into the domain. Existing event-sourcing history requires compatibility fixtures before names, assemblies or contracts change.
