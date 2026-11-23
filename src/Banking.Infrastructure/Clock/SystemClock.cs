using Banking.Application.Abstractions.Clock;
using Banking.Domain.Time;

namespace Banking.Infrastructure.Clock;

internal sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => UtcTimestamp.Now();
}

