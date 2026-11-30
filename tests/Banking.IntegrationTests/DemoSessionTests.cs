using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Banking.Application.Abstractions.Clock;
using Banking.Application.Accounts;
using Banking.Application.Demo;
using Banking.Infrastructure.Demo;
using Banking.Infrastructure.Outbox;
using Banking.Infrastructure.Persistence;
using Banking.IntegrationTests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class DemoSessionTests(BankingApiFactory factory)
{
    [Fact]
    public async Task should_provision_exactly_two_funded_fictional_accounts_without_credentials()
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        var before = DateTimeOffset.UtcNow;
        var session = await ProvisionAsync(client);
        Assert.Equal(new[] { "Demo Checking", "Demo Savings" }, session.Accounts.Select(account => account.Name));
        Assert.Equal(new[] { 1000m, 0m }, session.Accounts.Select(account => account.Balance));
        Assert.InRange(session.ExpiresAt, before.AddMinutes(15), DateTimeOffset.UtcNow.AddMinutes(15));
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(session.AccessToken);
        Assert.Equal(session.SessionId.ToString(), jwt.Subject);
        Assert.Equal(session.ExpiresAt.ToUnixTimeSeconds(), new DateTimeOffset(jwt.ValidTo).ToUnixTimeSeconds());
        Authenticate(client, session);
        var accounts = await client.GetFromJsonAsync<AccountDetailsResponse[]>("/api/v1/accounts");
        Assert.Equal(2, accounts!.Length);
        Assert.Equal(1000m, accounts.Single(account => account.AccountId == session.Accounts[0].AccountId).Balance);
        Assert.Equal(0m, accounts!.Single(account => account.AccountId == session.Accounts[1].AccountId).Balance);
        await factory.ExecuteDbContextAsync(async db =>
        {
            Assert.Equal(2, await db.AccountsReadModel.CountAsync(account => account.OwnerUserId == session.SessionId));
            Assert.Equal(0, await db.RefreshTokens.CountAsync(token => token.UserId == session.SessionId));
            Assert.EndsWith("@ledgerforge.invalid", (await db.Users.SingleAsync(user => user.Id == session.SessionId)).Email);
            Assert.Equal(0, (await db.DemoSessions.SingleAsync(row => row.Id == session.SessionId)).WriteAttempts);
            return true;
        });
    }

    [Fact]
    public async Task should_allow_bounded_deposits_transfers_statements_and_idempotent_replay()
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        var session = await ProvisionAsync(client);
        Authenticate(client, session);
        var key = Guid.NewGuid().ToString();
        var body = new { sourceAccountId = session.Accounts[0].AccountId, destinationAccountId = session.Accounts[1].AccountId, amount = 100m };
        using var first = await WriteAsync(client, "transfers", body, key);
        using var replay = await WriteAsync(client, "transfers", body, key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        using var deposit = await WriteAsync(client, "deposits", new { accountId = session.Accounts[1].AccountId, amount = 100m });
        Assert.Equal(HttpStatusCode.Created, deposit.StatusCode);
        var accounts = await client.GetFromJsonAsync<AccountDetailsResponse[]>("/api/v1/accounts");
        Assert.Equal(900m, accounts!.Single(account => account.AccountId == session.Accounts[0].AccountId).Balance);
        Assert.Equal(200m, accounts!.Single(account => account.AccountId == session.Accounts[1].AccountId).Balance);
        using var statement = await client.GetAsync($"/api/v1/accounts/{session.Accounts[0].AccountId}/statement");
        Assert.Equal(HttpStatusCode.OK, statement.StatusCode);
        Assert.Equal(3, await AttemptsAsync(session.SessionId));
    }

    [Fact]
    public async Task should_enforce_exact_session_expiry_independently_of_jwt_clock_skew()
    {
        var clock = new TestClock(DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        using var host = CreateDemoHost(services => services.AddSingleton<IClock>(clock));
        using var client = host.CreateClient();
        var session = await ProvisionAsync(client);
        Authenticate(client, session);
        clock.UtcNow = session.ExpiresAt.AddTicks(-1);
        using var active = await client.GetAsync("/api/v1/accounts");
        Assert.Equal(HttpStatusCode.OK, active.StatusCode);
        clock.UtcNow = session.ExpiresAt;
        using var expired = await client.GetAsync("/api/v1/accounts");
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        using var write = await WriteAsync(client, "deposits", new { accountId = session.Accounts[0].AccountId, amount = 1m });
        Assert.Equal(HttpStatusCode.Unauthorized, write.StatusCode);
        Assert.Equal(0, await AttemptsAsync(session.SessionId));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/statement")]
    public async Task should_reject_cross_session_account_reads(string suffix)
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        var first = await ProvisionAsync(client);
        var second = await ProvisionAsync(client);
        Authenticate(client, first);
        using var response = await client.GetAsync($"/api/v1/accounts/{second.Accounts[0].AccountId}{suffix}");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("deposits", false)]
    [InlineData("transfers", false)]
    [InlineData("transfers", true)]
    public async Task should_reject_cross_session_financial_writes(string operation, bool foreignSource)
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        var first = await ProvisionAsync(client);
        var second = await ProvisionAsync(client);
        Authenticate(client, first);
        object body = operation == "deposits"
            ? new { accountId = second.Accounts[0].AccountId, amount = 1m }
            : new
            {
                sourceAccountId = foreignSource ? second.Accounts[0].AccountId : first.Accounts[0].AccountId,
                destinationAccountId = foreignSource ? first.Accounts[0].AccountId : second.Accounts[0].AccountId,
                amount = 1m
            };
        using var response = await WriteAsync(client, operation, body);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(1, await AttemptsAsync(first.SessionId));
        await factory.ExecuteDbContextAsync(async db =>
        {
            Assert.Equal(1000m, (await db.AccountsReadModel.SingleAsync(account => account.Id == second.Accounts[0].AccountId)).Balance);
            Assert.Equal(1000m, (await db.AccountsReadModel.SingleAsync(account => account.Id == first.Accounts[0].AccountId)).Balance);
            return true;
        });
    }

    [Theory]
    [InlineData("deposits", 100.01)]
    [InlineData("transfers", 100.01)]
    [InlineData("deposits", 0)]
    [InlineData("transfers", -1)]
    public async Task should_reject_invalid_amounts_and_count_attempts(string operation, decimal amount)
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        var session = await ProvisionAsync(client);
        Authenticate(client, session);
        object body = operation == "deposits"
            ? new { accountId = session.Accounts[0].AccountId, amount }
            : new { sourceAccountId = session.Accounts[0].AccountId, destinationAccountId = session.Accounts[1].AccountId, amount };
        using var response = await WriteAsync(client, operation, body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, await AttemptsAsync(session.SessionId));
    }

    [Fact]
    public async Task should_atomically_admit_only_twenty_concurrent_write_attempts()
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        var session = await ProvisionAsync(client);
        Authenticate(client, session);
        using var otherHost = CreateDemoHost();
        using var otherClient = otherHost.CreateClient();
        Authenticate(otherClient, session);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 25).Select(async index =>
        {
            await gate.Task;
            // Mix both financial routes to verify a shared persistent budget.
            return index % 2 == 0
                ? await WriteAsync(client, "deposits", new { accountId = session.Accounts[1].AccountId, amount = 1m })
                : await WriteAsync(otherClient, "transfers", new
                {
                    sourceAccountId = session.Accounts[0].AccountId,
                    destinationAccountId = session.Accounts[1].AccountId,
                    amount = 1m
                });
        }).ToArray();
        gate.SetResult();
        var responses = await Task.WhenAll(tasks);
        try
        {
            Assert.Equal(20, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
            Assert.Equal(5, responses.Count(response => response.StatusCode == HttpStatusCode.TooManyRequests));
            Assert.Equal(20, await AttemptsAsync(session.SessionId));
            var accounts = await client.GetFromJsonAsync<AccountDetailsResponse[]>("/api/v1/accounts");
            Assert.Equal(20m, accounts!.Single(account => account.AccountId == session.Accounts[1].AccountId).Balance);
            var transfers = responses.Where((response, index) => index % 2 == 1 && response.StatusCode == HttpStatusCode.Created).Count();
            Assert.Equal(1000m - transfers, accounts!.Single(account => account.AccountId == session.Accounts[0].AccountId).Balance);
            // Both API hosts share the same exhausted budget.
            using var rejected = await WriteAsync(otherClient, "deposits", new { accountId = session.Accounts[1].AccountId, amount = 1m });
            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [Theory]
    [InlineData("auth/register", "POST")]
    [InlineData("auth/login", "POST")]
    [InlineData("auth/refresh", "POST")]
    [InlineData("auth/logout", "POST")]
    [InlineData("accounts", "POST")]
    [InlineData("pix/keys", "POST")]
    [InlineData("pix/payments", "POST")]
    [InlineData("pix/keys", "GET")]
    [InlineData("accounts/00000000-0000-0000-0000-000000000001/activate", "PATCH")]
    [InlineData("accounts/00000000-0000-0000-0000-000000000001/deactivate", "PATCH")]
    public async Task should_block_other_routes_for_demo_visitors(string path, string method)
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        Authenticate(client, await ProvisionAsync(client));
        using var request = new HttpRequestMessage(new HttpMethod(method), $"/api/v1/{path}") { Content = JsonContent.Create(new { }) };
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("auth/register")]
    [InlineData("auth/login")]
    [InlineData("auth/refresh")]
    public async Task should_block_anonymous_authentication_bypass(string path)
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        using var response = await client.PostAsJsonAsync($"/api/v1/{path}", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid-token")]
    public async Task should_require_real_bearer_authentication(string? token)
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        if (token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.GetAsync("/api/v1/accounts");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task should_reject_tampered_demo_token()
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        var session = await ProvisionAsync(client);
        var parts = session.AccessToken.Split('.');
        parts[2] = (parts[2][0] == 'A' ? "B" : "A") + parts[2][1..];
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", string.Join('.', parts));
        using var response = await client.GetAsync("/api/v1/accounts");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task should_disable_provisioning_by_default_and_reject_ordinary_identity_in_demo_mode()
    {
        using var normalClient = factory.CreateClient();
        using var disabled = await normalClient.PostAsync("/api/v1/demo/sessions", null);
        Assert.Equal(HttpStatusCode.NotFound, disabled.StatusCode);
        var ordinary = await new BankingApiClient(normalClient).RegisterAsync();
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ordinary.AccessToken);
        using var response = await client.GetAsync("/api/v1/accounts");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task should_preserve_demo_restrictions_when_mode_is_disabled()
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        var session = await ProvisionAsync(client);
        using var normalClient = factory.CreateClient();
        Authenticate(normalClient, session);
        using var response = await normalClient.PostAsJsonAsync("/api/v1/accounts", new { });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task should_enforce_global_provisioning_limit_across_concurrent_hosts()
    {
        var start = new DateTimeOffset(DateTimeOffset.UtcNow.UtcDateTime.Date, TimeSpan.Zero);
        var existing = await factory.ExecuteDbContextAsync(db => db.DemoSessions.CountAsync(row => row.CreatedAt >= start));
        void Limit(IServiceCollection services) => services.PostConfigure<DemoSessionOptions>(options => options.MaxSessionsPerDay = existing + 2);
        using var firstHost = CreateDemoHost(Limit);
        using var secondHost = CreateDemoHost(Limit);
        using var first = firstHost.CreateClient();
        using var second = secondHost.CreateClient();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 8).Select(async index =>
        {
            await gate.Task;
            return await (index % 2 == 0 ? first : second).PostAsync("/api/v1/demo/sessions", null);
        }).ToArray();
        gate.SetResult();
        var responses = await Task.WhenAll(tasks);
        try
        {
            Assert.Equal(2, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
            Assert.Equal(6, responses.Count(response => response.StatusCode == HttpStatusCode.TooManyRequests));
            Assert.Equal(existing + 2, await factory.ExecuteDbContextAsync(db => db.DemoSessions.CountAsync(row => row.CreatedAt >= start)));
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [Fact]
    public async Task should_enforce_persistent_per_address_provisioning_limit()
    {
        // TestServer has no remote IP: all unknown addresses deliberately share a bucket.
        var since = DateTimeOffset.UtcNow.AddHours(-1);
        var existing = await factory.ExecuteDbContextAsync(db => db.DemoSessions.CountAsync(row => row.CreatedAt >= since));
        void Limit(IServiceCollection services) => services.PostConfigure<DemoSessionOptions>(options => options.MaxSessionsPerIpPerHour = existing + 1);
        using var firstHost = CreateDemoHost(Limit);
        using var first = firstHost.CreateClient();
        await ProvisionAsync(first);
        using var secondHost = CreateDemoHost(Limit);
        using var second = secondHost.CreateClient();
        using var rejected = await second.PostAsync("/api/v1/demo/sessions", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
    }

    [Fact]
    public async Task should_isolate_per_ip_provisioning_buckets_when_forwarded_headers_arrive_from_trusted_proxy()
    {
        void ConfigureTrustedProxyAndLimit(IServiceCollection services)
        {
            services.PostConfigure<DemoSessionOptions>(options => options.MaxSessionsPerIpPerHour = 1);
            services.AddTransient<IStartupFilter, LoopbackRemoteIpStartupFilter>();
        }

        using var host = CreateDemoHost(ConfigureTrustedProxyAndLimit);
        using var client = host.CreateClient();

        using var reqIpA1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/demo/sessions");
        reqIpA1.Headers.Add("X-Forwarded-For", "198.51.100.10");
        using var resIpA1 = await client.SendAsync(reqIpA1);
        Assert.Equal(HttpStatusCode.Created, resIpA1.StatusCode);

        using var reqIpA2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/demo/sessions");
        reqIpA2.Headers.Add("X-Forwarded-For", "198.51.100.10");
        using var resIpA2 = await client.SendAsync(reqIpA2);
        Assert.Equal(HttpStatusCode.TooManyRequests, resIpA2.StatusCode);

        using var reqIpB1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/demo/sessions");
        reqIpB1.Headers.Add("X-Forwarded-For", "198.51.100.20");
        using var resIpB1 = await client.SendAsync(reqIpB1);
        Assert.Equal(HttpStatusCode.Created, resIpB1.StatusCode);
    }

    private sealed class LoopbackRemoteIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(async (context, nextMiddleware) =>
                {
                    context.Connection.RemoteIpAddress ??= IPAddress.Loopback;
                    await nextMiddleware(context);
                });
                next(app);
            };
        }
    }

    [Fact]
    public async Task should_count_malformed_and_failed_financial_attempts()
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        var session = await ProvisionAsync(client);
        Authenticate(client, session);
        using var malformed = await client.PostAsync("/api/v1/deposits", new StringContent("{", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        using var failed = await WriteAsync(client, "transfers", new
        {
            sourceAccountId = session.Accounts[1].AccountId,
            destinationAccountId = session.Accounts[0].AccountId,
            amount = 1m
        });
        Assert.Equal(HttpStatusCode.Conflict, failed.StatusCode);
        Assert.Equal(2, await AttemptsAsync(session.SessionId));
    }

    [Fact]
    public async Task should_rollback_all_provisioning_when_initial_funding_fails()
    {
        var interceptor = new FailFundingInterceptor();
        using var host = CreateDemoHost(services => services.AddDbContext<BankingDbContext>(options => options.AddInterceptors(interceptor)));
        using var client = host.CreateClient();
        using var response = await client.PostAsync("/api/v1/demo/sessions", null);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        var error = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("InvalidOperationException", error);
        Assert.NotEqual(Guid.Empty, interceptor.UserId);
        await factory.ExecuteDbContextAsync(async db =>
        {
            Assert.False(await db.Users.AnyAsync(user => user.Id == interceptor.UserId));
            Assert.False(await db.DemoSessions.AnyAsync(row => row.Id == interceptor.UserId));
            Assert.False(await db.AccountsReadModel.AnyAsync(account => account.OwnerUserId == interceptor.UserId));
            Assert.False(await db.EventStore.AnyAsync(row => interceptor.AccountIds.Contains(row.AggregateId)));
            return true;
        });
    }

    private sealed class FailFundingInterceptor : SaveChangesInterceptor
    {
        public Guid UserId { get; private set; }
        public Guid[] AccountIds { get; private set; } = [];

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var db = (BankingDbContext)eventData.Context!;
            if (db.ChangeTracker.Entries<OutboxMessageRecord>().Any(entry => entry.State == EntityState.Added))
            {
                UserId = db.Users.Local.Single().Id;
                AccountIds = db.AccountsReadModel.Local.Select(account => account.Id).ToArray();
                throw new InvalidOperationException("Injected demo funding failure");
            }

            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task should_fail_closed_when_signed_demo_identity_has_no_session_metadata()
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        var session = await ProvisionAsync(client);
        await factory.ExecuteDbContextAsync(db => db.DemoSessions.Where(row => row.Id == session.SessionId).ExecuteDeleteAsync());
        using var normalClient = factory.CreateClient();
        Authenticate(normalClient, session);
        using var response = await normalClient.GetAsync("/api/v1/accounts");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task should_reject_expired_jwt_even_when_test_session_clock_is_earlier()
    {
        var clock = new TestClock(DateTimeOffset.UtcNow.AddMinutes(-30));
        using var host = CreateDemoHost(services => services.AddSingleton<IClock>(clock));
        using var client = host.CreateClient();
        Authenticate(client, await ProvisionAsync(client));
        using var response = await client.GetAsync("/api/v1/accounts");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task should_reject_other_sessions_transfer_details()
    {
        using var host = CreateDemoHost();
        using var client = host.CreateClient();
        var first = await ProvisionAsync(client);
        var second = await ProvisionAsync(client);
        var transfer = await new BankingApiClient(client).TransferAsync(second.AccessToken,
            second.Accounts[0].AccountId, second.Accounts[1].AccountId, 1m, Guid.NewGuid().ToString());
        Authenticate(client, first);
        using var response = await client.GetAsync($"/api/v1/transfers/{transfer.TransferId}");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task should_allow_admin_login_in_demo_mode_only_when_opted_in_and_still_block_customers_and_registration()
    {
        var adminEmail = $"admin-demo-{Guid.NewGuid():N}@example.com";
        var customerEmail = $"cust-demo-{Guid.NewGuid():N}@example.com";
        const string password = "StrongPassword123!";

        using var standardClient = factory.CreateClient();
        var regCust = await standardClient.PostAsJsonAsync("/api/v1/auth/register", new { email = customerEmail, password });
        Assert.Equal(HttpStatusCode.Created, regCust.StatusCode);

        var regAdmin = await standardClient.PostAsJsonAsync("/api/v1/auth/register", new { email = adminEmail, password });
        Assert.Equal(HttpStatusCode.Created, regAdmin.StatusCode);

        await factory.ExecuteDbContextAsync(async db =>
        {
            await db.Users
                .Where(u => u.NormalizedEmail == adminEmail.ToLowerInvariant())
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, "Admin"));
            return true;
        });

        using var host = CreateDemoHost(services =>
            services.PostConfigure<DemoSessionOptions>(options => options.AllowAdminLogin = true));
        using var demoClient = host.CreateClient();

        // Public registration remains blocked in demo mode.
        using var blockedRegister = await demoClient.PostAsJsonAsync("/api/v1/auth/register", new { email = $"new-{Guid.NewGuid():N}@example.com", password });
        Assert.Equal(HttpStatusCode.Unauthorized, blockedRegister.StatusCode);

        // Non-admin customer password login is rejected even with valid credentials.
        using var blockedCustomerLogin = await demoClient.PostAsJsonAsync("/api/v1/auth/login", new { email = customerEmail, password });
        Assert.Equal(HttpStatusCode.Unauthorized, blockedCustomerLogin.StatusCode);

        // Admin login succeeds and grants access to admin reconciliation endpoint.
        using var adminLogin = await demoClient.PostAsJsonAsync("/api/v1/auth/login", new { email = adminEmail, password });
        Assert.Equal(HttpStatusCode.OK, adminLogin.StatusCode);
        using var authDoc = await System.Text.Json.JsonDocument.ParseAsync(await adminLogin.Content.ReadAsStreamAsync());
        var accessToken = authDoc.RootElement.GetProperty("accessToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        demoClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var reconcileResponse = await demoClient.GetAsync("/api/v1/ledger/reconciliation");
        Assert.Equal(HttpStatusCode.OK, reconcileResponse.StatusCode);
    }

    [Fact]
    public async Task should_prune_only_expired_demo_owned_pending_outbox_rows_and_preserve_non_demo_and_recent_rows()
    {
        var expiredDemoOutboxId = Guid.NewGuid();
        var expiredNonDemoOutboxId = Guid.NewGuid();
        var recentDemoOutboxId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        using var host = CreateDemoHost(services =>
            services.PostConfigure<DemoSessionOptions>(options => options.PruneExpiredPendingOutboxHours = 24));
        using var client = host.CreateClient();

        // Provision a real demo session and backdate its expiry >24h so its accounts are explicitly expired demo data.
        var expiredSession = await ProvisionAsync(client);
        await factory.ExecuteDbContextAsync(async db =>
        {
            await db.DemoSessions
                .Where(s => s.Id == expiredSession.SessionId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpiresAt, now.AddHours(-30)));

            db.OutboxMessages.Add(new OutboxMessageRecord
            {
                Id = expiredDemoOutboxId,
                Type = "Test.DemoEvent",
                Payload = $"{{\"accountId\":\"{expiredSession.Accounts[0].AccountId}\"}}",
                Headers = "{}",
                OccurredOn = now.AddHours(-30),
                Status = OutboxStatus.Pending,
                CorrelationId = Guid.NewGuid()
            });
            db.OutboxMessages.Add(new OutboxMessageRecord
            {
                Id = expiredNonDemoOutboxId,
                Type = "Test.RealCustomerEvent",
                Payload = $"{{\"accountId\":\"{Guid.NewGuid()}\"}}",
                Headers = "{}",
                OccurredOn = now.AddHours(-30),
                Status = OutboxStatus.Pending,
                CorrelationId = Guid.NewGuid()
            });
            db.OutboxMessages.Add(new OutboxMessageRecord
            {
                Id = recentDemoOutboxId,
                Type = "Test.RecentDemoEvent",
                Payload = $"{{\"accountId\":\"{expiredSession.Accounts[0].AccountId}\"}}",
                Headers = "{}",
                OccurredOn = now.AddMinutes(-5),
                Status = OutboxStatus.Pending,
                CorrelationId = Guid.NewGuid()
            });
            await db.SaveChangesAsync();
            return true;
        });

        _ = await ProvisionAsync(client);

        await factory.ExecuteDbContextAsync(async db =>
        {
            Assert.False(await db.OutboxMessages.AnyAsync(m => m.Id == expiredDemoOutboxId));
            Assert.True(await db.OutboxMessages.AnyAsync(m => m.Id == expiredNonDemoOutboxId));
            Assert.True(await db.OutboxMessages.AnyAsync(m => m.Id == recentDemoOutboxId));
            return true;
        });
    }

    private WebApplicationFactory<Program> CreateDemoHost(Action<IServiceCollection>? configure = null)
        => factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.PostConfigure<DemoSessionOptions>(options =>
            {
                options.Enabled = true;
                options.MaxSessionsPerDay = 10_000;
                options.MaxSessionsPerIpPerHour = 10_000;
            });
            configure?.Invoke(services);
        }));

    private static async Task<DemoSessionResponse> ProvisionAsync(HttpClient client)
    {
        using var response = await client.PostAsync("/api/v1/demo/sessions", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return (await response.Content.ReadFromJsonAsync<DemoSessionResponse>())!;
    }

    private static void Authenticate(HttpClient client, DemoSessionResponse session)
        => client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

    private static Task<HttpResponseMessage> WriteAsync(HttpClient client, string route, object body, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/{route}") { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return SendAsync(client, request);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request)
    {
        using (request) return await client.SendAsync(request);
    }

    private Task<int> AttemptsAsync(Guid id) => factory.ExecuteDbContextAsync(db =>
        db.DemoSessions.Where(session => session.Id == id).Select(session => session.WriteAttempts).SingleAsync());

    private sealed class TestClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = now;
    }
}
