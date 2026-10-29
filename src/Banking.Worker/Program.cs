using Banking.Application.Observability;
using Banking.Infrastructure;
using Banking.Worker;
using MassTransit;
using MassTransit.Logging;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = Host.CreateApplicationBuilder(args);

builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("Banking.Worker"))
    .WithTracing(tracing => tracing
        .AddSource(OperationTelemetry.SourceName, DiagnosticHeaders.DefaultListenerName)
        .AddConsoleExporter());

builder.Services.AddMassTransit(bus =>
{
    bus.UsingRabbitMq((context, configurator) =>
    {
        var rabbitMq = builder.Configuration.GetSection("RabbitMq");

        var host = rabbitMq["Host"] ?? "localhost";

        var port = ushort.TryParse(rabbitMq["Port"], out var configuredPort)
            && configuredPort > 0
                ? configuredPort
                : (ushort)5672;

        configurator.Host(host, port, "/", credentials =>
        {
            credentials.Username(rabbitMq["Username"] ?? "guest");
            credentials.Password(rabbitMq["Password"] ?? "guest");
        });
    });
});

builder.Services.AddHostedService<OutboxPublisherWorker>();

var host = builder.Build();

host.Run();
