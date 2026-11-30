using Banking.Application.Abstractions.Clock;
using Banking.Application.Abstractions.Persistence;
using Banking.Application.Accounts;
using Banking.Application.Assistant;
using Banking.Application.Auth;
using Banking.Application.Demo;
using Banking.Application.Deposits;
using Banking.Application.Investigations;
using Banking.Application.Ledger;
using Banking.Application.Messaging;
using Banking.Application.Observability;
using Banking.Application.PaySim;
using Banking.Application.Pix;
using Banking.Application.Planning;
using Banking.Application.Risk;
using Banking.Application.Statements;
using Banking.Application.Transfers;
using Banking.Infrastructure.Accounts;
using Banking.Infrastructure.Assistant;
using Banking.Infrastructure.Auth;
using Banking.Infrastructure.Clock;
using Banking.Infrastructure.Demo;
using Banking.Infrastructure.Deposits;
using Banking.Infrastructure.Inbox;
using Banking.Infrastructure.Investigations;
using Banking.Infrastructure.Ledger;
using Banking.Infrastructure.Observability;
using Banking.Infrastructure.Outbox;
using Banking.Infrastructure.PaySim;
using Banking.Infrastructure.Persistence;
using Banking.Infrastructure.Persistence.EventStore;
using Banking.Infrastructure.Pix;
using Banking.Infrastructure.Planning;
using Banking.Infrastructure.Risk;
using Banking.Infrastructure.Statements;
using Banking.Infrastructure.Transfers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Banking.Infrastructure;

