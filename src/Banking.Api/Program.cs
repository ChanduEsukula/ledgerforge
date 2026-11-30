using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text.Json;
using System.Threading.RateLimiting;
using Banking.Api.Demo;
using Banking.Api.Diagnostics;
using Banking.Api.Middleware;
using Banking.Api.Ml;
using Banking.Application.Observability;
using Banking.Application.PaySim;
using Banking.Infrastructure;
using Banking.Infrastructure.Auth;
using Banking.Infrastructure.Persistence;
using Banking.Infrastructure.Seed;
using FluentValidation;
using FluentValidation.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

// Preserve JWT claim names instead of mapping them to framework claim types.
JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();

builder.Host.UseSerilog((context, configuration) =>
{
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("Service", "Banking.Api")
        .WriteTo.Console();
});

builder.Services.AddControllers(options =>
    options.Filters.Add<DemoSessionFilter>(-3000));

builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddValidatorsFromAssemblyContaining<Program>();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseReadinessHealthCheck>("database", tags: ["ready"]);
builder.Services.Configure<ForwardedHeadersOptions>(options =>
    Banking.Api.Networking.ForwardedHeadersConfiguration.Configure(options, builder.Configuration));
builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Banking API",
        Version = "v1",
        Description = "Educational banking API with Clean Architecture, CQRS, Event Sourcing, Outbox, idempotency, and concurrency control."
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter a JWT bearer token."
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            []
        }
    });
});

var enableConsoleExporter = !bool.TryParse(
    builder.Configuration["Observability:EnableConsoleExporter"],
    out var configuredConsoleExporter) || configuredConsoleExporter;
var enableConsoleMetricsExporter = bool.TryParse(
    builder.Configuration["Observability:EnableConsoleMetricsExporter"],
    out var configuredConsoleMetrics) && configuredConsoleMetrics;
var otlpEndpoint = OtlpEndpointValidator.ParseOptional(
    builder.Configuration["Observability:OtlpEndpoint"]
    ?? builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource =>
        resource.AddService("Banking.Api"))
    .WithTracing(tracing =>
    {
        tracing
            .AddSource(OperationTelemetry.SourceName)
            .AddAspNetCoreInstrumentation(options => options.EnrichWithHttpResponse = (activity, response) =>
            {
                // The default server span also exports untrusted diagnostic data.
                activity.TraceStateString = string.Empty;
                activity.SetTag("user_agent.original", null);
                activity.SetTag("server.address", null);
                activity.SetTag("url.full", null);
                activity.SetTag("url.query", null);
                activity.SetTag("url.path", DiagnosticRoute(response.HttpContext));
                activity.DisplayName = $"{response.HttpContext.Request.Method} {DiagnosticRoute(response.HttpContext)}";
                foreach (var baggage in activity.Baggage.ToArray())
                    activity.SetBaggage(baggage.Key, null);
            })
            .AddHttpClientInstrumentation();

        if (enableConsoleExporter)
        {
            tracing.AddConsoleExporter();
        }

        if (otlpEndpoint is not null)
        {
            tracing.AddOtlpExporter(options => options.Endpoint = otlpEndpoint);
        }
    })
    .WithMetrics(metrics =>
    {
        metrics
            .AddMeter(OperationMetrics.MeterName)
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation();

        if (enableConsoleMetricsExporter)
        {
            metrics.AddConsoleExporter();
        }

        if (otlpEndpoint is not null)
        {
            metrics.AddOtlpExporter(options => options.Endpoint = otlpEndpoint);
        }
    });

var configuredCorsOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .Get<string[]>()?
    .Where(origin => !string.IsNullOrWhiteSpace(origin))
    .Select(origin => origin.Trim().TrimEnd('/'))
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray() ?? [];

if (configuredCorsOrigins.Length > 0)
{
    builder.Services.AddCors(options =>
    {
        options.AddPolicy("ConfiguredFrontendOrigins", policy =>
        {
            policy.WithOrigins(configuredCorsOrigins)
                .WithMethods("GET", "POST", "PUT", "PATCH", "OPTIONS")
                .WithHeaders("Authorization", "Content-Type", "Idempotency-Key", "X-Correlation-ID", "traceparent")
                .WithExposedHeaders("X-Correlation-ID", "X-Request-ID", "X-Operation-ID", "X-Trace-ID");
        });
    });
}

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.Configure<MlServiceOptions>(
    builder.Configuration.GetSection(MlServiceOptions.SectionName));
