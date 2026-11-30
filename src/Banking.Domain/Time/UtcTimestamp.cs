namespace Banking.Domain.Time;

/// <summary>
/// Normalizes UTC timestamps to microsecond precision to match PostgreSQL timestamptz
/// storage across operating systems (Linux 100-nanosecond vs macOS microsecond clocks).
/// </summary>
public static class UtcTimestamp
{
    public static DateTimeOffset Now() => TruncateToMicroseconds(DateTimeOffset.UtcNow);

    public static DateTimeOffset TruncateToMicroseconds(DateTimeOffset timestamp)
    {
        var utc = timestamp.ToUniversalTime();
        var truncatedTicks = utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMicrosecond);
        return new DateTimeOffset(truncatedTicks, TimeSpan.Zero);
    }
}
