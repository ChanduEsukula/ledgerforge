using Banking.Application.Accounts;
using Banking.Application.Auth;
using Banking.Application.Deposits;
using Banking.Application.Ledger;
using Banking.Application.Transfers;
using Banking.Infrastructure;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Banking.IntegrationTests;

public sealed class CoreMigrationTests
{
    [Fact]
    public async Task Additive_upgrade_preserves_existing_financial_data_and_enables_reversal_and_history()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
        await postgres.StartAsync();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = postgres.GetConnectionString()
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BankingDbContext>();
        await db.GetService<IMigrator>().MigrateAsync("20261108231437_AddPaymentRiskAssessmentsTable");
        var owner = Guid.NewGuid();
        var accounts = scope.ServiceProvider.GetRequiredService<IAccountService>();
        var source = await accounts.OpenAsync(new OpenAccountCommand(owner, UserRoles.Customer));
        var destination = await accounts.OpenAsync(new OpenAccountCommand(owner, UserRoles.Customer));
        await scope.ServiceProvider.GetRequiredService<IDepositService>().DepositAsync(
            new DepositMoneyCommand(source.AccountId, 100m, "Before upgrade", "upgrade-funding", owner, UserRoles.Customer));
        var transfer = await scope.ServiceProvider.GetRequiredService<ITransferService>().TransferAsync(
            new TransferMoneyCommand(source.AccountId, destination.AccountId, 20m, "Before upgrade", "upgrade-payment", owner, UserRoles.Customer));
        var eventsBefore = await db.EventStore.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Payload).ToArrayAsync();
        var postingsBefore = await db.JournalPostings.AsNoTracking().OrderBy(x => x.Id).Select(x => x.AmountMinorUnits).ToArrayAsync();

        await db.Database.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(eventsBefore, await db.EventStore.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Payload).ToArrayAsync());
        Assert.Equal(postingsBefore, await db.JournalPostings.AsNoTracking().OrderBy(x => x.Id).Select(x => x.AmountMinorUnits).ToArrayAsync());
        var reversals = scope.ServiceProvider.GetRequiredService<ITransferReversalService>();
        var result = await reversals.ReverseAsync(new ReverseTransferCommand(transfer.TransferId,
            "After upgrade", "upgrade-reversal", Guid.NewGuid(), UserRoles.Admin), default);
        Assert.Equal(20m, result.Compensation.Amount);
        Assert.Equal(100m, await db.AccountsReadModel.Where(x => x.Id == source.AccountId).Select(x => x.Balance).SingleAsync());
        Assert.Equal(0m, await db.AccountsReadModel.Where(x => x.Id == destination.AccountId).Select(x => x.Balance).SingleAsync());
        var run = await scope.ServiceProvider.GetRequiredService<IReconciliationHistoryService>().RunAsync(Guid.NewGuid(), default);
        Assert.True(run.Report.IsFullyReconciled);
        Assert.Equal(1, await db.ReconciliationRuns.CountAsync());
    }
}
