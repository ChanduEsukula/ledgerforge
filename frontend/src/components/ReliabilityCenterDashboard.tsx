import React, { useMemo, useState } from 'react'
import { EChartWrapper } from './EChartWrapper'

export const ReliabilityCenterDashboard: React.FC = () => {
  const [activeTab, setActiveTab] = useState<'outbox' | 'reconciliation' | 'lifecycle'>('outbox')

  const retryBackoffOption = useMemo(
    () => ({
      tooltip: { trigger: 'axis', backgroundColor: '#0f172a', borderColor: '#38bdf8', textStyle: { color: '#f8fafc' } },
      grid: { left: 48, right: 18, top: 24, bottom: 32 },
      xAxis: {
        type: 'category',
        data: ['Attempt 1', 'Attempt 2', 'Attempt 3', 'Attempt 4', 'Attempt 5 (parked)'],
        axisLabel: { color: '#94a3b8', fontSize: 11 },
        axisLine: { lineStyle: { color: 'rgba(148,163,184,0.25)' } },
      },
      yAxis: {
        type: 'value',
        name: 'Backoff (s)',
        nameTextStyle: { color: '#94a3b8', fontSize: 10 },
        axisLabel: { color: '#94a3b8', fontSize: 11 },
        splitLine: { lineStyle: { color: 'rgba(148,163,184,0.12)' } },
      },
      series: [
        {
          name: 'Default next-retry delay (seconds)',
          type: 'line',
          smooth: true,
          data: [2, 4, 8, 16, null],
          lineStyle: { color: '#38bdf8', width: 3 },
          itemStyle: { color: '#a855f7' },
          areaStyle: {
            color: {
              type: 'linear',
              x: 0,
              y: 0,
              x2: 0,
              y2: 1,
              colorStops: [
                { offset: 0, color: 'rgba(56, 189, 248, 0.32)' },
                { offset: 1, color: 'rgba(124, 58, 237, 0.02)' },
              ],
            },
          },
        },
      ],
    }),
    []
  )

  return (
    <div className="intelligence-dashboard">
      <div className="dashboard-section-header">
        <div>
          <h2>Engineering Reliability Center &amp; Message Guarantees</h2>
          <p>
            Architecture reference, not a live monitoring feed. Explore configured defaults and the boundaries of outbox, inbox and reconciliation guarantees.
          </p>
        </div>
        <div className="section-badge-cluster">
          <span className="badge badge--advisory">Distributed Architecture</span>
          <span className="badge badge--model">At-Least-Once Delivery · Idempotent Inbox</span>
        </div>
      </div>

      {/* Primary KPI Row */}
      <div className="intelligence-grid-4">
        <div className="glass-card stat-card stat-card--low">
          <span className="stat-label">Trial Balance Reconciliation</span>
          <span className="stat-value">Not queried</span>
          <span className="stat-hint">An authorized server report is required to verify the current ledger.</span>
        </div>
        <div className="glass-card stat-card">
          <span className="stat-label">Outbox Lease Fencing</span>
          <span className="stat-value">By design</span>
          <span className="stat-hint">Optimistic concurrency token fencing</span>
        </div>
        <div className="glass-card stat-card">
          <span className="stat-label">Durable Inbox Deduplication</span>
          <span className="stat-value">By design</span>
          <span className="stat-hint">(ConsumerName, MessageId) composite PK</span>
        </div>
        <div className="glass-card stat-card">
          <span className="stat-label">Fail-Open Advisory Isolation</span>
          <span className="stat-value">Independent</span>
          <span className="stat-hint">Ledger commit independent of ML/worker</span>
        </div>
      </div>

      {/* Navigation Sub-Tabs */}
      <div className="model-tabs-bar">
        <button
          className={`model-tab-btn ${activeTab === 'outbox' ? 'active' : ''}`}
          onClick={() => setActiveTab('outbox')}
        >
          Transactional Outbox &amp; Messaging
        </button>
        <button
          className={`model-tab-btn ${activeTab === 'reconciliation' ? 'active' : ''}`}
          onClick={() => setActiveTab('reconciliation')}
        >
          Ledger Reconciliation &amp; Parity
        </button>
        <button
          className={`model-tab-btn ${activeTab === 'lifecycle' ? 'active' : ''}`}
          onClick={() => setActiveTab('lifecycle')}
        >
          Payment Lifecycle Flow
        </button>
      </div>

      {activeTab === 'outbox' && (
        <div className="intelligence-split-layout">
          <div className="glass-card panel-card">
            <div className="panel-header">
              <h3>Transactional Outbox Telemetry · Reference</h3>
              <span className="panel-sub">Posting and outbox intent commit atomically; broker publication happens asynchronously.</span>
            </div>

            <div className="outbox-status-grid">
              <div className="outbox-metric-item">
                <span className="metric-num">5</span>
                <span className="metric-desc">Default attempt budget (configurable)</span>
              </div>
              <div className="outbox-metric-item">
                <span className="metric-num">60s</span>
                <span className="metric-desc">Default claim lease (configurable)</span>
              </div>
              <div className="outbox-metric-item">
                <span className="metric-num">Not queried</span>
                <span className="metric-desc">Quarantined / Dead-Letter Messages</span>
              </div>
              <div className="outbox-metric-item">
                <span className="metric-num">Not queried</span>
                <span className="metric-desc">Orphaned Unfenced Leases</span>
              </div>
            </div>

            <div style={{ margin: '1rem 0' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '0.35rem' }}>
                <h4 style={{ margin: 0, fontSize: '0.88rem', color: '#e2e8f0' }}>Default retry backoff · illustrative policy</h4>
                <span className="pill-badge">Policy Model · Not Live Queue Depth</span>
              </div>
              <EChartWrapper ariaLabel="Illustrative default retry delay in seconds; not live broker telemetry"
                option={retryBackoffOption}
                height={185}
              />
            </div>

            <div className="outbox-flow-card">
              <h4>Outbox Claim &amp; Fencing Mechanism</h4>
              <p>
                When a payment commits in PostgreSQL, an outbox row is inserted in the <b>exact same ACID transaction</b>.
                The independent background publisher worker queries:
              </p>
              <pre className="code-block">
{`SELECT * FROM outbox_messages
WHERE status = 'Pending' OR (status = 'Processing' AND lease_expires_at < NOW())
ORDER BY created_at ASC
FOR UPDATE SKIP LOCKED
LIMIT 10;`}
              </pre>
              <p>
                <b>Lease Token Fencing:</b> The worker claims the message by setting a fresh GUID <code>lease_token</code> and advancing <code>attempt_count</code>.
                When dispatching to RabbitMQ completes, the completion statement asserts:
                <br />
                <code>UPDATE outbox_messages SET status = 'Processed' WHERE id = @id AND lease_token = @leaseToken;</code>
                <br />
                If the worker crashed or stalled and its lease was reclaimed by a second worker, the stale worker’s completion is safely rejected.
              </p>
            </div>
          </div>

          <div className="glass-card panel-card">
            <div className="panel-header">
              <h3>Durable Inbox &amp; Deduplication Reference</h3>
              <span className="panel-sub">MassTransit RabbitMQ Consumer Handlers</span>
            </div>

            <div className="inbox-guarantee-list">
              <div className="inbox-item">
                <div className="inbox-item-head">
                  <b>At-Least-Once Transport Guard</b>
                  <span className="pill-badge pill-badge--primary">Guaranteed</span>
                </div>
                <p>Network drops after broker dispatch can cause duplicate redeliveries of the same message payload.</p>
              </div>

              <div className="inbox-item">
                <div className="inbox-item-head">
                  <b>Durable Inbox Table (PostgreSQL)</b>
                  <span className="pill-badge pill-badge--primary">Guaranteed</span>
                </div>
                <p>
                  Consumers record <code>(ConsumerName, MessageId)</code> in the <code>inbox_messages</code> table.
                  Duplicates are absorbed with zero side-effects and exactly one durable <code>transfer_audit_receipt</code>.
                </p>
              </div>

              <div className="inbox-item">
                <div className="inbox-item-head">
                  <b>Immutable Non-Financial Impact</b>
                  <span className="pill-badge pill-badge--primary">Guaranteed</span>
                </div>
                <p>
                  Audit message processing creates audit verification receipts only; it <b>never alters account balances, ledger postings, or transfer states</b>.
                </p>
              </div>
            </div>
          </div>
        </div>
      )}

      {activeTab === 'reconciliation' && (
        <div className="intelligence-split-layout">
          <div className="glass-card panel-card">
            <div className="panel-header">
              <h3>Ledger Double-Entry Invariants</h3>
              <span className="panel-sub">Mathematical guarantees enforced across all accounts</span>
            </div>

            <div className="recon-invariants-list">
              <div className="recon-row">
                <div className="recon-info">
                  <b>1. Zero Trial Balance Sum</b>
                  <span>Every journal entry contains equal Debits and Credits in USD minor units.</span>
                </div>
                <span className="recon-status status--ok">Σ Debits = Σ Credits (Enforced)</span>
              </div>

              <div className="recon-row">
                <div className="recon-info">
                  <b>2. Clearing Asset vs. Customer Liability Conservation</b>
                  <span>System external clearing asset accounts exactly balance total customer liability accounts.</span>
                </div>
                <span className="recon-status status--ok">Schema-Enforced</span>
              </div>

              <div className="recon-row">
                <div className="recon-info">
                  <b>3. Account Projection / Event Store Parity</b>
                  <span>Replaying the event stream produces the exact current balance in <code>accounts_read_model</code>.</span>
                </div>
                <span className="recon-status status--ok">Auditable via Admin API</span>
              </div>

              <div className="recon-row">
                <div className="recon-info">
                  <b>4. Immutable Journal History</b>
                  <span>PostgreSQL table triggers disallow UPDATE or DELETE operations on <code>journal_entries</code> and <code>journal_postings</code>.</span>
                </div>
                <span className="recon-status status--ok">Append-Only</span>
              </div>
            </div>
          </div>

          <div className="glass-card panel-card">
            <div className="panel-header">
              <h3>Reconciliation Run History</h3>
              <span className="panel-sub">Repeatable-read snapshot verification (Admin-only endpoint)</span>
            </div>

            <div className="recon-history-preview">
              <p>
                Reconciliation runs capture consistent read-only database snapshots using PostgreSQL <code>REPEATABLE READ</code> isolation.
                Discrepancies (if any) are recorded immutably in <code>reconciliation_runs</code> with stable observation keys.
              </p>
              <div className="recon-stat-box">
                <div className="stat-mini">
                  <span>Live Reconciliation Status:</span>
                  <b>Not queried in demo view (Admin JWT required)</b>
                </div>
                <div className="stat-mini">
                  <span>Verification Endpoint:</span>
                  <b><code>GET /api/v1/ledger/reconciliation</code></b>
                </div>
                <div className="stat-mini">
                  <span>Async Worker Mode:</span>
                  <b>Optional (disabled by default in $0 cloud demo; core ledger unaffected)</b>
                </div>
              </div>
            </div>
          </div>
        </div>
      )}

      {activeTab === 'lifecycle' && (
        <div className="glass-card panel-card">
          <div className="panel-header">
            <h3>End-to-End Payment Lifecycle Architecture</h3>
            <span className="panel-sub">Step-by-step transaction journey through synchronous settlement and asynchronous delivery</span>
          </div>

          <div className="lifecycle-stepper">
            <div className="step-card">
              <div className="step-num">1</div>
              <div className="step-content">
                <h4>Client Idempotent Request</h4>
                <p>Client sends <code>POST /api/v1/risk/simulated-card-transactions</code> with required <code>Idempotency-Key: &lt;UUID&gt;</code>.</p>
              </div>
            </div>

            <div className="step-card">
              <div className="step-num">2</div>
              <div className="step-content">
                <h4>Ordered Account Locks &amp; ACID Commit</h4>
                <p>
                  PostgreSQL acquires deterministic advisory locks in ascending GUID order.
                  Transfers, journal entries (debits/credits), account events, idempotency records, and outbox messages commit in a single database transaction.
                </p>
              </div>
            </div>

            <div className="step-card">
              <div className="step-num">3</div>
              <div className="step-content">
                <h4>Synchronous 201 Response &amp; Advisory Risk</h4>
                <p>
                  API returns confirmed transfer and advisory fraud score.
                  If advisory scoring fails or times out, the transfer still returns <code>Completed</code> (fail-open advisory isolation).
                </p>
              </div>
            </div>

            <div className="step-card">
              <div className="step-num">4</div>
              <div className="step-content">
                <h4>Outbox Publisher &amp; Broker Dispatch</h4>
                <p>
                  Independent background worker claims outbox message with leased token fencing and publishes <code>TransferCompletedIntegrationEvent</code> to RabbitMQ.
                </p>
              </div>
            </div>

            <div className="step-card">
              <div className="step-num">5</div>
              <div className="step-content">
                <h4>Durable Inbox Deduplication &amp; Audit Receipt</h4>
                <p>
                  Consumer verifies <code>(ConsumerName, MessageId)</code>. Deduplicates transport retries and creates an immutable <code>transfer_audit_receipt</code>.
                </p>
              </div>
            </div>
          </div>
        </div>
      )}
    </div>
  )
}
