using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using Banking.Api.Controllers;
using Banking.Api.Demo;
using Banking.Api.Middleware;
using Banking.Api.Validation;
using Banking.Application.Abstractions.Clock;
using Banking.Application.Assistant;
using Banking.Application.Demo;
using Banking.Application.Exceptions;
using Banking.Application.Observability;
using Banking.Application.Planning;
using Banking.Domain.Exceptions;
using Banking.Infrastructure.Assistant;
using Banking.Infrastructure.Demo;
using Banking.Infrastructure.Planning;
using FluentAssertions;
using FluentValidation;
using FluentValidation.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Banking.IntegrationTests;

public sealed class MoneyAssistantEndpointHttpTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly byte[] SigningKey = RandomNumberGenerator.GetBytes(32);
    private const string Issuer = "Banking.Api.Tests";
    private const string Audience = "Banking.Api.Tests";

    [Fact]
    public async Task Endpoint_enforces_customer_only_policy_allows_active_demo_session_and_rejects_expired_demo_session()
    {
        var customerId = Guid.NewGuid();
        var activeDemoId = Guid.NewGuid();
        var expiredDemoId = Guid.NewGuid();

        var turn1 = JsonSerializer.Serialize(new
        {
            id = "resp_1",
            status = "completed",
            output = new object[]
            {
                new { type = "function_call", call_id = "c1", name = MoneyAssistantTools.GetMyAccounts, arguments = "{}" }
            }
        });
        var turn2Conclusion = JsonSerializer.Serialize(new MoneyAssistantConclusion(
            "completed",
            "You have 1,000.00 USD across your two demo accounts.",
            [new AssistantFinding("Total balance is 1,000.00 USD.", ["E1"])],
            ["Reflects committed account projections only."]), Json);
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

        var handler = new RecordingHttpHandler([turn1, turn2, turn1, turn2]);
        await using var app = await CreateTestAppAsync(
            httpHandler: handler,
            activeDemoUserId: activeDemoId,
            expiredDemoUserId: expiredDemoId);
        using var client = app.GetTestClient();

        var body = new { message = "How much money do I have?" };

        // 1. Anonymous -> 401
        using var anonResp = await client.PostAsJsonAsync("/api/v1/assistant/messages", body);
        anonResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Admin role -> 403 Forbidden (Admin cannot use CustomerOnly assistant endpoint)
        using var adminReq = CreateAuthorizedRequest(
            CreateJwt(Guid.NewGuid(), "Admin"),
            body);
        using var adminResp = await client.SendAsync(adminReq);
        adminResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Expired Demo Session -> 401 Unauthorized (DemoSessionFilter enforces exact expiry)
        using var expiredDemoReq = CreateAuthorizedRequest(
            CreateJwt(expiredDemoId, "Customer", isDemoSession: true),
            body);
        using var expiredDemoResp = await client.SendAsync(expiredDemoReq);
        expiredDemoResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 4. Registered Customer -> 200 OK
        using var customerReq = CreateAuthorizedRequest(
            CreateJwt(customerId, "Customer"),
            body);
        using var customerResp = await client.SendAsync(customerReq);
        customerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var customerResult = (await customerResp.Content.ReadFromJsonAsync<AssistantMessageResponse>(Json))!;
        customerResult.Status.Should().Be("completed");
        customerResult.EvidenceCards.Should().ContainSingle().Which.EvidenceId.Should().Be("E1");

        // 5. Active Demo Session -> 200 OK
        using var activeDemoReq = CreateAuthorizedRequest(
            CreateJwt(activeDemoId, "Customer", isDemoSession: true),
            body);
        using var activeDemoResp = await client.SendAsync(activeDemoReq);
        activeDemoResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Endpoint_returns_503_when_disabled_by_default_and_429_when_rate_limited()
    {
        var customerJwt = CreateJwt(Guid.NewGuid(), "Customer");

        // 1. Disabled by default
        await using var disabledApp = await CreateTestAppAsync(
            assistantOptions: new MoneyAssistantOptions { Enabled = false });
        using var disabledClient = disabledApp.GetTestClient();

        using var disabledReq = CreateAuthorizedRequest(customerJwt, new { message = "How much money do I have?" });
        using var disabledResp = await disabledClient.SendAsync(disabledReq);
        disabledResp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await disabledResp.Content.ReadAsStringAsync()).Should().Contain("assistant_disabled");

        // 2. Rate limit enforcement
        await using var rateLimitedApp = await CreateTestAppAsync(
            assistantOptions: new MoneyAssistantOptions { Enabled = false },
            permitLimitPerMinute: 1);
        using var rateLimitedClient = rateLimitedApp.GetTestClient();

        using var firstReq = CreateAuthorizedRequest(customerJwt, new { message = "First call" });
        using var firstResp = await rateLimitedClient.SendAsync(firstReq);
        firstResp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        using var secondReq = CreateAuthorizedRequest(customerJwt, new { message = "Second call exceeding limit" });
        using var secondResp = await rateLimitedClient.SendAsync(secondReq);
        secondResp.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Planning_endpoints_enforce_authorization_demo_session_rules_and_budget_category_validation()
    {
        var customerId = Guid.NewGuid();
        var activeDemoId = Guid.NewGuid();
        var expiredDemoId = Guid.NewGuid();
        var externalTxId = StubCustomerSpendingPlanningService.ExternalSpendingOperationId;
        var ownAccountTxId = StubCustomerSpendingPlanningService.OwnAccountTransferOperationId;
        var unownedTxId = Guid.NewGuid();

        await using var app = await CreateTestAppAsync(
            activeDemoUserId: activeDemoId,
            expiredDemoUserId: expiredDemoId);
        using var client = app.GetTestClient();

        var customerJwt = CreateJwt(customerId, "Customer");
        var activeDemoJwt = CreateJwt(activeDemoId, "Customer", isDemoSession: true);
        var activeDemoMissingClaimJwt = CreateJwt(activeDemoId, "Customer", isDemoSession: false);
        var expiredDemoJwt = CreateJwt(expiredDemoId, "Customer", isDemoSession: true);
        var adminJwt = CreateJwt(Guid.NewGuid(), "Admin");
        var currentUtcMonth = DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        var demoSessionService = (StubDemoSessionService)app.Services.GetRequiredService<IDemoSessionService>();
        var planningService = (StubCustomerSpendingPlanningService)app.Services.GetRequiredService<ICustomerSpendingPlanningService>();

        // 1. Anonymous & Admin & Expired Demo -> rejected on GET /api/v1/planning/spending-summary
        using var anonGet = await client.GetAsync("/api/v1/planning/spending-summary?month=2026-11");
        anonGet.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var adminGet = new HttpRequestMessage(HttpMethod.Get, "/api/v1/planning/spending-summary?month=2026-11");
        adminGet.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
        (await client.SendAsync(adminGet)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var expiredGet = new HttpRequestMessage(HttpMethod.Get, "/api/v1/planning/spending-summary?month=2026-11");
        expiredGet.Headers.Authorization = new AuthenticationHeaderValue("Bearer", expiredDemoJwt);
        (await client.SendAsync(expiredGet)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Active Demo Session -> 200 OK on GET /api/v1/planning/spending-summary
        using var demoGet = new HttpRequestMessage(HttpMethod.Get, "/api/v1/planning/spending-summary?month=2026-11");
        demoGet.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeDemoJwt);
        using var demoGetResp = await client.SendAsync(demoGet);
        demoGetResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var initialSummary = (await demoGetResp.Content.ReadFromJsonAsync<MonthlySpendingSummaryResponse>(Json))!;
        initialSummary.Period.Should().Be("2026-11");
        initialSummary.UncategorizedSpending.Should().Be(45.00m);
        initialSummary.ExcludedOwnAccountTransfers.Should().Be(80.00m);

        // 3. PUT /api/v1/planning/budgets rejects "Uncategorized" as a budgetable category (400 Bad Request)
        using var invalidBudgetReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/planning/budgets")
        {
            Content = JsonContent.Create(new { month = "2026-11", category = "Uncategorized", monthlyBudget = 100.00m }, options: Json)
        };
        invalidBudgetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", customerJwt);
        (await client.SendAsync(invalidBudgetReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. PUT /api/v1/planning/budgets succeeds for valid category ("Groceries")
        using var validBudgetReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/planning/budgets")
        {
            Content = JsonContent.Create(new { month = "2026-11", category = "Groceries", monthlyBudget = 200.00m }, options: Json)
        };
        validBudgetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", customerJwt);
        using var validBudgetResp = await client.SendAsync(validBudgetReq);
        validBudgetResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterBudget = (await validBudgetResp.Content.ReadFromJsonAsync<MonthlySpendingSummaryResponse>(Json))!;
        afterBudget.TotalBudgeted.Should().Be(200.00m);

        // 5. PUT /api/v1/planning/transactions/{operationId}/category rejects own-account transfer (400) and unowned tx (404)
        using var ownTransferCatReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/planning/transactions/{ownAccountTxId:D}/category")
        {
            Content = JsonContent.Create(new { category = "Groceries", month = "2026-11" }, options: Json)
        };
        ownTransferCatReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", customerJwt);
        (await client.SendAsync(ownTransferCatReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var unownedCatReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/planning/transactions/{unownedTxId:D}/category")
        {
            Content = JsonContent.Create(new { category = "Groceries", month = "2026-11" }, options: Json)
        };
        unownedCatReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", customerJwt);
        (await client.SendAsync(unownedCatReq)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 6. PUT /api/v1/planning/transactions/{operationId}/category succeeds for external spending debit
        using var validCatReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/planning/transactions/{externalTxId:D}/category")
        {
            Content = JsonContent.Create(new { category = "Groceries", month = "2026-11" }, options: Json)
        };
        validCatReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", customerJwt);
        using var validCatResp = await client.SendAsync(validCatReq);
        validCatResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterCat = (await validCatResp.Content.ReadFromJsonAsync<MonthlySpendingSummaryResponse>(Json))!;
        afterCat.UncategorizedSpending.Should().Be(0.00m);
        afterCat.Categories.Single(c => c.Category == "Groceries").ActualSpending.Should().Be(45.00m);
        afterCat.Categories.Single(c => c.Category == "Groceries").RemainingAmount.Should().Be(155.00m);

        // 7. POST /api/v1/planning/demo-scenario rejects ordinary customers even when DemoSessionOptions.Enabled == false (403 Forbidden)
        using var ordinaryCustomerScenarioReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/planning/demo-scenario")
        {
            Content = JsonContent.Create(new { month = currentUtcMonth }, options: Json)
        };
        ordinaryCustomerScenarioReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", customerJwt);
        using var ordinaryCustomerScenarioResp = await client.SendAsync(ordinaryCustomerScenarioReq);
        ordinaryCustomerScenarioResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        demoSessionService.WriteAttemptsConsumed.Should().Be(0);

        // 8. POST /api/v1/planning/demo-scenario rejects demo user token missing matching demo_session claim (401 Unauthorized)
        using var missingClaimScenarioReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/planning/demo-scenario")
        {
            Content = JsonContent.Create(new { month = currentUtcMonth }, options: Json)
        };
        missingClaimScenarioReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeDemoMissingClaimJwt);
        (await client.SendAsync(missingClaimScenarioReq)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        demoSessionService.WriteAttemptsConsumed.Should().Be(0);

        // 9. POST /api/v1/planning/demo-scenario rejects expired demo session (401 Unauthorized)
        using var expiredScenarioReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/planning/demo-scenario")
        {
            Content = JsonContent.Create(new { month = currentUtcMonth }, options: Json)
        };
        expiredScenarioReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", expiredDemoJwt);
        (await client.SendAsync(expiredScenarioReq)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        demoSessionService.WriteAttemptsConsumed.Should().Be(0);

        // 10. POST /api/v1/planning/demo-scenario rejects non-current UTC month (400 Bad Request) and consumes 1 demo write attempt
        using var pastMonthScenarioReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/planning/demo-scenario")
        {
            Content = JsonContent.Create(new { month = "2025-01" }, options: Json)
        };
        pastMonthScenarioReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeDemoJwt);
        using var pastMonthScenarioResp = await client.SendAsync(pastMonthScenarioReq);
        pastMonthScenarioResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        demoSessionService.WriteAttemptsConsumed.Should().Be(1);

        // 11. POST /api/v1/planning/demo-scenario loads the fictional spending scenario for current UTC month and consumes 1 demo write attempt
        using var demoScenarioReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/planning/demo-scenario")
        {
            Content = JsonContent.Create(new { month = currentUtcMonth }, options: Json)
        };
        demoScenarioReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeDemoJwt);
        using var demoScenarioResp = await client.SendAsync(demoScenarioReq);
        demoScenarioResp.StatusCode.Should().Be(HttpStatusCode.OK);
        demoSessionService.WriteAttemptsConsumed.Should().Be(2);
        var demoScenarioSummary = (await demoScenarioResp.Content.ReadFromJsonAsync<MonthlySpendingSummaryResponse>(Json))!;
        demoScenarioSummary.Period.Should().Be(currentUtcMonth);
        demoScenarioSummary.TotalSpending.Should().Be(155.00m);
        demoScenarioSummary.ExcludedOwnAccountTransfers.Should().Be(50.00m);
        var demoGroceries = demoScenarioSummary.Categories.Single(c => c.Category == "Groceries");
        demoGroceries.BudgetAmount.Should().Be(150.00m);
        demoGroceries.ActualSpending.Should().Be(95.00m);
        demoGroceries.RemainingAmount.Should().Be(55.00m);

        // 12. POST /api/v1/planning/demo-scenario maps financial conflicts (InsufficientFundsException -> 409 Conflict)
        planningService.NextScenarioException = new InsufficientFundsException("Insufficient funds in checking account.");
        using var insufficientFundsReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/planning/demo-scenario")
        {
            Content = JsonContent.Create(new { month = currentUtcMonth }, options: Json)
        };
        insufficientFundsReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeDemoJwt);
        using var insufficientFundsResp = await client.SendAsync(insufficientFundsReq);
        insufficientFundsResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        demoSessionService.WriteAttemptsConsumed.Should().Be(3);

        // 13. POST /api/v1/planning/demo-scenario returns 429 Too Many Requests when demo write budget is exhausted
        demoSessionService.MaxWriteBudget = 3;
        using var exhaustedBudgetReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/planning/demo-scenario")
        {
            Content = JsonContent.Create(new { month = currentUtcMonth }, options: Json)
        };
        exhaustedBudgetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeDemoJwt);
        using var exhaustedBudgetResp = await client.SendAsync(exhaustedBudgetReq);
        exhaustedBudgetResp.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        demoSessionService.WriteAttemptsConsumed.Should().Be(3);
    }

    private static async Task<WebApplication> CreateTestAppAsync(
        MoneyAssistantOptions? assistantOptions = null,
        HttpMessageHandler? httpHandler = null,
        Guid? activeDemoUserId = null,
        Guid? expiredDemoUserId = null,
        int permitLimitPerMinute = 15)
    {
        JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();

        var now = DateTimeOffset.UtcNow;
        builder.Services.AddScoped<OperationContext>();
        builder.Services.AddSingleton<IClock>(new FixedClock(now));
        builder.Services.AddSingleton<IDemoSessionService>(
            new StubDemoSessionService(now, activeDemoUserId, expiredDemoUserId));
        builder.Services.Configure<DemoSessionOptions>(o => o.Enabled = false);

        builder.Services.AddControllers(options =>
                options.Filters.Add<DemoSessionFilter>(-3000))
            .AddApplicationPart(typeof(AssistantController).Assembly);

        builder.Services.AddFluentValidationAutoValidation();
        builder.Services.AddValidatorsFromAssemblyContaining<AssistantMessageRequestValidator>();
        builder.Services.AddProblemDetails();

        var effectiveOptions = Options.Create(assistantOptions ?? new MoneyAssistantOptions
        {
            Enabled = true,
            ApiKey = "sk-test-assistant-key",
            Model = "gpt-5-mini",
            Endpoint = "https://api.openai.com/v1/responses",
            PermitLimitPerMinute = permitLimitPerMinute
        });

        builder.Services.AddSingleton<ICustomerSpendingPlanningService>(new StubCustomerSpendingPlanningService(now));
        builder.Services.AddSingleton<ICustomerMoneyEvidenceReader>(new StubCustomerEvidenceReader());
        builder.Services.AddScoped<IMoneyAssistantModel>(_ => new OpenAiMoneyAssistantModel(
            new HttpClient(httpHandler ?? new RecordingHttpHandler([]), disposeHandler: false),
            effectiveOptions,
            NullLogger<OpenAiMoneyAssistantModel>.Instance));
        builder.Services.AddScoped<ICustomerMoneyAssistant, CustomerMoneyAssistant>();

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,
                    ValidIssuer = Issuer,
                    ValidAudience = Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(SigningKey),
                    NameClaimType = JwtRegisteredClaimNames.Sub,
                    RoleClaimType = "role"
                };
            });

        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("AdminOnly", policy => policy.RequireRole("Admin"));
            options.AddPolicy("CustomerOnly", policy => policy.RequireRole("Customer"));
        });

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("MoneyAssistantLimiter", context =>
            {
                var partitionKey =
                    context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
                    ?? "anonymous";
                return RateLimitPartition.GetFixedWindowLimiter(
                    $"money-assistant:{partitionKey}",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permitLimitPerMinute,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });
        });

        var app = builder.Build();
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.MapControllers();

        await app.StartAsync();
        return app;
    }

    private static string CreateJwt(Guid userId, string role, bool isDemoSession = false)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new("role", role)
        };
        if (isDemoSession)
        {
            claims.Add(new Claim("demo_session", userId.ToString()));
        }

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(15),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(SigningKey),
                SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static HttpRequestMessage CreateAuthorizedRequest(string jwt, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assistant/messages")
        {
            Content = JsonContent.Create(body, options: Json)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        return request;
    }

    private sealed class StubCustomerSpendingPlanningService(DateTimeOffset now) : ICustomerSpendingPlanningService
    {
        public static readonly Guid ExternalSpendingOperationId = Guid.Parse("0196ed10-5c11-7e20-8a14-649f710b9401");
        public static readonly Guid OwnAccountTransferOperationId = Guid.Parse("0196ed10-5c11-7e20-8a14-649f710b9402");

        private string _assignedCategory = SpendingCategories.Uncategorized;
        private decimal? _groceriesBudget;

        public Exception? NextScenarioException { get; set; }

        public Task<MonthlySpendingSummaryResponse> GetMonthlySummaryAsync(
            Guid customerUserId,
            string? yearMonth,
            CancellationToken cancellationToken)
        {
            var period = string.IsNullOrWhiteSpace(yearMonth) ? "2026-11" : yearMonth;
            if (!SpendingCategories.TryParseYearMonth(period, out var normalized, out var startUtc, out var endUtc))
            {
                throw new ArgumentException("Invalid month format.", nameof(yearMonth));
            }

            var uncategorized = _assignedCategory == SpendingCategories.Uncategorized ? 45.00m : 0.00m;
            var groceriesSpent = _assignedCategory == SpendingCategories.Groceries ? 45.00m : 0.00m;
            var remaining = _groceriesBudget.HasValue ? _groceriesBudget.Value - groceriesSpent : (decimal?)null;

            var categories = new List<CategorySpendingBreakdown>
            {
                new(
                    SpendingCategories.Uncategorized,
                    uncategorized,
                    null,
                    null,
                    false,
                    uncategorized > 0 ? 1 : 0),
                new(
                    SpendingCategories.Groceries,
                    groceriesSpent,
                    _groceriesBudget,
                    remaining,
                    remaining < 0,
                    groceriesSpent > 0 ? 1 : 0,
                    remaining < 0 ? "OverBudget" : _groceriesBudget.HasValue ? "WithinBudget" : "NoBudgetSet")
            };

            return Task.FromResult(new MonthlySpendingSummaryResponse(
                normalized,
                now,
                new SpendingPeriodCoverage(normalized, startUtc, endUtc, 3, 3, 1, 1, 1, true),
                45.00m,
                uncategorized,
                _groceriesBudget ?? 0.00m,
                remaining ?? 0.00m,
                80.00m,
                categories,
                [
                    new CategorizedSpendingTransaction(
                        ExternalSpendingOperationId.ToString("D"),
                        "acct_1",
                        "Demo Checking",
                        "Transfer",
                        45.00m,
                        _assignedCategory,
                        startUtc.AddDays(1))
                ],
                SpendingCategories.All));
        }

        public Task<MonthlySpendingSummaryResponse> LoadFictionalSpendingScenarioAsync(
            Guid customerUserId,
            string? yearMonth,
            CancellationToken cancellationToken)
        {
            if (NextScenarioException is not null)
            {
                var ex = NextScenarioException;
                NextScenarioException = null;
                throw ex;
            }

            var normalized = CustomerSpendingPlanningService.NormalizeAndValidateCurrentUtcScenarioMonth(yearMonth, now);
            SpendingCategories.TryParseYearMonth(normalized, out _, out var startUtc, out var endUtc);

            return Task.FromResult(new MonthlySpendingSummaryResponse(
                normalized,
                now,
                new SpendingPeriodCoverage(normalized, startUtc, endUtc, 6, 6, 4, 1, 1, true),
                155.00m,
                18.00m,
                230.00m,
                93.00m,
                50.00m,
                [
                    new CategorySpendingBreakdown(
                        SpendingCategories.Groceries,
                        95.00m,
                        150.00m,
                        55.00m,
                        false,
                        2,
                        "WithinBudget"),
                    new CategorySpendingBreakdown(
                        SpendingCategories.Dining,
                        42.00m,
                        80.00m,
                        38.00m,
                        false,
                        1,
                        "WithinBudget"),
                    new CategorySpendingBreakdown(
                        SpendingCategories.Uncategorized,
                        18.00m,
                        null,
                        null,
                        false,
                        1)
                ],
                [],
                SpendingCategories.All));
        }

        public Task<MonthlySpendingSummaryResponse> UpsertMonthlyBudgetAsync(
            Guid customerUserId,
            string yearMonth,
            string category,
            decimal budgetAmount,
            CancellationToken cancellationToken)
        {
            if (!SpendingCategories.IsBudgetable(category))
            {
                throw new ArgumentException("Category is not budgetable.", nameof(category));
            }

            if (category == SpendingCategories.Groceries)
            {
                _groceriesBudget = budgetAmount;
            }

            return GetMonthlySummaryAsync(customerUserId, yearMonth, cancellationToken);
        }

        public Task<MonthlySpendingSummaryResponse> AssignTransactionCategoryAsync(
            Guid customerUserId,
            Guid operationId,
            string category,
            string? summaryYearMonth,
            CancellationToken cancellationToken)
        {
            if (operationId == OwnAccountTransferOperationId)
            {
                throw new ArgumentException("Own-account transfers cannot be categorized as spending.", nameof(operationId));
            }

            if (operationId != ExternalSpendingOperationId)
            {
                throw new NotFoundException("Transaction was not found in your owned accounts.");
            }

            _assignedCategory = category;
            return GetMonthlySummaryAsync(customerUserId, summaryYearMonth, cancellationToken);
        }
    }

    private sealed class StubCustomerEvidenceReader : ICustomerMoneyEvidenceReader
    {
        public Task<CustomerToolObservation> ExecuteToolAsync(
            Guid customerUserId,
            string evidenceId,
            string toolName,
            JsonElement arguments,
            CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            var facts = JsonSerializer.SerializeToElement(new
            {
                currency = "USD",
                accountCount = 2,
                totalBalance = 1000.00m
            }, Json);

            var card = new AssistantEvidenceCard(
                evidenceId,
                toolName,
                "account_summary",
                "Total Balance: 1000.00 USD across 2 accounts",
                "Demo Checking (acct_1): 1000.00 USD · Demo Savings (acct_2): 0.00 USD",
                null,
                "all",
                1000.00m,
                now,
                now);

            return Task.FromResult(new CustomerToolObservation(evidenceId, toolName, now, facts, [card]));
        }
    }

    private sealed class RecordingHttpHandler(IReadOnlyList<string> responses) : HttpMessageHandler
    {
        private int _index;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (_index >= responses.Count)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responses[_index++], Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class StubDemoSessionService(
        DateTimeOffset now,
        Guid? activeDemoId,
        Guid? expiredDemoId) : IDemoSessionService
    {
        public int WriteAttemptsConsumed { get; private set; }
        public int MaxWriteBudget { get; set; } = 20;

        public Task<DemoSessionResponse?> ProvisionAsync(string clientIp, CancellationToken cancellationToken)
            => Task.FromResult<DemoSessionResponse?>(null);

        public Task<DemoSessionAccess?> GetAsync(Guid userId, CancellationToken cancellationToken)
        {
            if (userId == activeDemoId)
            {
                return Task.FromResult<DemoSessionAccess?>(new DemoSessionAccess(
                    now.AddMinutes(10),
                    Guid.NewGuid(),
                    Guid.NewGuid()));
            }

            if (userId == expiredDemoId)
            {
                return Task.FromResult<DemoSessionAccess?>(new DemoSessionAccess(
                    now.AddMinutes(-1),
                    Guid.NewGuid(),
                    Guid.NewGuid()));
            }

            return Task.FromResult<DemoSessionAccess?>(null);
        }

        public Task<bool> TryConsumeWriteAsync(Guid userId, CancellationToken cancellationToken)
        {
            if (userId != activeDemoId || WriteAttemptsConsumed >= MaxWriteBudget)
            {
                return Task.FromResult(false);
            }

            WriteAttemptsConsumed++;
            return Task.FromResult(true);
        }
    }
}
