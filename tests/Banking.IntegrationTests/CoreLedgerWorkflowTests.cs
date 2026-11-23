using System.Net;
using System.Net.Http.Json;
using Banking.Api.Controllers;
using Banking.Application.Auth;
using Banking.Application.Ledger;
using Banking.Application.Observability;
using Banking.Application.Transfers;
using Banking.Infrastructure.Outbox;
using Banking.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Banking.IntegrationTests;

public sealed class CoreLedgerWorkflowTests : IClassFixture<BankingApiFactory>
{
    private readonly BankingApiFactory factory;
    private readonly HttpClient http;
    private readonly BankingApiClient api;
    public CoreLedgerWorkflowTests(BankingApiFactory factory)
    {
        this.factory = factory;
        http = factory.CreateClient();
        api = new BankingApiClient(http);
    }

    [Fact]
    public async Task Reversal_posts_exact_compensation_and_replays_after_lost_response_without_mutating_original()
    {
        var (admin, alice, source, destination, transfer) = await Scenario();
        var before = await OriginalSnapshot(transfer.TransferId);
        var key = Guid.NewGuid().ToString();
        // Intentionally discard the first HTTP outcome, then retry through a fresh client.
        using (var ignored = await Reverse(admin.AccessToken, transfer.TransferId, key))
            Assert.Equal(HttpStatusCode.Created, ignored.StatusCode);
        using var fresh = factory.CreateClient();
        using var retry = BankingApiClient.CreateRequest(HttpMethod.Post, $"/api/v1/transfers/{transfer.TransferId}/reversal",
            admin.AccessToken, key, new { reason = "Customer correction" });
        using var replayResponse = await fresh.SendAsync(retry);
        Assert.Equal(HttpStatusCode.Created, replayResponse.StatusCode);
        var reversal = (await replayResponse.Content.ReadFromJsonAsync<TransferReversalResponse>())!;
        Assert.Equal(destination, reversal.Compensation.SourceAccountId);
        Assert.Equal(source, reversal.Compensation.DestinationAccountId);
        Assert.Equal(20m, reversal.Compensation.Amount);
        Assert.Equal(before, await OriginalSnapshot(transfer.TransferId));
        var balances = await Balances(source, destination);
        Assert.Equal((100m, 0m), balances);
        var journal = await api.GetJournalEntryAsync(admin.AccessToken, reversal.CompensatingJournalEntryId);
        Assert.True(journal.IsBalanced);
        Assert.Equal(2000, journal.TotalDebitsMinorUnits);
        var count = await factory.ExecuteDbContextAsync(db => db.TransferReversals.CountAsync(x => x.OriginalTransferId == transfer.TransferId));
        Assert.Equal(1, count);
        Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.OutboxMessages.CountAsync(x => EF.Functions.JsonContains(x.Payload,
            $"{{\"transferId\":\"{reversal.Compensation.TransferId}\"}}"))));
        using var get = await Send(HttpMethod.Get, $"/api/v1/transfers/{transfer.TransferId}/reversal", admin.AccessToken);
        var fetched = (await get.Content.ReadFromJsonAsync<TransferReversalResponse>())!;
        Assert.Equal(0, reversal.CreatedAt.Ticks % TimeSpan.TicksPerMicrosecond);
        Assert.Equal(0, reversal.Compensation.OccurredOn.Ticks % TimeSpan.TicksPerMicrosecond);
        Assert.Equal(reversal, fetched);
        Assert.Equal(reversal.CreatedAt.Ticks, fetched.CreatedAt.Ticks);
        Assert.Equal(reversal.Compensation.OccurredOn.Ticks, fetched.Compensation.OccurredOn.Ticks);
        using var conflict = await Reverse(admin.AccessToken, transfer.TransferId, key, "Different reason");
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using var duplicate = await Reverse(admin.AccessToken, transfer.TransferId, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var chain = await Reverse(admin.AccessToken, reversal.Compensation.TransferId, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, chain.StatusCode);
        using var customer = await Reverse(alice.AccessToken, transfer.TransferId, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, customer.StatusCode);
        var reconciliation = await api.GetLedgerReconciliationAsync(admin.AccessToken);
        Assert.True(reconciliation.IsFullyReconciled);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Concurrent_reversal_requests_have_one_financial_effect(bool sameKey, bool differentOperators)
    {
        var (admin, _, source, destination, transfer) = await Scenario();
        var key = Guid.NewGuid().ToString();
        var secondOperator = differentOperators ? await CreateAdmin() : admin;
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            Reverse(i % 2 == 0 ? admin.AccessToken : secondOperator.AccessToken, transfer.TransferId, sameKey ? key : $"{key}-{i}")));
        try
        {
            Assert.Equal(sameKey ? 6 : 1, results.Count(x => x.StatusCode == HttpStatusCode.Created));
            Assert.All(results, x => Assert.Contains(x.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }));
            Assert.Equal((100m, 0m), await Balances(source, destination));
            Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.TransferReversals.CountAsync(x => x.OriginalTransferId == transfer.TransferId)));
        }
        finally { foreach (var result in results) result.Dispose(); }
    }

    [Fact]
    public async Task Reversal_database_failure_rolls_back_balances_events_journal_outbox_and_idempotency()
    {
        var (admin, _, source, destination, transfer) = await Scenario();
        var before = await Counts();
        var key = Guid.NewGuid().ToString();
        await factory.ExecuteDbContextAsync(async db => await db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION test_reject_reversal() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'Injected reversal persistence failure'; END; $$;
            CREATE TRIGGER test_reject_reversal BEFORE INSERT ON transfer_reversals
                FOR EACH ROW EXECUTE FUNCTION test_reject_reversal();
            """));
        try
        {
            using var failed = await Reverse(admin.AccessToken, transfer.TransferId, key);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.Equal(before, await Counts());
            Assert.Equal((80m, 20m), await Balances(source, destination));
        }
        finally
        {
            await factory.ExecuteDbContextAsync(async db => await db.Database.ExecuteSqlRawAsync(
                "DROP TRIGGER test_reject_reversal ON transfer_reversals; DROP FUNCTION test_reject_reversal();"));
        }
        using var recovered = await Reverse(admin.AccessToken, transfer.TransferId, key);
        Assert.Equal(HttpStatusCode.Created, recovered.StatusCode);
    }

    [Fact]
    public async Task Reversal_requires_available_funds_and_active_accounts()
    {
        var (admin, _, source, destination, transfer) = await Scenario();
        var bobId = await factory.ExecuteDbContextAsync(db => db.AccountsReadModel.Where(x => x.Id == destination).Select(x => x.OwnerUserId).SingleAsync());
        var bobEmail = await factory.ExecuteDbContextAsync(db => db.Users.Where(x => x.Id == bobId).Select(x => x.Email).SingleAsync());
        var bob = await api.LoginAsync(bobEmail);
        await api.TransferAsync(bob.AccessToken, destination, source, 20m, Guid.NewGuid().ToString());
        var before = await Counts();
        using var insufficient = await Reverse(admin.AccessToken, transfer.TransferId, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, insufficient.StatusCode);
        Assert.Equal(before, await Counts());
        using var inactive = await Send(HttpMethod.Patch, $"/api/v1/accounts/{destination}/deactivate", admin.AccessToken);
        Assert.Equal(HttpStatusCode.OK, inactive.StatusCode);
        using var rejected = await Reverse(admin.AccessToken, transfer.TransferId, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
    }

    [Fact]
    public async Task Read_apis_enforce_authorization_pagination_redaction_and_explicit_reversal_links()
    {
        var (admin, alice, source, _, transfer) = await Scenario();
        using var reversal = await Reverse(admin.AccessToken, transfer.TransferId, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, reversal.StatusCode);
        using var history = await Send(HttpMethod.Get, $"/api/v1/transfers?accountId={source}&pageSize=100", alice.AccessToken);
        var rows = (await history.Content.ReadFromJsonAsync<PageResult<TransferHistoryItem>>())!;
        Assert.Contains(rows.Items, x => x.Transfer.TransferId == transfer.TransferId && x.ReversedByTransferId.HasValue);
        using var audit = await Send(HttpMethod.Get, $"/api/v1/accounts/{source}/audit?pageSize=1", alice.AccessToken);
        var events = (await audit.Content.ReadFromJsonAsync<PageResult<AccountAuditEvent>>())!;
        Assert.Single(events.Items);
        Assert.True(events.Total > 1);
        using var stranger = await Send(HttpMethod.Get, $"/api/v1/accounts/{source}/audit", (await api.RegisterAsync()).AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, stranger.StatusCode);
        using var anonymous = await Send(HttpMethod.Get, "/api/v1/outbox", null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var customer = await Send(HttpMethod.Get, "/api/v1/outbox", alice.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, customer.StatusCode);
        using var delivery = await Send(HttpMethod.Get, "/api/v1/outbox?status=Pending&pageSize=1", admin.AccessToken);
        var text = await delivery.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, delivery.StatusCode);
        Assert.DoesNotContain("payload", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("leaseToken", text, StringComparison.OrdinalIgnoreCase);
        foreach (var path in new[] { "/api/v1/transfers?page=2147483647", "/api/v1/outbox?status=Unknown", "/api/v1/ledger/reconciliation-runs?pageSize=101",
            $"/api/v1/accounts/{source}/statement?page=2147483647", $"/api/v1/ledger/accounts/{source}/entries?page=2147483647" })
        {
            using var invalid = await Send(HttpMethod.Get, path, admin.AccessToken);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Contains("problem+json", invalid.Content.Headers.ContentType!.MediaType!);
        }
        using var missing = await Reverse(admin.AccessToken, Guid.NewGuid(), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Reconciliation_records_unresolved_then_resolved_discrepancies_without_modifying_finances()
    {
        var (admin, alice, _, _, transfer) = await Scenario();
        var before = await Counts();
        // Corrupt comparison data only in this disposable Testcontainers DB. No ledger guards are disabled.
        var statementId = await factory.ExecuteDbContextAsync(db => db.StatementEntriesReadModel.Where(x =>
            x.OperationId == transfer.TransferId && x.Direction == "Debit").Select(x => x.Id).SingleAsync());
        await factory.ExecuteDbContextAsync(db => db.StatementEntriesReadModel.Where(x => x.Id == statementId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Amount, 19m)));
        ReconciliationRun broken;
        try
        {
            broken = await Run(admin.AccessToken);
            Assert.False(broken.Report.IsFullyReconciled);
            Assert.True(broken.Report.IsTrialBalanceBalanced);
            Assert.Contains(broken.Report.OperationDiscrepancies, x => x.OperationId == transfer.TransferId);
            Assert.NotEmpty(broken.UnresolvedDiscrepancies);
            Assert.Equal(before, await Counts());
        }
        finally
        {
            await factory.ExecuteDbContextAsync(db => db.StatementEntriesReadModel.Where(x => x.Id == statementId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Amount, 20m)));
        }
        var repaired = await Run(admin.AccessToken);
        Assert.True(repaired.Report.IsFullyReconciled);
        Assert.Empty(repaired.UnresolvedDiscrepancies);
        Assert.All(broken.UnresolvedDiscrepancies, key => Assert.Contains(key, repaired.ResolvedSincePreviousRun));
        using var get = await Send(HttpMethod.Get, $"/api/v1/ledger/reconciliation-runs/{broken.Id}", admin.AccessToken);
        var saved = (await get.Content.ReadFromJsonAsync<ReconciliationRun>())!;
        Assert.False(saved.Report.IsFullyReconciled);
        using var denied = await Send(HttpMethod.Get, $"/api/v1/ledger/reconciliation-runs/{broken.Id}", alice.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var error = await Assert.ThrowsAsync<PostgresException>(() => factory.ExecuteDbContextAsync(async db =>
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM reconciliation_runs WHERE id = {broken.Id}")));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    [Theory]
    [InlineData("0.001")]
    [InlineData("10.125")]
    [InlineData("10000000000000000")]
    public async Task Invalid_financial_precision_is_rejected_before_any_effect(string amount)
    {
        var (_, alice, source, _, _) = await Scenario();
        var before = await Counts();
        using var request = BankingApiClient.CreateRequest(HttpMethod.Post, "/api/v1/deposits", alice.AccessToken,
            Guid.NewGuid().ToString(), new { accountId = source, amount = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture) });
        using var response = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, await Counts());
    }

    [Fact]
    public async Task Configured_outbox_attempt_budget_quarantines_without_touching_finances()
    {
        var (admin, alice, _, _, _) = await Scenario();
        var id = Guid.NewGuid();
        await factory.ExecuteDbContextAsync(async db =>
        {
            db.OutboxMessages.Add(new OutboxMessageRecord { Id = id, Type = "Banking.Application.Messaging.IntegrationEvents.TransferCompletedIntegrationEvent", Payload = "{}", OccurredOn = DateTimeOffset.UtcNow.AddYears(-1) });
            await db.SaveChangesAsync();
            return 0;
        });
        var before = await Counts();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Banking.Infrastructure.Persistence.BankingDbContext>();
        var options = Options.Create(new OutboxDeliveryOptions { MaxAttempts = 1 });
        var claimed = await new OutboxMessageClaimer(db, options).ClaimNextAsync(default);
        Assert.Equal(id, claimed!.Id);
        Assert.True(await new OutboxMessageCompletion(db, options).MarkFailedAsync(id, claimed.LeaseToken!.Value, 1, "Injected outage", default));
        Assert.Equal(OutboxStatus.Failed, await db.OutboxMessages.Where(x => x.Id == id).Select(x => x.Status).SingleAsync());
        Assert.Equal(before, await Counts());

        // Customer cannot replay dead-letter outbox messages.
        using var forbiddenReplay = await Send(HttpMethod.Post, $"/api/v1/outbox/{id}/replay", alice.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenReplay.StatusCode);

        // Missing message returns 404 NotFound.
        using var missingReplay = await Send(HttpMethod.Post, $"/api/v1/outbox/{Guid.NewGuid()}/replay", admin.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, missingReplay.StatusCode);

        // Concurrent admin replays on the same Failed message: exactly one succeeds, the rest return 409 Conflict.
        var concurrentReplays = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            Send(HttpMethod.Post, $"/api/v1/outbox/{id}/replay", admin.AccessToken)));
        try
        {
            Assert.Equal(1, concurrentReplays.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(3, concurrentReplays.Count(r => r.StatusCode == HttpStatusCode.Conflict));
            var winner = concurrentReplays.Single(r => r.StatusCode == HttpStatusCode.OK);
            var replayed = (await winner.Content.ReadFromJsonAsync<DeliveryStatus>())!;
            Assert.Equal(id, replayed.MessageId);
            Assert.Equal(OutboxStatus.Pending, replayed.Status);
            Assert.Equal(0, replayed.Attempts);
            Assert.False(replayed.HasError);
        }
        finally
        {
            foreach (var r in concurrentReplays) r.Dispose();
        }

        // Internal replay metadata stored in jsonb headers must never leak through OperationHeaders.Read.
        var rawHeaders = await db.OutboxMessages.AsNoTracking().Where(x => x.Id == id).Select(x => x.Headers).SingleAsync();
        Assert.Contains("X-Replay-Count", rawHeaders, StringComparison.Ordinal);
        Assert.DoesNotContain("X-Replay-Count", OperationHeaders.Read(rawHeaders).Keys);

        // Exhaust the remaining manual replay budget (total cap = 3); a 4th replay must return 409 Conflict.
        for (var cycle = 2; cycle <= 3; cycle++)
        {
            await factory.ExecuteDbContextAsync(ctx => ctx.OutboxMessages.Where(x => x.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, OutboxStatus.Failed)));
            using var nextReplay = await Send(HttpMethod.Post, $"/api/v1/outbox/{id}/replay", admin.AccessToken);
            Assert.Equal(HttpStatusCode.OK, nextReplay.StatusCode);
        }

        await factory.ExecuteDbContextAsync(ctx => ctx.OutboxMessages.Where(x => x.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, OutboxStatus.Failed)));
        using var cappedReplay = await Send(HttpMethod.Post, $"/api/v1/outbox/{id}/replay", admin.AccessToken);
        Assert.Equal(HttpStatusCode.Conflict, cappedReplay.StatusCode);
        Assert.Equal(before, await Counts());
    }

    [Fact]
    public async Task Database_rejects_incorrect_reversal_links_and_mutation_of_committed_links()
    {
        var (admin, _, source, destination, transfer) = await Scenario();
        var bobId = await factory.ExecuteDbContextAsync(db => db.AccountsReadModel.Where(x => x.Id == destination).Select(x => x.OwnerUserId).SingleAsync());
        var bobEmail = await factory.ExecuteDbContextAsync(db => db.Users.Where(x => x.Id == bobId).Select(x => x.Email).SingleAsync());
        var bob = await api.LoginAsync(bobEmail);
        var wrong = await api.TransferAsync(bob.AccessToken, destination, source, 1m, Guid.NewGuid().ToString());
        var mismatch = await Assert.ThrowsAsync<PostgresException>(() => factory.ExecuteDbContextAsync(async db =>
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO transfer_reversals (original_transfer_id, compensating_transfer_id, reason, requested_by, correlation_id, created_at)
                VALUES ({transfer.TransferId}, {wrong.TransferId}, 'Mismatch test', {admin.UserId}, {Guid.NewGuid()}, {DateTimeOffset.UtcNow})
                """)));
        Assert.Equal(PostgresErrorCodes.CheckViolation, mismatch.SqlState);
        await api.DepositAsync(bob.AccessToken, destination, 1m, Guid.NewGuid().ToString());
        using var created = await Reverse(admin.AccessToken, transfer.TransferId, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var immutable = await Assert.ThrowsAsync<PostgresException>(() => factory.ExecuteDbContextAsync(async db =>
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM transfer_reversals WHERE original_transfer_id = {transfer.TransferId}")));
        Assert.Equal(PostgresErrorCodes.CheckViolation, immutable.SqlState);
        Assert.True((await api.GetLedgerReconciliationAsync(admin.AccessToken)).IsFullyReconciled);
    }

    private async Task<(AuthResponse Admin, AuthResponse Alice, Guid Source, Guid Destination, TransferResponse Transfer)> Scenario()
    {
        var admin = await CreateAdmin();
        var alice = await api.RegisterAsync();
        var bob = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(alice.AccessToken);
        var destination = await api.OpenAccountAsync(bob.AccessToken);
        await api.DepositAsync(alice.AccessToken, source.AccountId, 100m, Guid.NewGuid().ToString());
        var transfer = await api.TransferAsync(alice.AccessToken, source.AccountId, destination.AccountId, 20m, Guid.NewGuid().ToString());
        return (admin, alice, source.AccountId, destination.AccountId, transfer);
    }
    private async Task<AuthResponse> CreateAdmin()
    {
        var user = await api.RegisterAsync();
        await factory.ExecuteDbContextAsync(db => db.Users.Where(x => x.Id == user.UserId).ExecuteUpdateAsync(s => s.SetProperty(x => x.Role, UserRoles.Admin)));
        return await api.LoginAsync(user.Email);
    }
    private Task<HttpResponseMessage> Reverse(string token, Guid id, string key, string reason = "Customer correction") =>
        Send(HttpMethod.Post, $"/api/v1/transfers/{id}/reversal", token, key, new { reason });
    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, string? token, string? key = null, object? body = null)
    {
        using var request = BankingApiClient.CreateRequest(method, path, token, key, body);
        return await http.SendAsync(request);
    }
    private async Task<ReconciliationRun> Run(string token)
    {
        using var response = await Send(HttpMethod.Post, "/api/v1/ledger/reconciliation-runs", token);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ReconciliationRun>())!;
    }
    private Task<string> OriginalSnapshot(Guid id) => factory.ExecuteDbContextAsync(async db =>
    {
        var transfer = await db.TransfersReadModel.AsNoTracking().SingleAsync(x => x.Id == id);
        var journal = await db.JournalEntries.AsNoTracking().SingleAsync(x => x.OperationId == id && x.OperationType == "Transfer");
        var postings = await db.JournalPostings.AsNoTracking().Where(x => x.JournalEntryId == journal.Id).OrderBy(x => x.Id).ToArrayAsync();
        return System.Text.Json.JsonSerializer.Serialize(new { transfer, journal, postings });
    });
    private Task<(decimal, decimal)> Balances(Guid source, Guid destination) => factory.ExecuteDbContextAsync(async db =>
        (await db.AccountsReadModel.Where(x => x.Id == source).Select(x => x.Balance).SingleAsync(),
         await db.AccountsReadModel.Where(x => x.Id == destination).Select(x => x.Balance).SingleAsync()));
    private Task<(int, int, int, int, int)> Counts() => factory.ExecuteDbContextAsync(async db =>
        (await db.EventStore.CountAsync(), await db.JournalEntries.CountAsync(), await db.JournalPostings.CountAsync(),
         await db.OutboxMessages.CountAsync(), await db.IdempotencyRecords.CountAsync()));
}
