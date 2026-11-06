using System.Runtime.InteropServices;
using System.Text.Json;
using Banking.Application.Assistant;
using Banking.Infrastructure.Demo;
using Banking.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

// Real API/Kestrel + existing disposable PostgreSQL/Redis/RabbitMQ test fixture.
// Never connects to the developer's existing Compose database.
var factory = new BankingApiFactory
{
    ConfigureHost = builder =>
    {
        builder.UseContentRoot(Path.GetFullPath("../src/Banking.Api"));
        builder.ConfigureServices(services =>
        {
            services.PostConfigure<DemoSessionOptions>(options =>
            {
                options.Enabled = true;
                // Test-host-only limits let the browser suite provision independent sessions.
                options.MaxSessionsPerDay = 500;
                options.MaxSessionsPerIpPerHour = 500;
            });
            services.AddScoped<IMoneyAssistantModel, BrowserTestMoneyAssistantModel>();
        });
    }
};
factory.UseKestrel(15001);
try
{
    Console.Error.WriteLine("Starting disposable PostgreSQL-backed browser-test API...");
    await factory.InitializeAsync();
    using var client = factory.CreateClient();
    using var stop = new CancellationTokenSource();
    using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
    {
        context.Cancel = true;
        stop.Cancel();
    });
    Console.CancelKeyPress += (_, args) => { args.Cancel = true; stop.Cancel(); };
    Console.Error.WriteLine($"Browser-test API ready at {client.BaseAddress} (disposable data only).");
    try
    {
        await Task.Delay(Timeout.Infinite, stop.Token);
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
    }
}
finally
{
    await ((Xunit.IAsyncLifetime)factory).DisposeAsync();
}

internal sealed class BrowserTestMoneyAssistantModel : IMoneyAssistantModel
{
    public IMoneyAssistantSession CreateSession(
        string message,
        IReadOnlyList<AssistantConversationMessage> history)
        => new Session(message);

    private sealed class Session(string message) : IMoneyAssistantSession
    {
        private int _turn;

        public Task<MoneyAssistantTurn> NextAsync(
            IReadOnlyList<MoneyAssistantToolOutput> outputs,
            CancellationToken cancellationToken)
        {
            _turn++;
            if (_turn == 1)
            {
                var calls = new List<MoneyAssistantToolCall>
                {
                    new("call_accounts", MoneyAssistantTools.GetMyAccounts, "{}")
                };

                if (message.Contains("budget", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("spending", StringComparison.OrdinalIgnoreCase))
                {
                    calls.Add(new MoneyAssistantToolCall(
                        "call_spending",
                        MoneyAssistantTools.GetMySpendingSummary,
                        """{"month":null}"""));
                }
                else if (message.Contains("transaction", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("change", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("why", StringComparison.OrdinalIgnoreCase))
                {
                    calls.Add(new MoneyAssistantToolCall(
                        "call_transactions",
                        MoneyAssistantTools.GetMyTransactions,
                        """{"accountRef":"all","fromUtc":null,"toUtc":null,"page":1,"pageSize":10}"""));
                }

                return Task.FromResult(new MoneyAssistantTurn(calls, null));
            }

            var accountEvidence = outputs.First(o => o.Tool == MoneyAssistantTools.GetMyAccounts);
            var totalBalance = accountEvidence.Facts.GetProperty("totalBalance").GetDecimal();
            var findings = new List<AssistantFinding>
            {
                new($"Your combined balance across owned accounts is {totalBalance:0.00} USD.", [accountEvidence.EvidenceId])
            };

            var txEvidence = outputs.FirstOrDefault(o => o.Tool == MoneyAssistantTools.GetMyTransactions);
            if (txEvidence is not null)
            {
                var count = txEvidence.Facts.GetProperty("returnedEntryCount").GetInt32();
                findings.Add(new AssistantFinding(
                    $"Retrieved {count} recent statement entries for your owned accounts.",
                    [txEvidence.EvidenceId]));
            }

            var spendingEvidence = outputs.FirstOrDefault(o => o.Tool == MoneyAssistantTools.GetMySpendingSummary);
            if (spendingEvidence is not null)
            {
                var month = spendingEvidence.Facts.GetProperty("month").GetString();
                var spent = spendingEvidence.Facts.GetProperty("totalSpendingAmount").GetDecimal();
                var budgeted = spendingEvidence.Facts.GetProperty("totalBudgetedAmount").GetDecimal();
                findings.Add(new AssistantFinding(
                    $"For {month}, actual spending is {spent:0.00} USD against {budgeted:0.00} USD in monthly category budgets.",
                    [spendingEvidence.EvidenceId]));
            }

            var conclusion = new MoneyAssistantConclusion(
                "completed",
                $"You currently have {totalBalance:0.00} USD across your owned accounts.",
                findings,
                ["Balances reflect committed statement and account projections only; future bills or holds are not included."]);

            return Task.FromResult(new MoneyAssistantTurn([], conclusion));
        }
    }
}
