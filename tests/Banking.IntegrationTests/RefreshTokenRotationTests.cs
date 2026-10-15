using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Banking.Api.Controllers;
using Banking.Application.Auth;
using Banking.Infrastructure.Auth;
using Banking.Infrastructure.Persistence;
using Banking.IntegrationTests.Support;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit.Abstractions;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class RefreshTokenRotationTests(BankingApiFactory factory, ITestOutputHelper output)
{
    [Fact]
    public async Task should_allow_only_one_concurrent_refresh_to_consume_token()
    {
        using var setupClient = factory.CreateClient();
        var registered = await new BankingApiClient(setupClient).RegisterAsync();
        var barrier = new RefreshReadBarrier();
        using var concurrentFactory = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddScoped(_ =>
                new DbContextOptionsBuilder<BankingDbContext>()
                    .UseNpgsql(factory.PostgresConnectionString)
                    .AddInterceptors(barrier)
                    .Options)));
        using var client = concurrentFactory.CreateClient();

        // Both SELECTs must have reached PostgreSQL before either request can continue.
        // This forces the vulnerable read-active/read-active interleaving without sleeps.
        var responses = await Task.WhenAll(
            client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = registered.RefreshToken }),
            client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = registered.RefreshToken }))
            .WaitAsync(TimeSpan.FromSeconds(20));
        try
        {
            var tokens = await factory.ExecuteDbContextAsync(db => db.RefreshTokens.AsNoTracking()
                .Where(token => token.UserId == registered.UserId).ToArrayAsync());
            output.WriteLine("Refresh outcomes: {0} OK, {1} Unauthorized; stored tokens: {2}, unrevoked: {3}.",
                responses.Count(response => response.StatusCode == HttpStatusCode.OK),
                responses.Count(response => response.StatusCode == HttpStatusCode.Unauthorized),
                tokens.Length, tokens.Count(token => token.RevokedOn is null));

            Assert.True(barrier.Synchronized, "Both refresh reads must reach the database barrier.");
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Unauthorized));
            Assert.Equal(2, tokens.Length);
            Assert.Single(tokens, token => token.RevokedOn is null);

            var winner = await BankingApiClient.ReadAsync<AuthResponse>(
                responses.Single(response => response.StatusCode == HttpStatusCode.OK));
            Assert.Equal(registered.UserId, winner.UserId);
            var original = Assert.Single(tokens, token => token.TokenHash == Hash(registered.RefreshToken));
            var successorHash = Hash(winner.RefreshToken);
            Assert.NotNull(original.RevokedOn);
            Assert.Equal(successorHash, original.ReplacedByTokenHash);
            Assert.Null(Assert.Single(tokens, token => token.TokenHash == successorHash).RevokedOn);
            // The winning successor remains usable through the normal HTTP refresh flow.
            using var successor = await client.PostAsJsonAsync("/api/v1/auth/refresh",
                new { refreshToken = winner.RefreshToken });
            Assert.Equal(HttpStatusCode.OK, successor.StatusCode);
            using var replay = await client.PostAsJsonAsync("/api/v1/auth/refresh",
                new { refreshToken = registered.RefreshToken });
            Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task should_rollback_consumption_when_successor_save_fails(bool afterSave)
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var registered = await api.RegisterAsync();
        await using (var provider = PersistenceTestScope.CreateProvider(factory, new SuccessorSaveFailure(afterSave)))
        await using (var scope = provider.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IAuthService>();
            await Assert.ThrowsAsync<InjectedPersistenceFailureException>(() =>
                service.RefreshAsync(new RefreshTokenRequest(registered.RefreshToken)));
        }

        var tokens = await factory.ExecuteDbContextAsync(db => db.RefreshTokens.AsNoTracking()
            .Where(token => token.UserId == registered.UserId).ToArrayAsync());
        var original = Assert.Single(tokens);
        Assert.Null(original.RevokedOn);
        Assert.Null(original.ReplacedByTokenHash);
        Assert.Equal(Hash(registered.RefreshToken), original.TokenHash);

        // Rolling back must leave the original token usable, without an orphan successor.
        using var retry = await client.PostAsJsonAsync("/api/v1/auth/refresh",
            new { refreshToken = registered.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var saved = await factory.ExecuteDbContextAsync(db => db.RefreshTokens.AsNoTracking()
            .Where(token => token.UserId == registered.UserId).ToArrayAsync());
        Assert.Equal(2, saved.Length);
        Assert.Single(saved, token => token.RevokedOn is null);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("revoked")]
    [InlineData("unknown")]
    public async Task should_reject_inactive_or_unknown_token_without_creating_successor(string state)
    {
        using var client = factory.CreateClient();
        var registered = await new BankingApiClient(client).RegisterAsync();
        await factory.ExecuteDbContextAsync(async db =>
        {
            var tokens = db.RefreshTokens.Where(token => token.UserId == registered.UserId);
            return state switch
            {
                "expired" => await tokens.ExecuteUpdateAsync(setters =>
                    setters.SetProperty(token => token.ExpiresOn, DateTimeOffset.UtcNow.AddDays(-1))),
                "revoked" => await tokens.ExecuteUpdateAsync(setters =>
                    setters.SetProperty(token => token.RevokedOn, DateTimeOffset.UtcNow.AddMinutes(-1))),
                _ => 0
            };
        });

        var submittedToken = state == "unknown"
            ? Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64))
            : registered.RefreshToken;
        using var response = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = submittedToken });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var saved = Assert.Single(await factory.ExecuteDbContextAsync(db => db.RefreshTokens.AsNoTracking()
            .Where(token => token.UserId == registered.UserId).ToArrayAsync()));
        Assert.Null(saved.ReplacedByTokenHash);
    }

    private static string Hash(string token) => Base64UrlEncoder.Encode(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private sealed class SuccessorSaveFailure(bool afterSave) : SaveChangesInterceptor
    {
        private bool _savingSuccessor;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            _savingSuccessor = eventData.Context!.ChangeTracker.Entries<RefreshTokenRecord>()
                .Any(entry => entry.State == EntityState.Added);
            if (_savingSuccessor && !afterSave)
            {
                throw new InjectedPersistenceFailureException();
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            if (_savingSuccessor && afterSave)
            {
                throw new InjectedPersistenceFailureException();
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class RefreshReadBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _bothRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _readers;

        public bool Synchronized => _bothRead.Task.IsCompletedSuccessfully;

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("SELECT", StringComparison.Ordinal)
                && command.CommandText.Contains("refresh_tokens", StringComparison.Ordinal)
                && command.CommandText.Contains("JOIN", StringComparison.Ordinal)
                && command.CommandText.Contains("users", StringComparison.Ordinal))
            {
                var readers = Interlocked.Increment(ref _readers);
                if (readers == 2)
                {
                    _bothRead.TrySetResult();
                }

                if (readers <= 2)
                {
                    await _bothRead.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
                }
            }

            return result;
        }
    }
}
