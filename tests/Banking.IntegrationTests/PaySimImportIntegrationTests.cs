using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Banking.Application.Accounts;
using Banking.Application.Auth;
using Banking.Application.Deposits;
using Banking.Application.Exceptions;
using Banking.Application.Ledger;
using Banking.Application.PaySim;
using Banking.Application.Transfers;
using Banking.Domain.Accounts;
using Banking.Infrastructure.Auth;
using Banking.Infrastructure.PaySim;
using Banking.Infrastructure.Persistence;
using Banking.IntegrationTests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class PaySimImportIntegrationTests(BankingApiFactory factory)
{
    private const string Header = PaySimCsvParser.ExpectedHeader;

    [Fact]
    public async Task SyntheticUser_CannotRegisterWithReservedDomain_OrAuthenticate()
    {
        using var scope = factory.Services.CreateScope();
        var authService = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var db = scope.ServiceProvider.GetRequiredService<BankingDbContext>();

        // 1. Attempt to register synthetic domain should fail
        var registerAct = async () => await authService.RegisterAsync(
            new RegisterRequest("attacker@paysim.ledgerforge.invalid", "StrongPassword123!"));
        await registerAct.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Reserved synthetic identity domain cannot be registered*");

        // 2. Synthetic user in DB cannot login
        var batchId = Guid.NewGuid();
        var syntheticUser = SyntheticUserIdentity.CreatePaySimParticipantUser(batchId, "C999888777", DateTimeOffset.UtcNow);
        db.Users.Add(syntheticUser);
        await db.SaveChangesAsync();

        var loginAct = async () => await authService.LoginAsync(
            new LoginRequest(syntheticUser.Email, "AnyPassword!"));
        await loginAct.Should().ThrowAsync<AuthenticationFailedException>()
            .WithMessage("Invalid email or password.");

        // 3. Synthetic user cannot refresh token
        var refreshAct = async () => await authService.RefreshAsync(
            new RefreshTokenRequest("fake_refresh_token_string"));
        await refreshAct.Should().ThrowAsync<AuthenticationFailedException>();
    }

    [Fact]
    public async Task Import_ZeroInitialBalance_RejectsTransfersDueToInsufficientFunds_AndReconciles()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_zero_{Guid.NewGuid():N}.csv");
        var csvContent = $"{Header}\n" +
                         "1,TRANSFER,50.00,C101,0.00,0.00,C202,0.00,0.00,0,0\n" +
                         "1,TRANSFER,20.00,C202,0.00,0.00,C101,0.00,0.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, csvContent, Encoding.UTF8);

        try
        {
            using var scope = factory.Services.CreateScope();
            var importService = scope.ServiceProvider.GetRequiredService<IPaySimImportService>();

            var batchKey = $"test-zero-{Guid.NewGuid():N}";
            var result = await importService.RunImportAsync(
                new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ZeroInitialBalance, 10));

            result.Status.Should().Be("Completed");
            result.TotalParticipantsInitialized.Should().Be(2);
            result.TotalBootstrapFundedMinorUnits.Should().Be(0);
            result.TotalRowsProcessed.Should().Be(2);
            result.CommittedTransferCount.Should().Be(0);
            result.RejectedInsufficientFundsCount.Should().Be(2);
            result.Reconciliation.IsFullyReconciled.Should().BeTrue();

            var db = scope.ServiceProvider.GetRequiredService<BankingDbContext>();
            var mappings = await db.PaySimAccountMappings.Where(m => m.BatchId == result.BatchId).ToListAsync();
            mappings.Should().HaveCount(2);
            mappings.All(m => m.InitializationStatus == "Ready" && m.BootstrapFundedAmount == 0m).Should().BeTrue();

            var outcomes = await db.PaySimImportRowOutcomes.Where(o => o.BatchId == result.BatchId).ToListAsync();
            outcomes.Should().HaveCount(2);
            outcomes.All(o => o.OutcomeStatus == "RejectedInsufficientFunds").Should().BeTrue();
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_ExplicitSimulationBootstrap_FundsBalances_ExecutesTransfers_AndReconciles()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_bootstrap_{Guid.NewGuid():N}.csv");
        var csvContent = $"{Header}\n" +
                         "1,TRANSFER,50.00,C301,200.00,150.00,C302,100.00,150.00,0,0\n" +
                         "1,TRANSFER,30.00,C302,150.00,120.00,C303,0.00,30.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, csvContent, Encoding.UTF8);

        try
        {
            using var scope = factory.Services.CreateScope();
            var importService = scope.ServiceProvider.GetRequiredService<IPaySimImportService>();

            var batchKey = $"test-bootstrap-{Guid.NewGuid():N}";
            var result = await importService.RunImportAsync(
                new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));

            result.Status.Should().Be("Completed");
            result.TotalParticipantsInitialized.Should().Be(3);
            result.TotalBootstrapFundedAmount.Should().Be(300.00m); // C301 funded 200, C302 funded 100, C303 funded 0
            result.TotalRowsProcessed.Should().Be(2);
            result.CommittedTransferCount.Should().Be(2);
            result.RejectedInsufficientFundsCount.Should().Be(0);
            result.Reconciliation.IsFullyReconciled.Should().BeTrue();

            var db = scope.ServiceProvider.GetRequiredService<BankingDbContext>();
            var mappings = await db.PaySimAccountMappings
                .Where(m => m.BatchId == result.BatchId)
                .ToDictionaryAsync(m => m.PaySimParticipantId);

            mappings["C301"].BootstrapFundedAmount.Should().Be(200.00m);
            mappings["C301"].BootstrapJournalEntryId.Should().NotBeNull();
            mappings["C302"].BootstrapFundedAmount.Should().Be(100.00m);
            mappings["C302"].BootstrapJournalEntryId.Should().NotBeNull();
            mappings["C303"].BootstrapFundedAmount.Should().Be(0.00m);

            var outcomes = await db.PaySimImportRowOutcomes
                .Where(o => o.BatchId == result.BatchId)
                .OrderBy(o => o.SourceRowNumber)
                .ToListAsync();

            outcomes.Should().HaveCount(2);
            outcomes[0].OutcomeStatus.Should().Be("Committed");
            outcomes[0].TransferId.Should().NotBeNull();
            outcomes[0].JournalEntryId.Should().NotBeNull();
            outcomes[0].LedgerSourceBalanceAfter.Should().Be(150.00m);
            outcomes[0].LedgerDestBalanceAfter.Should().Be(150.00m);

            outcomes[1].OutcomeStatus.Should().Be("Committed");
            outcomes[1].LedgerSourceBalanceAfter.Should().Be(120.00m);
            outcomes[1].LedgerDestBalanceAfter.Should().Be(30.00m);
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_SkippedUnsupportedTypes_And_InvalidRows_AreAuditedWithoutAffectingFinancialState()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_mixed_{Guid.NewGuid():N}.csv");
        var csvContent = $"{Header}\n" +
                         "1,CASH_IN,100.00,C401,0.00,100.00,C402,0.00,0.00,0,0\n" +
                         "1,PAYMENT,50.00,C401,100.00,50.00,M999,0.00,50.00,0,0\n" +
                         "1,CASH_OUT,20.00,C401,50.00,30.00,M888,0.00,20.00,0,0\n" +
                         "1,DEBIT,10.00,C401,30.00,20.00,C403,0.00,10.00,0,0\n" +
                         "1,TRANSFER,15.00,C401,20.00,5.00,C401,20.00,35.00,0,0\n" + // self-transfer
                         "1,TRANSFER,-5.00,C401,20.00,25.00,C404,0.00,5.00,0,0\n"; // invalid amount
        await File.WriteAllTextAsync(csvPath, csvContent, Encoding.UTF8);

        try
        {
            using var scope = factory.Services.CreateScope();
            var importService = scope.ServiceProvider.GetRequiredService<IPaySimImportService>();

            var batchKey = $"test-mixed-{Guid.NewGuid():N}";
            var result = await importService.RunImportAsync(
                new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ZeroInitialBalance, 10));

            result.Status.Should().Be("Completed");
            result.TotalParticipantsInitialized.Should().Be(0); // Zero accounts created for skipped or invalid rows
            result.TotalRowsProcessed.Should().Be(6);
            result.CommittedTransferCount.Should().Be(0);
            result.SkippedUnsupportedCount.Should().Be(4);
            result.RejectedBusinessRuleCount.Should().Be(1);
            result.InvalidRowCount.Should().Be(1);
            result.Reconciliation.IsFullyReconciled.Should().BeTrue();

            var db = scope.ServiceProvider.GetRequiredService<BankingDbContext>();
            var outcomes = await db.PaySimImportRowOutcomes
                .Where(o => o.BatchId == result.BatchId)
                .OrderBy(o => o.SourceRowNumber)
                .ToListAsync();

            outcomes.Should().HaveCount(6);
            outcomes[0].OutcomeStatus.Should().Be("SkippedUnsupportedType");
            outcomes[0].OutcomeReason.Should().Contain("CASH_IN");
            outcomes[1].OutcomeStatus.Should().Be("SkippedUnsupportedType");
            outcomes[1].OutcomeReason.Should().Contain("PAYMENT");
            outcomes[2].OutcomeStatus.Should().Be("SkippedUnsupportedType");
            outcomes[2].OutcomeReason.Should().Contain("CASH_OUT");
            outcomes[3].OutcomeStatus.Should().Be("SkippedUnsupportedType");
            outcomes[3].OutcomeReason.Should().Contain("DEBIT");
            outcomes[4].OutcomeStatus.Should().Be("RejectedBusinessRule");
            outcomes[4].OutcomeReason.Should().Contain("Source and destination accounts must be different");
            outcomes[5].OutcomeStatus.Should().Be("InvalidRow");
            outcomes[5].OutcomeReason.Should().Contain("Amount must be greater than zero");
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_DuplicateRows_ExecutedWithDistinctKeys()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_dup_{Guid.NewGuid():N}.csv");
        // Two identical rows at row 2 and row 3
        var csvContent = $"{Header}\n" +
                         "1,TRANSFER,25.00,C501,100.00,75.00,C502,0.00,25.00,0,0\n" +
                         "1,TRANSFER,25.00,C501,100.00,75.00,C502,0.00,25.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, csvContent, Encoding.UTF8);

        try
        {
            using var scope = factory.Services.CreateScope();
            var importService = scope.ServiceProvider.GetRequiredService<IPaySimImportService>();

            var batchKey = $"test-dup-{Guid.NewGuid():N}";
            var result = await importService.RunImportAsync(
                new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));

            result.Status.Should().Be("Completed");
            result.CommittedTransferCount.Should().Be(2);

            var db = scope.ServiceProvider.GetRequiredService<BankingDbContext>();
            var outcomes = await db.PaySimImportRowOutcomes
                .Where(o => o.BatchId == result.BatchId)
                .OrderBy(o => o.SourceRowNumber)
                .ToListAsync();

            outcomes.Should().HaveCount(2);
            outcomes[0].TransferId.Should().NotBeNull();
            outcomes[1].TransferId.Should().NotBeNull();
            (outcomes[0].TransferId != outcomes[1].TransferId).Should().BeTrue();
            outcomes[0].LedgerSourceBalanceAfter.Should().Be(75.00m);
            outcomes[1].LedgerSourceBalanceAfter.Should().Be(50.00m);
            result.Reconciliation.IsFullyReconciled.Should().BeTrue();
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_CrashRecovery_ReplaysIdempotentlyWithoutDoubleDebiting()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_crash_{Guid.NewGuid():N}.csv");
        var csvContent = $"{Header}\n" +
                         "1,TRANSFER,40.00,C601,100.00,60.00,C602,0.00,40.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, csvContent, Encoding.UTF8);

        try
        {
            var batchKey = $"test-crash-{Guid.NewGuid():N}";

            // Run 1: Inject fault right after TransferAsync commits row 2, before outcome save
            using (var scope1 = factory.Services.CreateScope())
            {
                var importService1 = (PaySimImportService)scope1.ServiceProvider.GetRequiredService<IPaySimImportService>();
                importService1.FaultInjectionHook = (hookPoint, rowNumber) =>
                {
                    if (hookPoint == "AfterTransferCommitBeforeOutcome" && rowNumber == 2)
                    {
                        throw new InvalidOperationException("Simulated crash right after TransferAsync commit!");
                    }
                    return Task.CompletedTask;
                };

                var act = async () => await importService1.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));

                await act.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage("*Simulated crash right after TransferAsync commit!*");
            }

            // Verify state in DB: Transfer committed, but no row outcome recorded for row 2
            using (var verifyScope = factory.Services.CreateScope())
            {
                var db = verifyScope.ServiceProvider.GetRequiredService<BankingDbContext>();
                var batch = await db.PaySimImportBatches.SingleAsync(b => b.BatchKey == batchKey);
                var outcomes = await db.PaySimImportRowOutcomes.Where(o => o.BatchId == batch.Id).ToListAsync();
                outcomes.Should().BeEmpty(); // outcome was NOT saved before the crash
            }

            // Run 2: Resume import with the same batch key (without fault injection)
            using (var scope2 = factory.Services.CreateScope())
            {
                var importService2 = scope2.ServiceProvider.GetRequiredService<IPaySimImportService>();
                var result = await importService2.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));

                result.Status.Should().Be("Completed");
                result.CommittedTransferCount.Should().Be(1);
                result.Reconciliation.IsFullyReconciled.Should().BeTrue();

                var db = scope2.ServiceProvider.GetRequiredService<BankingDbContext>();
                var outcomes = await db.PaySimImportRowOutcomes.Where(o => o.BatchId == result.BatchId).ToListAsync();
                outcomes.Should().HaveCount(1);
                outcomes[0].OutcomeStatus.Should().Be("Committed");
                outcomes[0].LedgerSourceBalanceAfter.Should().Be(60.00m); // NOT 20.00m! Single debit occurred.
            }
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_FraudLabels_ArePreservedInAuditMetadataOnly()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_fraud_{Guid.NewGuid():N}.csv");
        var csvContent = $"{Header}\n" +
                         "1,TRANSFER,15.00,C701,100.00,85.00,C702,0.00,15.00,1,1\n";
        await File.WriteAllTextAsync(csvPath, csvContent, Encoding.UTF8);

        try
        {
            using var scope = factory.Services.CreateScope();
            var importService = scope.ServiceProvider.GetRequiredService<IPaySimImportService>();

            var batchKey = $"test-fraud-{Guid.NewGuid():N}";
            var result = await importService.RunImportAsync(
                new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));

            result.Status.Should().Be("Completed");
            result.CommittedTransferCount.Should().Be(1);

            var db = scope.ServiceProvider.GetRequiredService<BankingDbContext>();
            var outcome = await db.PaySimImportRowOutcomes.SingleAsync(o => o.BatchId == result.BatchId);
            outcome.SourceIsFraud.Should().BeTrue();
            outcome.SourceIsFlaggedFraud.Should().BeTrue();
            outcome.OutcomeStatus.Should().Be("Committed");
            result.Reconciliation.IsFullyReconciled.Should().BeTrue();
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_DisabledConfiguration_Or_ProductionEnvironment_Throws()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_guard_{Guid.NewGuid():N}.csv");
        await File.WriteAllTextAsync(csvPath, $"{Header}\n", Encoding.UTF8);

        try
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BankingDbContext>();
            var accountService = scope.ServiceProvider.GetRequiredService<IAccountService>();
            var depositService = scope.ServiceProvider.GetRequiredService<IDepositService>();
            var transferService = scope.ServiceProvider.GetRequiredService<ITransferService>();
            var reconService = scope.ServiceProvider.GetRequiredService<ILedgerQueryService>();
            var clock = scope.ServiceProvider.GetRequiredService<Application.Abstractions.Clock.IClock>();

            // 1. Disabled configuration throws
            var disabledService = new PaySimImportService(
                db, accountService, depositService, transferService, reconService, clock,
                new FakeHostEnvironment("Development"),
                Options.Create(new PaySimImportOptions { Enabled = false }));

            var act1 = async () => await disabledService.RunImportAsync(
                new PaySimImportCommand(csvPath, "guard-key-1"));
            await act1.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*PaySim import is disabled by configuration*");

            // 2. Production environment throws
            var prodService = new PaySimImportService(
                db, accountService, depositService, transferService, reconService, clock,
                new FakeHostEnvironment("Production"),
                Options.Create(new PaySimImportOptions { Enabled = true }));

            var act2 = async () => await prodService.RunImportAsync(
                new PaySimImportCommand(csvPath, "guard-key-2"));
            await act2.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*only permitted in Development and Testing environments*");
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Benchmark_100Rows_And_1000Rows_EstablishMeasuredBaselineAndReconcile()
    {
        // 1. Generate 100-row CSV
        var csv100Path = Path.Combine(Path.GetTempPath(), $"paysim_bench_100_{Guid.NewGuid():N}.csv");
        await GenerateDeterministicBenchmarkCsvAsync(csv100Path, 100);

        // 2. Generate 1,000-row CSV
        var csv1000Path = Path.Combine(Path.GetTempPath(), $"paysim_bench_1000_{Guid.NewGuid():N}.csv");
        await GenerateDeterministicBenchmarkCsvAsync(csv1000Path, 1000);

        try
        {
            using var scope = factory.Services.CreateScope();
            var importService = scope.ServiceProvider.GetRequiredService<IPaySimImportService>();

            // Benchmark 100 rows
            var sw100 = Stopwatch.StartNew();
            var result100 = await importService.RunImportAsync(
                new PaySimImportCommand(csv100Path, $"bench-100-{Guid.NewGuid():N}", PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 100));
            sw100.Stop();

            result100.Status.Should().Be("Completed");
            result100.TotalRowsProcessed.Should().Be(100);
            result100.CommittedTransferCount.Should().Be(100);
            result100.Reconciliation.IsFullyReconciled.Should().BeTrue();

            Console.WriteLine("================================================================================");
            Console.WriteLine($"[BENCHMARK 100 ROWS] Total Duration: {result100.TotalDurationMs} ms");
            Console.WriteLine($"  Phase A (Account Init + Bootstrap): {result100.PhaseADurationMs} ms ({result100.TotalParticipantsInitialized} participants, ${result100.TotalBootstrapFundedAmount:N2})");
            Console.WriteLine($"  Phase B (100 TRANSFER executions):  {result100.PhaseBDurationMs} ms");
            Console.WriteLine($"  Ledger Reconciliation Verification: {result100.ReconciliationDurationMs} ms (IsFullyReconciled={result100.Reconciliation.IsFullyReconciled})");
            Console.WriteLine("================================================================================");

            // Benchmark 1,000 rows
            var sw1000 = Stopwatch.StartNew();
            var result1000 = await importService.RunImportAsync(
                new PaySimImportCommand(csv1000Path, $"bench-1000-{Guid.NewGuid():N}", PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 1000));
            sw1000.Stop();

            result1000.Status.Should().Be("Completed");
            result1000.TotalRowsProcessed.Should().Be(1000);
            result1000.CommittedTransferCount.Should().Be(1000);
            result1000.Reconciliation.IsFullyReconciled.Should().BeTrue();

            Console.WriteLine("================================================================================");
            Console.WriteLine($"[BENCHMARK 1,000 ROWS] Total Duration: {result1000.TotalDurationMs} ms");
            Console.WriteLine($"  Phase A (Account Init + Bootstrap): {result1000.PhaseADurationMs} ms ({result1000.TotalParticipantsInitialized} participants, ${result1000.TotalBootstrapFundedAmount:N2})");
            Console.WriteLine($"  Phase B (1,000 TRANSFER executions): {result1000.PhaseBDurationMs} ms");
            Console.WriteLine($"  Ledger Reconciliation Verification: {result1000.ReconciliationDurationMs} ms (IsFullyReconciled={result1000.Reconciliation.IsFullyReconciled})");
            Console.WriteLine("================================================================================");
        }
        finally
        {
            if (File.Exists(csv100Path)) File.Delete(csv100Path);
            if (File.Exists(csv1000Path)) File.Delete(csv1000Path);
        }
    }

    [Fact]
    public async Task Import_ReusingBatchKey_WithModifiedCsvContent_ThrowsInvalidOperationException()
    {
        var csvPath1 = Path.Combine(Path.GetTempPath(), $"paysim_mod1_{Guid.NewGuid():N}.csv");
        var csvPath2 = Path.Combine(Path.GetTempPath(), $"paysim_mod2_{Guid.NewGuid():N}.csv");
        var batchKey = $"test-reuse-{Guid.NewGuid():N}";

        var content1 = $"{Header}\n1,TRANSFER,50.00,C801,100.00,50.00,C802,0.00,50.00,0,0\n";
        var content2 = $"{Header}\n1,TRANSFER,99.00,C801,100.00,1.00,C802,0.00,99.00,0,0\n";

        await File.WriteAllTextAsync(csvPath1, content1, Encoding.UTF8);
        await File.WriteAllTextAsync(csvPath2, content2, Encoding.UTF8);

        try
        {
            // Run 1 on csvPath1 with crash after transfer commit
            using (var scope1 = factory.Services.CreateScope())
            {
                var service1 = (PaySimImportService)scope1.ServiceProvider.GetRequiredService<IPaySimImportService>();
                service1.FaultInjectionHook = (_, _) => throw new InvalidOperationException("Crash!");

                var act1 = async () => await service1.RunImportAsync(
                    new PaySimImportCommand(csvPath1, batchKey, PaySimBootstrapFundingMode.ZeroInitialBalance, 10));
                await act1.Should().ThrowAsync<InvalidOperationException>();
            }

            // Run 2 on csvPath2 with same batchKey should be rejected because SHA-256 differs
            using (var scope2 = factory.Services.CreateScope())
            {
                var service2 = scope2.ServiceProvider.GetRequiredService<IPaySimImportService>();
                var act2 = async () => await service2.RunImportAsync(
                    new PaySimImportCommand(csvPath2, batchKey, PaySimBootstrapFundingMode.ZeroInitialBalance, 10));
                await act2.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage("*was created with dataset SHA-256*cannot run with*");
            }
        }
        finally
        {
            if (File.Exists(csvPath1)) File.Delete(csvPath1);
            if (File.Exists(csvPath2)) File.Delete(csvPath2);
        }
    }

    [Fact]
    public async Task Import_ReusingBatchKey_WithModifiedRowHash_ThrowsInvalidOperationException()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_rowhash_{Guid.NewGuid():N}.csv");
        var batchKey = $"test-rowhash-{Guid.NewGuid():N}";

        var content = $"{Header}\n" +
                      "1,TRANSFER,10.00,C811,100.00,90.00,C812,0.00,10.00,0,0\n" +
                      "1,TRANSFER,20.00,C811,90.00,70.00,C812,10.00,30.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, content, Encoding.UTF8);

        try
        {
            // Run 1: Interrupt on row 3 so row 2 outcome is committed in DB
            using (var scope1 = factory.Services.CreateScope())
            {
                var service1 = (PaySimImportService)scope1.ServiceProvider.GetRequiredService<IPaySimImportService>();
                service1.FaultInjectionHook = (hookPoint, rowNumber) =>
                {
                    if (hookPoint == "AfterTransferCommitBeforeOutcome" && rowNumber == 3)
                    {
                        throw new InvalidOperationException("Crash at row 3!");
                    }
                    return Task.CompletedTask;
                };

                var act1 = async () => await service1.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));
                await act1.Should().ThrowAsync<InvalidOperationException>();
            }

            // Tamper with the raw row sha256 in the DB to simulate row 2 having changed in the CSV
            using (var tamperScope = factory.Services.CreateScope())
            {
                var db = tamperScope.ServiceProvider.GetRequiredService<BankingDbContext>();
                var batch = await db.PaySimImportBatches.SingleAsync(b => b.BatchKey == batchKey);
                var row2Outcome = await db.PaySimImportRowOutcomes.SingleAsync(o => o.BatchId == batch.Id && o.SourceRowNumber == 2);
                row2Outcome.RawRowSha256 = "0000000000000000000000000000000000000000000000000000000000000000";
                await db.SaveChangesAsync();
            }

            // Run 2: Resume import, should detect raw hash mismatch on row 2
            using (var scope2 = factory.Services.CreateScope())
            {
                var service2 = scope2.ServiceProvider.GetRequiredService<IPaySimImportService>();
                var act2 = async () => await service2.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));
                await act2.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage("*raw hash*does not match previously recorded outcome hash*The CSV file content at line 2 has been modified.*");
            }
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_ReusingBatchKey_WithDifferentMaxRows_ThrowsInvalidOperationException()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_maxrows_{Guid.NewGuid():N}.csv");
        var batchKey = $"test-maxrows-{Guid.NewGuid():N}";
        var content = $"{Header}\n1,TRANSFER,10.00,C821,50.00,40.00,C822,0.00,10.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, content, Encoding.UTF8);

        try
        {
            using (var scope1 = factory.Services.CreateScope())
            {
                var service1 = (PaySimImportService)scope1.ServiceProvider.GetRequiredService<IPaySimImportService>();
                service1.FaultInjectionHook = (_, _) => throw new InvalidOperationException("Fail");
                var act1 = async () => await service1.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ZeroInitialBalance, 10));
                await act1.Should().ThrowAsync<InvalidOperationException>();
            }

            using (var scope2 = factory.Services.CreateScope())
            {
                var service2 = scope2.ServiceProvider.GetRequiredService<IPaySimImportService>();
                var act2 = async () => await service2.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ZeroInitialBalance, 20));
                await act2.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage("*was created with MaxRows=10, cannot run with MaxRows=20*");
            }
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_ReusingBatchKey_WithDifferentBootstrapMode_ThrowsInvalidOperationException()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_mode_{Guid.NewGuid():N}.csv");
        var batchKey = $"test-mode-{Guid.NewGuid():N}";
        var content = $"{Header}\n1,TRANSFER,10.00,C831,50.00,40.00,C832,0.00,10.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, content, Encoding.UTF8);

        try
        {
            using (var scope1 = factory.Services.CreateScope())
            {
                var service1 = (PaySimImportService)scope1.ServiceProvider.GetRequiredService<IPaySimImportService>();
                service1.FaultInjectionHook = (_, _) => throw new InvalidOperationException("Fail");
                var act1 = async () => await service1.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ZeroInitialBalance, 10));
                await act1.Should().ThrowAsync<InvalidOperationException>();
            }

            using (var scope2 = factory.Services.CreateScope())
            {
                var service2 = scope2.ServiceProvider.GetRequiredService<IPaySimImportService>();
                var act2 = async () => await service2.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));
                await act2.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage("*was created with bootstrap mode 'ZeroInitialBalance', cannot run with 'ExplicitSimulationBootstrapFromFirstObservedBalance'*");
            }
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_ReusingBatchKey_WhenAlreadyCompleted_ThrowsInvalidOperationException()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_completed_{Guid.NewGuid():N}.csv");
        var batchKey = $"test-completed-{Guid.NewGuid():N}";
        var content = $"{Header}\n1,TRANSFER,10.00,C841,50.00,40.00,C842,0.00,10.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, content, Encoding.UTF8);

        try
        {
            using (var scope1 = factory.Services.CreateScope())
            {
                var service1 = scope1.ServiceProvider.GetRequiredService<IPaySimImportService>();
                var result = await service1.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ZeroInitialBalance, 10));
                result.Status.Should().Be("Completed");
            }

            using (var scope2 = factory.Services.CreateScope())
            {
                var service2 = scope2.ServiceProvider.GetRequiredService<IPaySimImportService>();
                var act2 = async () => await service2.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ZeroInitialBalance, 10));
                await act2.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage($"*Batch '{batchKey}' has already completed successfully.*");
            }
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_ResumingFailedBatch_WithOriginalCsv_SucceedsAndReconciles()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_resumefail_{Guid.NewGuid():N}.csv");
        var batchKey = $"test-resumefail-{Guid.NewGuid():N}";
        var content = $"{Header}\n1,TRANSFER,25.00,C851,100.00,75.00,C852,0.00,25.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, content, Encoding.UTF8);

        try
        {
            // Run 1: Fails with unhandled exception
            using (var scope1 = factory.Services.CreateScope())
            {
                var service1 = (PaySimImportService)scope1.ServiceProvider.GetRequiredService<IPaySimImportService>();
                service1.FaultInjectionHook = (_, _) => throw new InvalidOperationException("Simulated transient failure");
                var act1 = async () => await service1.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));
                await act1.Should().ThrowAsync<InvalidOperationException>();
            }

            // Verify batch is marked Failed
            using (var verifyScope = factory.Services.CreateScope())
            {
                var db = verifyScope.ServiceProvider.GetRequiredService<BankingDbContext>();
                var batch = await db.PaySimImportBatches.SingleAsync(b => b.BatchKey == batchKey);
                batch.Status.Should().Be("Failed");
                batch.FailureReason.Should().Contain("Simulated transient failure");
            }

            // Run 2: Resume cleanly
            using (var scope2 = factory.Services.CreateScope())
            {
                var service2 = scope2.ServiceProvider.GetRequiredService<IPaySimImportService>();
                var result = await service2.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));

                result.Status.Should().Be("Completed");
                result.CommittedTransferCount.Should().Be(1);
                result.Reconciliation.IsFullyReconciled.Should().BeTrue();
            }

            // Verify batch in DB is now Completed with cleared failure reason
            using (var verifyScope2 = factory.Services.CreateScope())
            {
                var db = verifyScope2.ServiceProvider.GetRequiredService<BankingDbContext>();
                var batch = await db.PaySimImportBatches.SingleAsync(b => b.BatchKey == batchKey);
                batch.Status.Should().Be("Completed");
                batch.FailureReason.Should().BeNull();
            }
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_ConcurrentExecutionOnSameBatchKey_RejectsSecondProcessGracefully()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_concurrent_{Guid.NewGuid():N}.csv");
        var batchKey = $"test-concurrent-{Guid.NewGuid():N}";
        var content = $"{Header}\n" +
                      "1,TRANSFER,15.00,C861,100.00,85.00,C862,0.00,15.00,0,0\n" +
                      "1,TRANSFER,10.00,C861,85.00,75.00,C862,15.00,25.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, content, Encoding.UTF8);

        var import1PausedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowImport1ToCompleteTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            using var scope1 = factory.Services.CreateScope();
            var service1 = (PaySimImportService)scope1.ServiceProvider.GetRequiredService<IPaySimImportService>();

            service1.FaultInjectionHook = async (hookPoint, rowNumber) =>
            {
                if (hookPoint == "AfterTransferCommitBeforeOutcome" && rowNumber == 2)
                {
                    import1PausedTcs.TrySetResult(true);
                    await allowImport1ToCompleteTcs.Task;
                }
            };

            // Start import 1 asynchronously in background
            var import1Task = Task.Run(async () =>
            {
                return await service1.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));
            });

            // Wait until import 1 has acquired the advisory lock and reached row 2
            await import1PausedTcs.Task;

            // Attempt to start import 2 with the same batch key while import 1 holds the lock
            using (var scope2 = factory.Services.CreateScope())
            {
                var service2 = scope2.ServiceProvider.GetRequiredService<IPaySimImportService>();
                var act2 = async () => await service2.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));

                await act2.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage($"*Another import process is currently operating on batch '{batchKey}'.*");
            }

            // Now release import 1 and let it complete
            allowImport1ToCompleteTcs.TrySetResult(true);

            var result1 = await import1Task;
            result1.Status.Should().Be("Completed");
            result1.Reconciliation.IsFullyReconciled.Should().BeTrue();
        }
        finally
        {
            allowImport1ToCompleteTcs.TrySetResult(true);
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_DifferentBatchKeys_CanRunConcurrently()
    {
        var csvPathA = Path.Combine(Path.GetTempPath(), $"paysim_batchA_{Guid.NewGuid():N}.csv");
        var csvPathB = Path.Combine(Path.GetTempPath(), $"paysim_batchB_{Guid.NewGuid():N}.csv");
        var batchKeyA = $"batch-a-{Guid.NewGuid():N}";
        var batchKeyB = $"batch-b-{Guid.NewGuid():N}";

        var contentA = $"{Header}\n1,TRANSFER,10.00,CA01,100.00,90.00,CA02,0.00,10.00,0,0\n";
        var contentB = $"{Header}\n1,TRANSFER,20.00,CB01,100.00,80.00,CB02,0.00,20.00,0,0\n";

        await File.WriteAllTextAsync(csvPathA, contentA, Encoding.UTF8);
        await File.WriteAllTextAsync(csvPathB, contentB, Encoding.UTF8);

        try
        {
            using var scopeA = factory.Services.CreateScope();
            using var scopeB = factory.Services.CreateScope();

            var serviceA = scopeA.ServiceProvider.GetRequiredService<IPaySimImportService>();
            var serviceB = scopeB.ServiceProvider.GetRequiredService<IPaySimImportService>();

            var taskA = Task.Run(() => serviceA.RunImportAsync(
                new PaySimImportCommand(csvPathA, batchKeyA, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10)));
            var taskB = Task.Run(() => serviceB.RunImportAsync(
                new PaySimImportCommand(csvPathB, batchKeyB, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10)));

            var results = await Task.WhenAll(taskA, taskB);

            results[0].Status.Should().Be("Completed");
            results[1].Status.Should().Be("Completed");
            results[0].Reconciliation.IsFullyReconciled.Should().BeTrue();
            results[1].Reconciliation.IsFullyReconciled.Should().BeTrue();
        }
        finally
        {
            if (File.Exists(csvPathA)) File.Delete(csvPathA);
            if (File.Exists(csvPathB)) File.Delete(csvPathB);
        }
    }

    [Fact]
    public async Task Import_UnhandledException_MarksBatchAsFailedWithActionableReason()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_failreason_{Guid.NewGuid():N}.csv");
        var batchKey = $"test-failreason-{Guid.NewGuid():N}";
        var content = $"{Header}\n1,TRANSFER,10.00,C871,50.00,40.00,C872,0.00,10.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, content, Encoding.UTF8);

        try
        {
            using (var scope = factory.Services.CreateScope())
            {
                var service = (PaySimImportService)scope.ServiceProvider.GetRequiredService<IPaySimImportService>();
                service.FaultInjectionHook = (_, _) => throw new InvalidOperationException("Specific actionable error message.");

                var act = async () => await service.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ZeroInitialBalance, 10));

                await act.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage("Specific actionable error message.");
            }

            using (var verifyScope = factory.Services.CreateScope())
            {
                var db = verifyScope.ServiceProvider.GetRequiredService<BankingDbContext>();
                var batch = await db.PaySimImportBatches.SingleAsync(b => b.BatchKey == batchKey);
                batch.Status.Should().Be("Failed");
                batch.FailureReason.Should().Be("Import failed: Specific actionable error message.");
                batch.CompletedAt.Should().NotBeNull();
            }
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_Cancellation_MarksBatchAsCanceledAndRethrows()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_cancel_{Guid.NewGuid():N}.csv");
        var batchKey = $"test-cancel-{Guid.NewGuid():N}";
        var content = $"{Header}\n1,TRANSFER,10.00,C881,50.00,40.00,C882,0.00,10.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, content, Encoding.UTF8);

        using var cts = new CancellationTokenSource();

        try
        {
            using (var scope = factory.Services.CreateScope())
            {
                var service = (PaySimImportService)scope.ServiceProvider.GetRequiredService<IPaySimImportService>();
                service.FaultInjectionHook = (_, _) =>
                {
                    cts.Cancel();
                    cts.Token.ThrowIfCancellationRequested();
                    return Task.CompletedTask;
                };

                var act = async () => await service.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ZeroInitialBalance, 10),
                    cts.Token);

                await act.Should().ThrowAsync<OperationCanceledException>();
            }

            using (var verifyScope = factory.Services.CreateScope())
            {
                var db = verifyScope.ServiceProvider.GetRequiredService<BankingDbContext>();
                var batch = await db.PaySimImportBatches.SingleAsync(b => b.BatchKey == batchKey);
                batch.Status.Should().Be("Failed");
                batch.FailureReason.Should().Contain("Import was canceled by the caller");
                batch.CompletedAt.Should().NotBeNull();
            }
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task Import_CrashRecovery_AfterBootstrapDepositCommitBeforeMappingReady_RecoversIdempotently()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"paysim_crash_boot_{Guid.NewGuid():N}.csv");
        var batchKey = $"test-crash-boot-{Guid.NewGuid():N}";
        var content = $"{Header}\n1,TRANSFER,50.00,C901,200.00,150.00,C902,100.00,150.00,0,0\n";
        await File.WriteAllTextAsync(csvPath, content, Encoding.UTF8);

        try
        {
            // Run 1: Crash after C901's bootstrap deposit is committed, before mapping is updated to Ready
            using (var scope1 = factory.Services.CreateScope())
            {
                var service1 = (PaySimImportService)scope1.ServiceProvider.GetRequiredService<IPaySimImportService>();
                service1.FaultInjectionHook = (hookPoint, rowNumber) =>
                {
                    if (hookPoint == "AfterBootstrapDepositCommitBeforeMappingReady" && rowNumber == 2)
                    {
                        throw new InvalidOperationException("Crash right after bootstrap deposit committed!");
                    }
                    return Task.CompletedTask;
                };

                var act1 = async () => await service1.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));

                await act1.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage("*Crash right after bootstrap deposit committed!*");
            }

            // Verify DB state after crash:
            // C901 mapping is still "AccountOpened" (not Ready), but deposit was committed
            using (var verifyScope1 = factory.Services.CreateScope())
            {
                var db = verifyScope1.ServiceProvider.GetRequiredService<BankingDbContext>();
                var batch = await db.PaySimImportBatches.SingleAsync(b => b.BatchKey == batchKey);
                batch.Status.Should().Be("Failed");

                var mapping901 = await db.PaySimAccountMappings
                    .SingleAsync(m => m.BatchId == batch.Id && m.PaySimParticipantId == "C901");
                mapping901.InitializationStatus.Should().Be("AccountOpened");

                var account901 = await db.AccountsReadModel.SingleAsync(a => a.Id == mapping901.BankingAccountId!.Value);
                account901.Balance.Should().Be(200.00m); // deposit succeeded

                // C902 mapping should not have been funded yet
                var mapping902 = await db.PaySimAccountMappings
                    .SingleOrDefaultAsync(m => m.BatchId == batch.Id && m.PaySimParticipantId == "C902");
                mapping902.Should().BeNull();
            }

            // Run 2: Resume import with the same batch key (no fault injection)
            using (var scope2 = factory.Services.CreateScope())
            {
                var service2 = scope2.ServiceProvider.GetRequiredService<IPaySimImportService>();
                var result = await service2.RunImportAsync(
                    new PaySimImportCommand(csvPath, batchKey, PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance, 10));

                result.Status.Should().Be("Completed");
                result.TotalParticipantsInitialized.Should().Be(2);
                result.TotalBootstrapFundedAmount.Should().Be(300.00m); // C901 (200.00) + C902 (100.00)
                result.CommittedTransferCount.Should().Be(1);
                result.Reconciliation.IsFullyReconciled.Should().BeTrue();
            }

            // Verify final DB state:
            // C901 mapping is "Ready"
            // Exactly ONE deposit of 200.00 exists for C901 (idempotent recovery did not duplicate funding)
            // Final balances: C901 = 150.00 (200 - 50), C902 = 150.00 (100 + 50)
            using (var verifyScope2 = factory.Services.CreateScope())
            {
                var db = verifyScope2.ServiceProvider.GetRequiredService<BankingDbContext>();
                var batch = await db.PaySimImportBatches.SingleAsync(b => b.BatchKey == batchKey);
                batch.Status.Should().Be("Completed");
                batch.FailureReason.Should().BeNull();

                var mapping901 = await db.PaySimAccountMappings
                    .SingleAsync(m => m.BatchId == batch.Id && m.PaySimParticipantId == "C901");
                mapping901.InitializationStatus.Should().Be("Ready");
                mapping901.BootstrapFundedAmount.Should().Be(200.00m);

                var deposits901 = await db.StatementEntriesReadModel
                    .Where(s => s.AccountId == mapping901.BankingAccountId!.Value && s.OperationType == "Deposit")
                    .ToListAsync();
                deposits901.Should().HaveCount(1); // exactly one deposit!
                deposits901[0].Amount.Should().Be(200.00m);

                var account901 = await db.AccountsReadModel.SingleAsync(a => a.Id == mapping901.BankingAccountId!.Value);
                account901.Balance.Should().Be(150.00m);

                var mapping902 = await db.PaySimAccountMappings
                    .SingleAsync(m => m.BatchId == batch.Id && m.PaySimParticipantId == "C902");
                mapping902.InitializationStatus.Should().Be("Ready");
                mapping902.BootstrapFundedAmount.Should().Be(100.00m);

                var account902 = await db.AccountsReadModel.SingleAsync(a => a.Id == mapping902.BankingAccountId!.Value);
                account902.Balance.Should().Be(150.00m);
            }
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    private static async Task GenerateDeterministicBenchmarkCsvAsync(string path, int rowCount)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Header);

        for (var i = 1; i <= rowCount; i++)
        {
            var step = 1 + (i / 100);
            var origIndex = i % 25;
            var destIndex = (i + 1) % 25;
            if (origIndex == destIndex) destIndex = (destIndex + 1) % 25;

            var nameOrig = $"C10{origIndex:D3}";
            var nameDest = $"C20{destIndex:D3}";
            var amount = 10.00m;
            var oldOrig = 50_000.00m;
            var newOrig = 49_990.00m;
            var oldDest = 10_000.00m;
            var newDest = 10_010.00m;
            var isFraud = (i % 25 == 0) ? 1 : 0;
            var isFlagged = (i % 50 == 0) ? 1 : 0;

            sb.AppendLine($"{step},TRANSFER,{amount:F2},{nameOrig},{oldOrig:F2},{newOrig:F2},{nameDest},{oldDest:F2},{newDest:F2},{isFraud},{isFlagged}");
        }

        await File.WriteAllTextAsync(path, sb.ToString(), Encoding.UTF8);
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Banking.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
