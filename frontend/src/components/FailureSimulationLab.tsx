import React, { useEffect, useRef, useState } from 'react'

interface SimulationScenario {
  id: string
  title: string
  category: string
  description: string
  technicalGuarantee: string
  executionSteps: string[]
  expectedOutcome: string
  verificationCode: string
}

const SCENARIOS: SimulationScenario[] = [
  {
    id: 'lost_response',
    title: 'Scenario 1: Lost HTTP Response After Server Commit',
    category: 'Network Resilience & Exact Idempotency',
    description:
      'A client submits a payment. The server commits the debit and credit, but the TCP connection drops before the client receives the 201 Created response.',
    technicalGuarantee:
      'The client reconciles using the exact original Idempotency-Key. The server returns the authoritative original outcome without duplicate debiting or duplicate journal entries.',
    executionSteps: [
      '1. Client prepares Payment B ($28.50) with Idempotency-Key: B.',
      '2. Request reaches ASP.NET Core API; PostgreSQL commits the balance debit and journal entry.',
      '3. Network drop is simulated: HTTP response is discarded before reaching client.',
      '4. Client initiates reconciliation: GET /api/v1/risk/simulated-card-transactions/reconcile with Idempotency-Key: B.',
      '5. Server returns confirmed Completed status and original transfer projection.',
    ],
    expectedOutcome: 'Checking balance is debited exactly once ($28.50). Zero duplicate journal postings.',
    verificationCode: `// Client Reconciles With Exact Retained Key
GET /api/v1/risk/simulated-card-transactions/reconcile
Idempotency-Key: 7b3e1c94-0f2d-4819-a1d2-9a3b4c5d6e7f
=> 200 OK { "transfer": { "status": "Completed", "amount": 28.50 } }`,
  },
  {
    id: 'duplicate_payload_conflict',
    title: 'Scenario 2: Idempotency Key Reuse With Conflicting Payload',
    category: 'Financial Protection & Payload Mismatch',
    description:
      'A client or attacker re-submits a previously used Idempotency-Key with a different transaction amount or counterparty.',
    technicalGuarantee:
      'The server detects payload hash divergence, returns 409 Conflict, and aborts before executing any ledger mutation.',
    executionSteps: [
      '1. Original payment used Idempotency-Key: X with amount $50.00 (Committed).',
      '2. Malicious or erroneous request re-uses Idempotency-Key: X with amount $100.00.',
      '3. PostgreSQL advisory transaction lock serializes request inspection.',
      '4. Server validates SHA-256 request payload hash against stored idempotency_records row.',
      '5. Hash mismatch triggers immediate 409 Conflict rejection.',
    ],
    expectedOutcome: 'HTTP 409 Conflict returned. No new transfer created; account balance unchanged.',
    verificationCode: `// Conflicting Replay Attempt
POST /api/v1/risk/simulated-card-transactions
Idempotency-Key: X
{ "amount": 100.00 } // Original was 50.00
=> 409 Conflict { "detail": "The request payload does not match the original idempotency record." }`,
  },
  {
    id: 'broker_outage',
    title: 'Scenario 3: Message Broker Outage (Decoupled Financial Settlement)',
    category: 'Decoupled Event Sourcing & Outbox Resilience',
    description:
      'RabbitMQ message broker is temporarily offline or partitioned when customer transactions arrive.',
    technicalGuarantee:
      'Financial posting does not depend synchronously on the broker; database and application availability are still required. Integration events remain safely quarantined in PostgreSQL outbox_messages until broker connectivity is restored.',
    executionSteps: [
      '1. Broker outage simulated: RabbitMQ connection refused.',
      '2. Customer submits $40.00 payment.',
      '3. PostgreSQL commits financial debit, credit, journal entry, and outbox row with status "Pending".',
      '4. Synchronous API returns 201 Created to the user immediately.',
      '5. When broker restarts, background OutboxPublisherWorker resumes claims and drains backlog within the configured retry budget; exhausted messages require operator review.',
    ],
    expectedOutcome: 'Financial posting can commit independently of broker availability. Audit receipts appear asynchronously after broker recovery.',
    verificationCode: `// Financial Commit Unaffected by Broker Outage
POST /api/v1/transfers => 201 Created
SELECT status FROM outbox_messages WHERE id = @id => 'Pending'
// After Broker Restart:
Worker claims lease => status: 'Processing' => Dispatches to RMQ => status: 'Processed'`,
  },
  {
    id: 'duplicate_delivery_inbox',
    title: 'Scenario 4: Transport Duplicate Delivery (Durable Inbox Deduplication)',
    category: 'At-Least-Once Messaging & Idempotent Consumer',
    description:
      'The message broker redelivers an identical integration event multiple times due to unacknowledged transport retries.',
    technicalGuarantee:
      'The consumer uses the PostgreSQL durable inbox table (ConsumerName, MessageId). The duplicate is absorbed with zero side-effects and exactly one audit receipt.',
    executionSteps: [
      '1. Outbox worker dispatches TransferCompletedIntegrationEvent to RabbitMQ.',
      '2. Consumer receives message and executes within transaction: inserts inbox_messages and transfer_audit_receipts.',
      '3. Network hiccup causes RabbitMQ to redeliver the exact same message.',
      '4. Consumer attempts insert into inbox_messages with same composite key.',
      '5. Duplicate key is absorbed; second execution exits cleanly without duplicate receipts.',
    ],
    expectedOutcome: 'Exactly 1 TransferAuditReceipt exists in database. Account balances untouched.',
    verificationCode: `// Durable Inbox Consumer Deduplication
INSERT INTO inbox_messages (consumer_name, message_id, received_at)
VALUES ('TransferAuditConsumer', 'msg-uuid-1234', NOW())
ON CONFLICT (consumer_name, message_id) DO NOTHING;`,
  },
]

