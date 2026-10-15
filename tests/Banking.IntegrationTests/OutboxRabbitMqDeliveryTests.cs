using System.Globalization;
using System.Text;
using System.Text.Json;
using Banking.Infrastructure;
using Banking.Infrastructure.Outbox;
using Banking.IntegrationTests.Support;
using Banking.Worker;
using FluentAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OutboxRabbitMqDeliveryTests(BankingApiFactory factory)
{
    [Fact]
    public async Task should_publish_deposit_event_to_rabbitmq()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);

        var user = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(user.AccessToken);

        var queueName = $"ledgerforge-test-{Guid.NewGuid():N}";

        // MassTransit uses the event namespace and type for its exchange.
        var exchangeName =
            "Banking.Application.Messaging.IntegrationEvents:MoneyDepositedIntegrationEvent";

        var connectionFactory = new ConnectionFactory
        {
            HostName = factory.RabbitMqHost,
            Port = factory.RabbitMqPort,
            UserName = factory.RabbitMqUsername,
            Password = factory.RabbitMqPassword
        };

        using var connection = connectionFactory.CreateConnection();
        using var channel = connection.CreateModel();

        // Create a dedicated queue before publishing.
        channel.QueueDeclare(
            queue: queueName,
            durable: false,
            exclusive: false,
            autoDelete: true,
            arguments: null);

        // The exchange must exist before binding the queue.
        channel.ExchangeDeclare(
            exchange: exchangeName,
            type: ExchangeType.Fanout,
            durable: true,
            autoDelete: false,
            arguments: null);

        channel.QueueBind(
            queue: queueName,
            exchange: exchangeName,
            routingKey: "");

        try
        {
            // Generate a real deposit event through the API.
            _ = await api.DepositAsync(
                user.AccessToken,
                account.AccountId,
                100m,
                $"deposit-{Guid.NewGuid():N}");

            // PostgreSQL stores Payload as jsonb.
            // Load matching event records, then inspect their JSON in memory.
            var depositMessages = await factory.ExecuteDbContextAsync(db =>
                db.OutboxMessages
                    .AsNoTracking()
                    .Where(message =>
                        message.Type.Contains("MoneyDepositedIntegrationEvent"))
                    .ToListAsync());

            var outboxMessage = depositMessages.Single(message =>
            {
                using var document = JsonDocument.Parse(message.Payload);

                var accountId = document.RootElement
                    .GetProperty("accountId")
                    .GetGuid();

                return accountId == account.AccountId;
            });

            outboxMessage.Status.Should().Be(OutboxStatus.Pending);

            // Configure a host using the same PostgreSQL and RabbitMQ
            // containers as the API integration tests.
            var builder = Host.CreateApplicationBuilder();

            builder.Configuration["ConnectionStrings:Postgres"] =
                factory.PostgresConnectionString;

            builder.Configuration["RabbitMq:Host"] =
                factory.RabbitMqHost;

            builder.Configuration["RabbitMq:Port"] =
                factory.RabbitMqPort.ToString();

            builder.Configuration["RabbitMq:Username"] =
                factory.RabbitMqUsername;

            builder.Configuration["RabbitMq:Password"] =
                factory.RabbitMqPassword;

            builder.Services.AddInfrastructure(builder.Configuration);

            builder.Services.AddMassTransit(bus =>
            {
                bus.UsingRabbitMq((context, configurator) =>
                {
                    configurator.Host(
                        factory.RabbitMqHost,
                        (ushort)factory.RabbitMqPort,
                        "/",
                        credentials =>
                        {
                            credentials.Username(factory.RabbitMqUsername);
                            credentials.Password(factory.RabbitMqPassword);
                        });
                });
            });

            builder.Services.AddHostedService<OutboxPublisherWorker>();

            using var host = builder.Build();

            await host.StartAsync();

            try
            {
                // Other integration tests may have pending deposit events.
                // Keep reading until we receive the event for this account.
                var matchingEventReceived = false;

                using var timeout = new CancellationTokenSource(
                    TimeSpan.FromSeconds(45));

                while (!timeout.IsCancellationRequested)
                {
                    var delivery = channel.BasicGet(
                        queue: queueName,
                        autoAck: true);

                    if (delivery is null)
                    {
                        await Task.Delay(200);
                        continue;
                    }

                    var messageJson = Encoding.UTF8.GetString(
                        delivery.Body.ToArray());

                    using var deliveredDocument =
                        JsonDocument.Parse(messageJson);

                    // MassTransit wraps the event in a JSON envelope.
                    var eventPayload = deliveredDocument.RootElement
                        .GetProperty("message");

                    var deliveredAccountId = eventPayload
                        .GetProperty("accountId")
                        .GetGuid();

                    // Ignore events created by other integration tests.
                    if (deliveredAccountId != account.AccountId)
                    {
                        continue;
                    }

                    // MassTransit may serialize decimal values as strings.
                    // Support both string and numeric representations.
                    var amountElement = eventPayload.GetProperty("amount");

                    var deliveredAmount = amountElement.ValueKind switch
                    {
                        JsonValueKind.Number => amountElement.GetDecimal(),

                        JsonValueKind.String => decimal.Parse(
                            amountElement.GetString()!,
                            CultureInfo.InvariantCulture),

                        _ => throw new InvalidOperationException(
                            $"Unexpected amount JSON type: {amountElement.ValueKind}")
                    };

                    // Validate the matching deposit event.
                    deliveredAccountId.Should().Be(account.AccountId);
                    deliveredAmount.Should().Be(100m);

                    matchingEventReceived = true;
                    break;
                }

                matchingEventReceived.Should().BeTrue(
                    "the worker should publish the deposit event for this test account");

                // Verify that the outbox message becomes Processed.
                var processed = false;

                using var statusTimeout = new CancellationTokenSource(
                    TimeSpan.FromSeconds(15));

                while (!statusTimeout.IsCancellationRequested)
                {
                    processed = await factory.ExecuteDbContextAsync(db =>
                        db.OutboxMessages
                            .AsNoTracking()
                            .AnyAsync(message =>
                                message.Id == outboxMessage.Id
                                && message.Status == OutboxStatus.Processed));

                    if (processed)
                    {
                        break;
                    }

                    await Task.Delay(200);
                }

                processed.Should().BeTrue(
                    "the outbox message should be marked processed after publishing");
            }
            finally
            {
                await host.StopAsync();
            }
        }
        finally
        {
            channel.QueueDelete(queueName);
        }
    }
}
