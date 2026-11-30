using System.Security.Cryptography;
using System.Text;
using Banking.Application.Abstractions.Clock;
using Banking.Application.Accounts;
using Banking.Application.Auth;
using Banking.Application.Demo;
using Banking.Application.Deposits;
using Banking.Infrastructure.Auth;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Banking.Infrastructure.Demo;

internal sealed class DemoSessionService(
    BankingDbContext dbContext,
    IAccountService accounts,
    IDepositService deposits,
    IPasswordHasher passwordHasher,
    IClock clock,
    IOptions<JwtOptions> jwtOptions,
    IOptions<DemoSessionOptions> demoOptions) : IDemoSessionService
{
    public async Task<DemoSessionResponse?> ProvisionAsync(string clientAddress, CancellationToken cancellationToken)
    {
        if (!demoOptions.Value.Enabled)
        {
            throw new InvalidOperationException("Demo mode is disabled.");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        // Serialize the bounded provisioning operation across all API processes.
        await dbContext.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(748310052)", cancellationToken);
        var now = clock.UtcNow;
        var dayStart = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var hourStart = now.AddHours(-1);
        var addressHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clientAddress)));
        var options = demoOptions.Value;
        if (await dbContext.DemoSessions.CountAsync(session => session.CreatedAt >= dayStart, cancellationToken)
                >= options.MaxSessionsPerDay
            || await dbContext.DemoSessions.CountAsync(session => session.ClientAddressHash == addressHash
                && session.CreatedAt >= hourStart, cancellationToken) >= options.MaxSessionsPerIpPerHour)
        {
            return null;
        }

        if (options.PruneExpiredPendingOutboxHours > 0)
        {
            var outboxCutoff = now.AddHours(-options.PruneExpiredPendingOutboxHours);
            // Strictly scope destructive cleanup to explicitly identified expired demo session accounts
            // using structured JSONB field extraction (no fragile substring matching).
            // Non-demo (Admin/Customer) outbox rows are never pruned, preserving eventual delivery guarantees.
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                DELETE FROM outbox_messages
                WHERE id IN (
                    SELECT om.id
                    FROM outbox_messages om
                    WHERE om.status = 'Pending'
                      AND om.occurred_on < {outboxCutoff}
                      AND EXISTS (
                          SELECT 1
                          FROM demo_sessions ds
                          WHERE ds.expires_at < {outboxCutoff}
                            AND (
                                om.payload ->> 'accountId' IN (ds.checking_account_id::text, ds.savings_account_id::text)
                                OR om.payload ->> 'sourceAccountId' IN (ds.checking_account_id::text, ds.savings_account_id::text)
                                OR om.payload ->> 'destinationAccountId' IN (ds.checking_account_id::text, ds.savings_account_id::text)
                            )
                      )
                    ORDER BY om.occurred_on
                    LIMIT 200
                )
                """,
                cancellationToken);
        }

        var id = Guid.NewGuid();
        var email = $"demo-{id:N}@ledgerforge.invalid";
        var user = new UserRecord
        {
            Id = id,
            Email = email,
            NormalizedEmail = email,
            PasswordHash = passwordHasher.Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
            Role = UserRoles.Customer,
            CreatedAt = now
        };
        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync(cancellationToken);
        var checking = await accounts.OpenAsync(new OpenAccountCommand(id, UserRoles.Customer), cancellationToken);
        var savings = await accounts.OpenAsync(new OpenAccountCommand(id, UserRoles.Customer), cancellationToken);
        await deposits.DepositAsync(new DepositMoneyCommand(
            checking.AccountId, 1_000m, "Fictional demo starting funds", $"demo-funding-{id:N}", id, UserRoles.Customer),
            cancellationToken);

        var expiresAt = now.AddMinutes(15);
        dbContext.DemoSessions.Add(new DemoSessionRecord
        {
            Id = id,
            CheckingAccountId = checking.AccountId,
            SavingsAccountId = savings.AccountId,
            CreatedAt = now,
            ExpiresAt = expiresAt,
            ClientAddressHash = addressHash
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        var token = JwtTokenFactory.Create(user, jwtOptions.Value, expiresAt, isDemo: true);
        await transaction.CommitAsync(cancellationToken);
        return new DemoSessionResponse(id, token, expiresAt,
        [
            new(checking.AccountId, "Demo Checking", 1_000m),
            new(savings.AccountId, "Demo Savings", 0m)
        ]);
    }

    public Task<DemoSessionAccess?> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        return dbContext.DemoSessions.AsNoTracking().Where(session => session.Id == userId)
            .Select(session => new DemoSessionAccess(session.ExpiresAt, session.CheckingAccountId, session.SavingsAccountId))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> TryConsumeWriteAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        // Separate committed admission: failed/invalid/replayed attempts also spend budget.
        // PostgreSQL rechecks the predicate after waiting for concurrent updates.
        return await dbContext.DemoSessions
            .Where(session => session.Id == userId && session.ExpiresAt > now && session.WriteAttempts < 20)
            .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.WriteAttempts,
                session => session.WriteAttempts + 1), cancellationToken) == 1;
    }
}
