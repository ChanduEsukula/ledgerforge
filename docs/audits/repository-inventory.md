# Repository inventory

Audit date: 2026-10-14. Revision `328c9c0`; initial branch `main`. All **198 tracked files** were read in full across coordinated review scopes; empty placeholders were verified. This claim applies to maintained tracked content, not exhaustive binary inspection of ignored build artifacts. [Machine-readable inventory](repository-inventory.json) records one row per file with content hash, size, lines, reviewer, purpose, usage, heuristic reference paths, retention, correctness/security limits, maintainability, duplication, outdatedness, credential/identity classification, action and evidence reports.

Inspection assignments: financial reviewer read all 123 Domain/Application/Infrastructure files (including every migration/designer/snapshot); security/reliability reviewer read API/Worker, root config, CI and scripts (64 files with overlap); testing reviewer read all 20 test files and assigned documentation/performance; root reviewed solution, Git metadata, tracked-content identity scan and generated metadata. Counts overlap deliberately. Findings are evidence-based reports, not blanket certification of every file.

## Composition

| Area | Files |
|---|---:|
| other | 15 |
| docs | 13 |
| Banking.Api | 20 |
| Banking.Application | 45 |
| Banking.Domain | 20 |
| Banking.Infrastructure | 58 |
| Banking.Worker | 7 |
| Banking.ArchitectureTests | 2 |
| Banking.IntegrationTests | 14 |
| Banking.UnitTests | 4 |

The solution contains five runtime projects and three test projects. Domain models event-sourced accounts and money; Application contains contracts/commands/queries/events; Infrastructure implements EF persistence, authentication, financial orchestration, Dapper statements and custom outbox. API exposes versioned HTTP operations; Worker publishes pending records. No tracked binaries/images, licensing file, cloud IaC or ledger/reconciliation module exists.

## Per-file action ledger

The abbreviated table below links each maintained file to its role and action. Full uncertainty/reference fields live in JSON. KEEP means retain, not verified defect-free. IMPROVE means a scoped maintenance target, not authorization for change. REVIEW means purpose confirmed but cleanup decision deferred. Text references are substring heuristics; reflection/DI/EF migration/controller discovery were considered separately and absence of references is never a deletion criterion.

