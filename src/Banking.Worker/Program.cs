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

// Establish durable receive topology before the outbox publisher starts publishing.
builder.Services.Configure<MassTransitHostOptions>(options => options.WaitUntilStarted = true);
builder.Services.AddMassTransit(bus =>
{
    bus.AddConsumer<TransferAuditConsumer>();
    bus.UsingRabbitMq((context, configurator) =>
    {
        var rabbitMq = builder.Configuration.GetSection("RabbitMq");

        var host = rabbitMq["Host"] ?? "localhost";

        var port = ushort.TryParse(rabbitMq["Port"], out var configuredPort)
            && configuredPort > 0
                ? configuredPort
                : (ushort)5672;

        configurator.ReceiveEndpoint(TransferAuditConsumer.QueueName, endpoint =>
            TransferAuditConsumer.Configure(endpoint, context));

        configurator.Host(host, port, "/", credentials =>
        {
            credentials.Username(rabbitMq["Username"] ?? "guest");
            credentials.Password(rabbitMq["Password"] ?? "guest");
        });
    });
});

builder.Services.AddHostedService<OutboxPublisherWorker>();
builder.Services.AddHostedService<InboxRetentionWorker>();

var host = builder.Build();

host.Run();
