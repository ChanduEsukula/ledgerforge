using Banking.Domain.Time;

namespace Banking.UnitTests.ValueObjects;

public sealed class UtcTimestampTests
{
    [Fact]
    public void TruncateToMicroseconds_removes_sub_microsecond_ticks_and_normalizes_to_utc()
    {
        var nonUtcWith100NsTicks = new DateTimeOffset(2026, 11, 23, 15, 30, 45, TimeSpan.FromHours(-6))
            .AddTicks(1234567);

        var normalized = UtcTimestamp.TruncateToMicroseconds(nonUtcWith100NsTicks);

        Assert.Equal(TimeSpan.Zero, normalized.Offset);
        Assert.Equal(0, normalized.Ticks % TimeSpan.TicksPerMicrosecond);
        Assert.Equal(nonUtcWith100NsTicks.ToUniversalTime().Ticks - 7, normalized.Ticks);
    }

    [Fact]
    public void Now_returns_utc_with_microsecond_precision()
    {
        var now = UtcTimestamp.Now();

        Assert.Equal(TimeSpan.Zero, now.Offset);
        Assert.Equal(0, now.Ticks % TimeSpan.TicksPerMicrosecond);
    }
}
