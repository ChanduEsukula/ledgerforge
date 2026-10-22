using Banking.Application.Abstractions.Persistence;
using Banking.Application.Accounts;
using Banking.Application.Auth;
using Banking.Application.Deposits;
using Banking.Domain.Accounts;
using Banking.Domain.ValueObjects;
using Banking.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class AccountAtomicityTests(BankingApiFactory factory)
{
    [Fact]
    public async Task should_rollback_open_event_when_projection_save_fails()
    {
        var owner = Guid.NewGuid();
        await using var provider = PersistenceTestScope.CreateProvider(factory, new ProjectionSaveInterceptor(fail: true));
        await using var scope = provider.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IAccountService>();

        await Assert.ThrowsAsync<InjectedPersistenceFailureException>(() =>
            service.OpenAsync(new OpenAccountCommand(owner, UserRoles.Customer)));

        var events = await factory.ExecuteDbContextAsync(db => db.EventStore.CountAsync(e => e.UserId == owner));
        var projections = await factory.ExecuteDbContextAsync(db => db.AccountsReadModel.CountAsync(a => a.OwnerUserId == owner));
        Assert.Equal(0, events);
        Assert.Equal(0, projections);
    }

    [Fact]
    public async Task should_rollback_status_event_when_projection_save_fails()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var owner = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(owner.AccessToken);
        await using var provider = PersistenceTestScope.CreateProvider(factory, new ProjectionSaveInterceptor(fail: true));
        await using var scope = provider.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IAccountService>();

        await Assert.ThrowsAsync<InjectedPersistenceFailureException>(() =>
            service.DeactivateAsync(new DeactivateAccountCommand(account.AccountId, Guid.NewGuid(), UserRoles.Admin)));

        var events = await factory.ExecuteDbContextAsync(db => db.EventStore.CountAsync(e => e.AggregateId == account.AccountId));
        var projection = await factory.ExecuteDbContextAsync(db => db.AccountsReadModel.AsNoTracking().SingleAsync(a => a.Id == account.AccountId));
        Assert.Equal(account.Version, events);
        Assert.Equal("Active", projection.Status);
        Assert.Equal(account.Version, projection.Version);
    }

    [Fact]
    public async Task should_not_expose_status_event_before_projection_commit()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var owner = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(owner.AccessToken);
        var barrier = new ProjectionSaveInterceptor(fail: false);
        await using var provider = PersistenceTestScope.CreateProvider(factory, barrier);
        await using var scope = provider.CreateAsyncScope();
        var operation = scope.ServiceProvider.GetRequiredService<IAccountService>()
            .DeactivateAsync(new DeactivateAccountCommand(account.AccountId, Guid.NewGuid(), UserRoles.Admin));
        try
        {
            await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var events = await factory.ExecuteDbContextAsync(db => db.EventStore.CountAsync(e => e.AggregateId == account.AccountId));
            Assert.Equal(account.Version, events);
        }
        finally
        {
            barrier.Release.TrySetResult();
            await operation;
        }

        var committedEvents = await factory.ExecuteDbContextAsync(db => db.EventStore.CountAsync(e => e.AggregateId == account.AccountId));
        var projection = await factory.ExecuteDbContextAsync(db => db.AccountsReadModel.AsNoTracking().SingleAsync(a => a.Id == account.AccountId));
        Assert.Equal(account.Version + 1, committedEvents);
        Assert.Equal(committedEvents, projection.Version);
        Assert.Equal("Inactive", projection.Status);
    }

    [Fact]
    public async Task should_serialize_activation_and_deposit_without_overwriting_balance()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var owner = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(owner.AccessToken);
        await using (var setup = factory.Services.CreateAsyncScope())
        {
            await setup.ServiceProvider.GetRequiredService<IAccountService>()
                .DeactivateAsync(new DeactivateAccountCommand(account.AccountId, Guid.NewGuid(), UserRoles.Admin));
        }

        var barrier = new ProjectionSaveInterceptor(fail: false);
        await using var statusProvider = PersistenceTestScope.CreateProvider(factory, barrier);
        await using var statusScope = statusProvider.CreateAsyncScope();
        var activation = statusScope.ServiceProvider.GetRequiredService<IAccountService>()
            .ActivateAsync(new ActivateAccountCommand(account.AccountId, Guid.NewGuid(), UserRoles.Admin));
        var observer = new AccountQueryObserver();
        await using var moneyProvider = PersistenceTestScope.CreateProvider(factory, observer);
        await using var moneyScope = moneyProvider.CreateAsyncScope();
        Task<Banking.Application.Deposits.DepositResponse>? deposit = null;
        try
        {
            await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            deposit = moneyScope.ServiceProvider.GetRequiredService<IDepositService>().DepositAsync(
                new DepositMoneyCommand(account.AccountId, 25m, "concurrent activation", Guid.NewGuid().ToString(), owner.UserId, UserRoles.Customer));
            var sql = await observer.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Contains("FOR UPDATE", sql);
            Assert.False(deposit.IsCompleted);
        }
        finally
        {
            barrier.Release.TrySetResult();
            await activation.WaitAsync(TimeSpan.FromSeconds(10));
            if (deposit is not null)
            {
                await deposit.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }

        var projection = await factory.ExecuteDbContextAsync(db => db.AccountsReadModel.AsNoTracking().SingleAsync(a => a.Id == account.AccountId));
        Assert.Equal(25m, projection.Balance);
        Assert.Equal("Active", projection.Status);
        await AssertReplayMatchesAsync(account.AccountId);
    }

    [Fact]
    public async Task should_conserve_funds_during_opposing_transfers()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var owner = await api.RegisterAsync();
        var first = await api.OpenAccountAsync(owner.AccessToken);
        var second = await api.OpenAccountAsync(owner.AccessToken);
        await api.DepositAsync(owner.AccessToken, first.AccountId, 100m, Guid.NewGuid().ToString());
        await api.DepositAsync(owner.AccessToken, second.AccountId, 100m, Guid.NewGuid().ToString());

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 8).Select(async i =>
        {
            await start.Task;
            return await api.TransferAsync(owner.AccessToken,
                i % 2 == 0 ? first.AccountId : second.AccountId,
                i % 2 == 0 ? second.AccountId : first.AccountId, 1m, Guid.NewGuid().ToString());
        }).ToArray();
        start.SetResult();
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(20));

        var balances = await factory.ExecuteDbContextAsync(db => db.AccountsReadModel.AsNoTracking()
            .Where(a => a.Id == first.AccountId || a.Id == second.AccountId).Select(a => a.Balance).ToArrayAsync());
        Assert.Equal(200m, balances.Sum());
        Assert.All(balances, balance => Assert.Equal(100m, balance));
        await AssertReplayMatchesAsync(first.AccountId);
        await AssertReplayMatchesAsync(second.AccountId);
    }

    private async Task AssertReplayMatchesAsync(Guid id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var stream = await scope.ServiceProvider.GetRequiredService<IEventStore>().LoadAsync(new AccountId(id));
        var replay = Account.Rehydrate(stream.Select(envelope => envelope.Event));
        var projection = await factory.ExecuteDbContextAsync(db => db.AccountsReadModel.AsNoTracking().SingleAsync(a => a.Id == id));
        var ledgerAccount = await factory.ExecuteDbContextAsync(db => db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == id));
        var postings = await factory.ExecuteDbContextAsync(db => db.JournalPostings.AsNoTracking()
            .Where(jp => jp.LedgerAccountId == ledgerAccount.Id).ToArrayAsync());
        var netLiabilityMinorUnits = postings.Sum(p => p.Direction == "Credit" ? p.AmountMinorUnits : -p.AmountMinorUnits);
        Assert.Equal(replay.Balance.Amount, projection.Balance);
        Assert.Equal(replay.Version, projection.Version);
        Assert.Equal(replay.Status.ToString(), projection.Status);
        Assert.Equal(projection.Balance, netLiabilityMinorUnits / 100m);
    }
}