| File | Purpose | Action | Reviewer |
|---|---|---|---|
| `.dockerignore` | Repository tooling/configuration | IMPROVE | security_reliability |
| `.editorconfig` | Repository tooling/configuration | KEEP | security_reliability |
| `.github/workflows/.gitkeep` | Empty directory placeholder | REVIEW | security_reliability |
| `.github/workflows/ci.yml` | Automated build/test/format/container pipeline | IMPROVE | security_reliability |
| `.gitignore` | Repository tooling/configuration | KEEP | security_reliability |
| `Banking.sln` | Build graph/framework and package metadata | IMPROVE | root |
| `README.md` | Project documentation/ADR/request examples | IMPROVE | testing_review |
| `docker-compose.yml` | Container build/local service topology | IMPROVE | security_reliability |
| `docs/adr/.gitkeep` | Empty directory placeholder | REVIEW | testing_review |
| `docs/adr/0001-use-clean-architecture.md` | Project documentation/ADR/request examples | KEEP | testing_review |
| `docs/adr/0002-use-event-sourcing-for-account-movements.md` | Project documentation/ADR/request examples | KEEP | testing_review |
| `docs/adr/0003-use-cqrs-with-dapper-read-models.md` | Project documentation/ADR/request examples | KEEP | testing_review |
| `docs/adr/0004-use-transactional-outbox.md` | Project documentation/ADR/request examples | KEEP | testing_review |
| `docs/adr/0005-use-postgresql-as-source-of-truth.md` | Project documentation/ADR/request examples | KEEP | testing_review |
| `docs/adr/0006-use-redis-only-for-cache-idempotency-and-optimization.md` | Project documentation/ADR/request examples | KEEP | testing_review |
| `docs/adr/0007-use-testcontainers-for-integration-tests.md` | Project documentation/ADR/request examples | KEEP | testing_review |
| `docs/adr/0008-use-optimistic-concurrency-for-financial-consistency.md` | Project documentation/ADR/request examples | KEEP | testing_review |
| `docs/api/banking-api.http` | Project documentation/ADR/request examples | IMPROVE | testing_review |
| `docs/diagrams/.gitkeep` | Empty directory placeholder | REVIEW | testing_review |
| `docs/learning-journal.md` | Project documentation/ADR/request examples | IMPROVE | testing_review |
| `docs/local-run-evidence.md` | Project documentation/ADR/request examples | IMPROVE | testing_review |
| `performance/k6-statement-test.js` | k6 workload or measurement report | IMPROVE | testing_review |
| `performance/k6-transfer-test.js` | k6 workload or measurement report | IMPROVE | testing_review |
| `performance/results.md` | k6 workload or measurement report | IMPROVE | testing_review |
| `plano.md` | Project documentation/ADR/request examples | IMPROVE | testing_review |
| `scripts/project-local.sh` | Local isolated Compose lifecycle script | IMPROVE | security_reliability |
| `scripts/start-local.sh` | Local isolated Compose lifecycle script | IMPROVE | security_reliability |
| `scripts/stop-local.sh` | Local isolated Compose lifecycle script | IMPROVE | security_reliability |
| `src/Banking.Api/Banking.Api.csproj` | Build graph/framework and package metadata | IMPROVE | security_reliability |
| `src/Banking.Api/Controllers/AccountsController.cs` | Authenticated HTTP routing/error mapping | KEEP | security_reliability |
| `src/Banking.Api/Controllers/AuthController.cs` | Authenticated HTTP routing/error mapping | KEEP | security_reliability |
| `src/Banking.Api/Controllers/AuthResponse.cs` | Domain/application contract or infrastructure support type | KEEP | security_reliability |
| `src/Banking.Api/Controllers/CreatePixKeyRequest.cs` | Domain/application contract or infrastructure support type | KEEP | security_reliability |
| `src/Banking.Api/Controllers/DepositRequest.cs` | Domain/application contract or infrastructure support type | KEEP | security_reliability |
| `src/Banking.Api/Controllers/DepositsController.cs` | Authenticated HTTP routing/error mapping | KEEP | security_reliability |
| `src/Banking.Api/Controllers/PayPixRequest.cs` | Domain/application contract or infrastructure support type | KEEP | security_reliability |
| `src/Banking.Api/Controllers/PixController.cs` | Authenticated HTTP routing/error mapping | KEEP | security_reliability |
| `src/Banking.Api/Controllers/StatementController.cs` | Authenticated HTTP routing/error mapping | KEEP | security_reliability |
| `src/Banking.Api/Controllers/TransferRequest.cs` | Domain/application contract or infrastructure support type | KEEP | security_reliability |
| `src/Banking.Api/Controllers/TransfersController.cs` | Authenticated HTTP routing/error mapping | KEEP | security_reliability |
| `src/Banking.Api/Dockerfile` | Container build/local service topology | IMPROVE | security_reliability |
| `src/Banking.Api/Middleware/CorrelationIdMiddleware.cs` | Domain/application contract or infrastructure support type | KEEP | security_reliability |
| `src/Banking.Api/Program.cs` | Host composition and middleware/worker startup | IMPROVE | security_reliability |
| `src/Banking.Api/Properties/launchSettings.json` | Repository tooling/configuration | KEEP | security_reliability |
| `src/Banking.Api/Validation/AuthRequestValidators.cs` | FluentValidation request boundary | IMPROVE | security_reliability |
| `src/Banking.Api/Validation/FinancialRequestValidators.cs` | FluentValidation request boundary | IMPROVE | security_reliability |
| `src/Banking.Api/appsettings.Development.json` | Runtime configuration defaults | IMPROVE | security_reliability |
| `src/Banking.Api/appsettings.json` | Runtime configuration defaults | IMPROVE | security_reliability |
| `src/Banking.Application/Abstractions/Clock/IClock.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Abstractions/Persistence/EventEnvelope.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Abstractions/Persistence/EventMetadata.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Abstractions/Persistence/IEventStore.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Accounts/AccountDetailsResponse.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Accounts/AccountsQuery.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Accounts/ActivateAccountCommand.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Accounts/DeactivateAccountCommand.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Accounts/GetAccountByIdQuery.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Accounts/IAccountService.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Accounts/OpenAccountCommand.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Auth/AuthResult.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Auth/IAuthService.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Auth/LoginRequest.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Auth/RefreshTokenRequest.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Auth/RegisterRequest.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Auth/UserRoles.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Banking.Application.csproj` | Build graph/framework and package metadata | IMPROVE | financial_audit |
| `src/Banking.Application/Deposits/DepositMoneyCommand.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Deposits/DepositResponse.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Deposits/IDepositService.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Exceptions/AuthenticationFailedException.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Exceptions/ConcurrencyConflictException.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Exceptions/ConflictException.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Exceptions/ForbiddenException.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Exceptions/IdempotencyConflictException.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Exceptions/NotFoundException.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Messaging/IOutboxWriter.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Messaging/IntegrationEvents/MoneyDepositedIntegrationEvent.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Messaging/IntegrationEvents/PixPaymentCompletedIntegrationEvent.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Messaging/IntegrationEvents/TransferCompletedIntegrationEvent.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Pix/CreatePixKeyCommand.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Pix/GetPixKeysQuery.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Pix/IPixService.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Pix/PayPixCommand.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Pix/PixKeyResponse.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Pix/PixPaymentResponse.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Statements/GetStatementQuery.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Statements/IStatementService.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Statements/PagedStatementResponse.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Statements/StatementEntryResponse.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Transfers/GetTransferByIdQuery.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Transfers/ITransferService.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Transfers/TransferMoneyCommand.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Application/Transfers/TransferResponse.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Accounts/Account.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Accounts/AccountStatus.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Accounts/Events/AccountActivated.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Accounts/Events/AccountCredited.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Accounts/Events/AccountDeactivated.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Accounts/Events/AccountDebited.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Accounts/Events/AccountOpened.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Accounts/Events/MoneyDeposited.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Accounts/Events/TransferCompleted.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Banking.Domain.csproj` | Build graph/framework and package metadata | IMPROVE | financial_audit |
| `src/Banking.Domain/Events/DomainEvent.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Events/IDomainEvent.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Exceptions/DomainException.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Exceptions/InactiveAccountException.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Exceptions/InsufficientFundsException.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Exceptions/InvalidMoneyAmountException.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/Exceptions/SameAccountTransferException.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/ValueObjects/AccountId.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/ValueObjects/Money.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Domain/ValueObjects/UserId.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Accounts/AccountReadModel.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Accounts/AccountReadModelConfiguration.cs` | EF relational mapping and constraints | KEEP | financial_audit |
| `src/Banking.Infrastructure/Accounts/AccountService.cs` | Use-case orchestration and persistence | IMPROVE | financial_audit |
| `src/Banking.Infrastructure/Auth/AuthService.cs` | Use-case orchestration and persistence | IMPROVE | financial_audit |
| `src/Banking.Infrastructure/Auth/IPasswordHasher.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Auth/IRefreshTokenProtector.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Auth/JwtOptions.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Auth/JwtTokenFactory.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Auth/Pbkdf2PasswordHasher.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Auth/RefreshTokenRecord.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Auth/RefreshTokenRecordConfiguration.cs` | EF relational mapping and constraints | KEEP | financial_audit |
| `src/Banking.Infrastructure/Auth/Sha256RefreshTokenProtector.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Auth/UserRecord.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Auth/UserRecordConfiguration.cs` | EF relational mapping and constraints | KEEP | financial_audit |
| `src/Banking.Infrastructure/Banking.Infrastructure.csproj` | Build graph/framework and package metadata | IMPROVE | financial_audit |
| `src/Banking.Infrastructure/Clock/SystemClock.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/DependencyInjection.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Deposits/DepositService.cs` | Use-case orchestration and persistence | IMPROVE | financial_audit |
| `src/Banking.Infrastructure/Idempotency/IdempotencyRecord.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Idempotency/IdempotencyRecordConfiguration.cs` | EF relational mapping and constraints | KEEP | financial_audit |
| `src/Banking.Infrastructure/Idempotency/RequestHasher.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Outbox/OutboxMessageRecord.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Outbox/OutboxMessageRecordConfiguration.cs` | EF relational mapping and constraints | KEEP | financial_audit |
| `src/Banking.Infrastructure/Outbox/OutboxStatus.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Outbox/OutboxWriter.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/BankingDbContext.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/DatabaseMigrationExtensions.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/EventStore/EventStoreRecord.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/EventStore/EventStoreRecordConfiguration.cs` | EF relational mapping and constraints | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/EventStore/EventStoreSerializationOptions.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529004247_InitialEventStore.Designer.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529004247_InitialEventStore.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529123816_AddAuthTables.Designer.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529123816_AddAuthTables.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529125240_AddAccountsReadModel.Designer.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529125240_AddAccountsReadModel.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529125540_AddIdempotencyRecords.Designer.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529125540_AddIdempotencyRecords.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529125847_AddTransfersReadModel.Designer.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529125847_AddTransfersReadModel.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529130149_AddStatementEntriesReadModel.Designer.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529130149_AddStatementEntriesReadModel.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529130622_AddPixKeys.Designer.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529130622_AddPixKeys.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529130948_AddOutboxMessages.Designer.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/20260529130948_AddOutboxMessages.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Persistence/Migrations/BankingDbContextModelSnapshot.cs` | EF historical schema migration/model metadata | KEEP | financial_audit |
| `src/Banking.Infrastructure/Pix/PixKeyRecord.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Pix/PixKeyRecordConfiguration.cs` | EF relational mapping and constraints | KEEP | financial_audit |
| `src/Banking.Infrastructure/Pix/PixService.cs` | Use-case orchestration and persistence | IMPROVE | financial_audit |
| `src/Banking.Infrastructure/Seed/DevelopmentDataSeeder.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Statements/StatementEntryReadModel.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Statements/StatementEntryReadModelConfiguration.cs` | EF relational mapping and constraints | KEEP | financial_audit |
| `src/Banking.Infrastructure/Statements/StatementService.cs` | Use-case orchestration and persistence | IMPROVE | financial_audit |
| `src/Banking.Infrastructure/Transfers/TransferReadModel.cs` | Domain/application contract or infrastructure support type | KEEP | financial_audit |
| `src/Banking.Infrastructure/Transfers/TransferReadModelConfiguration.cs` | EF relational mapping and constraints | KEEP | financial_audit |
| `src/Banking.Infrastructure/Transfers/TransferService.cs` | Use-case orchestration and persistence | IMPROVE | financial_audit |
| `src/Banking.Worker/Banking.Worker.csproj` | Build graph/framework and package metadata | IMPROVE | security_reliability |
| `src/Banking.Worker/Dockerfile` | Container build/local service topology | IMPROVE | security_reliability |
| `src/Banking.Worker/OutboxPublisherWorker.cs` | Poll/claim/publish outbox records | IMPROVE | security_reliability |
| `src/Banking.Worker/Program.cs` | Host composition and middleware/worker startup | IMPROVE | security_reliability |
| `src/Banking.Worker/Properties/launchSettings.json` | Repository tooling/configuration | KEEP | security_reliability |
| `src/Banking.Worker/appsettings.Development.json` | Runtime configuration defaults | IMPROVE | security_reliability |
| `src/Banking.Worker/appsettings.json` | Runtime configuration defaults | IMPROVE | security_reliability |
| `tests/Banking.ArchitectureTests/Banking.ArchitectureTests.csproj` | Build graph/framework and package metadata | IMPROVE | testing_review |
| `tests/Banking.ArchitectureTests/CleanArchitectureTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/AccountsApiTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/AssemblyInfo.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/AuthApiTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj` | Build graph/framework and package metadata | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/ConcurrentTransfersTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/DepositsApiTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/HealthApiTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/OutboxTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/PixApiTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/StatementApiTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/Support/BankingApiClient.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/Support/BankingApiFactory.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/Support/IntegrationTestCollection.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.IntegrationTests/TransfersApiTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.UnitTests/Accounts/AccountTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.UnitTests/Accounts/TransferTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |
| `tests/Banking.UnitTests/Banking.UnitTests.csproj` | Build graph/framework and package metadata | IMPROVE | testing_review |
| `tests/Banking.UnitTests/ValueObjects/MoneyTests.cs` | Test fixture/helper or invariant/API/dependency test | IMPROVE | testing_review |

## Untracked and ignored scope

Initial untracked `test-results.txt`: historical failed-test output, 942,921 bytes/6,271 lines, read for identity/baseline context and preserved. It contains home paths and is not evidence of today's outcome. New audit files are intentionally untracked until the user chooses to commit.

Ignored-file listing at audit time: 942 bin artifacts, 176 obj artifacts, and three .DS_Store files. Build/dependency manifests and generated-path patterns were examined as needed for SDK and dependency checks; every ignored binary was not disassembled or individually security-reviewed. No ignored .env file was present in the listing. .git remotes/authors/log were read; remote GitHub settings and private user-secret stores were not accessed. No directory, file, Docker volume, or historical attribution was removed.

## Cleanup decisions

See [cleanup candidates](cleanup-candidates.md). Most generated migrations and support contracts are legitimate; do not remove them to reduce file count. Optional empty placeholders and duplicate planning material can be reviewed later. Existing scripts and ADRs have useful work worth retaining with targeted corrections. License/remote ownership are review matters, not cleanup targets. No application source, old documentation, project names or maintainership identity was modified during this pass.