builder.Services.AddHttpClient<IMlProxyClient, MlProxyClient>()
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        AllowAutoRedirect = false
    });

builder.Services.AddSingleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>();
builder.Services.AddOptions<JwtOptions>().ValidateOnStart();

// JWT authentication.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services.AddOptions<JwtBearerOptions>(
        JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((options, jwtOptions) =>
    {
        var jwt = jwtOptions.Value;

        // Keep the JWT's original claim names, including "role".
        // This allows RequireRole("Admin") to recognize the Admin role.
        options.MapInboundClaims = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(
                jwt.GetSigningKeyBytes()),
            NameClaimType = JwtRegisteredClaimNames.Sub,
            RoleClaimType = "role"
        };
    });

// Role-based authorization.
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(
        "AdminOnly",
        policy => policy.RequireRole("Admin"));

    options.AddPolicy(
        "CustomerOnly",
        policy => policy.RequireRole("Customer"));
});

// Global rate limiting.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.GlobalLimiter =
        PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            var partitionKey =
                context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
                ?? context.Connection.RemoteIpAddress?.ToString()
                ?? "anonymous";

            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 1_000,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        });

    var investigationPermitLimit =
        int.TryParse(builder.Configuration["Investigations:PermitLimitPerMinute"], out var configuredLimit)
        && configuredLimit is >= 1 and <= 60
            ? configuredLimit
            : 10;

    options.AddPolicy("InvestigationLimiter", context =>
    {
        var partitionKey =
            context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? context.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous";

        return RateLimitPartition.GetFixedWindowLimiter(
            $"investigation:{partitionKey}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = investigationPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

    var assistantPermitLimit =
        int.TryParse(builder.Configuration["MoneyAssistant:PermitLimitPerMinute"], out var configuredAssistantLimit)
        && configuredAssistantLimit is >= 1 and <= 60
            ? configuredAssistantLimit
            : 15;

    options.AddPolicy("MoneyAssistantLimiter", context =>
    {
        var partitionKey =
            context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? context.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous";

        return RateLimitPartition.GetFixedWindowLimiter(
            $"money-assistant:{partitionKey}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = assistantPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

    var authPermitLimit =
        int.TryParse(builder.Configuration["Auth:PermitLimitPerMinute"], out var configuredAuthLimit)
        && configuredAuthLimit is >= 1 and <= 10_000
            ? configuredAuthLimit
            : 10;

    options.AddPolicy("AuthLimiter", context =>
    {
        var partitionKey =
            context.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous";

        return RateLimitPartition.GetFixedWindowLimiter(
            $"auth:{partitionKey}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = authPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

    var mlProxyPermitLimit =
        int.TryParse(builder.Configuration["MlService:PermitLimitPerMinute"], out var configuredMlLimit)
        && configuredMlLimit is >= 1 and <= 120
            ? configuredMlLimit
            : 30;

    options.AddPolicy("MlProxyLimiter", context =>
    {
        var partitionKey =
            context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? context.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous";

        return RateLimitPartition.GetFixedWindowLimiter(
            $"ml-proxy:{partitionKey}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = mlProxyPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

var app = builder.Build();

// Validate JWT configuration before touching the database.
_ = app.Services.GetRequiredService<IOptions<JwtOptions>>().Value;

// Apply database migrations when configured (default true for dev/test) or when invoked with --migrate-only.
var isMigrateOnlyCli = args.Contains("--migrate-only", StringComparer.Ordinal);
var applyMigrationsOnStartup = !bool.TryParse(
    builder.Configuration["Database:ApplyMigrationsOnStartup"],
    out var configuredMigrateOnStartup) || configuredMigrateOnStartup;

if (applyMigrationsOnStartup || isMigrateOnlyCli)
{
    await app.Services.ApplyDatabaseMigrationsAsync();
}

if (isMigrateOnlyCli)
{
    return 0;
}

// Seed development users only in the development environment.
if (app.Environment.IsDevelopment())
{
    await app.Services.SeedDevelopmentDataAsync();
}

// Development and testing CLI commands.
if (PaySimCliParser.IsPaySimImportCommand(args))
{
    return await RunPaySimImportCliAsync(app, args);
}

// Apply defensive security headers to all responses, including static SPA assets, Swagger, health, and API routes.
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        headers.TryAdd("X-Content-Type-Options", "nosniff");
        headers.TryAdd("X-Frame-Options", "DENY");
        headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
        headers.TryAdd("Permissions-Policy", "camera=(), microphone=(), geolocation=(), payment=()");
        return Task.CompletedTask;
    });
    await next();
});

var webRootPath = !string.IsNullOrWhiteSpace(app.Environment.WebRootPath)
    ? app.Environment.WebRootPath
    : Path.Combine(app.Environment.ContentRootPath, "wwwroot");
var spaIndexFile = Path.Combine(webRootPath, "index.html");
var hasColocatedSpaBundle = File.Exists(spaIndexFile);

if (hasColocatedSpaBundle)
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}
else
{
    // Root endpoint when running API without colocated static bundle.
    app.MapGet("/", () =>
        Results.Ok(new { service = "Banking API" }));
}

// Swagger: disabled in Production by default (opt-in via Swagger:Enabled=true).
var enableSwagger = app.Environment.IsDevelopment()
    || app.Environment.IsEnvironment("IntegrationTests")
    || (bool.TryParse(builder.Configuration["Swagger:Enabled"], out var configuredSwagger) && configuredSwagger);

if (enableSwagger)
{
    app.UseSwagger();

    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint(
            "/swagger/v1/swagger.json",
            "Banking API v1");
    });
}

// Middleware.
app.UseExceptionHandler();
app.UseForwardedHeaders();
if (configuredCorsOrigins.Length > 0)
{
    app.UseCors("ConfiguredFrontendOrigins");
}
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging(options =>
{
    // Retain route templates, not raw account identifiers, arbitrary paths or query values.
    options.GetMessageTemplateProperties = (http, _, elapsed, status) =>
    [
        new LogEventProperty("RequestMethod", new ScalarValue(http.Request.Method)),
        new LogEventProperty("RequestPath", new ScalarValue(DiagnosticRoute(http))),
        new LogEventProperty("StatusCode", new ScalarValue(status)),
        new LogEventProperty("Elapsed", new ScalarValue(elapsed))
    ];
    options.EnrichDiagnosticContext = (diagnostics, http) =>
    {
        var operation = http.RequestServices.GetRequiredService<OperationContext>();
        diagnostics.Set("CorrelationId", operation.CorrelationId);
        diagnostics.Set("RequestId", operation.RequestId);
        if (operation.OperationId is Guid operationId)
            diagnostics.Set("OperationId", operationId);
    };
});

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

// API endpoints.
app.MapControllers();

// Health checks.
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
});

if (hasColocatedSpaBundle)
{
    app.MapFallback(async context =>
    {
        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.StartsWithSegments("/swagger", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(spaIndexFile);
    });
}

app.Run();
return 0;

static async Task<int> RunPaySimImportCliAsync(WebApplication app, string[] args)
{
    if (!PaySimCliParser.TryParse(args, out var cliArgs, out var errorMessage))
    {
        Console.Error.WriteLine($"Error: {errorMessage}");
        return 1;
    }

    await using var scope = app.Services.CreateAsyncScope();
    var importService = scope.ServiceProvider.GetRequiredService<IPaySimImportService>();

    try
    {
        var result = await importService.RunImportAsync(
            new PaySimImportCommand(cliArgs!.File, cliArgs.BatchKey, cliArgs.BootstrapMode, cliArgs.MaxRows));

        var json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
        Console.WriteLine(json);

        return result.Reconciliation.IsFullyReconciled ? 0 : 2;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"PaySim import failed: {ex.Message}");
        return 3;
    }
}

static string DiagnosticRoute(HttpContext context) =>
    (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "unmatched";

public partial class Program;
