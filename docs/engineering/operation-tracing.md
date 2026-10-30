# Operation and trace identity

PR 02 connects HTTP/CLI financial services, event metadata, ledger journals,
outbox rows and RabbitMQ publication. Identifiers are diagnostics and join keys,
never authorization or a replacement for transactional state.

## Identifier contract

| Identifier | Origin and propagation | Retry behavior |
| --- | --- | --- |
| OperationId | Server-generated business identity. Deposit uses the existing statement/journal operation ID; transfer uses TransferId. PIX uses its underlying TransferId across both notifications; PaymentId remains a separate payment identity. Account lifecycle commands receive their own operation IDs. | New financial writes save the ID in the idempotency response JSON and reuse it on replay. |
| RequestId | Fresh server-generated UUID for each HTTP attempt; non-HTTP DI scopes receive a fresh attempt UUID. Returned as X-Request-ID. | Each HTTP retry gets a new ID; persisted events/outbox keep the original write attempt's ID. CLI scope may contain multiple operations sharing one attempt ID. |
| CorrelationId | Workflow UUID. Accept one nonzero canonical UUID in X-Correlation-ID, normalize its casing, otherwise replace it. Without HTTP, generate it per DI scope. | Replay restores the original persisted operation's correlation, even if the caller supplies another correlation ID. It is independent of OperationId and is not an idempotency key. |
| TraceId / SpanId | ASP.NET Core accepts W3C trace context; otherwise create a trace. Named activities cover the HTTP attempt, financial service, event append, ledger posting, outbox staging and publication. | Fresh attempts have fresh spans. Requests without propagated context get separate traces. Callers may intentionally supply the same trace across retries. |
| MessageId | Existing outbox primary key, set as MassTransit MessageId and X-Message-ID. | Unchanged across retry, lease recovery and duplicate publication. |
| CausationId | The server-owned operation immediately causing a domain event or outbox notification. Stored in event metadata, X-Causation-ID, and MassTransit InitiatorId. | Original causation remains unchanged. A future consumer must use the incoming MessageId as the cause of new work; PR 02 implemented no consumer; the [Milestone 3 transfer audit consumer](durable-inbox-and-consumer-recovery.md) now records the incoming MessageId as the cause of its receipt. |

HTTP X-Operation-ID, X-Request-ID, X-Causation-ID and message identity headers
cannot choose authoritative identities. Responses expose X-Correlation-ID,
X-Request-ID, X-Trace-ID and, when known, X-Operation-ID. Health/read requests
have no business operation identity. These headers do not grant access to data.
An operation header alone does not prove commit; use the HTTP outcome and
persisted financial state to distinguish failed attempts.

## Propagation and storage

```mermaid
flowchart LR
    HTTP[HTTP attempt R1 / trace T1] --> Service[Financial operation O1 / correlation C1]
    Service --> Events[Event metadata O1 C1 R1 T1]
    Service --> Journal[Journal OperationId O1]
    Service --> Outbox[Outbox M1 / headers O1 C1 R1 / producer span]
    Outbox --> Publish[Publish M1 / new child span in T1]
    Publish --> Rabbit[RabbitMQ envelope and AMQP MessageId M1]
```

For example, a $25 transfer creates one journal identified by TransferId O1,
three account events (debit, credit, transfer completion), two statement entries,
and one outbox notification M1. All event metadata and notification headers join
to O1 and C1. A same-key replay returns the original response and O1/C1 with a
fresh request R2 and trace T2, without new financial rows. Publication retries
retain M1 and the original producer headers but send a new traceparent span for
each delivery attempt, parented to the persisted producer span in T1.

EventMetadata gains optional JSON fields: operationId, requestId, traceId,
spanId and traceParent. Existing correlation/causation columns remain unchanged.
The journal already stores OperationId, so it needs no new columns. Outbox
metadata uses the existing headers JSON column. Idempotency response JSON gains
an operationTrace object containing only operationId and correlationId; public
response DTOs and integration-message payloads are unchanged. Semantic request
fingerprints receive no execution metadata. No database migration is needed.

The transport header allowlist is X-Operation-ID, X-Request-ID,
X-Correlation-ID, X-Causation-ID, X-Message-ID and traceparent. UUID fields must
be nonzero canonical UUIDs; the persisted traceparent parser accepts a valid
lowercase W3C version-00 context. The worker bounds header parsing to 4096
characters and filters again before publishing. The old optional IOutboxWriter
headers argument remains source-compatible but cannot inject arbitrary headers.
Authorization, cookies, customer data, idempotency keys, baggage and tracestate
are not copied into these headers. The outbox column remains authoritative for
CorrelationId and MessageId is always the outbox row ID.

