using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Banking.Application.Messaging.IntegrationEvents;
using Banking.Application.Observability;
using Banking.Infrastructure;
using Banking.Infrastructure.Inbox;
using Banking.Infrastructure.Persistence;
using Banking.IntegrationTests.Support;
using Banking.Worker;
using MassTransit;
using MassTransit.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Trace;
using RabbitMQ.Client;

namespace Banking.IntegrationTests;

[Collection("Inbox")]
public sealed class InboxRabbitMqTests(BankingApiFactory factory)
{
    [Fact]
    public async Task Actual_outbox_publication_is_consumed_and_duplicate_is_acknowledged_without_new_effect()
    {
        var setup = await SetupAsync();
        var probe = new Probe(setup.Envelope.MessageId);
        using var host = BuildHost(QueueName(), probe);
        await host.StartAsync();
        using var publisher = ActivatorUtilities.CreateInstance<OutboxPublisherWorker>(host.Services);
        await publisher.StartAsync(default);
        try
        {
            await WaitAsync(() => probe.Count >= 1);
            var completed = await InboxAsync(setup);
            Assert.Equal(InboxStatus.Completed, completed.Status);
            Assert.Equal(setup.Envelope.OperationId, completed.OperationId);
            Assert.Equal(setup.Envelope.CorrelationId, completed.CorrelationId);
            Assert.Equal(setup.Envelope.CausationId, completed.CausationId);
            Assert.Equal(setup.Envelope.RequestId, completed.RequestId);
            Assert.True(OperationHeaders.TryParseParent(completed.TraceParent, out var consumedParent));
            Assert.True(OperationHeaders.TryParseParent(setup.Envelope.TraceParent, out var originalParent));
            Assert.Equal(originalParent.TraceId, consumedParent.TraceId);
            await PublishAsync(host, setup);
            await WaitAsync(() => probe.Count >= 2);
            Assert.Equal(completed.CompletedAt, (await InboxAsync(setup)).CompletedAt);
            Assert.Equal(1, (await InboxAsync(setup)).AttemptCount);
            await AssertReceiptAndBalancesAsync(setup);
        }
        finally
        {
            await publisher.StopAsync(default);
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Connection_loss_after_database_commit_before_ack_redelivers_to_restarted_consumer()
    {
        var setup = await SetupAsync();
        var queue = QueueName();
        using var producer = BuildHost(null);
        await producer.StartAsync();
        // A real broker delivery is held unacknowledged while the real inbox work commits.
        using (var connection = Connect())
        using (var channel = connection.CreateModel())
        {
            Declare(channel, queue);
            await PublishAsync(producer, setup);
            var delivery = await ReadAsync(channel, queue, autoAck: false);
            using var delivered = JsonDocument.Parse(delivery.Body.ToArray());
            Assert.Equal(setup.Envelope.MessageId, delivered.RootElement.GetProperty("messageId").GetGuid());
            using var scope = factory.Services.CreateScope();
            var handler = scope.ServiceProvider.GetRequiredService<TransferAuditHandler>();
            await scope.ServiceProvider.GetRequiredService<DurableInbox>().ProcessAsync(setup.Envelope,
                ct => handler.VerifyAsync(setup.Message, setup.Envelope.MessageId, ct), default);
            Assert.Equal(InboxStatus.Completed, (await InboxAsync(setup)).Status);
            // Closing the connection without BasicAck is the broker-visible failure window.
            connection.Close();
        }
        var probe = new Probe(setup.Envelope.MessageId);
        using var restarted = BuildHost(queue, probe);
        await restarted.StartAsync();
        await WaitAsync(() => probe.Count > 0);
        Assert.True(probe.Redelivered);
        Assert.Equal(1, (await InboxAsync(setup)).AttemptCount);
        await AssertReceiptAndBalancesAsync(setup);
        await restarted.StopAsync();
        await producer.StopAsync();
    }

    [Fact]
    public async Task Permanent_failure_is_parked_in_real_error_queue_without_financial_changes()
    {
        var setup = await SetupAsync();
        setup = setup with
        {
            Message = setup.Message with { Amount = setup.Message.Amount + 1m },
            Envelope = setup.Envelope with { MessageId = Guid.NewGuid() }
        };
        var queue = QueueName();
        using var connection = Connect();
        using var channel = connection.CreateModel();
        channel.QueueDeclare(queue + "_error", durable: true, exclusive: false, autoDelete: false);
        using var host = BuildHost(queue);
        await host.StartAsync();
        try
        {
            await PublishAsync(host, setup);
            var error = await ReadAsync(channel, queue + "_error", autoAck: true);
            using var payload = JsonDocument.Parse(error.Body.ToArray());
            Assert.Equal(setup.Envelope.MessageId, payload.RootElement.GetProperty("messageId").GetGuid());
            var saved = await InboxAsync(setup);
            Assert.Equal(InboxStatus.Failed, saved.Status);
            Assert.Equal(1, saved.AttemptCount);
            Assert.Equal("TransferOutcomeMismatch", saved.LastErrorCode);
            Assert.Equal(0, await factory.ExecuteDbContextAsync(db => db.TransferAuditReceipts.CountAsync(r => r.TransferId == setup.Message.TransferId)));
            await AssertBalancesAsync(setup);
        }
        finally { await host.StopAsync(); }
    }

    [Fact]
    public async Task Retry_exhaustion_parks_delivery_after_five_real_broker_attempts()
    {
        var setup = await SetupAsync();
        // Well-formed event whose committed transfer is absent: genuinely retryable.
        setup = setup with
        {
            Message = setup.Message with { TransferId = Guid.NewGuid() },
            Envelope = setup.Envelope with { MessageId = Guid.NewGuid() }
        };
        var queue = QueueName();
        using var connection = Connect();
        using var channel = connection.CreateModel();
        channel.QueueDeclare(queue + "_error", durable: true, exclusive: false, autoDelete: false);
        using var host = BuildHost(queue);
        await host.StartAsync();
        try
        {
            await PublishAsync(host, setup);
            var delivery = await ReadAsync(channel, queue + "_error", autoAck: true, timeoutSeconds: 120);
            Assert.NotEmpty(delivery.Body.ToArray());
            var saved = await InboxAsync(setup);
            Assert.Equal(InboxStatus.Failed, saved.Status);
            Assert.Equal(5, saved.AttemptCount);
            Assert.Equal("CommittedTransferUnavailable", saved.LastErrorCode);
            Assert.Equal(0, await factory.ExecuteDbContextAsync(db => db.TransferAuditReceipts.CountAsync(r => r.TransferId == setup.Message.TransferId)));
        }
        finally { await host.StopAsync(); }
    }

    [Fact]
    public async Task Malformed_transport_payload_reaches_error_queue_without_creating_inbox_state()
    {
        var queue = QueueName();
        using var host = BuildHost(queue);
        await host.StartAsync();
        using var connection = Connect();
        using var channel = connection.CreateModel();
        channel.QueueDeclare(queue + "_error", durable: true, exclusive: false, autoDelete: false);
        var count = await factory.ExecuteDbContextAsync(db => db.InboxMessages.CountAsync());
        try
        {
            var properties = channel.CreateBasicProperties();
            properties.ContentType = "application/vnd.masstransit+json";
            channel.BasicPublish("", queue, properties, Encoding.UTF8.GetBytes("{malformed-json"));
            var error = await ReadAsync(channel, queue + "_error", autoAck: true);
            Assert.Equal("{malformed-json", Encoding.UTF8.GetString(error.Body.Span));
            Assert.Equal(count, await factory.ExecuteDbContextAsync(db => db.InboxMessages.CountAsync()));
        }
        finally { await host.StopAsync(); }
    }

    [Fact]
    public async Task Invalid_oversized_and_injection_headers_do_not_enter_durable_metadata()
    {
        var setup = await SetupAsync();
        var probe = new Probe(setup.Envelope.MessageId);
        using var host = BuildHost(QueueName(), probe);
        await host.StartAsync();
        try
        {
            await host.Services.GetRequiredService<IBus>().Publish(setup.Message, context =>
            {
                context.MessageId = setup.Envelope.MessageId;
                context.CorrelationId = setup.Envelope.CorrelationId;
                context.Headers.Set("X-Request-ID", new string('x', 4096) + "\r\nprivate-marker");
                context.Headers.Set("traceparent", new string('a', 4096));
                context.Headers.Set("X-Operation-ID", "private-marker");
                context.Headers.Set("Authorization", "private-marker");
            });
            await WaitAsync(() => probe.Count > 0);
            var saved = await InboxAsync(setup);
            Assert.Null(saved.RequestId);
            Assert.Null(saved.TraceParent);
            Assert.Equal(setup.Message.TransferId, saved.OperationId);
            await AssertReceiptAndBalancesAsync(setup);
        }
        finally { await host.StopAsync(); }
    }

    [Fact]
    public async Task Consumer_diagnostics_exclude_private_transport_headers_and_payload()
    {
        var setup = await SetupAsync();
        const string marker = "inbox-review-private-marker";
        var captured = new ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is OperationTelemetry.SourceName or DiagnosticHeaders.DefaultListenerName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => captured.Enqueue(string.Join("|", activity.DisplayName, activity.TraceStateString,
                string.Join("|", activity.TagObjects.Select(t => t.Value)), string.Join("|", activity.Baggage.Select(b => b.Value))))
        };
        ActivitySource.AddActivityListener(listener);
        var logs = new DiagnosticLogCapture(captured);
        var probe = new Probe(setup.Envelope.MessageId);
        using var host = BuildHost(QueueName(), probe, logs);
        await host.StartAsync();
        try
        {
            await host.Services.GetRequiredService<IBus>().Publish(setup.Message, context =>
            {
                context.MessageId = setup.Envelope.MessageId;
                context.Headers.Set("traceparent", $"00-{ActivityTraceId.CreateRandom()}-{ActivitySpanId.CreateRandom()}-01");
                context.Headers.Set("tracestate", "customer=" + marker);
                context.Headers.Set("baggage", "customer=" + marker);
                context.Headers.Set("Authorization", "Bearer " + marker);
                context.Headers.Set("Cookie", "session=" + marker);
            });
            await WaitAsync(() => probe.Count > 0);
        }
        finally { await host.StopAsync(); }
        Assert.Contains(captured, value => value.Contains("inbox.consume", StringComparison.Ordinal));
        Assert.Contains(captured, value => value.Contains("Inbox Completed", StringComparison.Ordinal));
        Assert.DoesNotContain(captured, value => value.Contains(marker, StringComparison.Ordinal));
        Assert.DoesNotContain(captured, value => value.Contains(setup.Message.Description, StringComparison.Ordinal));
    }

    private sealed class DiagnosticLogCapture(ConcurrentQueue<string> captured) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Capture(captured);
        public void Dispose() { }
        private sealed class Capture(ConcurrentQueue<string> captured) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => captured.Enqueue(formatter(state, exception) + exception);
        }
    }

    private IHost BuildHost(string? queue, Probe? probe = null, ILoggerProvider? logs = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        if (logs is not null) builder.Logging.AddProvider(logs);
        builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing
            .AddSource(OperationTelemetry.SourceName, DiagnosticHeaders.DefaultListenerName));
        builder.Configuration["ConnectionStrings:Postgres"] = factory.PostgresConnectionString;
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.Configure<MassTransitHostOptions>(options => options.WaitUntilStarted = true);
        builder.Services.AddMassTransit(bus =>
        {
            if (queue is not null)
                bus.AddConsumer<TransferAuditConsumer>();
            bus.UsingRabbitMq((context, rabbit) =>
            {
                if (probe is not null) rabbit.ConnectConsumeObserver(probe);
                rabbit.Host(factory.RabbitMqHost, (ushort)factory.RabbitMqPort, "/", credentials =>
                {
                    credentials.Username(factory.RabbitMqUsername);
                    credentials.Password(factory.RabbitMqPassword);
                });
                if (queue is not null)
                    rabbit.ReceiveEndpoint(queue, endpoint => TransferAuditConsumer.Configure(endpoint, context));
            });
        });
        return builder.Build();
    }

    private static Task PublishAsync(IHost host, Setup setup) => host.Services.GetRequiredService<IBus>().Publish(setup.Message, context =>
    {
        context.MessageId = setup.Envelope.MessageId;
        context.CorrelationId = setup.Envelope.CorrelationId;
        context.InitiatorId = setup.Envelope.CausationId;
        if (setup.Envelope.TraceParent is not null)
            context.Headers.Set("traceparent", setup.Envelope.TraceParent);
        if (setup.Envelope.RequestId is Guid request)
            context.Headers.Set("X-Request-ID", request.ToString());
    });

    private async Task<Setup> SetupAsync()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var destination = await api.OpenAccountAsync(user.AccessToken);
        await api.DepositAsync(user.AccessToken, source.AccountId, 100m, Guid.NewGuid().ToString());
        var transfer = await api.TransferAsync(user.AccessToken, source.AccountId, destination.AccountId, 40m, Guid.NewGuid().ToString());
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var rows = await factory.ExecuteDbContextAsync(db => db.OutboxMessages.AsNoTracking()
            .Where(m => m.Type.StartsWith(typeof(TransferCompletedIntegrationEvent).FullName!)).ToArrayAsync());
        var row = rows.Single(m => JsonSerializer.Deserialize<TransferCompletedIntegrationEvent>(m.Payload, options)!.TransferId == transfer.TransferId);
        var message = JsonSerializer.Deserialize<TransferCompletedIntegrationEvent>(row.Payload, options)!;
        var headers = OperationHeaders.Read(row.Headers);
        return new Setup(message, new InboxEnvelope(TransferAuditHandler.ConsumerName, row.Id, TransferAuditHandler.Fingerprint(message),
            message.TransferId, row.CorrelationId, message.TransferId,
            OperationContext.ParseIdentifier(headers.GetValueOrDefault("X-Request-ID")), headers.GetValueOrDefault("traceparent")));
    }

    private async Task AssertReceiptAndBalancesAsync(Setup setup)
    {
        Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.TransferAuditReceipts.CountAsync(r => r.TransferId == setup.Message.TransferId)));
        await AssertBalancesAsync(setup);
    }

    private async Task AssertBalancesAsync(Setup setup)
    {
        await factory.ExecuteDbContextAsync(async db =>
        {
            Assert.Equal(60m, await db.AccountsReadModel.Where(a => a.Id == setup.Message.SourceAccountId).Select(a => a.Balance).SingleAsync());
            Assert.Equal(40m, await db.AccountsReadModel.Where(a => a.Id == setup.Message.DestinationAccountId).Select(a => a.Balance).SingleAsync());
            Assert.Equal(1, await db.JournalEntries.CountAsync(j => j.OperationId == setup.Message.TransferId));
            return 0;
        });
    }

    private Task<InboxMessageRecord> InboxAsync(Setup setup) => factory.ExecuteDbContextAsync(db => db.InboxMessages.AsNoTracking()
        .SingleAsync(i => i.Consumer == TransferAuditHandler.ConsumerName && i.MessageId == setup.Envelope.MessageId));

    private IConnection Connect() => new ConnectionFactory
    {
        HostName = factory.RabbitMqHost,
        Port = factory.RabbitMqPort,
        UserName = factory.RabbitMqUsername,
        Password = factory.RabbitMqPassword
    }.CreateConnection();

    private static void Declare(IModel channel, string queue)
    {
        channel.QueueDeclare(queue, durable: true, exclusive: false, autoDelete: false);
        const string exchange = "Banking.Application.Messaging.IntegrationEvents:TransferCompletedIntegrationEvent";
        channel.ExchangeDeclare(exchange, ExchangeType.Fanout, durable: true);
        channel.QueueBind(queue, exchange, "");
    }

    private static string QueueName() => "inbox-test-" + Guid.NewGuid().ToString("N");

    private static async Task<BasicGetResult> ReadAsync(IModel channel, string queue, bool autoAck, int timeoutSeconds = 30)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        while (true)
        {
            if (channel.BasicGet(queue, autoAck) is { } delivery) return delivery;
            await Task.Delay(25, timeout.Token);
        }
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!condition()) await Task.Delay(25, timeout.Token);
    }

    private sealed record Setup(TransferCompletedIntegrationEvent Message, InboxEnvelope Envelope);

    private sealed class Probe(Guid messageId) : IConsumeObserver
    {
        private int count;
        private int redelivered;
        public bool Redelivered => Volatile.Read(ref redelivered) > 0;
        public int Count => Volatile.Read(ref count);
        public Task PreConsume<T>(ConsumeContext<T> context) where T : class => Task.CompletedTask;
        public Task PostConsume<T>(ConsumeContext<T> context) where T : class
        {
            if (context.MessageId == messageId)
            {
                if (context.ReceiveContext.Redelivered) Interlocked.Exchange(ref redelivered, 1);
                Interlocked.Increment(ref count);
            }
            return Task.CompletedTask;
        }
        public Task ConsumeFault<T>(ConsumeContext<T> context, Exception exception) where T : class => Task.CompletedTask;
    }
}
