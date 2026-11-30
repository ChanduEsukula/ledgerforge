namespace Banking.Infrastructure.Planning;

public sealed class TransactionCategoryAssignmentRecord
{
    public Guid Id { get; init; }

    public Guid OwnerUserId { get; init; }

    public Guid OperationId { get; init; }

    public string Category { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; }
}
