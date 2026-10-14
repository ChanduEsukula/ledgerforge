using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Idempotency;

internal static class IdempotencyLocks
{
    public static Task AcquireAsync(
        BankingDbContext dbContext,
        Guid userId,
        string operationType,
        string key,
        CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Idempotency locks require a caller-owned transaction.");
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{operationType}:{userId:N}:{key}"));
        var lockId = BinaryPrimitives.ReadInt64BigEndian(hash);
        // Hash collisions only serialize unrelated keys; the full unique DB key is authoritative.
        return dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({lockId})", cancellationToken);
    }
}
