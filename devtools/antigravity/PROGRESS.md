# LedgerForge agent progress

- Task: Implement Phase A of fictional spending scenario hardening (`POST /api/v1/planning/demo-scenario` / `LoadFictionalSpendingScenarioAsync`) directly in the main conversation without subagents or teamwork.
- Stage: Phase A implementation, verification, and self-review complete; stopped at human review checkpoint before Phase B.
- Subagent status: All subagents stopped prior to editing (`manage_subagents(Action: "kill_all")` -> `No active subagents to kill`). No subagents or teamwork invoked during Phase A.
- Phase A requirements implemented:
  1. **Active, unexpired demo session and matching `demo_session` claim required:**
     - `DemoSessionFilter` enforces `if ((demoClaim is not null || session is not null) && (session is null || demoClaim != subject))` -> `401 Unauthorized` (`title: "Invalid demo session"`).
     - `CustomerSpendingPlanningService.LoadFictionalSpendingScenarioAsync` (via `ValidateScenarioDemoSessionAndAccounts`) independently verifies `demoSession is not null && demoSession.Id == customerUserId && demoSession.ExpiresAt > clock.UtcNow`, throwing `ForbiddenException` (`403 Forbidden`) otherwise.
  2. **Ordinary customers rejected even when demo mode (`DemoSessionOptions.Enabled`) is disabled:**
     - `DemoSessionFilter` classifies `("Planning", "LoadDemoScenario")` as `isDemoScenario` and rejects requests without an active demo session with `403 Forbidden` (authenticated ordinary customer) or `401 Unauthorized` (unauthenticated) titled `"An active demo session is required"`, regardless of `DemoSessionOptions.Enabled`.
  3. **Consume one demo write attempt per scenario request:**
     - `DemoSessionFilter` removes `("Planning", "LoadDemoScenario")` from `allowedRead` and includes it in `consumesWriteBudget = financialWrite || isDemoScenario`, calling `await sessions.TryConsumeWriteAsync(...)` once per scenario request and rejecting with `401` (expired) or `429 Too Many Requests` (`title: "Demo write budget exhausted or session expired"`) when exhausted.
  4. **Use only the session's provisioned checking/savings accounts & remove extra account creation and `$1,000` auto-funding:**
     - `LoadFictionalSpendingScenarioAsync` loads `demoSession.CheckingAccountId` and `demoSession.SavingsAccountId` from `db.AccountsReadModel.AsNoTracking()` (requiring both to exist and belong to `customerUserId`), removes the `while (customerAccounts.Count < 2)` account-opening loop, and removes the `deposits.DepositAsync` `$1,000.00` funding call and `IDepositService` dependency.
  5. **Reject requested months other than the current UTC month:**
     - `CustomerSpendingPlanningService.NormalizeAndValidateCurrentUtcScenarioMonth` defaults `null`/empty `yearMonth` to `clock.UtcNow.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture)` and rejects any non-current UTC `YYYY-MM` with `ArgumentException` (`400 Bad Request`).
  6. **Map expected authorization and financial conflicts consistently:**
     - `PlanningController.LoadDemoScenario` maps `ArgumentException` (`400`), `InvalidMoneyAmountException` (`400`), `ForbiddenException` (`403`), `NotFoundException` (`404`), `IdempotencyConflictException` (`409`), `ConcurrencyConflictException` (`409`), `InactiveAccountException` (`409`), `InsufficientFundsException` (`409`), and `SameAccountTransferException` (`409`) consistently with `TransfersController`.
- Changed files in Phase A:
  - `src/Banking.Api/Demo/DemoSessionFilter.cs`
  - `src/Banking.Api/Controllers/PlanningController.cs`
  - `src/Banking.Infrastructure/Planning/CustomerSpendingPlanningService.cs`
  - `tests/Banking.UnitTests/Planning/CustomerSpendingPlanningAndEvidenceSemanticsTests.cs`
  - `tests/Banking.IntegrationTests/MoneyAssistantEndpointHttpTests.cs`
  - `tests/Banking.IntegrationTests/MoneyAssistantPostgresIntegrationTests.cs`
  - `devtools/antigravity/PROGRESS.md`
