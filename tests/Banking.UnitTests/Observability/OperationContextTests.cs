using System.Diagnostics;
using System.Text.Json;
using Banking.Application.Abstractions.Persistence;
using Banking.Application.Observability;
using Banking.Infrastructure.Observability;
using Banking.Infrastructure.Outbox;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Banking.UnitTests.Observability;

public sealed class OperationContextTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unsafe\r\nheader")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("1234")]
    public void Invalid_correlation_is_replaced(string? input)
    {
        var context = new OperationContext();
        context.InitializeRequest(input);
        Assert.NotEqual(Guid.Empty, context.CorrelationId);
        Assert.NotEqual(Guid.Empty, context.RequestId);
        Assert.Null(context.OperationId);
    }

    [Fact]
    public void Background_context_has_w3c_identity_without_http_or_listener()
    {
        var context = new OperationContext();
        var operation = Guid.NewGuid();
        using var activity = context.StartActivity("test.background");
        context.SetOperation(operation);
        var metadata = context.CreateMetadata(Guid.NewGuid());
        Assert.Equal(ActivityIdFormat.W3C, activity.IdFormat);
        Assert.Equal(operation, metadata.OperationId);
        Assert.Equal(operation, metadata.CausationId);
        Assert.Equal(context.RequestId, metadata.RequestId);
        Assert.Equal(activity.TraceId.ToHexString(), metadata.TraceId);
        Assert.Equal(activity.Id, context.CreateHeaders()["traceparent"]);
    }

    [Fact]
    public void Parent_trace_is_continued_with_new_span()
    {
        using var producer = OperationTelemetry.StartActivity("test.producer");
        Assert.True(OperationHeaders.TryParseParent(producer.Id, out var parent));
        using var publication = OperationTelemetry.StartActivity("test.publication", parent);
        Assert.Equal(producer.TraceId, publication.TraceId);
        Assert.Equal(producer.SpanId, publication.ParentSpanId);
        Assert.NotEqual(producer.SpanId, publication.SpanId);
    }

    [Fact]
    public void Replay_restores_business_context_but_retains_attempt_context()
    {
        var original = new OperationContext();
        original.SetOperation(Guid.NewGuid());
        var stored = OperationResponseMetadata.Serialize(new { Amount = 10 }, original).ToJsonString();
        var retry = new OperationContext();
        var request = retry.RequestId;
        OperationResponseMetadata.Restore(stored, retry);
        Assert.Equal(original.OperationId, retry.OperationId);
        Assert.Equal(original.CorrelationId, retry.CorrelationId);
        Assert.Equal(request, retry.RequestId);
        Assert.NotEqual(original.RequestId, retry.RequestId);
    }

    [Fact]
    public void Legacy_metadata_and_response_remain_readable_without_fabricated_operation()
    {
        var metadata = JsonSerializer.Deserialize<EventMetadata>("{\"correlationId\":\"" + Guid.NewGuid() + "\",\"causationId\":null,\"userId\":null}",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Null(metadata.OperationId);
        Assert.Null(metadata.TraceParent);
        var context = new OperationContext();
        OperationResponseMetadata.Restore("{}", context);
        Assert.Null(context.OperationId);
        var transferId = Guid.NewGuid();
        OperationResponseMetadata.Restore("{}", context, transferId);
        Assert.Equal(transferId, context.OperationId);
    }

    [Fact]
    public void Header_allowlist_rejects_arbitrary_and_malformed_values()
    {
        var id = Guid.NewGuid().ToString();
        var headers = OperationHeaders.Read(JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["Authorization"] = "Bearer secret",
            ["baggage"] = "customer=private",
            ["tracestate"] = "tenant=private",
            ["X-Operation-ID"] = id,
            ["X-Request-ID"] = "malformed",
            ["traceparent"] = "00-invalid"
        }));
        Assert.Equal(id, Assert.Single(headers).Value);
        Assert.Empty(OperationHeaders.Read("[1]"));
        Assert.Empty(OperationHeaders.Read("{bad"));
        Assert.Empty(OperationHeaders.Read(new string('a', 4097)));
        Assert.Empty(OperationHeaders.Read("{}"));
    }
    [Fact]
    public void Outbox_writer_preserves_only_server_owned_headers_without_changing_payload()
    {
        using var db = new BankingDbContext(new DbContextOptionsBuilder<BankingDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Username=unused").Options);
        var context = new OperationContext();
        context.SetOperation(Guid.NewGuid());
        var writer = new OutboxWriter(db, context);
        writer.Add(new { Amount = 10 }, context.CorrelationId, new Dictionary<string, string>
        {
            ["Authorization"] = "synthetic-not-a-credential",
            ["baggage"] = "private",
            ["X-Operation-ID"] = Guid.NewGuid().ToString()
        });
        var message = Assert.Single(db.OutboxMessages.Local);
        var headers = OperationHeaders.Read(message.Headers);
        Assert.Equal(context.OperationId.ToString(), headers["X-Operation-ID"]);
        Assert.Equal(message.Id.ToString(), headers["X-Message-ID"]);
        Assert.False(message.Headers.Contains("Authorization", StringComparison.Ordinal));
        Assert.False(message.Headers.Contains("baggage", StringComparison.Ordinal));
        Assert.Equal("{\"amount\":10}", message.Payload);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activity_preserves_parent_identity_without_inheriting_private_trace_state_or_baggage(bool listenerEnabled)
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => listenerEnabled && source.Name == OperationTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(listener);
        using var parent = new Activity("external.request").SetIdFormat(ActivityIdFormat.W3C).Start();
        parent.TraceStateString = "tenant=synthetic-sensitive-marker";
        parent.AddBaggage("customer", "synthetic-sensitive-marker");
        using var child = new OperationContext().StartActivity("financial.deposit");
        Assert.Equal(parent.TraceId, child.TraceId);
        Assert.Equal(parent.SpanId, child.ParentSpanId);
        Assert.True(string.IsNullOrEmpty(child.TraceStateString));
        Assert.Empty(child.Baggage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Legacy_publication_starts_its_own_trace_and_restores_ambient_activity(bool listenerEnabled)
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => listenerEnabled && source.Name == OperationTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(listener);
        using var unrelated = new Activity("unrelated.operation").SetIdFormat(ActivityIdFormat.W3C).Start();
        using (var publication = OperationTelemetry.StartActivity("outbox.publish", kind: ActivityKind.Producer, useAmbientParent: false))
        {
            Assert.NotEqual(unrelated.TraceId, publication.TraceId);
            Assert.Equal(new string('0', 16), publication.ParentSpanId.ToHexString());
            Assert.Null(publication.Parent);
            Assert.True(OperationHeaders.TryParseParent(publication.Id, out _));
        }
        Assert.Same(unrelated, Activity.Current);
    }

    [Fact]
    public void OperationMetrics_emits_bounded_tags_for_financial_outbox_inbox_and_reconciliation_events()
    {
        var measurements = new List<(string Instrument, object Value, KeyValuePair<string, object?>[] Tags)>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == OperationMetrics.MeterName)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
            measurements.Add((instrument.Name, measurement, tags.ToArray())));
        listener.SetMeasurementEventCallback<double>((instrument, measurement, tags, _) =>
            measurements.Add((instrument.Name, measurement, tags.ToArray())));
        listener.Start();

        OperationMetrics.RecordFinancialOperation("Transfer", "completed", 12.5);
        OperationMetrics.RecordIdempotencyReplay("Transfer");
        OperationMetrics.RecordIdempotencyConflict("Deposit");
        OperationMetrics.RecordOutboxPublished(attempt: 2, lagMs: 45.0);
        OperationMetrics.RecordOutboxFailure(attempt: 1);
        OperationMetrics.RecordOutboxReplay();
        OperationMetrics.RecordInboxOutcome("transfer-audit-v1", "Duplicate");
        OperationMetrics.RecordReconciliationRun(isFullyReconciled: false, unresolvedDiscrepancies: 2);

        Assert.Contains(measurements, m => m.Instrument == "ledgerforge.financial.operations.total");
        Assert.Contains(measurements, m => m.Instrument == "ledgerforge.financial.operation.duration.ms");
        Assert.Contains(measurements, m => m.Instrument == "ledgerforge.idempotency.events.total"
            && m.Tags.Any(t => t.Key == "outcome" && Equals(t.Value, "replay")));
        Assert.Contains(measurements, m => m.Instrument == "ledgerforge.idempotency.events.total"
            && m.Tags.Any(t => t.Key == "outcome" && Equals(t.Value, "conflict")));
        Assert.Contains(measurements, m => m.Instrument == "ledgerforge.outbox.messages.total"
            && m.Tags.Any(t => t.Key == "outcome" && Equals(t.Value, "published")));
        Assert.Contains(measurements, m => m.Instrument == "ledgerforge.outbox.messages.total"
            && m.Tags.Any(t => t.Key == "outcome" && Equals(t.Value, "dead_letter_replayed")));
        Assert.Contains(measurements, m => m.Instrument == "ledgerforge.outbox.delivery.lag.ms");
        Assert.Contains(measurements, m => m.Instrument == "ledgerforge.inbox.messages.total"
            && m.Tags.Any(t => t.Key == "outcome" && Equals(t.Value, "Duplicate")));
        Assert.Contains(measurements, m => m.Instrument == "ledgerforge.reconciliation.runs.total"
            && m.Tags.Any(t => t.Key == "status" && Equals(t.Value, "discrepancy_detected")));
        Assert.Contains(measurements, m => m.Instrument == "ledgerforge.reconciliation.discrepancies.count" && Equals(m.Value, 2L));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void OtlpEndpointValidator_returns_null_when_unset(string? raw)
    {
        Assert.Null(OtlpEndpointValidator.ParseOptional(raw));
    }

    [Theory]
    [InlineData("http://localhost:4317")]
    [InlineData("https://otlp.eastus2.azurecontainerapps.io:4318")]
    public void OtlpEndpointValidator_accepts_valid_http_and_https_endpoints(string raw)
    {
        var uri = OtlpEndpointValidator.ParseOptional(raw);
        Assert.NotNull(uri);
        Assert.Equal(new Uri(raw), uri);
    }

    [Theory]
    [InlineData("not-a-uri")]
    [InlineData("ftp://collector.example.com:4317")]
    [InlineData("https://user:secret@collector.example.com:4317")]
    public void OtlpEndpointValidator_rejects_malformed_or_credentialed_endpoints(string raw)
    {
        Assert.Throws<InvalidOperationException>(() => OtlpEndpointValidator.ParseOptional(raw));
    }

}
