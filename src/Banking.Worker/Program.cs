using Banking.Application.Observability;
using Banking.Infrastructure;
using Banking.Worker;
using MassTransit;
using MassTransit.Logging;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = Host.CreateApplicationBuilder(args);

builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);

builder.Services.AddInfrastructure(builder.Configuration);
var enableConsoleExporter = !bool.TryParse(
    builder.Configuration["Observability:EnableConsoleExporter"],
    out var configuredConsoleExporter) || configuredConsoleExporter;
var enableConsoleMetricsExporter = bool.TryParse(
    builder.Configuration["Observability:EnableConsoleMetricsExporter"],
    out var configuredConsoleMetrics) && configuredConsoleMetrics;
var otlpEndpoint = OtlpEndpointValidator.ParseOptional(
    builder.Configuration["Observability:OtlpEndpoint"]
    ?? builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("Banking.Worker"))
    .WithTracing(tracing =>
    {
        tracing.AddSource(OperationTelemetry.SourceName, DiagnosticHeaders.DefaultListenerName);
        if (enableConsoleExporter)
        {
            tracing.AddConsoleExporter();
        }

        if (otlpEndpoint is not null)
        {
            tracing.AddOtlpExporter(options => options.Endpoint = otlpEndpoint);
        }
    })
    .WithMetrics(metrics =>
    {
        metrics.AddMeter(OperationMetrics.MeterName);
        if (enableConsoleMetricsExporter)
        {
            metrics.AddConsoleExporter();
        }

        if (otlpEndpoint is not null)
        {
            metrics.AddOtlpExporter(options => options.Endpoint = otlpEndpoint);
        }
    });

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
