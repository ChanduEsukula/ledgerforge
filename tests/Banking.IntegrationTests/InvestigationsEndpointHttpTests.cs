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
using Banking.Application.Demo;
using Banking.Application.Exceptions;
using Banking.Application.Investigations;
using Banking.Application.Observability;
using Banking.Infrastructure.Demo;
using Banking.Infrastructure.Investigations;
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

public sealed class InvestigationsEndpointHttpTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly byte[] SigningKey = RandomNumberGenerator.GetBytes(32);
    private const string Issuer = "Banking.Api.Tests";
    private const string Audience = "Banking.Api.Tests";

    [Fact]
    public async Task Endpoint_enforces_admin_only_authorization_and_blocks_customer_and_demo_sessions()
    {
        var transferId = Guid.NewGuid();
        var demoUserId = Guid.NewGuid();
        await using var app = await CreateTestAppAsync(
            validTransferId: transferId,
            demoSessionUserId: demoUserId);
        using var client = app.GetTestClient();

        var body = new { question = "The transfer succeeded but its notification is missing. Investigate and recommend the next checks." };

        // 1. Anonymous -> 401
        using var anonymousResp = await client.PostAsJsonAsync(
            $"/api/v1/investigations/transfers/{transferId}",
            body);
        anonymousResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Customer role -> 403
        using var customerReq = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"/api/v1/investigations/transfers/{transferId}",
            CreateJwt(Guid.NewGuid(), "Customer"),
            body);
        using var customerResp = await client.SendAsync(customerReq);
        customerResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Demo session principal -> 403 (blocked by DemoSessionFilter and AdminOnly)
        using var demoReq = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"/api/v1/investigations/transfers/{transferId}",
            CreateJwt(demoUserId, "Customer", isDemoSession: true),
            body);
        using var demoResp = await client.SendAsync(demoReq);
        demoResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Evidence_endpoint_enforces_admin_only_authorization_and_succeeds_even_when_model_is_disabled()
    {
        var transferId = Guid.NewGuid();
        var demoUserId = Guid.NewGuid();
        await using var app = await CreateTestAppAsync(
            validTransferId: transferId,
            demoSessionUserId: demoUserId,
            investigationOptions: new InvestigationOptions { Enabled = false });
        using var client = app.GetTestClient();

        // 1. Anonymous -> 401
        using var anonymousResp = await client.GetAsync($"/api/v1/investigations/transfers/{transferId}/evidence");
        anonymousResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Customer role -> 403
        using var customerReq = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/v1/investigations/transfers/{transferId}/evidence",
            CreateJwt(Guid.NewGuid(), "Customer"));
        using var customerResp = await client.SendAsync(customerReq);
        customerResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Demo session -> 403
        using var demoReq = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/v1/investigations/transfers/{transferId}/evidence",
            CreateJwt(demoUserId, "Customer", isDemoSession: true));
        using var demoResp = await client.SendAsync(demoReq);
        demoResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 4. Admin role -> 200 OK with TransferEvidenceBundle even when model is disabled!
        using var adminReq = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/v1/investigations/transfers/{transferId}/evidence",
            CreateJwt(Guid.NewGuid(), "Admin"));
        using var adminResp = await client.SendAsync(adminReq);
        adminResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var bundle = await adminResp.Content.ReadFromJsonAsync<TransferEvidenceBundle>(Json);
        bundle.Should().NotBeNull();
        bundle!.TransferId.Should().Be(transferId);
        bundle.Observations.Should().HaveCount(5);
        bundle.DeterministicSummary.Should().NotBeEmpty();
        bundle.InvariantsEnforced.Should().HaveCount(5);
    }

    [Fact]
    public async Task Endpoint_returns_503_when_disabled_by_default_or_unconfigured()
    {
        var transferId = Guid.NewGuid();

        // 1. Disabled by default
        await using var disabledApp = await CreateTestAppAsync(
            validTransferId: transferId,
            investigationOptions: new InvestigationOptions { Enabled = false });
        using var disabledClient = disabledApp.GetTestClient();

        using var disabledReq = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"/api/v1/investigations/transfers/{transferId}",
            CreateJwt(Guid.NewGuid(), "Admin"),
            new { question = "Investigate transfer." });
        using var disabledResp = await disabledClient.SendAsync(disabledReq);

        disabledResp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await disabledResp.Content.ReadAsStringAsync()).Should().Contain("investigation_disabled");

        // 2. Enabled but unconfigured (empty ApiKey)
        await using var unconfiguredApp = await CreateTestAppAsync(
            validTransferId: transferId,
            investigationOptions: new InvestigationOptions
            {
                Enabled = true,
                ApiKey = string.Empty,
                Model = "gpt-5-mini"
            });
        using var unconfiguredClient = unconfiguredApp.GetTestClient();

        using var unconfiguredReq = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"/api/v1/investigations/transfers/{transferId}",
            CreateJwt(Guid.NewGuid(), "Admin"),
            new { question = "Investigate transfer." });
        using var unconfiguredResp = await unconfiguredClient.SendAsync(unconfiguredReq);

        unconfiguredResp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await unconfiguredResp.Content.ReadAsStringAsync()).Should().Contain("investigation_unconfigured");
    }

    [Fact]
    public async Task Endpoint_returns_404_for_unknown_transfer_without_contacting_model_and_400_for_invalid_question()
    {
        var knownTransferId = Guid.NewGuid();
        var unknownTransferId = Guid.NewGuid();
        var handler = new RecordingHttpHandler([]);

        await using var app = await CreateTestAppAsync(
            validTransferId: knownTransferId,
            httpHandler: handler);
        using var client = app.GetTestClient();
        var adminJwt = CreateJwt(Guid.NewGuid(), "Admin");

        // Unknown transfer -> 404 Not Found, 0 model requests
        using var unknownReq = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"/api/v1/investigations/transfers/{unknownTransferId}",
            adminJwt,
            new { question = "Investigate missing transfer." });
        using var unknownResp = await client.SendAsync(unknownReq);

        unknownResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        handler.RecordedBodies.Should().BeEmpty();

        // Empty question -> 400 Bad Request, 0 model requests
        using var invalidReq = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"/api/v1/investigations/transfers/{knownTransferId}",
            adminJwt,
            new { question = "" });
        using var invalidResp = await client.SendAsync(invalidReq);

        invalidResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        handler.RecordedBodies.Should().BeEmpty();
    }

    [Fact]
    public async Task Endpoint_completes_multi_turn_investigation_and_enforces_rate_limit()
    {
        var transferId = Guid.NewGuid();
        var turn1Json = JsonSerializer.Serialize(new
        {
            id = "resp_1",
            status = "completed",
            output = new object[]
            {
                new { type = "function_call", call_id = "c1", name = InvestigationTools.Payment, arguments = "{}" },
                new { type = "function_call", call_id = "c2", name = InvestigationTools.Delivery, arguments = "{}" }
            }
        });
        var turn2Json = JsonSerializer.Serialize(new
        {
            id = "resp_2",
            status = "completed",
            output = new object[]
            {
                new { type = "function_call", call_id = "c3", name = InvestigationTools.Journal, arguments = "{}" },
                new { type = "function_call", call_id = "c4", name = InvestigationTools.Idempotency, arguments = "{}" }
            }
        });
        var turn3Conclusion = JsonSerializer.Serialize(new InvestigationConclusion(
            "completed",
            [
                new InvestigationFinding("Transfer projection is Completed for 125.50 USD.", ["E1"]),
                new InvestigationFinding("Outbox message is Processed by publisher, while inbox receipt is absent.", ["E2"]),
                new InvestigationFinding("Operation-local journal is balanced and idempotency record is present.", ["E3", "E4"])
            ],
            ["No live RabbitMQ broker inspection was performed."],
            ["inspect_broker", "inspect_worker"]), Json);
        var turn3Json = JsonSerializer.Serialize(new
        {
            id = "resp_3",
            status = "completed",
            output = new object[]
            {
                new
                {
                    type = "message",
                    content = new object[]
                    {
                        new { type = "output_text", text = turn3Conclusion }
                    }
                }
            }
        });

        var handler = new RecordingHttpHandler([turn1Json, turn2Json, turn3Json]);
        await using var app = await CreateTestAppAsync(
            validTransferId: transferId,
            httpHandler: handler,
            permitLimitPerMinute: 1);
        using var client = app.GetTestClient();
        var adminJwt = CreateJwt(Guid.NewGuid(), "Admin");

        using var req1 = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"/api/v1/investigations/transfers/{transferId}",
            adminJwt,
            new
            {
                question = "The transfer succeeded but its notification is missing. Investigate and recommend the next checks."
            });
        using var resp1 = await client.SendAsync(req1);

        resp1.StatusCode.Should().Be(HttpStatusCode.OK);
        resp1.Headers.CacheControl?.ToString().Should().Contain("no-store");
        var report = (await resp1.Content.ReadFromJsonAsync<InvestigationReport>(Json))!;

        report.TransferId.Should().Be(transferId);
        report.Status.Should().Be("completed");
        report.IsReadOnly.Should().BeTrue();
        report.ModelTurns.Should().Be(3);
        report.ToolCalls.Should().Be(4);
        report.Evidence.Should().HaveCount(4);
        report.RecommendedChecks.Should().Equal("inspect_broker", "inspect_worker");
        handler.RecordedBodies.Should().HaveCount(3);

        // Second request within the same 1-minute window exceeds PermitLimitPerMinute=1 -> 429 Too Many Requests
        using var req2 = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"/api/v1/investigations/transfers/{transferId}",
            adminJwt,
            new { question = "Second request exceeding rate limit." });
        using var resp2 = await client.SendAsync(req2);

        resp2.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    private static async Task<WebApplication> CreateTestAppAsync(
        Guid validTransferId,
        InvestigationOptions? investigationOptions = null,
        HttpMessageHandler? httpHandler = null,
        Guid? demoSessionUserId = null,
        int permitLimitPerMinute = 10)
    {
        JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();

        builder.Services.AddScoped<OperationContext>();
        builder.Services.AddSingleton<IClock>(new FixedClock(DateTimeOffset.UtcNow));
        builder.Services.AddSingleton<IDemoSessionService>(new StubDemoSessionService(demoSessionUserId));
        builder.Services.Configure<DemoSessionOptions>(o => o.Enabled = false);

        builder.Services.AddControllers(options =>
                options.Filters.Add<DemoSessionFilter>(-3000))
            .AddApplicationPart(typeof(InvestigationsController).Assembly);

        builder.Services.AddFluentValidationAutoValidation();
        builder.Services.AddValidatorsFromAssemblyContaining<InvestigateTransferRequestValidator>();
        builder.Services.AddProblemDetails();

        var effectiveOptions = Options.Create(investigationOptions ?? new InvestigationOptions
        {
            Enabled = true,
            ApiKey = "sk-test-endpoint-key",
            Model = "gpt-5-mini",
            Endpoint = "https://api.openai.com/v1/responses",
            PermitLimitPerMinute = permitLimitPerMinute
        });

        builder.Services.AddSingleton<IInvestigationEvidenceReader>(new InMemoryEvidenceReader(validTransferId));
        builder.Services.AddScoped<IInvestigationModel>(_ => new OpenAiInvestigationModel(
            new HttpClient(httpHandler ?? new RecordingHttpHandler([]), disposeHandler: false),
            effectiveOptions,
            NullLogger<OpenAiInvestigationModel>.Instance));
        builder.Services.AddScoped<ITransferInvestigator, TransferInvestigator>();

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
            options.AddPolicy("InvestigationLimiter", context =>
            {
                var partitionKey =
                    context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
                    ?? "anonymous";
                return RateLimitPartition.GetFixedWindowLimiter(
                    $"investigation:{partitionKey}",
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

    private static HttpRequestMessage CreateAuthorizedRequest(
        HttpMethod method,
        string path,
        string jwt,
        object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Json);
        }
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        return request;
    }

    private sealed class InMemoryEvidenceReader(Guid validTransferId) : IInvestigationEvidenceReader
    {
        public Task EnsureExistsAsync(Guid transferId, CancellationToken cancellationToken)
        {
            if (transferId != validTransferId)
            {
                throw new NotFoundException("Transfer was not found.");
            }

            return Task.CompletedTask;
        }

        public Task<JsonElement> ReadAsync(Guid transferId, string tool, CancellationToken cancellationToken)
        {
            if (transferId != validTransferId)
            {
                throw new NotFoundException("Transfer was not found.");
            }

            object facts = tool switch
            {
                InvestigationTools.Payment => new
                {
                    id = transferId,
                    status = "Completed",
                    amount = 125.50m,
                    occurredOn = DateTimeOffset.UtcNow,
                    meaning = "Committed transfer projection; not evidence of external settlement."
                },
                InvestigationTools.Delivery => new
                {
                    outbox = new[] { new { id = Guid.NewGuid(), status = "Processed", retryCount = 0, hasError = false } },
                    inbox = Array.Empty<object>(),
                    receipt = (object?)null,
                    truncated = false,
                    meaning = "Processed means publisher completion, not consumer processing."
                },
                InvestigationTools.Journal => new
                {
                    entryIds = new[] { Guid.NewGuid() },
                    postingCount = 2,
                    debitMinorUnits = 12550m,
                    creditMinorUnits = 12550m,
                    balanced = true,
                    amountMatchesTransfer = true,
                    truncated = false,
                    meaning = "Operation-local journal checks only."
                },
                InvestigationTools.Idempotency => new
                {
                    records = new[] { new { id = Guid.NewGuid(), operationType = "Transfer", statusCode = 201 } },
                    truncated = false,
                    meaning = "Saved outcomes linked to this transfer. Keys, hashes and response payloads are withheld."
                },
                InvestigationTools.RiskAssessment => new
                {
                    found = false,
                    meaning = "No advisory CardSim fraud-risk assessment record exists for this transfer."
                },
                _ => throw new InvestigationProtocolException()
            };

            return Task.FromResult(JsonSerializer.SerializeToElement(facts, Json));
        }
    }

    private sealed class RecordingHttpHandler(IReadOnlyList<string> responses) : HttpMessageHandler
    {
        private int _index;
        public List<string> RecordedBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            RecordedBodies.Add(body);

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

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class StubDemoSessionService(Guid? demoUserId) : IDemoSessionService
    {
        public Task<DemoSessionResponse?> ProvisionAsync(string clientIp, CancellationToken cancellationToken)
            => Task.FromResult<DemoSessionResponse?>(null);

        public Task<DemoSessionAccess?> GetAsync(Guid userId, CancellationToken cancellationToken)
        {
            if (demoUserId == userId)
            {
                return Task.FromResult<DemoSessionAccess?>(new DemoSessionAccess(
                    DateTimeOffset.UtcNow.AddMinutes(15),
                    Guid.NewGuid(),
                    Guid.NewGuid()));
            }

            return Task.FromResult<DemoSessionAccess?>(null);
        }

        public Task<bool> TryConsumeWriteAsync(Guid userId, CancellationToken cancellationToken)
            => Task.FromResult(false);
    }
}
