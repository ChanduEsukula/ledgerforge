namespace Banking.Infrastructure.Demo;

public sealed class DemoSessionRecord
{
    // The session identity is its dedicated synthetic customer's identity.
    public Guid Id { get; init; }

    public Guid CheckingAccountId { get; init; }

    public Guid SavingsAccountId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public string ClientAddressHash { get; init; } = string.Empty;

    public int WriteAttempts { get; set; }
}
