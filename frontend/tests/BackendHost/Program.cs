using System.Runtime.InteropServices;
using Banking.Infrastructure.Demo;
using Banking.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

// Real API/Kestrel + existing disposable PostgreSQL/Redis/RabbitMQ test fixture.
// Never connects to the developer's existing Compose database.
var factory = new BankingApiFactory
{
    ConfigureHost = builder =>
    {
        builder.UseContentRoot(Path.GetFullPath("../src/Banking.Api"));
        builder.ConfigureServices(services => services.PostConfigure<DemoSessionOptions>(options =>
        {
            options.Enabled = true;
            // Test-host-only limits let the browser suite provision independent sessions.
            options.MaxSessionsPerDay = 500;
            options.MaxSessionsPerIpPerHour = 500;
        }));
    }
};
factory.UseKestrel(15001);
try
{
    Console.Error.WriteLine("Starting disposable PostgreSQL-backed browser-test API...");
    await factory.InitializeAsync();
    using var client = factory.CreateClient();
    using var stop = new CancellationTokenSource();
    using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
    {
        context.Cancel = true;
        stop.Cancel();
    });
    Console.CancelKeyPress += (_, args) => { args.Cancel = true; stop.Cancel(); };
    Console.Error.WriteLine($"Browser-test API ready at {client.BaseAddress} (disposable data only).");
    try
    {
        await Task.Delay(Timeout.Infinite, stop.Token);
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
    }
}
finally
{
    await ((Xunit.IAsyncLifetime)factory).DisposeAsync();
}
