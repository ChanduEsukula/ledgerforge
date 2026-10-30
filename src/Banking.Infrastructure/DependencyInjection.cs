using Banking.Application.Abstractions.Clock;
using Banking.Application.Abstractions.Persistence;
using Banking.Application.Accounts;
using Banking.Application.Auth;
using Banking.Application.Demo;
using Banking.Application.Deposits;
using Banking.Application.Ledger;
using Banking.Application.Messaging;
using Banking.Application.Observability;
using Banking.Application.PaySim;
using Banking.Application.Pix;
using Banking.Application.Statements;
using Banking.Application.Transfers;
using Banking.Infrastructure.Accounts;
using Banking.Infrastructure.Auth;
using Banking.Infrastructure.Clock;
using Banking.Infrastructure.Demo;
using Banking.Infrastructure.Deposits;
using Banking.Infrastructure.Inbox;
using Banking.Infrastructure.Ledger;
using Banking.Infrastructure.Outbox;
using Banking.Infrastructure.PaySim;
using Banking.Infrastructure.Persistence;
using Banking.Infrastructure.Persistence.EventStore;
using Banking.Infrastructure.Pix;
using Banking.Infrastructure.Statements;
using Banking.Infrastructure.Transfers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Banking.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException(
                "Connection string 'Postgres' was not configured.");

        services.AddScoped<OperationContext>();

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
                options.MaxSessionsPerDay = int.TryParse(section["MaxSessionsPerDay"] ?? "100", out var daily) ? daily : 0;
                options.MaxSessionsPerIpPerHour = int.TryParse(section["MaxSessionsPerIpPerHour"] ?? "5", out var hourly) ? hourly : 0;
            })
            .Validate(options => options.MaxSessionsPerDay > 0 && options.MaxSessionsPerIpPerHour > 0,
                "Demo provisioning limits must be positive.")
            .ValidateOnStart();
        services.AddScoped<IDemoSessionService, DemoSessionService>();

        services.AddScoped<IDepositService, DepositService>();

        services.AddScoped<LedgerPoster>();
        services.AddScoped<ILedgerQueryService, LedgerQueryService>();

        services.AddScoped<TransferService>();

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

        services.AddScoped<IOutboxWriter, OutboxWriter>();

        // Transactional outbox processing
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
