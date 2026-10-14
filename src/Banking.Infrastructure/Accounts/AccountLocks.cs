using Banking.Application.Exceptions;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Accounts;

internal static class AccountLocks
{
    public static async Task<IReadOnlyDictionary<Guid, AccountReadModel>> AcquireAsync(
        BankingDbContext dbContext,
        IEnumerable<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Account locks require a caller-owned transaction.");
        }

        var accounts = new Dictionary<Guid, AccountReadModel>();
        // Every writer uses the same ordering, including the destination of a transfer.
        foreach (var id in accountIds.Distinct().Order())
        {
            var alreadyTracked = dbContext.AccountsReadModel.Local.Any(account => account.Id == id);
            var account = await dbContext.AccountsReadModel
                .FromSqlInterpolated($"SELECT * FROM accounts_read_model WHERE id = {id} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new NotFoundException("Account was not found.");

            if (alreadyTracked)
            {
                await dbContext.Entry(account).ReloadAsync(cancellationToken);
            }

            accounts.Add(id, account);
        }

        return accounts;
    }
}
