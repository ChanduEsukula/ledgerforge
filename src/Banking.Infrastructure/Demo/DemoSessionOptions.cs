namespace Banking.Infrastructure.Demo;

public sealed class DemoSessionOptions
{
    public bool Enabled { get; set; }

    public int MaxSessionsPerDay { get; set; } = 100;

    public int MaxSessionsPerIpPerHour { get; set; } = 5;
}
