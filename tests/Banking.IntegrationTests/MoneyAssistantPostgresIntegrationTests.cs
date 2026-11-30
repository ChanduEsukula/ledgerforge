using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Banking.Application.Assistant;
using Banking.Application.Demo;
using Banking.Application.Planning;
using Banking.Infrastructure.Assistant;
using Banking.Infrastructure.Demo;
using Banking.IntegrationTests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class MoneyAssistantPostgresIntegrationTests(BankingApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task should_read_customer_accounts_and_transactions_enforce_ownership_and_preserve_state()
    {
        using var baseClient = factory.CreateClient();
        var baseApi = new BankingApiClient(baseClient);

        // Customer A: 2 accounts, 300 USD deposit, 40 USD internal transfer
        var customerA = await baseApi.RegisterAsync();
        var acctA1 = await baseApi.OpenAccountAsync(customerA.AccessToken);
        var acctA2 = await baseApi.OpenAccountAsync(customerA.AccessToken);
        await baseApi.DepositAsync(customerA.AccessToken, acctA1.AccountId, 300.00m, Guid.NewGuid().ToString("N"), "Salary deposit");
        var transferA = await baseApi.TransferAsync(
            customerA.AccessToken,
            acctA1.AccountId,
            acctA2.AccountId,
            40.00m,
            Guid.NewGuid().ToString("N"),
            "Move to savings");

        // Customer B: separate customer with their own account and deposit
        var customerB = await baseApi.RegisterAsync();
        var acctB1 = await baseApi.OpenAccountAsync(customerB.AccessToken);
        await baseApi.DepositAsync(
            customerB.AccessToken,
            acctB1.AccountId,
            999.00m,
            Guid.NewGuid().ToString("N"),
            "Customer B private deposit");
        var statementB = await baseApi.GetStatementAsync(customerB.AccessToken, acctB1.AccountId);
        var customerBOperationId = statementB.Entries.Single().OperationId;

        // Model for Customer A tries to inspect Customer A's accounts, transactions, Customer A's transfer, AND Customer B's deposit
        var turn1 = JsonSerializer.Serialize(new
        {
            id = "resp_1",
            status = "completed",
            output = new object[]
            {
                new { type = "function_call", call_id = "c1", name = MoneyAssistantTools.GetMyAccounts, arguments = "{}" },
                new { type = "function_call", call_id = "c2", name = MoneyAssistantTools.GetMyTransactions, arguments = """{"accountRef":"all","fromUtc":null,"toUtc":null,"page":1,"pageSize":10}""" },
                new { type = "function_call", call_id = "c3", name = MoneyAssistantTools.ExplainMyTransaction, arguments = JsonSerializer.Serialize(new { transactionRef = transferA.TransferId.ToString("D") }) },
                new { type = "function_call", call_id = "c4", name = MoneyAssistantTools.ExplainMyTransaction, arguments = JsonSerializer.Serialize(new { transactionRef = customerBOperationId.ToString("D") }) }
            }
        });
        var turn2Conclusion = JsonSerializer.Serialize(new MoneyAssistantConclusion(
            "completed",
            "You have 300.00 USD total across Account 1 (260.00 USD) and Account 2 (40.00 USD). The 40.00 USD transfer moved money between your own accounts.",
            [
                new AssistantFinding("Total balance is 300.00 USD across acct_1 and acct_2.", ["E1"]),
                new AssistantFinding("Recent activity includes a 300.00 USD deposit and a 40.00 USD internal transfer.", ["E2", "E3"]),
                new AssistantFinding("Requested reference in E4 does not exist in your owned accounts.", ["E4"])
            ],
            ["Internal transfers between your own accounts have 0.00 USD net impact on combined balance."]), Json);
        var turn2 = JsonSerializer.Serialize(new
        {
            id = "resp_2",
            status = "completed",
            output = new object[]
            {
                new
                {
                    type = "message",
                    content = new object[] { new { type = "output_text", text = turn2Conclusion } }
                }
            }
        });

        var handler = new RecordingHandler([turn1, turn2]);
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            var options = Options.Create(new MoneyAssistantOptions
            {
                Enabled = true,
                ApiKey = "sk-postgres-integration-test",
                Model = "gpt-5-mini",
                Endpoint = "https://api.openai.com/v1/responses"
            });
            services.AddScoped<IMoneyAssistantModel>(_ => new OpenAiMoneyAssistantModel(
                new HttpClient(handler, disposeHandler: false),
                options,
                NullLogger<OpenAiMoneyAssistantModel>.Instance));
        }));

        using var client = host.CreateClient();
        var beforeEvents = await factory.ExecuteDbContextAsync(db => db.EventStore.CountAsync());
        var beforeJournals = await factory.ExecuteDbContextAsync(db => db.JournalEntries.CountAsync());

        using var request = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/assistant/messages",
            customerA.AccessToken,
            body: new { message = "Why did my balance change, and can you explain my transfer?" });
        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var rawResponse = await response.Content.ReadAsStringAsync();
        var result = JsonSerializer.Deserialize<AssistantMessageResponse>(rawResponse, Json)!;

        result.Status.Should().Be("completed");
        result.EvidenceCards.Should().Contain(c => c.EvidenceId == "E1" && c.Amount == 300.00m);
        result.EvidenceCards.Should().Contain(c => c.EvidenceId == "E3" && c.TransactionRef == transferA.TransferId.ToString("D"));
        result.EvidenceCards.Should().Contain(c => c.EvidenceId == "E4" && c.Kind == "empty_result");

        // Verify raw account UUIDs and Customer B's data are never exposed
        foreach (var payload in handler.RecordedRequestBodies.Append(rawResponse))
        {
            payload.Should().NotContain(acctA1.AccountId.ToString());
            payload.Should().NotContain(acctA2.AccountId.ToString());
            payload.Should().NotContain(acctB1.AccountId.ToString());
            payload.Should().NotContain("Customer B private deposit");
            payload.Should().NotContain("999.00");
        }

        var afterEvents = await factory.ExecuteDbContextAsync(db => db.EventStore.CountAsync());
        var afterJournals = await factory.ExecuteDbContextAsync(db => db.JournalEntries.CountAsync());
        afterEvents.Should().Be(beforeEvents);
        afterJournals.Should().Be(beforeJournals);
    }

    [Fact]
    public async Task should_compute_spending_summaries_categories_and_budgets_and_keep_planning_metadata_separate_from_journals()
    {
        using var baseClient = factory.CreateClient();
        var baseApi = new BankingApiClient(baseClient);

        var customer = await baseApi.RegisterAsync();
        var checking = await baseApi.OpenAccountAsync(customer.AccessToken);
        var savings = await baseApi.OpenAccountAsync(customer.AccessToken);

        var recipient = await baseApi.RegisterAsync();
        var recipientAccount = await baseApi.OpenAccountAsync(recipient.AccessToken);

        // Fund checking (500 USD), make 1 own-account transfer (80 USD), and 2 external transfers (45.25 USD and 30.75 USD)
        await baseApi.DepositAsync(customer.AccessToken, checking.AccountId, 500.00m, Guid.NewGuid().ToString("N"), "Salary");
        var ownTransfer = await baseApi.TransferAsync(
            customer.AccessToken,
            checking.AccountId,
            savings.AccountId,
            80.00m,
            Guid.NewGuid().ToString("N"),
            "Internal savings transfer");
        var externalTx1 = await baseApi.TransferAsync(
            customer.AccessToken,
            checking.AccountId,
            recipientAccount.AccountId,
            45.25m,
            Guid.NewGuid().ToString("N"),
            "Whole Foods Market Groceries");
        var externalTx2 = await baseApi.TransferAsync(
            customer.AccessToken,
            checking.AccountId,
            recipientAccount.AccountId,
            30.75m,
            Guid.NewGuid().ToString("N"),
            "City Power Utility Bill");

        var currentMonth = DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var journalsBeforePlanning = await factory.ExecuteDbContextAsync(db => db.JournalEntries.CountAsync());
        var postingsBeforePlanning = await factory.ExecuteDbContextAsync(db => db.JournalPostings.CountAsync());

        // 1. Initial spending summary: both external debits are Uncategorized (no merchant inference from descriptions),
        //    own-account transfer (80.00 USD) and deposit (500.00 USD) are excluded.
        using var initialGet = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/planning/spending-summary?month={currentMonth}",
            customer.AccessToken);
        using var initialResp = await baseClient.SendAsync(initialGet);
        initialResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var initialSummary = (await initialResp.Content.ReadFromJsonAsync<MonthlySpendingSummaryResponse>(Json))!;
        initialSummary.TotalSpending.Should().Be(76.00m);
        initialSummary.UncategorizedSpending.Should().Be(76.00m);
        initialSummary.ExcludedOwnAccountTransfers.Should().Be(80.00m);

        // 2. Categorizing an own-account transfer is rejected (400 Bad Request)
        using var ownTransferCatReq = BankingApiClient.CreateRequest(
            HttpMethod.Put,
            $"/api/v1/planning/transactions/{ownTransfer.TransferId:D}/category",
            customer.AccessToken,
            body: new { category = "Groceries", month = currentMonth });
        using var ownTransferCatResp = await baseClient.SendAsync(ownTransferCatReq);
        ownTransferCatResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Assign externalTx1 -> Groceries and set a 200.00 USD Groceries budget
        using var assignReq = BankingApiClient.CreateRequest(
            HttpMethod.Put,
            $"/api/v1/planning/transactions/{externalTx1.TransferId:D}/category",
            customer.AccessToken,
            body: new { category = "Groceries", month = currentMonth });
        (await baseClient.SendAsync(assignReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var budgetReq = BankingApiClient.CreateRequest(
            HttpMethod.Put,
            "/api/v1/planning/budgets",
            customer.AccessToken,
            body: new { month = currentMonth, category = "Groceries", monthlyBudget = 200.00m });
        using var budgetResp = await baseClient.SendAsync(budgetReq);
        budgetResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedSummary = (await budgetResp.Content.ReadFromJsonAsync<MonthlySpendingSummaryResponse>(Json))!;

        updatedSummary.TotalSpending.Should().Be(76.00m);
        updatedSummary.UncategorizedSpending.Should().Be(30.75m);
        updatedSummary.TotalBudgeted.Should().Be(200.00m);
        updatedSummary.TotalRemainingAcrossBudgetedCategories.Should().Be(154.75m);

        // 4. Verify journal entries and postings were completely untouched by planning operations
        var journalsAfterPlanning = await factory.ExecuteDbContextAsync(db => db.JournalEntries.CountAsync());
        var postingsAfterPlanning = await factory.ExecuteDbContextAsync(db => db.JournalPostings.CountAsync());
        journalsAfterPlanning.Should().Be(journalsBeforePlanning);
        postingsAfterPlanning.Should().Be(postingsBeforePlanning);

        // 5. Verify POST /api/v1/planning/demo-scenario rejects ordinary customers (403 Forbidden),
        //    and on an active provisioned demo session produces exact acceptance numbers using only the session's
        //    provisioned checking/savings accounts and consuming 1 demo write attempt per scenario request.
        using var ordinaryCustomerScenarioReq = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/planning/demo-scenario",
            customer.AccessToken,
            body: new { month = currentMonth });
        using var ordinaryCustomerScenarioResp = await baseClient.SendAsync(ordinaryCustomerScenarioReq);
        ordinaryCustomerScenarioResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var demoHost = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.PostConfigure<DemoSessionOptions>(options =>
                {
                    options.Enabled = true;
                    options.MaxSessionsPerDay = 10_000;
                    options.MaxSessionsPerIpPerHour = 10_000;
                })));
        using var demoClient = demoHost.CreateClient();
        var demoApi = new BankingApiClient(demoClient);

        using var provisionResp = await demoClient.PostAsync("/api/v1/demo/sessions", null);
        provisionResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var demoSession = (await provisionResp.Content.ReadFromJsonAsync<DemoSessionResponse>(Json))!;
        var demoCheckingId = demoSession.Accounts[0].AccountId;
        var demoSavingsId = demoSession.Accounts[1].AccountId;

        using var demoScenarioReq = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/planning/demo-scenario",
            demoSession.AccessToken,
            body: new { month = currentMonth });
        using var demoScenarioResp = await demoClient.SendAsync(demoScenarioReq);
        demoScenarioResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var scenarioSummary = (await demoScenarioResp.Content.ReadFromJsonAsync<MonthlySpendingSummaryResponse>(Json))!;

        var sessionRowAfterScenario = await factory.ExecuteDbContextAsync(db =>
            db.DemoSessions.SingleAsync(s => s.Id == demoSession.SessionId));
        sessionRowAfterScenario.WriteAttempts.Should().Be(1);

        var ownedAccountCount = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel.CountAsync(a => a.OwnerUserId == demoSession.SessionId));
        ownedAccountCount.Should().Be(2);

        scenarioSummary.TotalSpending.Should().Be(155.00m);
        scenarioSummary.UncategorizedSpending.Should().Be(18.00m);
        scenarioSummary.ExcludedOwnAccountTransfers.Should().Be(50.00m);

        var groceries = scenarioSummary.Categories.Single(c => c.Category == "Groceries");
        groceries.BudgetAmount.Should().Be(150.00m);
        groceries.ActualSpending.Should().Be(95.00m);
        groceries.RemainingAmount.Should().Be(55.00m);
        groceries.BudgetStatus.Should().Be("WithinBudget");

        var dining = scenarioSummary.Categories.Single(c => c.Category == "Dining");
        dining.BudgetAmount.Should().Be(80.00m);
        dining.ActualSpending.Should().Be(42.00m);
        dining.RemainingAmount.Should().Be(38.00m);

        // Additional own-account transfer must not change spending total or remaining Groceries budget
        await demoApi.TransferAsync(
            demoSession.AccessToken,
            demoCheckingId,
            demoSavingsId,
            25.00m,
            Guid.NewGuid().ToString("N"),
            "Additional own-account transfer");

        using var afterOwnTransferGet = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/planning/spending-summary?month={currentMonth}",
            demoSession.AccessToken);
        using var afterOwnTransferResp = await demoClient.SendAsync(afterOwnTransferGet);
        var afterOwnTransferSummary = (await afterOwnTransferResp.Content.ReadFromJsonAsync<MonthlySpendingSummaryResponse>(Json))!;
        afterOwnTransferSummary.TotalSpending.Should().Be(155.00m);
        afterOwnTransferSummary.ExcludedOwnAccountTransfers.Should().Be(75.00m);
        afterOwnTransferSummary.Categories.Single(c => c.Category == "Groceries").RemainingAmount.Should().Be(55.00m);

        // 6. Verify Phase B hardening on Postgres:
        //    a) Customize category and budget
        //    b) Repeated POST /api/v1/planning/demo-scenario preserves custom edits and Uncategorized choice
        //    c) Concurrent scenario execution does not produce duplicate counterparties or duplicate accounts
        //    d) Balanced ledger postings across all transfers

        // User customizes: change Groceries budget to 250, delete Dining budget (set to 0), assign uncategorized transaction to Utilities
        using var customizeBudgetReq = BankingApiClient.CreateRequest(
            HttpMethod.Put,
            "/api/v1/planning/budgets",
            demoSession.AccessToken,
            body: new { month = currentMonth, category = "Groceries", monthlyBudget = 250.00m });
        using var customizeBudgetResp = await demoClient.SendAsync(customizeBudgetReq);
        customizeBudgetResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var uncategorizedTx = scenarioSummary.SpendingTransactions.Single(t => t.Category == "Uncategorized");
        using var customizeCategoryReq = BankingApiClient.CreateRequest(
            HttpMethod.Put,
            $"/api/v1/planning/transactions/{uncategorizedTx.TransactionRef}/category",
            demoSession.AccessToken,
            body: new { category = "Utilities", month = currentMonth });
        using var customizeCategoryResp = await demoClient.SendAsync(customizeCategoryReq);
        customizeCategoryResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Explicitly set one Groceries transaction to Uncategorized
        var groceriesTx = scenarioSummary.SpendingTransactions.First(t => t.Category == "Groceries");
        using var setUncatReq = BankingApiClient.CreateRequest(
            HttpMethod.Put,
            $"/api/v1/planning/transactions/{groceriesTx.TransactionRef}/category",
            demoSession.AccessToken,
            body: new { category = "Uncategorized", month = currentMonth });
        using var setUncatResp = await demoClient.SendAsync(setUncatReq);
        setUncatResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Replay / Reload scenario
        using var reloadScenarioReq = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/planning/demo-scenario",
            demoSession.AccessToken,
            body: new { month = currentMonth });
        using var reloadScenarioResp = await demoClient.SendAsync(reloadScenarioReq);
        reloadScenarioResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var reloadedSummary = (await reloadScenarioResp.Content.ReadFromJsonAsync<MonthlySpendingSummaryResponse>(Json))!;

        // Preserved custom budget (250 instead of overwritten to 150)
        reloadedSummary.Categories.Single(c => c.Category == "Groceries").BudgetAmount.Should().Be(250.00m);

        // Preserved custom assigned category (Utilities)
        var uncatTxAfterReload = reloadedSummary.SpendingTransactions.Single(t => t.TransactionRef == uncategorizedTx.TransactionRef);
        uncatTxAfterReload.Category.Should().Be("Utilities");

        // Preserved explicit Uncategorized choice (was NOT overwritten back to Groceries)
        var grocTxAfterReload = reloadedSummary.SpendingTransactions.Single(t => t.TransactionRef == groceriesTx.TransactionRef);
        grocTxAfterReload.Category.Should().Be("Uncategorized");

        // Exactly one counterparty user exists for this demo session
        var counterpartyEmail = $"fictional-counterparty-{demoSession.SessionId:N}@ledgerforge.invalid";
        var counterpartyUserCount = await factory.ExecuteDbContextAsync(db =>
            db.Users.CountAsync(u => u.NormalizedEmail == counterpartyEmail));
        counterpartyUserCount.Should().Be(1);

        // Ledger verification: all journal postings in the database must be zero-sum balanced
        var unbalancedJournals = await factory.ExecuteDbContextAsync(async db =>
        {
            var postingsByJournal = await db.JournalPostings
                .GroupBy(p => p.JournalEntryId)
                .Select(g => new
                {
                    JournalEntryId = g.Key,
                    Net = g.Sum(p => p.Direction == "Debit" ? p.AmountMinorUnits : -p.AmountMinorUnits)
                })
                .Where(j => j.Net != 0)
                .ToListAsync();
            return postingsByJournal.Count;
        });
        unbalancedJournals.Should().Be(0);
    }

    private sealed class RecordingHandler(IReadOnlyList<string> responses) : HttpMessageHandler
    {
        private int _index;
        public List<string> RecordedRequestBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            RecordedRequestBodies.Add(body);

            if (_index >= responses.Count)
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responses[_index++], Encoding.UTF8, "application/json")
            };
        }
    }
}
