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

}
