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

        var virtualHost = !string.IsNullOrWhiteSpace(rabbitMq["VirtualHost"])
            ? rabbitMq["VirtualHost"]!
            : "/";

        var useSsl = bool.TryParse(rabbitMq["UseSsl"], out var configuredSsl) && configuredSsl;

        configurator.ReceiveEndpoint(TransferAuditConsumer.QueueName, endpoint =>
            TransferAuditConsumer.Configure(endpoint, context));

        configurator.Host(host, port, virtualHost, credentials =>
        {
            credentials.Username(rabbitMq["Username"] ?? "guest");
            credentials.Password(rabbitMq["Password"] ?? "guest");
            if (useSsl)
            {
                credentials.UseSsl(ssl => ssl.Protocol = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13);
            }
        });
    });
});

builder.Services.AddHostedService<OutboxPublisherWorker>();
builder.Services.AddHostedService<InboxRetentionWorker>();

var host = builder.Build();

host.Run();