API completion logs include operation/correlation/request identity; activities
carry bounded UUID attributes. Operation activities preserve W3C parent identity
through an explicit context, without inheriting baggage or tracestate. The API
clears server-span tracestate/baggage and removes raw user-agent, host and query
attributes before export. Server spans and request completion logs use route
templates (or `unmatched`) instead of raw request paths. This is a focused
privacy boundary for tracing/request completion, not a general redactor for
arbitrary application exception messages or third-party logging.
The worker adds the same join fields plus message,
trace, span and attempt identifiers to structured log scopes. The API and worker
subscribe to LedgerForge.Operations; the worker also subscribes to MassTransit's
activity source using its DiagnosticHeaders.DefaultListenerName, following the
[MassTransit OpenTelemetry configuration](https://masstransit.io/documentation/configuration/observability).
The worker reuses the API's existing OpenTelemetry hosting/console exporter
package versions. Without an exporter/listener, local activities still retain
W3C context for persistence and propagation.

## Compatibility and limits

- Old events deserialize with null new metadata fields; their payloads and
  aggregate replay are unchanged. No historical rows are rewritten automatically.
- Old transfer/PIX replays recover OperationId from the stored TransferId.
  Old deposit responses contain no operation identity: replay returns the same
  response and omits X-Operation-ID rather than inventing a journal link. Original
  correlation cannot be reconstructed from an old response without metadata.
- Legacy outbox rows with empty, malformed or unusable diagnostic headers still
  publish. Preserve their stored correlation; if it is zero, use MessageId as a
  stable diagnostic fallback. Missing operation/causation remains absent. Missing
  producer request/trace context gets a publication-attempt request ID/new trace,
  independently of any ambient startup or caller activity.
- A replay is a new execution attempt. It can share a caller-provided trace
  or begin a new trace. Join separate retry traces through OperationId/CorrelationId; there is no durable tracing backend or trace-link
  index in this PR. Export remains console-only, subject to sampling and process
  lifetime. Correlation is caller-influenced diagnostics, not a trusted tenant ID.
- Outbox delivery remains at least once. A successful publish followed by a
  completion failure can duplicate M1; lease fencing does not prevent broker
  delivery already in flight. The [transfer audit inbox](durable-inbox-and-consumer-recovery.md) now deduplicates that consumer; other downstream consumers remain deferred.
- Service entry points clear the current operation before a new command. This
  prevents rejected commands in reused CLI/demo scopes from inheriting the last
  successful command's OperationId. Scoped services (including the existing
  DbContext) require sequential use; concurrent requests use separate DI scopes.
- No balance, locking, posting, idempotency-fingerprint, lease or transaction
  rules changed in PR 02, which added no durable consumer, AI investigator or ML functionality.

## Reproduce locally

Start the local demo, register a fresh customer, create two accounts and fund the
source using the existing demo/API instructions. With TOKEN, SOURCE and DESTINATION
set to those local values, run:

```bash
correlation=$(python3 -c 'import uuid; print(uuid.uuid4())')
key=$(python3 -c 'import uuid; print(uuid.uuid4())')
curl -i http://localhost:5001/api/v1/transfers \
  -H "Authorization: Bearer $TOKEN" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $key" \
  -H "X-Correlation-ID: $correlation" \
  --data "{\"sourceAccountId\":\"$SOURCE\",\"destinationAccountId\":\"$DESTINATION\",\"amount\":25,\"description\":\"trace demo\"}"
```

Repeat the same command with the same key and body. Compare X-Operation-ID and
X-Correlation-ID (stable) against X-Request-ID and X-Trace-ID (fresh without an
incoming traceparent). Inspect local API/worker logs and join the returned IDs in
your disposable/local PostgreSQL instance:

```sql
-- Substitute the operation UUID returned by the API.
SELECT id, aggregate_id, correlation_id, causation_id, metadata
FROM event_store WHERE metadata->>'operationId' = '<operation-uuid>';
SELECT id, operation_id FROM journal_entries
WHERE operation_id = '<operation-uuid>';
SELECT id, status, retry_count, headers FROM outbox_messages
WHERE headers->>'X-Operation-ID' = '<operation-uuid>';
```

Automated verification uses isolated Testcontainers and needs no demo stack:

```bash
python3 scripts/test_verify_release.py
bash scripts/verify-release.sh pr02-your-unique-run-id
```

The tracing unit/integration tests validate actual HTTP, broker envelopes and AMQP headers,
replay identity (including concurrent requests sharing a caller trace), exported
header privacy, background contexts, legacy records, malformed headers and
unchanged journal/account state. Worker recovery tests exercise duplicate broker
publication and stale lease rejection with stable business/message identity.
