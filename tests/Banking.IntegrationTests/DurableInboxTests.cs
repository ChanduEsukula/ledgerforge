using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using Banking.Application.Messaging.IntegrationEvents;
using Banking.Application.Observability;
using Banking.Infrastructure.Inbox;
using Banking.Infrastructure.Persistence;
using Banking.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Banking.IntegrationTests;

[CollectionDefinition("Inbox")]
public sealed class InboxCollection : ICollectionFixture<BankingApiFactory>;

[Collection("Inbox")]
public sealed class DurableInboxTests(BankingApiFactory factory)
{
    [Fact]
    public async Task First_delivery_and_replays_commit_one_receipt_and_leave_finances_unchanged()
    {
        var setup = await SetupAsync();
        var before = await SnapshotAsync(setup.Message);
        Assert.Equal(InboxOutcome.Completed, await ProcessAsync(setup));
        Assert.Equal(InboxOutcome.Duplicate, await ProcessAsync(setup));
        Assert.Equal(before, await SnapshotAsync(setup.Message));
        await AssertCompletedAsync(setup, 1);
        // A different MessageId for the same logical event still produces only one receipt.
        var other = setup with { Envelope = setup.Envelope with { MessageId = Guid.NewGuid() } };
        Assert.Equal(InboxOutcome.Completed, await ProcessAsync(other));
        Assert.Equal(1, await ReceiptCountAsync(setup.Message.TransferId));
    }

