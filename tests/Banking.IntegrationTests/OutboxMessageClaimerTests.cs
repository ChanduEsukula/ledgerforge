using Banking.Infrastructure.Outbox;
using Banking.Infrastructure.Persistence;
using Banking.IntegrationTests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Banking.IntegrationTests;

[Collection(OutboxTestCollection.Name)]
public sealed class OutboxMessageClaimerTests(BankingApiFactory factory)
    : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        await factory.ExecuteDbContextAsync(async context =>
        {
            await context.OutboxMessages
                .Where(message => message.Type == "LedgerForge.TestEvent")
                .ExecuteDeleteAsync();

            return true;
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task should_claim_pending_message_and_assign_lease()
    {
        var messageId = await CreateTestMessageAsync();

        using var scope = factory.Services.CreateScope();

        var dbContext = scope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        var claimer = new OutboxMessageClaimer(dbContext);

        var claimed = await claimer.ClaimNextAsync(
            CancellationToken.None);

        claimed.Should().NotBeNull();
        claimed!.Id.Should().Be(messageId);
        claimed.Status.Should().Be(OutboxStatus.Processing);
        claimed.LeaseToken.Should().NotBeNull();
        claimed.LeaseExpiresAt.Should().BeAfter(DateTimeOffset.UtcNow);
        claimed.RetryCount.Should().Be(1);
    }

    [Fact]
    public async Task should_not_claim_message_with_active_lease()
    {
        var messageId = await CreateTestMessageAsync();

        using var firstScope = factory.Services.CreateScope();

        var firstContext = firstScope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        var firstClaimer = new OutboxMessageClaimer(firstContext);

        var firstClaim = await firstClaimer.ClaimNextAsync(
            CancellationToken.None);

        firstClaim.Should().NotBeNull();
        firstClaim!.Id.Should().Be(messageId);

        using var secondScope = factory.Services.CreateScope();

        var secondContext = secondScope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        var secondClaimer = new OutboxMessageClaimer(secondContext);

        var secondClaim = await secondClaimer.ClaimNextAsync(
            CancellationToken.None);

        secondClaim.Should().BeNull();
    }

    [Fact]
    public async Task should_reclaim_message_after_lease_expires()
    {
        var messageId = await CreateTestMessageAsync();

        using var firstScope = factory.Services.CreateScope();

        var firstContext = firstScope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        var firstClaimer = new OutboxMessageClaimer(firstContext);

        var firstClaim = await firstClaimer.ClaimNextAsync(
            CancellationToken.None);

        firstClaim.Should().NotBeNull();
        firstClaim!.Id.Should().Be(messageId);

        var originalLeaseToken = firstClaim.LeaseToken;

        // Simulate the first worker's lease expiring.
        await factory.ExecuteDbContextAsync(async context =>
        {
            await context.OutboxMessages
                .Where(message => message.Id == messageId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        message => message.LeaseExpiresAt,
                        DateTimeOffset.UtcNow.AddMinutes(-1)));

            return true;
        });

        using var secondScope = factory.Services.CreateScope();

        var secondContext = secondScope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        var secondClaimer = new OutboxMessageClaimer(secondContext);

        var secondClaim = await secondClaimer.ClaimNextAsync(
            CancellationToken.None);

        secondClaim.Should().NotBeNull();
        secondClaim!.Id.Should().Be(messageId);
        secondClaim.LeaseToken.Should().NotBeNull();
        secondClaim.LeaseToken!.Value.Should()
            .NotBe(originalLeaseToken!.Value);
        secondClaim.RetryCount.Should().Be(2);
    }

    [Fact]
    public async Task should_reject_completion_from_old_lease_owner()
    {
        var messageId = await CreateTestMessageAsync();

        using var firstScope = factory.Services.CreateScope();

        var firstContext = firstScope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        var firstClaimer = new OutboxMessageClaimer(firstContext);

        var firstClaim = await firstClaimer.ClaimNextAsync(
            CancellationToken.None);

        firstClaim.Should().NotBeNull();
        firstClaim!.Id.Should().Be(messageId);

        var oldLeaseToken = firstClaim.LeaseToken!.Value;

        // Simulate Worker A's lease expiring.
        await factory.ExecuteDbContextAsync(async context =>
        {
            await context.OutboxMessages
                .Where(message => message.Id == messageId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        message => message.LeaseExpiresAt,
                        DateTimeOffset.UtcNow.AddMinutes(-1)));

            return true;
        });

        // Worker B reclaims the message.
        using var secondScope = factory.Services.CreateScope();

        var secondContext = secondScope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        var secondClaimer = new OutboxMessageClaimer(secondContext);

        var secondClaim = await secondClaimer.ClaimNextAsync(
            CancellationToken.None);

        secondClaim.Should().NotBeNull();
        secondClaim!.Id.Should().Be(messageId);

        // Worker A tries to complete the message using its old token.
        var completion = new OutboxMessageCompletion(firstContext);

        var completed = await completion.MarkProcessedAsync(
            messageId,
            oldLeaseToken,
            CancellationToken.None);

        completed.Should().BeFalse();

        // Worker B must still own the message.
        var saved = await factory.ExecuteDbContextAsync(context =>
            context.OutboxMessages
                .AsNoTracking()
                .SingleAsync(message => message.Id == messageId));

        saved.Status.Should().Be(OutboxStatus.Processing);
        saved.LeaseToken.Should().Be(secondClaim.LeaseToken);
    }

    [Fact]
    public async Task should_reject_failure_from_old_lease_owner()
    {
        var messageId = await CreateTestMessageAsync();

        using var firstScope = factory.Services.CreateScope();

        var firstContext = firstScope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        var firstClaimer = new OutboxMessageClaimer(firstContext);

        var firstClaim = await firstClaimer.ClaimNextAsync(
            CancellationToken.None);

        firstClaim.Should().NotBeNull();
        firstClaim!.Id.Should().Be(messageId);

        var oldLeaseToken = firstClaim.LeaseToken!.Value;

        // Simulate Worker A's lease expiring.
        await factory.ExecuteDbContextAsync(async context =>
        {
            await context.OutboxMessages
                .Where(message => message.Id == messageId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        message => message.LeaseExpiresAt,
                        DateTimeOffset.UtcNow.AddMinutes(-1)));

            return true;
        });

        // Worker B reclaims the message.
        using var secondScope = factory.Services.CreateScope();

        var secondContext = secondScope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        var secondClaimer = new OutboxMessageClaimer(secondContext);

        var secondClaim = await secondClaimer.ClaimNextAsync(
            CancellationToken.None);

        secondClaim.Should().NotBeNull();
        secondClaim!.Id.Should().Be(messageId);

        // Worker A attempts to mark the message as failed.
        var completion = new OutboxMessageCompletion(firstContext);

        var updated = await completion.MarkFailedAsync(
            messageId,
            oldLeaseToken,
            firstClaim.RetryCount,
            "Simulated publishing failure",
            CancellationToken.None);

        updated.Should().BeFalse();

        // Worker B's lease must remain unchanged.
        var saved = await factory.ExecuteDbContextAsync(context =>
            context.OutboxMessages
                .AsNoTracking()
                .SingleAsync(message => message.Id == messageId));

        saved.Status.Should().Be(OutboxStatus.Processing);
        saved.LeaseToken.Should().Be(secondClaim.LeaseToken);
    }

    [Fact]
    public async Task should_recover_legacy_processing_message_without_lease()
    {
        var messageId = await CreateTestMessageAsync();

        // Simulate a message left in Processing before leases existed.
        await factory.ExecuteDbContextAsync(async context =>
        {
            await context.OutboxMessages
                .Where(message => message.Id == messageId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        message => message.Status,
                        OutboxStatus.Processing)
                    .SetProperty(
                        message => message.LeaseToken,
                        (Guid?)null)
                    .SetProperty(
                        message => message.LeaseExpiresAt,
                        (DateTimeOffset?)null));

            return true;
        });

        using var scope = factory.Services.CreateScope();

        var dbContext = scope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        var claimer = new OutboxMessageClaimer(dbContext);

        var claimed = await claimer.ClaimNextAsync(
            CancellationToken.None);

        claimed.Should().NotBeNull();
        claimed!.Id.Should().Be(messageId);
        claimed.Status.Should().Be(OutboxStatus.Processing);
        claimed.LeaseToken.Should().NotBeNull();
        claimed.LeaseExpiresAt.Should().BeAfter(DateTimeOffset.UtcNow);
        claimed.RetryCount.Should().Be(1);
    }

    [Fact]
    public async Task should_mark_exhausted_pending_message_as_failed()
    {
        var messageId = await CreateTestMessageAsync();

        // Simulate a legacy Pending message that exhausted its retries.
        await factory.ExecuteDbContextAsync(async context =>
        {
            await context.OutboxMessages
                .Where(message => message.Id == messageId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        message => message.RetryCount,
                        5));

            return true;
        });

        using var scope = factory.Services.CreateScope();

        var dbContext = scope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        var claimer = new OutboxMessageClaimer(dbContext);

        var claimed = await claimer.ClaimNextAsync(
            CancellationToken.None);

        claimed.Should().BeNull();

        var saved = await factory.ExecuteDbContextAsync(context =>
            context.OutboxMessages
                .AsNoTracking()
                .SingleAsync(message => message.Id == messageId));

        saved.Status.Should().Be(OutboxStatus.Failed);
        saved.RetryCount.Should().Be(5);
        saved.LeaseToken.Should().BeNull();
        saved.LeaseExpiresAt.Should().BeNull();
        saved.NextAttemptAt.Should().BeNull();
    }

    [Fact]
    public async Task should_mark_expired_fifth_attempt_as_failed()
    {
        var messageId = await CreateTestMessageAsync();

        // Simulate a worker crashing during its fifth attempt.
        await factory.ExecuteDbContextAsync(async context =>
        {
            await context.OutboxMessages
                .Where(message => message.Id == messageId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        message => message.Status,
                        OutboxStatus.Processing)
                    .SetProperty(
                        message => message.RetryCount,
                        5)
                    .SetProperty(
                        message => message.LeaseToken,
                        Guid.NewGuid())
                    .SetProperty(
                        message => message.LeaseExpiresAt,
                        DateTimeOffset.UtcNow.AddMinutes(-1)));

            return true;
        });

        using var scope = factory.Services.CreateScope();

        var dbContext = scope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        var claimer = new OutboxMessageClaimer(dbContext);

        var claimed = await claimer.ClaimNextAsync(
            CancellationToken.None);

        claimed.Should().BeNull();

        var saved = await factory.ExecuteDbContextAsync(context =>
            context.OutboxMessages
                .AsNoTracking()
                .SingleAsync(message => message.Id == messageId));

        saved.Status.Should().Be(OutboxStatus.Failed);
        saved.RetryCount.Should().Be(5);
        saved.LeaseToken.Should().BeNull();
        saved.LeaseExpiresAt.Should().BeNull();
        saved.NextAttemptAt.Should().BeNull();
    }

    private async Task<Guid> CreateTestMessageAsync()
    {
        var messageId = Guid.NewGuid();

        await factory.ExecuteDbContextAsync(async context =>
        {
            context.OutboxMessages.Add(new OutboxMessageRecord
            {
                Id = messageId,
                Type = "LedgerForge.TestEvent",
                Payload = "{}",
                Headers = "{}",
                OccurredOn = DateTimeOffset.UtcNow,
                CorrelationId = Guid.NewGuid(),
                Status = OutboxStatus.Pending,
                RetryCount = 0
            });

            await context.SaveChangesAsync();

            return true;
        });

        return messageId;
    }
}
