using System.Data.Common;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Banking.Application.Messaging.IntegrationEvents;
using Banking.Application.Observability;
using Banking.Infrastructure;
using Banking.Infrastructure.Outbox;
using Banking.Infrastructure.Persistence;
using Banking.IntegrationTests.Support;
using Banking.Worker;
using MassTransit;
using MassTransit.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Trace;
using RabbitMQ.Client;
using Xunit.Abstractions;

namespace Banking.IntegrationTests;

[CollectionDefinition("OutboxWorker")]
public sealed class OutboxWorkerCollection : ICollectionFixture<BankingApiFactory>;

[Collection("OutboxWorker")]
public sealed class OutboxWorkerTests(BankingApiFactory factory, ITestOutputHelper output)
{
    [Fact]
    public async Task should_drain_multiple_batches_to_rabbitmq()
    {
        const int count = 100;
        var source = Guid.NewGuid();
        var destination = Guid.NewGuid();
        var messages = Enumerable.Range(0, count).Select(_ => new OutboxMessageRecord
        {
            Id = Guid.NewGuid(),
            Type = typeof(TransferCompletedIntegrationEvent).AssemblyQualifiedName!,
            Payload = JsonSerializer.Serialize(new TransferCompletedIntegrationEvent(
                Guid.NewGuid(), source, destination, 1m, "Outbox benchmark notification", DateTimeOffset.UtcNow),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Headers = _ == 0 ? "[]" : _ == 1 ? "{\"Authorization\":\"synthetic-not-a-credential\",\"traceparent\":\"bad\"}" : "{}",
            // Deliberately aged synthetic notifications, only in the disposable test DB.
            OccurredOn = DateTimeOffset.UtcNow.AddSeconds(-30),
            CorrelationId = Guid.NewGuid()
        }).ToArray();
        var ids = messages.Select(message => message.Id).ToArray();
        await factory.ExecuteDbContextAsync(async db =>
        {
            db.OutboxMessages.AddRange(messages);
            return await db.SaveChangesAsync();
        });

        using var receiver = new BrokerReceiver(factory);
        using var host = BuildHost();
        await host.StartAsync(); // Warm the bus before timing the worker.
        using var worker = ActivatorUtilities.CreateInstance<OutboxPublisherWorker>(host.Services);
        var before = await SnapshotAsync(ids);
        Assert.Equal(count, before.Pending);
        output.WriteLine("Initial pending={0}, oldest pending age={1:F3}s.", before.Pending, before.OldestPendingAgeSeconds);

        var timer = Stopwatch.StartNew();
        await worker.StartAsync(CancellationToken.None);
        var received = new List<Guid>();
        var milestones = new List<double>();
        try
        {
            await WaitUntilAsync(async () =>
            {
                while (receiver.Read() is Guid id)
                {
                    if (ids.Contains(id))
                    {
                        received.Add(id);
                        if (received.Count % 20 == 0)
                        {
                            milestones.Add(timer.Elapsed.TotalSeconds);
                        }
                    }
                }

                return received.Count >= count && (await SnapshotAsync(ids)).Processed == count;
            });
            timer.Stop();
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            await host.StopAsync();
        }

        Assert.Equal(count, received.Count);
        Assert.Equal(count, received.Distinct().Count());
        foreach (var envelope in receiver.Envelopes.Where(e => ids.Contains(e.GetProperty("messageId").GetGuid())))
        {
            var headers = envelope.GetProperty("headers");
            Assert.False(headers.TryGetProperty("Authorization", out _));
            Assert.False(headers.TryGetProperty("X-Operation-ID", out _));
            Assert.True(OperationHeaders.TryParseParent(headers.GetProperty("traceparent").GetString(), out _));
            Assert.Equal(envelope.GetProperty("messageId").GetGuid().ToString(), headers.GetProperty("X-Message-ID").GetString());
        }
        var after = await SnapshotAsync(ids);
        Assert.Equal(0, after.Pending);
        Assert.Equal(0, after.Processing);
        Assert.Equal(0, after.Failed);
        Assert.Null(after.OldestPendingAgeSeconds);
        output.WriteLine("Drained {0} notifications in {1:F3}s = {2:F2}/s; final pending={3}, oldest pending age=null.",
            count, timer.Elapsed.TotalSeconds, count / timer.Elapsed.TotalSeconds, after.Pending);
        output.WriteLine("Broker receipt milestones for 20/40/60/80/100: {0} seconds.",
            string.Join(", ", milestones.Select(value => value.ToString("F3", System.Globalization.CultureInfo.InvariantCulture))));
        // No narrow timing threshold: correctness must remain stable on slow CI hosts.
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task should_recover_after_publication_without_reposting_money(bool interruptWorker)
    {
        var setup = await CreateTransferAsync();
        var before = await FinancialStateAsync(setup);
        Assert.Equal(new FinancialState(60m, 40m, 6, 3, 1, 2), before);
        using var receiver = new BrokerReceiver(factory);
        var fault = new CompletionFault(setup.MessageId);
        using (var host = BuildHost(fault))
        {
            await host.StartAsync();
            using var worker = ActivatorUtilities.CreateInstance<OutboxPublisherWorker>(host.Services);
            await worker.StartAsync(CancellationToken.None);
            try
            {
                await fault.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));
                // Publication already completed; pause before the fenced database UPDATE.
                await WaitUntilAsync(() => Task.FromResult(receiver.Read() == setup.MessageId));
                if (!interruptWorker)
                {
                    fault.Release.TrySetResult(); // Throw once, then let the real retry path run.
                    await WaitUntilAsync(async () => (await MessageAsync(setup.MessageId)).Status == OutboxStatus.Processed);
                }
            }
            finally
            {
                // Cancellation while paused leaves the message leased, just as an interrupted worker would.
                await worker.StopAsync(CancellationToken.None);
                await host.StopAsync();
            }
        }

        if (interruptWorker)
        {
            var leased = await MessageAsync(setup.MessageId);
            Assert.Equal(OutboxStatus.Processing, leased.Status);
            Assert.Equal(1, leased.RetryCount);
            Assert.NotNull(leased.LeaseToken);
            using (var scope = factory.Services.CreateScope())
            {
                var claimer = scope.ServiceProvider.GetRequiredService<OutboxMessageClaimer>();
                Assert.Null(await claimer.ClaimNextAsync(CancellationToken.None));
            }

            // Expire only this test record's lease, avoiding a wall-clock 60-second wait.
            // Expire in the same clock domain as the database lease predicate (Docker VM and host may drift).
            await factory.ExecuteDbContextAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE outbox_messages SET lease_expires_at = NOW() - INTERVAL '1 minute' WHERE id = {setup.MessageId}
                """));
            using (var scope = factory.Services.CreateScope())
            {
                var completion = scope.ServiceProvider.GetRequiredService<OutboxMessageCompletion>();
                Assert.False(await completion.MarkProcessedAsync(setup.MessageId, leased.LeaseToken.Value, CancellationToken.None));
            }

            using var restartedHost = BuildHost();
            await restartedHost.StartAsync();
            using var restartedWorker = ActivatorUtilities.CreateInstance<OutboxPublisherWorker>(restartedHost.Services);
            await restartedWorker.StartAsync(CancellationToken.None);
            try
            {
                await WaitUntilAsync(async () => (await MessageAsync(setup.MessageId)).Status == OutboxStatus.Processed);
            }
            finally
            {
                await restartedWorker.StopAsync(CancellationToken.None);
                await restartedHost.StopAsync();
            }
        }

        // The retry is a second real broker publication with the SAME stable identity.
        await WaitUntilAsync(() => Task.FromResult(receiver.Read() == setup.MessageId));
        Assert.Null(receiver.Read());
        var completed = await MessageAsync(setup.MessageId);
        Assert.Equal(OutboxStatus.Processed, completed.Status);
        Assert.Equal(2, completed.RetryCount);
        Assert.NotNull(completed.ProcessedOn);
        Assert.Null(completed.LeaseToken);
        Assert.Null(completed.LeaseExpiresAt);
        Assert.Null(completed.NextAttemptAt);
        Assert.Null(completed.Error);
        Assert.Equal(before, await FinancialStateAsync(setup));
        var producerHeaders = OperationHeaders.Read(completed.Headers);
        var publications = receiver.Envelopes.Where(e => e.GetProperty("messageId").GetGuid() == setup.MessageId).ToArray();
        Assert.Equal(2, publications.Length);
        var traceParents = new List<string>();
        foreach (var envelope in publications)
        {
            var headers = envelope.GetProperty("headers");
            foreach (var name in new[] { "X-Operation-ID", "X-Correlation-ID", "X-Causation-ID", "X-Request-ID", "X-Message-ID" })
                Assert.Equal(producerHeaders[name], headers.GetProperty(name).GetString());
            Assert.Equal(Guid.Parse(producerHeaders["X-Causation-ID"]), envelope.GetProperty("initiatorId").GetGuid());
            var traceParent = headers.GetProperty("traceparent").GetString()!;
            Assert.True(OperationHeaders.TryParseParent(traceParent, out var parent));
            Assert.True(OperationHeaders.TryParseParent(producerHeaders["traceparent"], out var producer));
            Assert.Equal(producer.TraceId, parent.TraceId);
            Assert.NotEqual(producer.SpanId, parent.SpanId);
            traceParents.Add(traceParent);
        }
        Assert.NotEqual(traceParents[0], traceParents[1]);
        Assert.Equal(producerHeaders, OperationHeaders.Read((await MessageAsync(setup.MessageId)).Headers));
        output.WriteLine("Two broker publications shared one MessageId; balances remained 60/40, with one transfer and unchanged events/statements/idempotency records.");
    }

    [Fact]
    public async Task should_preserve_retry_scheduling_and_five_attempt_quarantine()
    {
        var id = Guid.NewGuid();
        await factory.ExecuteDbContextAsync(async db =>
        {
            db.OutboxMessages.Add(new OutboxMessageRecord
            {
                Id = id,
                Type = typeof(TransferCompletedIntegrationEvent).AssemblyQualifiedName!,
                Payload = "{}",
                OccurredOn = DateTimeOffset.UtcNow,
                CorrelationId = Guid.NewGuid()
            });
            return await db.SaveChangesAsync();
        });
        using var scope = factory.Services.CreateScope();
        var claimer = scope.ServiceProvider.GetRequiredService<OutboxMessageClaimer>();
        var completion = scope.ServiceProvider.GetRequiredService<OutboxMessageCompletion>();
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var claimed = await claimer.ClaimNextAsync(CancellationToken.None);
            Assert.NotNull(claimed);
            Assert.Equal(id, claimed.Id);
            Assert.Equal(attempt, claimed.RetryCount);
            Assert.True(await completion.MarkFailedAsync(id, claimed.LeaseToken!.Value,
                claimed.RetryCount, "Injected publish failure", CancellationToken.None));
            var saved = await MessageAsync(id);
            Assert.Equal(attempt, saved.RetryCount); // Completion must not increment twice.
            Assert.Null(saved.LeaseToken);
            Assert.Null(saved.ProcessedOn);
            if (attempt < 5)
            {
                Assert.Equal(OutboxStatus.Pending, saved.Status);
                Assert.NotNull(saved.NextAttemptAt);
                // Advance eligibility only in this disposable fixture; production backoff is unchanged.
                await factory.ExecuteDbContextAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE outbox_messages SET next_attempt_at = NOW() - INTERVAL '1 minute' WHERE id = {id}
                    """));
            }
            else
            {
                Assert.Equal(OutboxStatus.Failed, saved.Status);
                Assert.Null(saved.NextAttemptAt);
                Assert.Null(await claimer.ClaimNextAsync(CancellationToken.None));
            }
        }
    }

    private async Task<TransferSetup> CreateTransferAsync()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var destination = await api.OpenAccountAsync(user.AccessToken);
        await api.DepositAsync(user.AccessToken, source.AccountId, 100m, Guid.NewGuid().ToString());
        var transfer = await api.TransferAsync(user.AccessToken, source.AccountId, destination.AccountId,
            40m, Guid.NewGuid().ToString());
        var candidates = await factory.ExecuteDbContextAsync(db => db.OutboxMessages.AsNoTracking()
            .Where(message => message.Type.StartsWith(typeof(TransferCompletedIntegrationEvent).FullName!)).ToArrayAsync());
        var message = Assert.Single(candidates, candidate =>
            JsonSerializer.Deserialize<TransferCompletedIntegrationEvent>(candidate.Payload,
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!.TransferId == transfer.TransferId);
        return new TransferSetup(message.Id, source.AccountId, destination.AccountId, user.UserId);
    }

    private Task<FinancialState> FinancialStateAsync(TransferSetup setup) => factory.ExecuteDbContextAsync(async db =>
    {
        var balances = await db.AccountsReadModel.AsNoTracking()
            .Where(account => account.Id == setup.Source || account.Id == setup.Destination)
            .ToDictionaryAsync(account => account.Id, account => account.Balance);
        return new FinancialState(balances[setup.Source], balances[setup.Destination],
            await db.EventStore.CountAsync(record => record.AggregateId == setup.Source || record.AggregateId == setup.Destination),
            await db.StatementEntriesReadModel.CountAsync(entry => entry.AccountId == setup.Source || entry.AccountId == setup.Destination),
            await db.TransfersReadModel.CountAsync(transfer => transfer.SourceAccountId == setup.Source),
            await db.IdempotencyRecords.CountAsync(record => record.UserId == setup.User));
    });

    private Task<OutboxMessageRecord> MessageAsync(Guid id) => factory.ExecuteDbContextAsync(db =>
        db.OutboxMessages.AsNoTracking().SingleAsync(message => message.Id == id));

    private IHost BuildHost(IInterceptor? interceptor = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration["ConnectionStrings:Postgres"] = factory.PostgresConnectionString;
        builder.Services.AddInfrastructure(builder.Configuration);
        // Exercise the same tracing listeners as the shipped worker, without a console exporter.
        builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing
            .AddSource(OperationTelemetry.SourceName, DiagnosticHeaders.DefaultListenerName));
        if (interceptor is not null)
        {
            builder.Services.AddScoped(_ => new DbContextOptionsBuilder<BankingDbContext>()
                .UseNpgsql(factory.PostgresConnectionString).AddInterceptors(interceptor).Options);
        }

        builder.Services.AddMassTransit(bus => bus.UsingRabbitMq((_, configuration) =>
            configuration.Host(factory.RabbitMqHost, (ushort)factory.RabbitMqPort, "/", credentials =>
            {
                credentials.Username(factory.RabbitMqUsername);
                credentials.Password(factory.RabbitMqPassword);
            })));
        return builder.Build();
    }

    private Task<BacklogSnapshot> SnapshotAsync(Guid[] ids) => factory.ExecuteDbContextAsync(async db =>
    {
        var rows = await db.OutboxMessages.AsNoTracking().Where(message => ids.Contains(message.Id)).ToArrayAsync();
        var pending = rows.Where(message => message.Status == OutboxStatus.Pending).ToArray();
        return new BacklogSnapshot(pending.Length,
            pending.Length == 0 ? null : (DateTimeOffset.UtcNow - pending.Min(message => message.OccurredOn)).TotalSeconds,
            rows.Count(message => message.Status == OutboxStatus.Processing),
            rows.Count(message => message.Status == OutboxStatus.Processed),
            rows.Count(message => message.Status == OutboxStatus.Failed));
    });

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        while (!await condition())
        {
            await Task.Delay(25, timeout.Token);
        }
    }

    private sealed record BacklogSnapshot(int Pending, double? OldestPendingAgeSeconds, int Processing, int Processed, int Failed);

    private sealed record TransferSetup(Guid MessageId, Guid Source, Guid Destination, Guid User);

    private sealed record FinancialState(decimal SourceBalance, decimal DestinationBalance, int Events, int Statements, int Transfers, int IdempotencyRecords);

    private sealed class CompletionFault(Guid messageId) : DbCommandInterceptor
    {
        private int _triggered;
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("processed_on = NOW()", StringComparison.Ordinal)
                && command.Parameters.Cast<DbParameter>().Any(parameter => parameter.Value is Guid id && id == messageId)
                && Interlocked.Exchange(ref _triggered, 1) == 0)
            {
                Reached.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
                throw new InvalidOperationException("Injected outbox completion failure");
            }

            return result;
        }
    }

    private sealed class BrokerReceiver : IDisposable
    {
        private readonly IConnection _connection;
        private readonly IModel _channel;
        private readonly string _queue = $"ledgerforge-outbox-test-{Guid.NewGuid():N}";

        public BrokerReceiver(BankingApiFactory factory)
        {
            _connection = new ConnectionFactory
            {
                HostName = factory.RabbitMqHost,
                Port = factory.RabbitMqPort,
                UserName = factory.RabbitMqUsername,
                Password = factory.RabbitMqPassword
            }.CreateConnection();
            _channel = _connection.CreateModel();
            _channel.QueueDeclare(_queue, durable: false, exclusive: true, autoDelete: true);
            const string exchange = "Banking.Application.Messaging.IntegrationEvents:TransferCompletedIntegrationEvent";
            _channel.ExchangeDeclare(exchange, ExchangeType.Fanout, durable: true);
            _channel.QueueBind(_queue, exchange, "");
        }

        public List<JsonElement> Envelopes { get; } = [];

        public Guid? Read()
        {
            var delivery = _channel.BasicGet(_queue, autoAck: true);
            if (delivery is null)
            {
                return null;
            }

            using var envelope = JsonDocument.Parse(delivery.Body.ToArray());
            Envelopes.Add(envelope.RootElement.Clone());
            foreach (var header in envelope.RootElement.GetProperty("headers").EnumerateObject())
            {
                if (header.Name is "X-Operation-ID" or "X-Request-ID" or "X-Correlation-ID" or "X-Causation-ID" or "X-Message-ID" or "traceparent")
                {
                    Assert.True(delivery.BasicProperties.Headers.TryGetValue(header.Name, out var transportValue), header.Name);
                    var text = transportValue is byte[] bytes ? Encoding.UTF8.GetString(bytes) : transportValue.ToString();
                    Assert.Equal(header.Value.GetString(), text);
                }
            }
            Assert.False(delivery.BasicProperties.Headers.ContainsKey("Authorization"));
            Assert.False(delivery.BasicProperties.Headers.ContainsKey("baggage"));
            Assert.False(delivery.BasicProperties.Headers.ContainsKey("tracestate"));
            Assert.Equal(envelope.RootElement.GetProperty("messageId").GetGuid(), Guid.Parse(delivery.BasicProperties.MessageId));
            return envelope.RootElement.GetProperty("messageId").GetGuid();
        }

        public void Dispose()
        {
            _channel.Dispose();
            _connection.Dispose(); // Exclusive queue belongs only to this disposable test connection.
        }
    }
}
