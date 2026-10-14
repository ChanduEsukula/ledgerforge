using Banking.Infrastructure;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Banking.IntegrationTests.Support;

internal static class PersistenceTestScope
{
    public static ServiceProvider CreateProvider(BankingApiFactory factory, params IInterceptor[] interceptors)
    {
        var services = new ServiceCollection();
        var configuration = factory.Services.GetRequiredService<IConfiguration>();
        services.AddInfrastructure(configuration);
        services.AddScoped(_ => new DbContextOptionsBuilder<BankingDbContext>()
            .UseNpgsql(configuration.GetConnectionString("Postgres"))
            .AddInterceptors(interceptors)
            .Options);
        return services.BuildServiceProvider();
    }
}

internal sealed class InjectedPersistenceFailureException : Exception;

internal sealed class ProjectionSaveInterceptor(bool fail) : SaveChangesInterceptor
{
    public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context!.ChangeTracker.Entries<Banking.Infrastructure.Accounts.AccountReadModel>()
            .Any(entry => entry.State is EntityState.Added or EntityState.Modified))
        {
            Reached.TrySetResult();
            if (fail)
            {
                throw new InjectedPersistenceFailureException();
            }

            await Release.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
        }

        return result;
    }
}

internal sealed class AccountQueryObserver : DbCommandInterceptor
{
    public TaskCompletionSource<string> Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override ValueTask<InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
        System.Data.Common.DbCommand command,
        CommandEventData eventData,
        InterceptionResult<System.Data.Common.DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("accounts_read_model", StringComparison.Ordinal))
        {
            Reached.TrySetResult(command.CommandText);
        }

        return ValueTask.FromResult(result);
    }
}
