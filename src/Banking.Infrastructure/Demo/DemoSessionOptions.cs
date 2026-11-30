namespace Banking.Infrastructure.Demo;

public sealed class DemoSessionOptions
{
    public bool Enabled { get; set; }

    public bool AllowAdminLogin { get; set; }

    public int MaxSessionsPerDay { get; set; } = 100;

    public int MaxSessionsPerIpPerHour { get; set; } = 5;

    /// <summary>
    /// When > 0 and demo mode is enabled (e.g., public demo deployed without a 24/7 RabbitMQ worker),
    /// bounds outbox_messages table growth by pruning abandoned Pending rows older than this many hours
    /// during demo session provisioning (zero idle polling; never touches ledger tables).
    /// </summary>
    public int PruneExpiredPendingOutboxHours { get; set; }
}