export const FailureSimulationLab: React.FC = () => {
  const [activeScenarioId, setActiveScenarioId] = useState<string>('lost_response')
  const [simulationState, setSimulationState] = useState<'idle' | 'running' | 'completed'>('idle')

  const timer = useRef<ReturnType<typeof setTimeout> | null>(null)
  useEffect(() => () => { if (timer.current) clearTimeout(timer.current) }, [activeScenarioId])

  const activeScenario = SCENARIOS.find((s) => s.id === activeScenarioId) ?? SCENARIOS[0]

  const handleRunSimulation = () => {
    setSimulationState('running')
    if (timer.current) clearTimeout(timer.current)
    timer.current = setTimeout(() => {
      setSimulationState('completed')
    }, 1200)
  }

  return (
    <div className="intelligence-dashboard">
      <div className="dashboard-section-header">
        <div>
          <h2>Failure Simulation Lab &amp; Distributed Drills</h2>
          <p>
            Conceptual walkthroughs, not live fault injection or verification. These illustrations do not post payments, stop services or query recovery evidence.
          </p>
        </div>
        <div className="section-badge-cluster">
          <span className="badge badge--advisory">Interactive Lab</span>
          <span className="badge badge--model">Safe Sandbox · Zero Real Money</span>
        </div>
      </div>

      <div className="model-tabs-bar">
        {SCENARIOS.map((s) => (
          <button
            key={s.id}
            className={`model-tab-btn ${activeScenarioId === s.id ? 'active' : ''}`}
            onClick={() => {
              setActiveScenarioId(s.id)
              setSimulationState('idle')
            }}
          >
            {s.title.split(':')[0]}
          </button>
        ))}
      </div>

      <div className="intelligence-split-layout">
        {/* Left: Scenario Specifications */}
        <div className="glass-card panel-card">
          <div className="panel-header">
            <h3>{activeScenario.title}</h3>
            <span className="panel-sub">{activeScenario.category}</span>
          </div>

          <div className="scenario-details">
            <p className="scenario-desc"><b>Context:</b> {activeScenario.description}</p>
            <div className="guarantee-box">
              <b>Distributed System Guarantee:</b>
              <p>{activeScenario.technicalGuarantee}</p>
            </div>

            <div className="scenario-steps">
              <h4>Execution Flow</h4>
              <ul>
                {activeScenario.executionSteps.map((step, idx) => (
                  <li key={idx}>{step}</li>
                ))}
              </ul>
            </div>

            <div className="simulation-action-bar">
              <button
                className="button button--primary"
                onClick={handleRunSimulation}
                disabled={simulationState === 'running'}
              >
                {simulationState === 'running' ? 'Playing conceptual sequence…' : 'Play failure walkthrough'}
              </button>
              {simulationState === 'completed' && (
                <span className="sim-success-badge" role="status">
                  Expected outcome (not verified here): {activeScenario.expectedOutcome}
                </span>
              )}
            </div>
          </div>
        </div>

        {/* Right: Technical Verification Code / Inspection */}
        <div className="glass-card panel-card">
          <div className="panel-header">
            <h3>Example Verification Procedure</h3>
            <span className="panel-sub">Illustrative request/query examples; this browser does not execute them.</span>
          </div>

          <pre className="code-block code-block--verification">
            {activeScenario.verificationCode}
          </pre>

          <div className="benchmark-takeaway-card">
            <h4>Engineering Interview Discussion Point</h4>
            <p>
              <i>"Never reconcile an uncertain financial request by matching non-unique payload attributes like amount, features, or merchant text.
              Authoritative reconciliation must query or replay by the exact original <code>Idempotency-Key</code>, ensuring idempotent deduplication across all network failure boundaries."</i>
            </p>
          </div>
        </div>
      </div>
    </div>
  )
}
