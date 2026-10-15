# Operational investigation guide

2026-10-14 guidance updated after [Phase 1](../audits/phase-1-implementation-report.md). This is an investigation runbook for the current local laboratory, not a certification of production operation. Commands below are operator instructions; they were not all executed during this audit. Never print signing keys/passwords/token payloads or publish raw personal account data. Never run `compose down -v`, destructive migrations, direct balance edits or bulk status resets as recovery.

## Reproduce development safely

1. Confirm `git status`, installed SDK and selected Docker context. All eight production and test projects currently target net10.0. Read the baseline report for the verified SDK/test environment.
2. Generate/inject JWT signing material as described in [secure local setup](jwt-configuration.md); Compose rejects an empty key. Review sample configuration and port exposure before starting. `scripts/start-local.sh` starts an isolated Compose project, but its printed API URL is fixed at port 5000; consult configured API_PORT. A successful Compose start is not proof of readiness.
3. Start according to existing README/scripts after checking that no valuable external database is configured. API startup automatically migrates the configured PostgreSQL database; use disposable local storage. Worker can race initial schema creation. Do not use these defaults publicly.
4. Inspect `docker compose ps` and bounded API/worker logs for the correct project. `/health/live` and `/health/ready` currently have no dependency checks; a 200 only proves the host answered.
5. Use Swagger/request examples to register a fresh synthetic user, create two accounts, deposit and replay, transfer and inspect statements. Sample seeded login has a normalization mismatch; fresh registration avoids relying on it. See testing-review's supported demo.
6. Run the test command in baseline-report; integration tests create isolated Testcontainers databases. Stop the matching Compose project through its stop script without removing volumes. Do not confuse the isolated script project with a separate default Compose project.

## Investigate an uncertain financial response

Retain the original scoped idempotency key and request payload. Retry the same deposit/transfer payload with the same key, and inspect returned operation identity. Direct deposit/transfer successful replay exists, but concurrent identical requests may still return a database error. New PIX operations serialize the scoped key and replay the full stable outcome atomically; an ambiguous legacy PIX key returns a conflict without additional movement. Do not bypass legacy conflicts before reconciling prior effects. There is no general durable in-progress/failed-request state. Do not issue a different key merely to bypass an unknown outcome.

Compare account projection balance/version/status with ordered event history, transfer records, paired statement entries and expected outbox type/operation identity. Correlation IDs differ across current records, so manually preserve the operation identifiers. Use read-only queries/consistent snapshots; no reconciliation or automatic projection repair tool currently exists. Escalate discrepancies for a reviewed fix and preserve source history.

## Investigate stalled outbox

Use a read-only aggregate query in the configured laboratory database:

```sql
SELECT status, count(*) AS messages, min(occurred_on) AS oldest
FROM outbox_messages
GROUP BY status
ORDER BY status;
```

Verify actual column names against the EF migration before using additional queries. Inspect bounded worker logs and broker connection/queue topology. Pending indicates eligible polling; Processing currently has no lease/reclaim; Failed is database quarantine after five handled attempts, not a broker dead-letter queue. Processed indicates publisher completion and does not prove a subscriber processed anything. No consumer is implemented.

A worker restart does not recover stranded Processing records. Do not bulk reset them: publication may already have succeeded and duplicates may reach downstream systems. Preserve record IDs/type/attempt/error/timestamps and review broker/consumer evidence before any replay. The future lease/replay work in the roadmap is required for automatic recovery. Broker recreation currently loses broker storage because Compose provides no RabbitMQ data volume; PostgreSQL outbox rows alone cannot certify delivery after that loss.

## Database or broker outage

Database failures prevent API writes/reads and can strand worker Processing status if failure handling cannot save. Empty readiness checks may still return 200. Stop initiating new financial work while outcomes are uncertain; preserve original request keys and inspect durable records after recovery. Restore connectivity without replacing or deleting volumes. Broker failure should leave persisted business state intact for ordinary deposits/transfers, but worker recovery still has gaps. New PIX transfer/completion/response saves share one transaction; historical pre-fix outcomes may still require investigation.

## Recovery and escalation evidence

Capture revision/schema version, operation identity, timestamp range, bounded redacted errors and the observed stream/projection/outbox state. Distinguish source-inferred failure modes from observed incidents. Before any remediation, take and verify a backup and reproduce on a disposable restored database. There is no tested backup/PITR/RPO/RTO procedure in the repository. Prefer roll-forward code/constraint repair and audited projection rebuild or compensating posting design; current code has no supported financial reversal feature.

Proposed future signals: operation latency/outcome, duplicate/conflict rate, oldest Pending age, expired leases, quarantined count, publish retries, reconciliation discrepancies and database lock waits. Labels must exclude account IDs, emails and idempotency keys. No dashboard, threshold or performance target is currently measured.

## Version cutover

No deployment was performed by Phase 1. For a future rollout, drain old financial writers before enabling the new version. Mixing old/new PIX code or reverting to old binaries after new PixPayment records exist can bypass the new replay scope. Prefer roll-forward; a rollback needs blocked money writes and a reviewed compatibility/reconciliation plan. Never delete idempotency rows to force a retry. Key rotation also invalidates access JWTs; plan client reauthentication.
