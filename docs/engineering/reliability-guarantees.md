# Reliability guarantees after Phase 1

Updated 2026-10-14. Mechanisms are bounded to the implemented service paths and executed tests; this is not production certification. [Phase 1 report](../audits/phase-1-implementation-report.md) records reproductions, cutover constraints and 76 passing cases. The original baseline report describes the pre-correction revision.

| Capability | Implemented mechanism | Tested boundary / limitation |
|---|---|---|
| Account open/status atomicity | Caller-owned Read Committed transaction includes event append, projection state/version/timestamps; status changes lock before replay | Injected failures leave no partial event/projection commit; second context cannot observe an uncommitted status event. Existing pre-fix divergence is not automatically repaired |
| Deposit atomicity | Event append, projected balance, statement, idempotency response and outbox share one transaction; account is locked before replay | Existing API tests remain passing; concurrent identical deposit-key winner replay remains incomplete |
| Transfer atomicity and writer ordering | Both account rows locked in deterministic GUID order; both streams/projections/statements/transfer/outbox/response share one transaction | Eight opposing transfers conserve total funds and projections match replay; no claim of universal deadlock freedom or measured contention performance |
| Event version backstop | Expected-version check plus unique aggregate/version index | Preserved alongside row locking; append-only is an application convention, not database immutability enforcement |
| PIX durable replay | Unique user/PixPayment/key record and advisory transaction lock before lookup; canonical fingerprint and full saved response | Eight concurrent identical submissions replay one complete outcome with one transfer and matching completion intents; altered payload conflicts; no broker exactly-once guarantee |
| PIX commit boundary | Underlying transfer posting, both completion intents and saved payment response commit together | Pre-save and post-save/pre-commit injected failures roll back all tested financial effects; retry succeeds. Network commit ambiguity and forced process kills are not exercised |
| Legacy PIX safety | Ambiguous old Transfer/pix:key records cause conflict without reposting | Old outcomes require review; do not bypass with a new key. Mixed-version payment writers and old-binary rollback after new postings are unsafe without a compatibility plan |
| JWT configuration | Non-Development base64 key policy and validated fields enforced before migrations/listening; shared decoded bytes for token issue/validation | Twelve invalid startup cases and existing auth tests pass. Development sample is nonsecret/local-only; operator key entropy and production secret custody remain responsibilities |
| Ownership | Existing route authentication plus service-side ownership/admin checks | Current tests retained; this phase is not an exhaustive authorization review |
| Stored publish intent | PostgreSQL outbox commits with ordinary deposit/transfer/PIX posting | Database intent is durable when DB storage survives; Worker Processing reclaim, atomic multiworker claim, consumer dedupe and end-to-end delivery remain absent |

Successful idempotency keys currently remain reserved; ExpiresAt does not purge or permit reuse. Direct deposit/transfer replay works sequentially, but concurrent winner handling still needs repair. Advisory/account lock waits may timeout or be canceled; clients must reuse the original key/payload after uncertain outcomes. One tested financial effect is not a claim of exactly-once distributed settlement.

Not demonstrated: real external PIX participation, ledger-backed accounting, reconciliation/reversals, reliable Worker crash recovery, strict broker ordering, dependency-aware readiness, backup restoration, public deployment or performance/SLA targets. See [known limitations](known-limitations.md).