- Commands executed and actual results:
  - `dotnet format Banking.sln --verify-no-changes` -> Exit code `0` (0 formatting issues).
  - `dotnet build Banking.sln -c Release --no-restore` -> Exit code `0` (`0 Warning(s)`, `0 Error(s)`).
  - `dotnet test tests/Banking.UnitTests/Banking.UnitTests.csproj -c Release --no-build --no-restore --filter Category!=LiveModelEvaluation` -> Exit code `0` (`Passed: 179, Failed: 0, Skipped: 0, Total: 179`).
  - `dotnet test tests/Banking.UnitTests/Banking.UnitTests.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~CustomerSpendingPlanningAndEvidenceSemanticsTests"` -> Exit code `0` (`Passed: 8, Failed: 0, Skipped: 0, Total: 8`).
  - `dotnet test tests/Banking.ArchitectureTests/Banking.ArchitectureTests.csproj -c Release --no-build --no-restore` -> Exit code `0` (`Passed: 5, Failed: 0, Skipped: 0, Total: 5`).
  - `dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~MoneyAssistantEndpointHttpTests"` -> Exit code `0` (`Passed: 3, Failed: 0, Skipped: 0, Total: 3`).
  - PostgreSQL Testcontainers integration suite (`MoneyAssistantPostgresIntegrationTests`, `DemoSessionTests`): Not run in this sandbox due to Docker socket restriction (see Blockers).
- Blockers:
  - PostgreSQL Testcontainers integration tests cannot connect to `/var/run/docker.sock` inside the sandbox (`SocketException (49): Can't assign requested address`). Updated `MoneyAssistantPostgresIntegrationTests.cs` compiles cleanly and is ready to execute in a Docker-enabled environment.
- Remaining risks (explicitly deferred to Phase B):
  1. **Non-atomic multi-transfer scenario execution:** `LoadFictionalSpendingScenarioAsync` executes 5 sequential `TransferAsync` calls (`$50` own-account transfer + `$60`, `$35`, `$42`, `$18` counterparty transfers = `$205.00` total checking outflow). Because each `TransferAsync` commits its own transaction (and even a precheck would not make 5 separate transactions atomic under concurrent demo transfers), a mid-sequence failure (`InsufficientFundsException` or `ConcurrencyConflictException`) leaves earlier transfers committed until retried via deterministic idempotency keys.
  2. **Concurrent counterparty provisioning race (`23505` unique violation):** Concurrent first-time `EnsurePrivateFictionalCounterpartyAccountAsync` calls for the same demo user can race on `Users.NormalizedEmail` or `AccountsReadModel` without per-customer advisory locking (`pg_advisory_xact_lock`) or unique-violation recovery.
  3. **Repeated-call metadata overwrite & `OperationContext.CorrelationId` mutation:** Repeated calls to `LoadFictionalSpendingScenarioAsync` currently call `AssignTransactionCategoryAsync` and `UpsertMonthlyBudgetAsync` unconditionally (which overwrites user-modified categories/budgets back to scenario defaults), and idempotent replay inside `TransferService.ReplayAsync` mutates `OperationContext.CorrelationId` across the 5 internal transfers unless captured and restored.
- Next step: Awaiting Chandu's review of Phase A before proceeding to Phase B (concurrency locking, non-destructive metadata replay, and `OperationContext.CorrelationId` preservation).

## Task record template

Record task/acceptance criteria, allowed files, stage, exact changed files, commands with exit codes/totals, blockers, focused review findings and next step. Mark unexecuted checks as not run. Never include API keys, JWTs, customer records or hidden model reasoning.