public static class DependencyInjection
{
    private static readonly HttpClient InvestigationHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        AllowAutoRedirect = false
    });
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var rawConnectionString = configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException(
                "Connection string 'Postgres' was not configured.");
        var connectionString = PostgresConnectionResilience.NormalizeConnectionString(rawConnectionString);

        services.AddScoped<OperationContext>();
        services.AddScoped<IOperationalReadService, OperationalReadService>();

        services.AddDbContext<BankingDbContext>(options =>
            options.UseNpgsql(connectionString));

        services.AddScoped<IEventStore, PostgresEventStore>();

        services.AddScoped<IAccountService, AccountService>();

        services.AddScoped<IAuthService, AuthService>();

        services.AddOptions<DemoSessionOptions>()
            .Configure(options =>
            {
                var section = configuration.GetSection("Demo");
                options.Enabled = bool.TryParse(section["Enabled"], out var enabled) && enabled;
                options.AllowAdminLogin = bool.TryParse(section["AllowAdminLogin"], out var allowAdminLogin) && allowAdminLogin;
                options.MaxSessionsPerDay = int.TryParse(section["MaxSessionsPerDay"] ?? "100", out var daily) ? daily : 0;
                options.MaxSessionsPerIpPerHour = int.TryParse(section["MaxSessionsPerIpPerHour"] ?? "5", out var hourly) ? hourly : 0;
                options.PruneExpiredPendingOutboxHours = int.TryParse(section["PruneExpiredPendingOutboxHours"] ?? "0", out var pruneHours) && pruneHours > 0 ? pruneHours : 0;
            })
            .Validate(options => options.MaxSessionsPerDay > 0 && options.MaxSessionsPerIpPerHour > 0,
                "Demo provisioning limits must be positive.")
            .ValidateOnStart();
        services.AddScoped<IDemoSessionService, DemoSessionService>();

        services.AddScoped<IDepositService, DepositService>();

        services.AddScoped<LedgerPoster>();
        services.AddScoped<ILedgerQueryService, LedgerQueryService>();
        services.AddScoped<IReconciliationHistoryService, ReconciliationHistoryService>();

        services.AddScoped<TransferService>();
        services.AddScoped<ITransferReversalService, TransferReversalService>();

        services.AddScoped<ITransferService>(provider =>
            provider.GetRequiredService<TransferService>());

        services.AddScoped<IStatementService, StatementService>();

        services.AddScoped<IPixService, PixService>();

        services.Configure<PaySimImportOptions>(options =>
        {
            var section = configuration.GetSection(PaySimImportOptions.SectionName);
            options.Enabled = bool.TryParse(section["Enabled"], out var enabled) && enabled;
            options.AllowNonLoopbackDatabase = bool.TryParse(section["AllowNonLoopbackDatabase"], out var allowNonLoopback) && allowNonLoopback;
        });

        services.AddScoped<IPaySimImportService, PaySimImportService>();

        services.Configure<InvestigationOptions>(options =>
        {
            var section = configuration.GetSection(InvestigationOptions.SectionName);
            options.Enabled = bool.TryParse(section["Enabled"], out var enabled) && enabled;
            if (!string.IsNullOrWhiteSpace(section["Endpoint"]))
            {
                options.Endpoint = section["Endpoint"]!;
            }

            options.ApiKey = section["ApiKey"] ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(section["Model"]))
            {
                options.Model = section["Model"]!;
            }

            if (int.TryParse(section["MaxOutputTokens"], out var maxTokens))
            {
                options.MaxOutputTokens = maxTokens;
            }

            if (int.TryParse(section["TimeoutSeconds"], out var timeoutSeconds))
            {
                options.TimeoutSeconds = timeoutSeconds;
            }

            if (int.TryParse(section["PermitLimitPerMinute"], out var permitLimit))
            {
                options.PermitLimitPerMinute = permitLimit;
            }
        });

        services.TryAddSingleton(InvestigationHttpClient);
        services.AddScoped<IInvestigationEvidenceReader, TransferInvestigationEvidenceReader>();
        services.AddScoped<IInvestigationModel, OpenAiInvestigationModel>();
        services.AddScoped<ITransferInvestigator, TransferInvestigator>();

        services.Configure<MoneyAssistantOptions>(options =>
        {
            var section = configuration.GetSection(MoneyAssistantOptions.SectionName);
            options.Enabled = bool.TryParse(section["Enabled"], out var enabled) && enabled;
            if (!string.IsNullOrWhiteSpace(section["Endpoint"]))
            {
                options.Endpoint = section["Endpoint"]!;
            }

            options.ApiKey = section["ApiKey"] ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(section["Model"]))
            {
                options.Model = section["Model"]!;
            }

            if (int.TryParse(section["MaxOutputTokens"], out var maxTokens))
            {
                options.MaxOutputTokens = maxTokens;
            }

            if (int.TryParse(section["TimeoutSeconds"], out var timeoutSeconds))
            {
                options.TimeoutSeconds = timeoutSeconds;
            }

            if (int.TryParse(section["PermitLimitPerMinute"], out var permitLimit))
            {
                options.PermitLimitPerMinute = permitLimit;
            }
        });

        services.AddScoped<ICustomerSpendingPlanningService, CustomerSpendingPlanningService>();
        services.AddScoped<ICustomerMoneyEvidenceReader, CustomerMoneyEvidenceReader>();
        services.AddScoped<IMoneyAssistantModel, OpenAiMoneyAssistantModel>();
        services.AddScoped<ICustomerMoneyAssistant, CustomerMoneyAssistant>();
        services.AddSingleton<ICardSimModelEvaluator, CardSimJsonModelEvaluator>();
        services.AddScoped<IPaymentRiskAssessmentService, PaymentRiskAssessmentService>();

        services.AddScoped<IOutboxWriter, OutboxWriter>();

        // Transactional outbox processing
        services.AddOptions<OutboxDeliveryOptions>()
            .Configure(options =>
            {
                var section = configuration.GetSection("OutboxDelivery");
                int Read(string key, int fallback) => section[key] is not { } text ? fallback : int.TryParse(text, out var value) ? value : 0;
                options.MaxAttempts = Read("MaxAttempts", options.MaxAttempts);
                options.LeaseSeconds = Read("LeaseSeconds", options.LeaseSeconds);
                options.MaxRetryDelaySeconds = Read("MaxRetryDelaySeconds", options.MaxRetryDelaySeconds);
            })
            .Validate(x => x.MaxAttempts is >= 1 and <= 20 && x.LeaseSeconds is >= 60 and <= 3600
                && x.MaxRetryDelaySeconds is >= 1 and <= 3600, "Invalid bounded outbox delivery policy.")
            .ValidateOnStart();
        services.AddScoped<DurableInbox>();
        services.AddScoped<TransferAuditHandler>();
        services.AddScoped<OutboxMessageClaimer>();
        services.AddScoped<OutboxMessageCompletion>();

        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();

        services.AddSingleton<IRefreshTokenProtector, Sha256RefreshTokenProtector>();

        services.AddSingleton<IClock, SystemClock>();

        services.Configure<JwtOptions>(options =>
        {
            var section = configuration.GetSection(JwtOptions.SectionName);

            options.Issuer = section["Issuer"] ?? string.Empty;

            options.Audience = section["Audience"] ?? string.Empty;

            options.SigningKey = section["SigningKey"] ?? string.Empty;

            options.AccessTokenMinutes =
                int.TryParse(section["AccessTokenMinutes"], out var minutes)
                    ? minutes
                    : 0;

            options.RefreshTokenDays =
                int.TryParse(section["RefreshTokenDays"], out var days)
                    ? days
                    : 0;
        });

        return services;
    }
}
