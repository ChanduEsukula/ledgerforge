using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Banking.Application.Abstractions.Clock;
using Banking.Application.Accounts;
using Banking.Application.Auth;
using Banking.Application.Deposits;
using Banking.Application.Exceptions;
using Banking.Application.Ledger;
using Banking.Application.PaySim;
using Banking.Application.Transfers;
using Banking.Domain.Exceptions;
using Banking.Infrastructure.Auth;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Banking.Infrastructure.PaySim;

internal sealed class PaySimImportService(
    BankingDbContext dbContext,
    IAccountService accountService,
    IDepositService depositService,
    ITransferService transferService,
    ILedgerQueryService ledgerQueryService,
    IClock clock,
    IHostEnvironment environment,
    IOptions<PaySimImportOptions> options) : IPaySimImportService
{
    internal Func<string, int, Task>? FaultInjectionHook { get; set; }

    internal static long ComputeAdvisoryLockKey(string batchKey)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("PaySimBatch:" + batchKey));
        return BitConverter.ToInt64(hash, 0);
    }

    public async Task<PaySimImportBatchResult> RunImportAsync(
        PaySimImportCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        ValidateEnvironmentAndConfiguration();
        ValidateDatabaseHost();

        if (!File.Exists(command.CsvFilePath))
        {
            throw new FileNotFoundException($"PaySim CSV file not found: {command.CsvFilePath}", command.CsvFilePath);
        }

        if (command.MaxRows <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(command), "MaxRows must be greater than zero.");
        }

        var lockKey = ComputeAdvisoryLockKey(command.BatchKey);
        var connectionString = dbContext.Database.GetConnectionString()
            ?? dbContext.Database.GetDbConnection().ConnectionString;

        await using var lockConnection = new NpgsqlConnection(connectionString);
        await lockConnection.OpenAsync(cancellationToken);

        await using (var lockCmd = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key);", lockConnection))
        {
            lockCmd.Parameters.AddWithValue("key", lockKey);
            var acquired = (bool?)await lockCmd.ExecuteScalarAsync(cancellationToken) ?? false;
            if (!acquired)
            {
                throw new InvalidOperationException($"Another import process is currently operating on batch '{command.BatchKey}'.");
            }
        }

        PaySimImportBatchRecord? batch = null;
        var totalStopwatch = Stopwatch.StartNew();

        try
        {
            var datasetSha256 = await ComputeFileSha256Async(command.CsvFilePath, cancellationToken);

            batch = await GetOrCreateBatchAsync(command, datasetSha256, cancellationToken);

            // Phase A: Participant Discovery & Resumable Account Initialization
            var phaseAStopwatch = Stopwatch.StartNew();
            await ExecutePhaseAAsync(batch, command, cancellationToken);
            phaseAStopwatch.Stop();

            // Phase B: Streaming TRANSFER Execution & Crash Recovery
            var phaseBStopwatch = Stopwatch.StartNew();
            await ExecutePhaseBAsync(batch, command, cancellationToken);
            phaseBStopwatch.Stop();

            // Reconciliation
            var reconStopwatch = Stopwatch.StartNew();
            var reconciliation = await ledgerQueryService.VerifyReconciliationAsync(cancellationToken);
            reconStopwatch.Stop();

            await FinalizeBatchAsync(batch, reconciliation.IsFullyReconciled, cancellationToken);

            totalStopwatch.Stop();

            return new PaySimImportBatchResult(
                batch.Id,
                batch.BatchKey,
                batch.SourceFileName,
                batch.DatasetSha256,
                command.BootstrapMode,
                batch.Status,
                batch.TotalParticipantsInitialized,
                batch.TotalBootstrapFundedMinorUnits,
                batch.TotalBootstrapFundedMinorUnits / 100m,
                batch.TotalRowsProcessed,
                batch.CommittedTransferCount,
                batch.RejectedInsufficientFundsCount,
                batch.RejectedBusinessRuleCount,
                batch.SkippedUnsupportedCount,
                batch.InvalidRowCount,
                phaseAStopwatch.ElapsedMilliseconds,
                phaseBStopwatch.ElapsedMilliseconds,
                reconStopwatch.ElapsedMilliseconds,
                totalStopwatch.ElapsedMilliseconds,
                reconciliation);
        }
        catch (OperationCanceledException)
        {
            if (batch is not null)
            {
                await TryRecordBatchFailureAsync(batch, "Import was canceled by the caller or host shutdown.");
            }
            throw;
        }
        catch (Exception ex)
        {
            if (batch is not null)
            {
                await TryRecordBatchFailureAsync(batch, $"Import failed: {ex.Message}");
            }
            throw;
        }
        finally
        {
            try
            {
                if (lockConnection.State == ConnectionState.Open)
                {
                    await using var unlockCmd = new NpgsqlCommand("SELECT pg_advisory_unlock(@key);", lockConnection);
                    unlockCmd.Parameters.AddWithValue("key", lockKey);
                    await unlockCmd.ExecuteScalarAsync(CancellationToken.None);
                }
            }
            catch
            {
                // Suppress unlock exceptions during cleanup as closing the connection automatically releases session locks in PostgreSQL
            }
        }
    }

    private void ValidateEnvironmentAndConfiguration()
    {
        if (!environment.IsDevelopment()
            && !environment.IsEnvironment("Testing")
            && !environment.IsEnvironment("IntegrationTests"))
        {
            throw new InvalidOperationException(
                $"PaySim import is only permitted in Development and Testing environments (current: '{environment.EnvironmentName}').");
        }

        if (!options.Value.Enabled)
        {
            throw new InvalidOperationException(
                "PaySim import is disabled by configuration (PaySimImport:Enabled = false).");
        }
    }

    private void ValidateDatabaseHost()
    {
        if (options.Value.AllowNonLoopbackDatabase)
        {
            return;
        }

        var connection = dbContext.Database.GetDbConnection();
        var host = connection is NpgsqlConnection npgsqlConn
            ? npgsqlConn.Host
            : new NpgsqlConnectionStringBuilder(connection.ConnectionString).Host;

        if (string.IsNullOrWhiteSpace(host))
        {
            return;
        }

        var isLoopback = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("testcontainers", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith('/');

        if (!isLoopback)
        {
            throw new InvalidOperationException(
                $"PaySim import cannot run against non-loopback database host '{host}' without explicit override.");
        }
    }

    private static async Task<string> ComputeFileSha256Async(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexStringLower(hash);
    }

    private async Task<PaySimImportBatchRecord> GetOrCreateBatchAsync(
        PaySimImportCommand command,
        string datasetSha256,
        CancellationToken cancellationToken)
    {
        var existing = await dbContext.PaySimImportBatches
            .SingleOrDefaultAsync(b => b.BatchKey == command.BatchKey, cancellationToken);

        if (existing is not null)
        {
            if (string.Equals(existing.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Batch '{command.BatchKey}' has already completed successfully.");
            }

            if (!string.Equals(existing.DatasetSha256, datasetSha256, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Existing batch '{command.BatchKey}' was created with dataset SHA-256 '{existing.DatasetSha256}', cannot run with '{datasetSha256}'.");
            }

            if (existing.MaxRows != command.MaxRows)
            {
                throw new InvalidOperationException(
                    $"Existing batch '{command.BatchKey}' was created with MaxRows={existing.MaxRows}, cannot run with MaxRows={command.MaxRows}.");
            }

            if (!string.Equals(existing.BootstrapMode, command.BootstrapMode.ToString(), StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Existing batch '{command.BatchKey}' was created with bootstrap mode '{existing.BootstrapMode}', cannot run with '{command.BootstrapMode}'.");
            }

            if (string.Equals(existing.Status, "Failed", StringComparison.OrdinalIgnoreCase))
            {
                existing.Status = existing.TotalParticipantsInitialized > 0 ? "ProcessingRows" : "InitializingAccounts";
                existing.FailureReason = null;
                existing.CompletedAt = null;
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            return existing;
        }

        var batch = new PaySimImportBatchRecord
        {
            Id = Guid.NewGuid(),
            BatchKey = command.BatchKey,
            SourceFileName = Path.GetFileName(command.CsvFilePath),
            DatasetSha256 = datasetSha256,
            BootstrapMode = command.BootstrapMode.ToString(),
            MaxRows = command.MaxRows,
            Status = "InitializingAccounts",
            TotalParticipantsInitialized = 0,
            TotalBootstrapFundedMinorUnits = 0,
            TotalRowsProcessed = 0,
            CommittedTransferCount = 0,
            RejectedInsufficientFundsCount = 0,
            RejectedBusinessRuleCount = 0,
            SkippedUnsupportedCount = 0,
            InvalidRowCount = 0,
            ReconciledAfterImport = false,
            StartedAt = clock.UtcNow
        };

        dbContext.PaySimImportBatches.Add(batch);
        await dbContext.SaveChangesAsync(cancellationToken);
        return batch;
    }

    private async Task TryRecordBatchFailureAsync(PaySimImportBatchRecord batch, string failureReason)
    {
        var truncatedReason = failureReason.Length > 2000 ? failureReason[..2000] : failureReason;
        try
        {
            batch.Status = "Failed";
            batch.FailureReason = truncatedReason;
            batch.CompletedAt = clock.UtcNow;
            await dbContext.SaveChangesAsync(CancellationToken.None);
        }
        catch
        {
            try
            {
                await dbContext.Database.ExecuteSqlRawAsync(
                    "UPDATE paysim_import_batches SET status = 'Failed', failure_reason = {0}, completed_at = {1} WHERE id = {2}",
                    [truncatedReason, clock.UtcNow, batch.Id],
                    CancellationToken.None);
            }
            catch
            {
                // Do not let failure recording hide or replace original exception
            }
        }
    }

    private sealed record DiscoveredParticipant(
        string ParticipantId,
        int FirstObservedRow,
        decimal FirstObservedBalance);

    private async Task ExecutePhaseAAsync(
        PaySimImportBatchRecord batch,
        PaySimImportCommand command,
        CancellationToken cancellationToken)
    {
        // 1. Discover unique participants from valid TRANSFER rows
        var discovered = new Dictionary<string, DiscoveredParticipant>(StringComparer.Ordinal);
        var processedCount = 0;

        await foreach (var row in PaySimCsvParser.ParseFileAsync(command.CsvFilePath, cancellationToken))
        {
            processedCount++;
            if (processedCount > command.MaxRows)
            {
                break;
            }

            if (!row.IsValid || !string.Equals(row.Type, "TRANSFER", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(row.NameOrig, row.NameDest, StringComparison.Ordinal))
            {
                continue;
            }

            if (row.NameOrig != null && !discovered.ContainsKey(row.NameOrig))
            {
                discovered[row.NameOrig] = new DiscoveredParticipant(
                    row.NameOrig,
                    row.SourceRowNumber,
                    row.OldBalanceOrig ?? 0m);
            }

            if (row.NameDest != null && !discovered.ContainsKey(row.NameDest))
            {
                discovered[row.NameDest] = new DiscoveredParticipant(
                    row.NameDest,
                    row.SourceRowNumber,
                    row.OldBalanceDest ?? 0m);
            }
        }

        var sortedParticipants = discovered.Values
            .OrderBy(p => p.ParticipantId, StringComparer.Ordinal)
            .ToList();

        // 2. Initialize each participant via the resumable state machine
        foreach (var p in sortedParticipants)
        {
            await AdvanceParticipantStateMachineAsync(batch, command.BootstrapMode, p, cancellationToken);
        }

        // 3. Update batch status to ProcessingRows and calculate initialization metrics
        var mappings = await dbContext.PaySimAccountMappings
            .Where(m => m.BatchId == batch.Id)
            .ToListAsync(cancellationToken);

        batch.TotalParticipantsInitialized = mappings.Count(m => m.InitializationStatus == "Ready");
        batch.TotalBootstrapFundedMinorUnits = mappings.Sum(m => (long)Math.Round(m.BootstrapFundedAmount * 100m));
        batch.Status = "ProcessingRows";

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task AdvanceParticipantStateMachineAsync(
        PaySimImportBatchRecord batch,
        PaySimBootstrapFundingMode bootstrapMode,
        DiscoveredParticipant p,
        CancellationToken cancellationToken)
    {
        var mapping = await dbContext.PaySimAccountMappings
            .SingleOrDefaultAsync(m => m.BatchId == batch.Id && m.PaySimParticipantId == p.ParticipantId, cancellationToken);

        // State 0 -> UserProvisioned
        if (mapping is null)
        {
            var user = SyntheticUserIdentity.CreatePaySimParticipantUser(batch.Id, p.ParticipantId, clock.UtcNow);
            dbContext.Users.Add(user);

            mapping = new PaySimAccountMappingRecord
            {
                Id = Guid.NewGuid(),
                BatchId = batch.Id,
                PaySimParticipantId = p.ParticipantId,
                OwnerUserId = user.Id,
                BankingAccountId = null,
                InitializationStatus = "UserProvisioned",
                SourceFirstObservedRowNumber = p.FirstObservedRow,
                SourceFirstObservedBalance = p.FirstObservedBalance,
                BootstrapFundedAmount = 0m,
                CreatedAt = clock.UtcNow
            };

            dbContext.PaySimAccountMappings.Add(mapping);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        // State: UserProvisioned -> AccountOpened (or Ready)
        if (mapping.InitializationStatus == "UserProvisioned")
        {
            var existingAccount = await dbContext.AccountsReadModel
                .SingleOrDefaultAsync(a => a.OwnerUserId == mapping.OwnerUserId, cancellationToken);

            Guid accountId;
            if (existingAccount is not null)
            {
                accountId = existingAccount.Id;
            }
            else
            {
                var openResult = await accountService.OpenAsync(
                    new OpenAccountCommand(mapping.OwnerUserId, UserRoles.Customer),
                    cancellationToken);
                accountId = openResult.AccountId;
            }

            mapping.BankingAccountId = accountId;

            if (bootstrapMode == PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance
                && mapping.SourceFirstObservedBalance > 0m)
            {
                mapping.InitializationStatus = "AccountOpened";
            }
            else
            {
                mapping.InitializationStatus = "Ready";
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        // State: AccountOpened -> Ready (funding bootstrap)
        if (mapping.InitializationStatus == "AccountOpened")
        {
            var bootstrapAmount = mapping.SourceFirstObservedBalance;
            var idempotencyKey = $"paysim:{batch.Id:N}:bootstrap:{p.ParticipantId}";
            const string description = "PaySim Phase-A synthetic simulation bootstrap funding (unverified source snapshot)";

            await depositService.DepositAsync(
                new DepositMoneyCommand(
                    mapping.BankingAccountId!.Value,
                    bootstrapAmount,
                    description,
                    idempotencyKey,
                    mapping.OwnerUserId,
                    UserRoles.Customer),
                cancellationToken);

            if (FaultInjectionHook is not null)
            {
                await FaultInjectionHook("AfterBootstrapDepositCommitBeforeMappingReady", p.FirstObservedRow);
            }

            var statementEntry = await dbContext.StatementEntriesReadModel
                .Where(s => s.AccountId == mapping.BankingAccountId!.Value && s.OperationType == "Deposit" && s.Description == description)
                .OrderByDescending(s => s.OccurredOn)
                .FirstOrDefaultAsync(cancellationToken);

            if (statementEntry is not null)
            {
                var journalEntry = await dbContext.JournalEntries
                    .Where(j => j.OperationType == "Deposit" && j.OperationId == statementEntry.OperationId)
                    .FirstOrDefaultAsync(cancellationToken);

                mapping.BootstrapFundedAmount = bootstrapAmount;
                mapping.BootstrapDepositOperationId = statementEntry.OperationId;
                mapping.BootstrapJournalEntryId = journalEntry?.Id;
            }

            mapping.InitializationStatus = "Ready";
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task ExecutePhaseBAsync(
        PaySimImportBatchRecord batch,
        PaySimImportCommand command,
        CancellationToken cancellationToken)
    {
        var mappings = await dbContext.PaySimAccountMappings
            .Where(m => m.BatchId == batch.Id)
            .ToDictionaryAsync(m => m.PaySimParticipantId, cancellationToken);

        var existingOutcomes = await dbContext.PaySimImportRowOutcomes
            .Where(o => o.BatchId == batch.Id)
            .ToDictionaryAsync(o => o.SourceRowNumber, cancellationToken);

        var processedCount = 0;

        await foreach (var row in PaySimCsvParser.ParseFileAsync(command.CsvFilePath, cancellationToken))
        {
            processedCount++;
            if (processedCount > command.MaxRows)
            {
                break;
            }

            if (existingOutcomes.TryGetValue(row.SourceRowNumber, out var existingOutcome))
            {
                if (!string.Equals(existingOutcome.RawRowSha256, row.RawRowSha256, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Source row {row.SourceRowNumber} raw hash '{row.RawRowSha256}' does not match previously recorded outcome hash '{existingOutcome.RawRowSha256}'. The CSV file content at line {row.SourceRowNumber} has been modified.");
                }

                continue;
            }

            if (FaultInjectionHook is not null)
            {
                await FaultInjectionHook("BeforeProcessRow", row.SourceRowNumber);
            }

            // Case 1: Malformed / invalid row
            if (!row.IsValid)
            {
                var invalidOutcome = new PaySimImportRowOutcomeRecord
                {
                    Id = Guid.NewGuid(),
                    BatchId = batch.Id,
                    SourceRowNumber = row.SourceRowNumber,
                    RawRowSha256 = row.RawRowSha256,
                    Step = row.Step,
                    PaySimType = row.Type,
                    Amount = row.Amount,
                    NameOrig = row.NameOrig,
                    SourceOldBalanceOrig = row.OldBalanceOrig,
                    SourceNewBalanceOrig = row.NewBalanceOrig,
                    NameDest = row.NameDest,
                    SourceOldBalanceDest = row.OldBalanceDest,
                    SourceNewBalanceDest = row.NewBalanceDest,
                    SourceIsFraud = row.IsFraud,
                    SourceIsFlaggedFraud = row.IsFlaggedFraud,
                    OutcomeStatus = "InvalidRow",
                    OutcomeReason = row.ErrorReason ?? "Invalid row format.",
                    ProcessedAt = clock.UtcNow
                };

                dbContext.PaySimImportRowOutcomes.Add(invalidOutcome);
                await dbContext.SaveChangesAsync(cancellationToken);
                existingOutcomes[row.SourceRowNumber] = invalidOutcome;
                continue;
            }

            // Case 2: Skipped unsupported type
            if (!string.Equals(row.Type, "TRANSFER", StringComparison.OrdinalIgnoreCase))
            {
                var skippedOutcome = new PaySimImportRowOutcomeRecord
                {
                    Id = Guid.NewGuid(),
                    BatchId = batch.Id,
                    SourceRowNumber = row.SourceRowNumber,
                    RawRowSha256 = row.RawRowSha256,
                    Step = row.Step,
                    PaySimType = row.Type,
                    Amount = row.Amount,
                    NameOrig = row.NameOrig,
                    SourceOldBalanceOrig = row.OldBalanceOrig,
                    SourceNewBalanceOrig = row.NewBalanceOrig,
                    NameDest = row.NameDest,
                    SourceOldBalanceDest = row.OldBalanceDest,
                    SourceNewBalanceDest = row.NewBalanceDest,
                    SourceIsFraud = row.IsFraud,
                    SourceIsFlaggedFraud = row.IsFlaggedFraud,
                    OutcomeStatus = "SkippedUnsupportedType",
                    OutcomeReason = GetSkippedReason(row.Type ?? string.Empty),
                    ProcessedAt = clock.UtcNow
                };

                dbContext.PaySimImportRowOutcomes.Add(skippedOutcome);
                await dbContext.SaveChangesAsync(cancellationToken);
                existingOutcomes[row.SourceRowNumber] = skippedOutcome;
                continue;
            }

            // Case 3: TRANSFER where NameOrig == NameDest
            if (string.Equals(row.NameOrig, row.NameDest, StringComparison.Ordinal))
            {
                var ruleOutcome = new PaySimImportRowOutcomeRecord
                {
                    Id = Guid.NewGuid(),
                    BatchId = batch.Id,
                    SourceRowNumber = row.SourceRowNumber,
                    RawRowSha256 = row.RawRowSha256,
                    Step = row.Step,
                    PaySimType = row.Type,
                    Amount = row.Amount,
                    NameOrig = row.NameOrig,
                    SourceOldBalanceOrig = row.OldBalanceOrig,
                    SourceNewBalanceOrig = row.NewBalanceOrig,
                    NameDest = row.NameDest,
                    SourceOldBalanceDest = row.OldBalanceDest,
                    SourceNewBalanceDest = row.NewBalanceDest,
                    SourceIsFraud = row.IsFraud,
                    SourceIsFlaggedFraud = row.IsFlaggedFraud,
                    OutcomeStatus = "RejectedBusinessRule",
                    OutcomeReason = "Source and destination accounts must be different.",
                    ProcessedAt = clock.UtcNow
                };

                dbContext.PaySimImportRowOutcomes.Add(ruleOutcome);
                await dbContext.SaveChangesAsync(cancellationToken);
                existingOutcomes[row.SourceRowNumber] = ruleOutcome;
                continue;
            }

            // Case 4: Valid TRANSFER execution
            if (!mappings.TryGetValue(row.NameOrig!, out var sourceMapping)
                || !mappings.TryGetValue(row.NameDest!, out var destMapping))
            {
                var notFoundOutcome = new PaySimImportRowOutcomeRecord
                {
                    Id = Guid.NewGuid(),
                    BatchId = batch.Id,
                    SourceRowNumber = row.SourceRowNumber,
                    RawRowSha256 = row.RawRowSha256,
                    Step = row.Step,
                    PaySimType = row.Type,
                    Amount = row.Amount,
                    NameOrig = row.NameOrig,
                    SourceOldBalanceOrig = row.OldBalanceOrig,
                    SourceNewBalanceOrig = row.NewBalanceOrig,
                    NameDest = row.NameDest,
                    SourceOldBalanceDest = row.OldBalanceDest,
                    SourceNewBalanceDest = row.NewBalanceDest,
                    SourceIsFraud = row.IsFraud,
                    SourceIsFlaggedFraud = row.IsFlaggedFraud,
                    OutcomeStatus = "InvalidRow",
                    OutcomeReason = "Participant not found in initialized account mappings.",
                    ProcessedAt = clock.UtcNow
                };

                dbContext.PaySimImportRowOutcomes.Add(notFoundOutcome);
                await dbContext.SaveChangesAsync(cancellationToken);
                existingOutcomes[row.SourceRowNumber] = notFoundOutcome;
                continue;
            }

            var idempotencyKey = $"paysim:{batch.Id:N}:row:{row.SourceRowNumber}";
            var description = $"PaySim batch={batch.Id:N} row={row.SourceRowNumber} step={row.Step} {row.NameOrig}->{row.NameDest}";

            TransferResponse transferResponse;
            try
            {
                transferResponse = await transferService.TransferAsync(
                    new TransferMoneyCommand(
                        sourceMapping.BankingAccountId!.Value,
                        destMapping.BankingAccountId!.Value,
                        row.Amount!.Value,
                        description,
                        idempotencyKey,
                        sourceMapping.OwnerUserId,
                        UserRoles.Customer),
                    cancellationToken);
            }
            catch (InsufficientFundsException)
            {
                var fundsOutcome = new PaySimImportRowOutcomeRecord
                {
                    Id = Guid.NewGuid(),
                    BatchId = batch.Id,
                    SourceRowNumber = row.SourceRowNumber,
                    RawRowSha256 = row.RawRowSha256,
                    Step = row.Step,
                    PaySimType = row.Type,
                    Amount = row.Amount,
                    NameOrig = row.NameOrig,
                    SourceOldBalanceOrig = row.OldBalanceOrig,
                    SourceNewBalanceOrig = row.NewBalanceOrig,
                    NameDest = row.NameDest,
                    SourceOldBalanceDest = row.OldBalanceDest,
                    SourceNewBalanceDest = row.NewBalanceDest,
                    SourceIsFraud = row.IsFraud,
                    SourceIsFlaggedFraud = row.IsFlaggedFraud,
                    OutcomeStatus = "RejectedInsufficientFunds",
                    OutcomeReason = "Source account balance in LedgerForge is insufficient for transfer amount.",
                    ProcessedAt = clock.UtcNow
                };

                dbContext.PaySimImportRowOutcomes.Add(fundsOutcome);
                await dbContext.SaveChangesAsync(cancellationToken);
                existingOutcomes[row.SourceRowNumber] = fundsOutcome;
                continue;
            }

            if (FaultInjectionHook is not null)
            {
                await FaultInjectionHook("AfterTransferCommitBeforeOutcome", row.SourceRowNumber);
            }

            var journalEntry = await dbContext.JournalEntries
                .Where(j => j.OperationType == "Transfer" && j.OperationId == transferResponse.TransferId)
                .SingleOrDefaultAsync(cancellationToken);

            var sourceStatement = await dbContext.StatementEntriesReadModel
                .Where(s => s.OperationId == transferResponse.TransferId && s.AccountId == sourceMapping.BankingAccountId!.Value && s.Direction == "Debit")
                .SingleOrDefaultAsync(cancellationToken);

            var destStatement = await dbContext.StatementEntriesReadModel
                .Where(s => s.OperationId == transferResponse.TransferId && s.AccountId == destMapping.BankingAccountId!.Value && s.Direction == "Credit")
                .SingleOrDefaultAsync(cancellationToken);

            var committedOutcome = new PaySimImportRowOutcomeRecord
            {
                Id = Guid.NewGuid(),
                BatchId = batch.Id,
                SourceRowNumber = row.SourceRowNumber,
                RawRowSha256 = row.RawRowSha256,
                Step = row.Step,
                PaySimType = row.Type,
                Amount = row.Amount,
                NameOrig = row.NameOrig,
                SourceOldBalanceOrig = row.OldBalanceOrig,
                SourceNewBalanceOrig = row.NewBalanceOrig,
                NameDest = row.NameDest,
                SourceOldBalanceDest = row.OldBalanceDest,
                SourceNewBalanceDest = row.NewBalanceDest,
                SourceIsFraud = row.IsFraud,
                SourceIsFlaggedFraud = row.IsFlaggedFraud,
                OutcomeStatus = "Committed",
                OutcomeReason = "Transfer committed and reconciled.",
                TransferId = transferResponse.TransferId,
                JournalEntryId = journalEntry?.Id,
                LedgerSourceBalanceAfter = sourceStatement?.BalanceAfter,
                LedgerDestBalanceAfter = destStatement?.BalanceAfter,
                ProcessedAt = clock.UtcNow
            };

            dbContext.PaySimImportRowOutcomes.Add(committedOutcome);
            await dbContext.SaveChangesAsync(cancellationToken);
            existingOutcomes[row.SourceRowNumber] = committedOutcome;
        }
    }

    private static string GetSkippedReason(string type) => type.ToUpperInvariant() switch
    {
        "CASH_IN" => "Skipped in Milestone 1: CASH_IN external agent deposit workflow is excluded in the TRANSFER-only initial milestone.",
        "PAYMENT" => "Skipped in Milestone 1: PAYMENT merchant settlement is excluded in the TRANSFER-only initial milestone.",
        "CASH_OUT" => "Skipped in Milestone 1: CASH_OUT external cash withdrawal cannot be modeled as an internal customer transfer.",
        "DEBIT" => "Skipped in Milestone 1: DEBIT external bank outflow cannot be modeled as an internal customer transfer.",
        _ => $"Skipped in Milestone 1: {type} transaction type is unsupported."
    };

    private async Task FinalizeBatchAsync(
        PaySimImportBatchRecord batch,
        bool isFullyReconciled,
        CancellationToken cancellationToken)
    {
        var outcomes = await dbContext.PaySimImportRowOutcomes
            .Where(o => o.BatchId == batch.Id)
            .ToListAsync(cancellationToken);

        batch.TotalRowsProcessed = outcomes.Count;
        batch.CommittedTransferCount = outcomes.Count(o => o.OutcomeStatus == "Committed");
        batch.RejectedInsufficientFundsCount = outcomes.Count(o => o.OutcomeStatus == "RejectedInsufficientFunds");
        batch.RejectedBusinessRuleCount = outcomes.Count(o => o.OutcomeStatus == "RejectedBusinessRule");
        batch.SkippedUnsupportedCount = outcomes.Count(o => o.OutcomeStatus == "SkippedUnsupportedType");
        batch.InvalidRowCount = outcomes.Count(o => o.OutcomeStatus == "InvalidRow");
        batch.ReconciledAfterImport = isFullyReconciled;
        batch.Status = isFullyReconciled ? "Completed" : "Failed";
        batch.CompletedAt = clock.UtcNow;

        if (!isFullyReconciled)
        {
            batch.FailureReason = "Post-import ledger reconciliation verification failed.";
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