    [Fact]
    public async Task Concurrent_duplicate_deliveries_have_one_owner_and_one_committed_receipt()
    {
        var setup = await SetupAsync();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            await start.Task;
            try { return (InboxOutcome?)await ProcessAsync(setup); }
            catch (InboxRetryableException) { return null; }
        }).ToArray();
        start.SetResult();
        var results = await Task.WhenAll(tasks);
        Assert.Equal(1, results.Count(result => result == InboxOutcome.Completed));
        Assert.Equal(InboxOutcome.Duplicate, await ProcessAsync(setup));
        await AssertCompletedAsync(setup, 1);
    }

    [Fact]
    public async Task Crash_before_commit_rolls_back_receipt_and_releases_lock_for_recovery()
    {
        var setup = await SetupAsync();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = new CancellationTokenSource();
        using (var scope = factory.Services.CreateScope())
        {
            var inbox = scope.ServiceProvider.GetRequiredService<DurableInbox>();
            var handler = scope.ServiceProvider.GetRequiredService<TransferAuditHandler>();
            var processing = inbox.ProcessAsync(setup.Envelope, async ct =>
            {
                await handler.VerifyAsync(setup.Message, setup.Envelope.MessageId, ct);
                reached.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }, cancel.Token);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal(0, await ReceiptCountAsync(setup.Message.TransferId));
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processing);
        }
        Assert.Equal(InboxStatus.Processing, (await InboxAsync(setup)).Status);
        await ExpireAsync(setup);
        Assert.Equal(InboxOutcome.Completed, await ProcessAsync(setup));
        await AssertCompletedAsync(setup, 2);
    }

    [Fact]
    public async Task Crash_after_claim_and_stale_owner_cannot_commit_after_reclaim()
    {
        var setup = await SetupAsync();
        InboxClaim first;
        using (var scope = factory.Services.CreateScope())
            first = (await scope.ServiceProvider.GetRequiredService<DurableInbox>().ClaimAsync(setup.Envelope, default))!;
        await ExpireAsync(setup);
        using var nextScope = factory.Services.CreateScope();
        var nextInbox = nextScope.ServiceProvider.GetRequiredService<DurableInbox>();
        var next = (await nextInbox.ClaimAsync(setup.Envelope, default))!;
        var staleEffectCalled = false;
        using (var staleScope = factory.Services.CreateScope())
        {
            await Assert.ThrowsAsync<InboxRetryableException>(() => staleScope.ServiceProvider.GetRequiredService<DurableInbox>()
                .ExecuteAsync(first, _ => { staleEffectCalled = true; return Task.CompletedTask; }, default));
        }
        Assert.False(staleEffectCalled);
        Assert.Equal(next.Token, (await InboxAsync(setup)).LeaseToken);
        var handler = nextScope.ServiceProvider.GetRequiredService<TransferAuditHandler>();
        await nextInbox.ExecuteAsync(next, ct => handler.VerifyAsync(setup.Message, setup.Envelope.MessageId, ct), default);
        await AssertCompletedAsync(setup, 2);
    }

    [Fact]
    public async Task Lease_expiry_during_work_rolls_back_all_local_effects()
    {
        var setup = await SetupAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var inbox = scope.ServiceProvider.GetRequiredService<DurableInbox>();
            var handler = scope.ServiceProvider.GetRequiredService<TransferAuditHandler>();
            var db = scope.ServiceProvider.GetRequiredService<BankingDbContext>();
            await Assert.ThrowsAsync<InboxRetryableException>(() => inbox.ProcessAsync(setup.Envelope, async ct =>
            {
                await handler.VerifyAsync(setup.Message, setup.Envelope.MessageId, ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE inbox_messages SET lease_expires_at = clock_timestamp() - INTERVAL '1 second'
                    WHERE consumer = {setup.Envelope.Consumer} AND message_id = {setup.Envelope.MessageId}
                    """, ct);
            }, default));
        }
        Assert.Equal(0, await ReceiptCountAsync(setup.Message.TransferId));
        Assert.Equal(InboxStatus.RetryableFailed, (await InboxAsync(setup)).Status);
        await ProcessAsync(setup);
        await AssertCompletedAsync(setup, 2);
    }

    [Fact]
    public async Task Actual_postgresql_statement_failure_is_observable_and_retryable()
    {
        var setup = await SetupAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var inbox = scope.ServiceProvider.GetRequiredService<DurableInbox>();
            var db = scope.ServiceProvider.GetRequiredService<BankingDbContext>();
            var error = await Assert.ThrowsAsync<InboxRetryableException>(() => inbox.ProcessAsync(setup.Envelope,
                ct => db.Database.ExecuteSqlRawAsync("DO $$ BEGIN RAISE EXCEPTION 'injected serialization failure' USING ERRCODE = '40001'; END $$;", ct), default));
            Assert.DoesNotContain("injected", error.Message);
        }
        Assert.Equal(InboxStatus.RetryableFailed, (await InboxAsync(setup)).Status);
        await ProcessAsync(setup);
        await AssertCompletedAsync(setup, 2);
    }

    [Fact]
    public async Task Permanent_failure_does_not_retry_or_modify_completed_financial_outcome()
    {
        var setup = await SetupAsync();
        var wrong = setup with { Message = setup.Message with { Amount = setup.Message.Amount + 1m } };
        wrong = wrong with { Envelope = wrong.Envelope with { PayloadSha256 = TransferAuditHandler.Fingerprint(wrong.Message) } };
        var before = await SnapshotAsync(setup.Message);
        await Assert.ThrowsAsync<InboxPermanentException>(() => ProcessAsync(wrong));
        var saved = await InboxAsync(wrong);
        Assert.Equal(InboxStatus.Failed, saved.Status);
        Assert.Equal("TransferOutcomeMismatch", saved.LastErrorCode);
        await Assert.ThrowsAsync<InboxPermanentException>(() => ProcessAsync(wrong));
        Assert.Equal(1, (await InboxAsync(wrong)).AttemptCount);
        Assert.Equal(0, await ReceiptCountAsync(setup.Message.TransferId));
        Assert.Equal(before, await SnapshotAsync(setup.Message));
    }

    [Fact]
    public async Task Conflicting_message_id_cannot_replace_original_fingerprint_or_receipt()
    {
        var setup = await SetupAsync();
        await ProcessAsync(setup);
        var saved = await InboxAsync(setup);
        var conflict = setup with { Envelope = setup.Envelope with { PayloadSha256 = new string('a', 64) } };
        await Assert.ThrowsAsync<InboxPermanentException>(() => ProcessAsync(conflict));
        var after = await InboxAsync(setup);
        Assert.Equal(saved.PayloadSha256, after.PayloadSha256);
        Assert.Equal(saved.CompletedAt, after.CompletedAt);
        Assert.Equal(InboxStatus.Completed, after.Status);
        Assert.Equal(1, await ReceiptCountAsync(setup.Message.TransferId));
    }

    [Fact]
    public async Task Retries_are_durably_bounded_and_cannot_be_reset_by_restart()
    {
        var setup = await SetupAsync();
        for (var attempt = 1; attempt <= DurableInbox.MaxAttempts; attempt++)
        {
            using var scope = factory.Services.CreateScope();
            var inbox = scope.ServiceProvider.GetRequiredService<DurableInbox>();
            Func<Task> action = () => inbox.ProcessAsync(setup.Envelope, _ => throw new IOException("synthetic private error"), default);
            if (attempt == DurableInbox.MaxAttempts)
                await Assert.ThrowsAsync<InboxPermanentException>(action);
            else
                await Assert.ThrowsAsync<InboxRetryableException>(action);
            Assert.Equal(attempt, (await InboxAsync(setup)).AttemptCount);
        }
        Assert.Equal(InboxStatus.Failed, (await InboxAsync(setup)).Status);
        await Assert.ThrowsAsync<InboxPermanentException>(() => ProcessAsync(setup));
        Assert.Equal(0, await ReceiptCountAsync(setup.Message.TransferId));
    }

    [Fact]
    public async Task Original_metadata_is_preserved_and_historical_missing_headers_are_accepted()
    {
        var setup = await SetupAsync();
        await ProcessAsync(setup);
        var saved = await InboxAsync(setup);
        Assert.Equal(setup.Envelope.OperationId, saved.OperationId);
        Assert.Equal(setup.Envelope.CorrelationId, saved.CorrelationId);
        Assert.Equal(setup.Envelope.CausationId, saved.CausationId);
        Assert.Equal(setup.Envelope.TraceParent, saved.TraceParent);
        await ProcessAsync(setup with { Envelope = setup.Envelope with { TraceParent = null, CorrelationId = Guid.NewGuid() } });
        Assert.Equal(saved.CorrelationId, (await InboxAsync(setup)).CorrelationId);
        var historical = await SetupAsync();
        await ProcessAsync(historical with { Envelope = historical.Envelope with { RequestId = null, TraceParent = null, CausationId = null } });
        Assert.Null((await InboxAsync(historical)).TraceParent);
    }

    [Fact]
    public async Task Retention_compacts_old_completed_deliveries_but_keeps_semantic_receipt()
    {
        var setup = await SetupAsync();
        await ProcessAsync(setup);
        var before = await SnapshotAsync(setup.Message);
        await factory.ExecuteDbContextAsync(db => db.InboxMessages
            .Where(i => i.Consumer == setup.Envelope.Consumer && i.MessageId == setup.Envelope.MessageId)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.CompletedAt, DateTimeOffset.UtcNow.AddDays(-91))));
        using (var scope = factory.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<DurableInbox>().PruneTerminalAsync(default));
        Assert.Equal(1, await ReceiptCountAsync(setup.Message.TransferId));
        await ProcessAsync(setup);
        await AssertCompletedAsync(setup, 1);
        Assert.Equal(before, await SnapshotAsync(setup.Message));
        using (var scope = factory.Services.CreateScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<DurableInbox>().PruneTerminalAsync(default));
    }

    [Fact]
    public async Task Repeated_crashes_after_claim_exhaust_durable_attempt_budget()
    {
        var setup = await SetupAsync();
        for (var attempt = 1; attempt <= DurableInbox.MaxAttempts; attempt++)
        {
            using var scope = factory.Services.CreateScope();
            var claim = await scope.ServiceProvider.GetRequiredService<DurableInbox>().ClaimAsync(setup.Envelope, default);
            Assert.Equal(attempt, claim!.AttemptCount);
            await ExpireAsync(setup);
        }
        await Assert.ThrowsAsync<InboxPermanentException>(() => ProcessAsync(setup));
        var saved = await InboxAsync(setup);
        Assert.Equal(InboxStatus.Failed, saved.Status);
        Assert.Equal("AttemptsExhausted", saved.LastErrorCode);
        Assert.Equal(0, await ReceiptCountAsync(setup.Message.TransferId));
    }

    [Fact]
    public async Task A_new_message_id_cannot_change_a_completed_operation_receipt()
    {
        var setup = await SetupAsync();
        await ProcessAsync(setup);
        var changedMessage = setup.Message with
        {
            OccurredOn = setup.Message.OccurredOn.AddTicks(
            setup.Message.OccurredOn.UtcTicks % TimeSpan.TicksPerMicrosecond == 0 ? 1 : -1)
        };
        var changed = setup with
        {
            Message = changedMessage,
            Envelope = setup.Envelope with { MessageId = Guid.NewGuid(), PayloadSha256 = TransferAuditHandler.Fingerprint(changedMessage) }
        };
        var error = await Assert.ThrowsAsync<InboxPermanentException>(() => ProcessAsync(changed));
        Assert.Equal("OperationIdentityConflict", error.Code);
        Assert.Equal(1, await ReceiptCountAsync(setup.Message.TransferId));
        await AssertCompletedAsync(setup, 1);
    }

    [Fact]
    public async Task Retention_bounds_terminal_failure_history_but_never_removes_active_claims()
    {
        var setup = await SetupAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var inbox = scope.ServiceProvider.GetRequiredService<DurableInbox>();
            await Assert.ThrowsAsync<InboxPermanentException>(() => inbox.ProcessAsync(setup.Envelope,
                _ => throw new InboxPermanentException("SyntheticPermanentFailure"), default));
        }
        await factory.ExecuteDbContextAsync(db => db.InboxMessages.Where(i => i.MessageId == setup.Envelope.MessageId)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.LastAttemptAt, DateTimeOffset.UtcNow.AddDays(-91))));
        var active = await SetupAsync();
        using var maintenance = factory.Services.CreateScope();
        var inboxMaintenance = maintenance.ServiceProvider.GetRequiredService<DurableInbox>();
        await inboxMaintenance.ClaimAsync(active.Envelope, default);
        Assert.Equal(1, await inboxMaintenance.PruneTerminalAsync(default));
        Assert.Equal(InboxStatus.Processing, (await InboxAsync(active)).Status);
        await ExpireAsync(active);
        await ProcessAsync(active);
        await AssertCompletedAsync(active, 2);
    }

    [Fact]
    public async Task Consumer_accepts_existing_api_maximum_description_length()
    {
        var setup = await SetupAsync(new string('x', 512));
        await ProcessAsync(setup);
        await AssertCompletedAsync(setup, 1);
    }

    [Theory]
    [InlineData("amount")]
    [InlineData("timestamp")]
    public async Task Audit_rejects_corrupt_journals_without_repairing_financial_state(string corruption)
    {
        var setup = await SetupAsync();
        await factory.ExecuteDbContextAsync(async db =>
        {
            // Privileged fixture-only corruption: normal roles are blocked by immutable-ledger triggers.
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SET LOCAL session_replication_role = 'replica';");
            var journal = await db.JournalEntries.SingleAsync(j => j.OperationId == setup.Message.TransferId);
            if (corruption == "timestamp")
                await db.JournalEntries.Where(j => j.Id == journal.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(j => j.OccurredOn, journal.OccurredOn.AddDays(1)));
            else
                await db.JournalPostings.Where(p => p.JournalEntryId == journal.Id && p.Direction == "Debit")
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.AmountMinorUnits, p => p.AmountMinorUnits + 1));
            await tx.CommitAsync();
            return 0;
        });
        var before = await SnapshotAsync(setup.Message);
        await Assert.ThrowsAsync<InboxPermanentException>(() => ProcessAsync(setup));
        Assert.Equal(InboxStatus.Failed, (await InboxAsync(setup)).Status);
        Assert.Equal(0, await ReceiptCountAsync(setup.Message.TransferId));
        Assert.Equal(before, await SnapshotAsync(setup.Message));
    }

    [Fact]
    public async Task Pre_ledger_transfer_exhausts_retries_without_fabricating_a_journal()
    {
        var setup = await SetupAsync();
        // Reproduce the historical shape: committed transfer projection/events, no journal.
        await factory.ExecuteDbContextAsync(async db =>
        {
            // Seed a pre-ledger fixture using a transaction-local privileged bypass; the
            // consumer runs later with all existing immutable-ledger triggers enabled.
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SET LOCAL session_replication_role = 'replica';");
            var journals = db.JournalEntries.Where(j => j.OperationId == setup.Message.TransferId);
            await db.JournalPostings.Where(p => journals.Any(j => j.Id == p.JournalEntryId)).ExecuteDeleteAsync();
            await journals.ExecuteDeleteAsync();
            await tx.CommitAsync();
            return 0;
        });
        var before = await SnapshotAsync(setup.Message);
        for (var attempt = 1; attempt <= DurableInbox.MaxAttempts; attempt++)
        {
            if (attempt == DurableInbox.MaxAttempts)
                Assert.Equal("CommittedTransferUnavailable", (await Assert.ThrowsAsync<InboxPermanentException>(() => ProcessAsync(setup))).Code);
            else
                Assert.Equal("CommittedTransferUnavailable", (await Assert.ThrowsAsync<InboxRetryableException>(() => ProcessAsync(setup))).Code);
        }
        Assert.Equal(InboxStatus.Failed, (await InboxAsync(setup)).Status);
        Assert.Equal(0, await ReceiptCountAsync(setup.Message.TransferId));
        Assert.Equal(before, await SnapshotAsync(setup.Message));
    }

    [Fact]
    public async Task Concurrent_new_message_ids_for_one_transfer_commit_one_semantic_receipt()
    {
        var setup = await SetupAsync();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var copies = Enumerable.Range(0, 8).Select(_ => setup with
        { Envelope = setup.Envelope with { MessageId = Guid.NewGuid() } }).ToArray();
        var tasks = copies.Select(async copy => { await start.Task; return await ProcessAsync(copy); }).ToArray();
        start.SetResult();
        Assert.All(await Task.WhenAll(tasks), outcome => Assert.Equal(InboxOutcome.Completed, outcome));
        Assert.Equal(1, await ReceiptCountAsync(setup.Message.TransferId));
        foreach (var copy in copies) await AssertCompletedAsync(copy, 1);
    }

    [Fact]
    public async Task Expired_delivery_history_cannot_replace_permanent_receipt_with_conflicting_payload()
    {
        var setup = await SetupAsync();
        await ProcessAsync(setup);
        await factory.ExecuteDbContextAsync(db => db.InboxMessages.Where(i => i.MessageId == setup.Envelope.MessageId)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.CompletedAt, DateTimeOffset.UtcNow.AddDays(-91))));
        using (var scope = factory.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<DurableInbox>().PruneTerminalAsync(default));
        var changedMessage = setup.Message with
        {
            OccurredOn = setup.Message.OccurredOn.AddTicks(
            setup.Message.OccurredOn.UtcTicks % TimeSpan.TicksPerMicrosecond == 0 ? 1 : -1)
        };
        var changed = setup with
        {
            Message = changedMessage,
            Envelope = setup.Envelope with
            { PayloadSha256 = TransferAuditHandler.Fingerprint(changedMessage) }
        };
        Assert.Equal("OperationIdentityConflict", (await Assert.ThrowsAsync<InboxPermanentException>(() => ProcessAsync(changed))).Code);
        Assert.Equal(1, await ReceiptCountAsync(setup.Message.TransferId));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task A_committed_outcome_is_reconciled_when_commit_confirmation_fails(int finalAttempt)
    {
        var setup = await SetupAsync();
        for (var attempt = 1; attempt < finalAttempt; attempt++)
        {
            using var previous = factory.Services.CreateScope();
            await Assert.ThrowsAsync<InboxRetryableException>(() => previous.ServiceProvider.GetRequiredService<DurableInbox>()
                .ProcessAsync(setup.Envelope, _ => throw new IOException("injected pre-commit failure"), default));
        }
        var fault = new CommitConfirmationFault();
        using var provider = PersistenceTestScope.CreateProvider(factory, fault);
        using var scope = provider.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<TransferAuditHandler>();
        var outcome = await scope.ServiceProvider.GetRequiredService<DurableInbox>().ProcessAsync(setup.Envelope, async ct =>
        {
            await handler.VerifyAsync(setup.Message, setup.Envelope.MessageId, ct);
            fault.Armed = true;
        }, default);
        Assert.True(fault.Triggered);
        Assert.Equal(InboxOutcome.Completed, outcome);
        await AssertCompletedAsync(setup, finalAttempt);
        Assert.Equal(InboxOutcome.Duplicate, await ProcessAsync(setup));
    }

    private sealed class CommitConfirmationFault : DbTransactionInterceptor
    {
        public bool Armed { get; set; }
        public bool Triggered { get; private set; }
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Armed && !Triggered)
            {
                Triggered = true;
                throw new IOException("injected lost commit confirmation after actual PostgreSQL commit");
            }
            return Task.CompletedTask;
        }
    }

    private async Task AssertCompletedAsync(Setup setup, int attempts)
    {
        var saved = await InboxAsync(setup);
        Assert.Equal(InboxStatus.Completed, saved.Status);
        Assert.Equal(attempts, saved.AttemptCount);
        Assert.NotNull(saved.CompletedAt);
        Assert.Null(saved.LeaseToken);
        Assert.Null(saved.LeaseExpiresAt);
        Assert.Null(saved.LastErrorCode);
        Assert.Equal(1, await ReceiptCountAsync(setup.Message.TransferId));
    }

    private Task<InboxOutcome> ProcessAsync(Setup setup) => ProcessInScopeAsync(setup);

    private async Task<InboxOutcome> ProcessInScopeAsync(Setup setup)
    {
        using var scope = factory.Services.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<TransferAuditHandler>();
        return await scope.ServiceProvider.GetRequiredService<DurableInbox>().ProcessAsync(setup.Envelope,
            ct => handler.VerifyAsync(setup.Message, setup.Envelope.MessageId, ct), default);
    }

    private async Task<Setup> SetupAsync(string description = "integration transfer")
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var destination = await api.OpenAccountAsync(user.AccessToken);
        await api.DepositAsync(user.AccessToken, source.AccountId, 100m, Guid.NewGuid().ToString());
        var transfer = await api.TransferAsync(user.AccessToken, source.AccountId, destination.AccountId, 40m, Guid.NewGuid().ToString(), description);
        var messages = await factory.ExecuteDbContextAsync(db => db.OutboxMessages.AsNoTracking()
            .Where(m => m.Type.StartsWith(typeof(TransferCompletedIntegrationEvent).FullName!)).ToArrayAsync());
        var row = messages.Single(m => JsonSerializer.Deserialize<TransferCompletedIntegrationEvent>(m.Payload,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!.TransferId == transfer.TransferId);
        var message = JsonSerializer.Deserialize<TransferCompletedIntegrationEvent>(row.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var headers = OperationHeaders.Read(row.Headers);
        return new Setup(message, new InboxEnvelope(TransferAuditHandler.ConsumerName, row.Id, TransferAuditHandler.Fingerprint(message),
            transfer.TransferId, row.CorrelationId, OperationContext.ParseIdentifier(headers.GetValueOrDefault("X-Causation-ID")),
            OperationContext.ParseIdentifier(headers.GetValueOrDefault("X-Request-ID")), headers.GetValueOrDefault("traceparent")));
    }

    private Task<InboxMessageRecord> InboxAsync(Setup setup) => factory.ExecuteDbContextAsync(db => db.InboxMessages.AsNoTracking()
        .SingleAsync(r => r.Consumer == setup.Envelope.Consumer && r.MessageId == setup.Envelope.MessageId));

    private Task<int> ReceiptCountAsync(Guid operation) => factory.ExecuteDbContextAsync(db => db.TransferAuditReceipts.CountAsync(r => r.TransferId == operation));

    private Task ExpireAsync(Setup setup) => factory.ExecuteDbContextAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"""
        UPDATE inbox_messages SET lease_expires_at = clock_timestamp() - INTERVAL '1 minute'
        WHERE consumer = {setup.Envelope.Consumer} AND message_id = {setup.Envelope.MessageId}
        """));

    private Task<string> SnapshotAsync(TransferCompletedIntegrationEvent message) => factory.ExecuteDbContextAsync(async db =>
    {
        var ids = new[] { message.SourceAccountId, message.DestinationAccountId };
        var balances = await db.AccountsReadModel.Where(a => ids.Contains(a.Id)).OrderBy(a => a.Id).Select(a => a.Balance).ToArrayAsync();
        var events = await db.EventStore.CountAsync(e => ids.Contains(e.AggregateId));
        var journals = await db.JournalEntries.AsNoTracking().Where(j => j.OperationId == message.TransferId).OrderBy(j => j.Id).ToArrayAsync();
        var postings = await db.JournalPostings.AsNoTracking().Where(p => db.JournalEntries.Any(j => j.Id == p.JournalEntryId && j.OperationId == message.TransferId)).OrderBy(p => p.Id).ToArrayAsync();
        return JsonSerializer.Serialize(new { balances, events, journals, postings });
    });

    private sealed record Setup(TransferCompletedIntegrationEvent Message, InboxEnvelope Envelope);
}
