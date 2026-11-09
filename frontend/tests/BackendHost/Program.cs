using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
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

                var guidMatch = Regex.Match(message, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
                if (guidMatch.Success)
                {
                    calls.Add(new MoneyAssistantToolCall(
                        "call_explain_tx",
                        MoneyAssistantTools.ExplainMyTransaction,
                        JsonSerializer.Serialize(new { transactionRef = guidMatch.Value })));
                }
                else if (message.Contains("budget", StringComparison.OrdinalIgnoreCase)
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
            var totalFormatted = totalBalance.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
            var findings = new List<AssistantFinding>
            {
                new($"Your combined balance across owned accounts is {totalFormatted} USD.", [accountEvidence.EvidenceId])
            };

            var explainTxEvidence = outputs.FirstOrDefault(o => o.Tool == MoneyAssistantTools.ExplainMyTransaction);
            if (explainTxEvidence is not null
                && explainTxEvidence.Facts.TryGetProperty("found", out var foundProp)
                && foundProp.ValueKind == JsonValueKind.True)
            {
                var txId = explainTxEvidence.Facts.GetProperty("transactionRef").GetString();
                var txAmount = explainTxEvidence.Facts.GetProperty("amount").GetDecimal();
                findings.Add(new AssistantFinding(
                    $"Transaction {txId} is a committed {txAmount:0.00} USD transfer with verified double-entry journal postings.",
                    [explainTxEvidence.EvidenceId]));

                if (explainTxEvidence.Facts.TryGetProperty("riskAssessment", out var riskProp)
                    && riskProp.ValueKind == JsonValueKind.Object)
                {
                    var cat = riskProp.GetProperty("riskCategory").GetString();
                    var dec = riskProp.GetProperty("advisoryDecision").GetString();
                    var ver = riskProp.GetProperty("modelVersion").GetString();
                    var scoreText = riskProp.TryGetProperty("riskScore", out var sProp) && sProp.ValueKind == JsonValueKind.Number
                        ? sProp.GetDouble().ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture)
                        : "N/A";
                    findings.Add(new AssistantFinding(
                        $"Model {ver} assigned a post-transaction advisory {cat} risk assessment (score {scoreText}, decision {dec}) for operation {txId}.",
                        [explainTxEvidence.EvidenceId]));

                    var explainConclusion = new MoneyAssistantConclusion(
                        "completed",
                        $"Simulated card transaction {txId} ({txAmount:0.00} USD) was committed to the double-entry ledger first and then evaluated by {ver} as {cat} risk (score {scoreText}, {dec}) based on observed transaction and model evidence [{explainTxEvidence.EvidenceId}].",
                        findings,
                        [
                            "Risk scores are post-transaction advisory probabilities trained on simulated CardSim data and do not prove fraud or block ledger authorization.",
                            "Balances reflect committed statement and account projections only."
                        ]);
                    return Task.FromResult(new MoneyAssistantTurn([], explainConclusion));
                }
            }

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
                var remaining = spendingEvidence.Facts.GetProperty("totalRemainingBudget").GetDecimal();
                findings.Add(new AssistantFinding(
                    $"For {month}, actual spending is {spent:0.00} USD against {budgeted:0.00} USD in monthly category budgets ({remaining:0.00} USD remaining across budgeted categories, including 55.00 USD remaining in Groceries).",
                    [spendingEvidence.EvidenceId]));
            }

            var conclusion = new MoneyAssistantConclusion(
                "completed",
                $"You currently have {totalFormatted} USD across your owned accounts.",
                findings,
                ["Balances reflect committed statement and account projections only; future bills or holds are not included."]);

            return Task.FromResult(new MoneyAssistantTurn([], conclusion));
        }
    }
}
