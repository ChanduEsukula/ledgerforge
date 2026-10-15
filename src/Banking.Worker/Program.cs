using Banking.Infrastructure;
using Banking.Worker;
using MassTransit;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);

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
