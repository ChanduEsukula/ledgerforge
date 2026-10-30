using Banking.Application.Messaging.IntegrationEvents;
using Banking.Infrastructure.Inbox;

namespace Banking.UnitTests.Inbox;

public sealed class TransferAuditTests
{
    private static readonly TransferCompletedIntegrationEvent Message = new(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10.00m, "audit", DateTimeOffset.Parse("2026-01-01T00:00:00Z"));

    [Fact]
    public void Fingerprint_is_deterministic_and_normalizes_decimal_scale_and_timestamp_offset()
    {
        Assert.Equal(TransferAuditHandler.Fingerprint(Message), TransferAuditHandler.Fingerprint(Message with
        { Amount = 10.0m, OccurredOn = Message.OccurredOn.ToOffset(TimeSpan.FromHours(3)) }));
        Assert.Equal(64, TransferAuditHandler.Fingerprint(Message).Length);
    }

    [Theory]
    [InlineData("amount")]
    [InlineData("description")]
    [InlineData("transfer")]
    [InlineData("source")]
    [InlineData("destination")]
    [InlineData("occurred")]
    public void Semantic_payload_changes_have_different_fingerprints(string field)
    {
        var changed = field switch
        {
            "amount" => Message with { Amount = 11m },
            "description" => Message with { Description = "changed" },
            "transfer" => Message with { TransferId = Guid.NewGuid() },
            "source" => Message with { SourceAccountId = Guid.NewGuid() },
            "destination" => Message with { DestinationAccountId = Guid.NewGuid() },
            _ => Message with { OccurredOn = Message.OccurredOn.AddSeconds(1) }
        };
        Assert.NotEqual(TransferAuditHandler.Fingerprint(Message), TransferAuditHandler.Fingerprint(changed));
    }
}
