using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Banking.Application.Auth;
using Banking.Application.Ledger;
using Banking.Application.Observability;
using Banking.Application.Transfers;
using Banking.Infrastructure;
using Banking.Infrastructure.Outbox;
using Banking.IntegrationTests.Support;
using Banking.Worker;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Banking.IntegrationTests;

public sealed class CoreWorkflowDemonstrationTests(BankingApiFactory factory) : IClassFixture<BankingApiFactory>
{
    [Fact]
    public async Task Demonstrates_posting_replay_real_broker_outage_recovery_reconciliation_reversal_and_audit()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var alice = await api.RegisterAsync();
        var bob = await api.RegisterAsync();
        var operatorUser = await api.RegisterAsync();
        await factory.ExecuteDbContextAsync(db => db.Users.Where(x => x.Id == operatorUser.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Role, UserRoles.Admin)));
        var admin = await api.LoginAsync(operatorUser.Email);
        var a = await api.OpenAccountAsync(alice.AccessToken);
        var b = await api.OpenAccountAsync(bob.AccessToken);
        await api.DepositAsync(alice.AccessToken, a.AccountId, 100m, "demo-funding");
        var first = await api.TransferAsync(alice.AccessToken, a.AccountId, b.AccountId, 20m, "demo-payment-1");
        var replay = await api.TransferAsync(alice.AccessToken, a.AccountId, b.AccountId, 20m, "demo-payment-1");
        Assert.Equal(first, replay);
        var ledger = await api.GetLedgerAccountEntriesAsync(alice.AccessToken, a.AccountId);
        Assert.Equal(80m, ledger.NetBalance);
        var entry = ledger.Entries.Single(x => x.OperationId == first.TransferId);
        Assert.True((await api.GetJournalEntryAsync(admin.AccessToken, entry.JournalEntryId)).IsBalanced);

        IHost? host = BuildWorkerHost();
        await host.StartAsync();
        try
        {
            using (var publisher = ActivatorUtilities.CreateInstance<OutboxPublisherWorker>(host.Services))
            {
                await publisher.StartAsync(default);
                await WaitForReceipt(first.TransferId);
                await publisher.StopAsync(default);
            }
            await host.StopAsync();
            host.Dispose();
            host = null;
            await factory.StopBrokerAsync();
            TransferResponse second;
            try
            {
                // Broker is genuinely stopped. Publisher is intentionally stopped to retain Pending evidence.
                second = await api.TransferAsync(alice.AccessToken, a.AccountId, b.AccountId, 10m, "demo-payment-2");
                Assert.Equal("Completed", second.Status);
                var pending = await factory.ExecuteDbContextAsync(db => db.OutboxMessages.AsNoTracking()
                    .SingleAsync(x => EF.Functions.JsonContains(x.Payload, $"{{\"transferId\":\"{second.TransferId}\"}}")));
                Assert.Equal(OutboxStatus.Pending, pending.Status);
                Assert.Equal(70m, (await api.GetLedgerAccountEntriesAsync(alice.AccessToken, a.AccountId)).NetBalance);
            }
            finally { await factory.StartBrokerAsync(); }

            // Recreate the worker after broker recovery, including fresh transport bindings/port resolution.
            host = BuildWorkerHost();
            await host.StartAsync();

            using (var recoveredPublisher = ActivatorUtilities.CreateInstance<OutboxPublisherWorker>(host.Services))
            {
                await recoveredPublisher.StartAsync(default);
                await WaitForReceipt(second.TransferId);
                await recoveredPublisher.StopAsync(default);
            }
            Assert.True((await api.GetLedgerReconciliationAsync(admin.AccessToken)).IsFullyReconciled);

            var statementId = await factory.ExecuteDbContextAsync(db => db.StatementEntriesReadModel
                .Where(x => x.OperationId == second.TransferId && x.Direction == "Debit").Select(x => x.Id).SingleAsync());
            await factory.ExecuteDbContextAsync(db => db.StatementEntriesReadModel.Where(x => x.Id == statementId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Amount, 9m)));
            ReconciliationRun discrepancy;
            try
            {
                discrepancy = await RunReconciliation();
                Assert.False(discrepancy.Report.IsFullyReconciled);
                Assert.Contains(discrepancy.Report.OperationDiscrepancies, x => x.OperationId == second.TransferId);
            }
            finally
            {
                await factory.ExecuteDbContextAsync(db => db.StatementEntriesReadModel.Where(x => x.Id == statementId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Amount, 10m)));
            }
            var resolved = await RunReconciliation();
            Assert.True(resolved.Report.IsFullyReconciled);
            Assert.All(discrepancy.UnresolvedDiscrepancies, x => Assert.Contains(x, resolved.ResolvedSincePreviousRun));

            using var reversalRequest = BankingApiClient.CreateRequest(HttpMethod.Post, $"/api/v1/transfers/{second.TransferId}/reversal",
                admin.AccessToken, "demo-reversal-2", new { reason = "Demonstrate a permitted compensation" });
            using var reversalResponse = await client.SendAsync(reversalRequest);
            Assert.Equal(HttpStatusCode.Created, reversalResponse.StatusCode);
            var reversal = (await reversalResponse.Content.ReadFromJsonAsync<TransferReversalResponse>())!;
            Assert.True((await api.GetJournalEntryAsync(admin.AccessToken, reversal.CompensatingJournalEntryId)).IsBalanced);
            Assert.Equal(80m, (await api.GetLedgerAccountEntriesAsync(alice.AccessToken, a.AccountId)).NetBalance);
            Assert.Equal(20m, (await api.GetLedgerAccountEntriesAsync(bob.AccessToken, b.AccountId)).NetBalance);
            using var auditRequest = BankingApiClient.CreateRequest(HttpMethod.Get, $"/api/v1/accounts/{a.AccountId}/audit", alice.AccessToken);
            using var auditResponse = await client.SendAsync(auditRequest);
            var audit = (await auditResponse.Content.ReadFromJsonAsync<PageResult<AccountAuditEvent>>())!;
            Assert.Contains(audit.Items, x => x.EventType == "AccountCredited" && x.CorrelationId == reversal.CorrelationId);
            using (var publisher = ActivatorUtilities.CreateInstance<OutboxPublisherWorker>(host.Services))
            {
                await publisher.StartAsync(default);
                await WaitForReceipt(reversal.Compensation.TransferId);
                await publisher.StopAsync(default);
            }
            Assert.True((await api.GetLedgerReconciliationAsync(admin.AccessToken)).IsFullyReconciled);
        }
        finally { if (host is not null) { await host.StopAsync(); host.Dispose(); } }

        async Task<ReconciliationRun> RunReconciliation()
        {
            using var request = BankingApiClient.CreateRequest(HttpMethod.Post, "/api/v1/ledger/reconciliation-runs", admin.AccessToken);
            using var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ReconciliationRun>())!;
        }
    }

    private async Task WaitForReceipt(Guid id)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(45))
        {
            if (await factory.ExecuteDbContextAsync(db => db.TransferAuditReceipts.AnyAsync(x => x.TransferId == id))) return;
            await Task.Delay(100);
        }
        Assert.Fail($"Audit receipt not observed for {id} within 45 seconds.");
    }
    private IHost BuildWorkerHost()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration["ConnectionStrings:Postgres"] = factory.PostgresConnectionString;
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.Configure<MassTransitHostOptions>(options => options.WaitUntilStarted = true);
        builder.Services.AddMassTransit(bus =>
        {
            bus.AddConsumer<TransferAuditConsumer>();
            bus.UsingRabbitMq((context, rabbit) =>
            {
                rabbit.Host(factory.RabbitMqHost, (ushort)factory.RabbitMqPort, "/", credentials =>
                {
                    credentials.Username(factory.RabbitMqUsername);
                    credentials.Password(factory.RabbitMqPassword);
                });
                rabbit.ReceiveEndpoint("ledgerforge-core-demo", endpoint => TransferAuditConsumer.Configure(endpoint, context));
            });
        });
        return builder.Build();
    }
}
