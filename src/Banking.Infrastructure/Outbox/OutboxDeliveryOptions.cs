namespace Banking.Infrastructure.Outbox;

public sealed class OutboxDeliveryOptions
{
    public int MaxAttempts { get; set; } = 5;
    public int LeaseSeconds { get; set; } = 60;
    public int MaxRetryDelaySeconds { get; set; } = 60;
}
