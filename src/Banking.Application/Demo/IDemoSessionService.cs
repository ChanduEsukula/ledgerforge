namespace Banking.Application.Demo;

public interface IDemoSessionService
{
    Task<DemoSessionResponse?> ProvisionAsync(string clientAddress, CancellationToken cancellationToken);

    Task<DemoSessionAccess?> GetAsync(Guid userId, CancellationToken cancellationToken);

    Task<bool> TryConsumeWriteAsync(Guid userId, CancellationToken cancellationToken);
}

public sealed record DemoSessionAccess(
    DateTimeOffset ExpiresAt,
    Guid CheckingAccountId,
    Guid SavingsAccountId);

public sealed record DemoAccountResponse(Guid AccountId, string Name, decimal Balance);

public sealed record DemoSessionResponse(
    Guid SessionId,
    string AccessToken,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<DemoAccountResponse> Accounts);
