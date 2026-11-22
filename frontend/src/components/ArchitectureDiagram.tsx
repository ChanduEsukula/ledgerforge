import { useState, type ReactNode } from "react"

interface ArchitectureNode {
  id: string
  name: string
  subtitle: string
  category: "sync" | "async" | "ml" | "cloud"
  badge?: string
  description: string
  guarantees: string[]
  icon: ReactNode
}

const ARCHITECTURE_NODES: ArchitectureNode[] = [
  {
    id: "browser",
    name: "Browser (React SPA)",
    subtitle: "Vite + TypeScript UI",
    category: "sync",
    description:
      "Interactive client interface. Holds in-flight idempotency intent in memory and executes exact-key reconciliation if network responses drop.",
    guarantees: [
      "Exact-key reconciliation via GET /reconcile",
      "Authoritative retry identity preserved across transient drops",
      "Zero client-side balance fabrication",
    ],
    icon: (
      <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
        <rect width="20" height="14" x="2" y="3" rx="2" />
        <line x1="8" x2="16" y1="21" y2="21" />
        <line x1="12" x2="12" y1="17" y2="21" />
      </svg>
    ),
  },
  {
    id: "api",
    name: ".NET 10 Web API",
    subtitle: "ASP.NET Core Server",
    category: "sync",
    description:
      "Validates demo sessions, acquires row-level account locks in PostgreSQL, writes double-entry journals, and stages transactional outbox messages.",
    guarantees: [
      "ACID isolation with row-level account locking",
      "Minor-unit USD integer arithmetic (no float rounding)",
      "Idempotency record persisted before HTTP 201 response",
    ],
    icon: (
      <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
        <polygon points="12 2 2 7 12 12 22 7 12 2" />
        <polyline points="2 17 12 22 22 17" />
        <polyline points="2 12 12 17 22 12" />
      </svg>
    ),
  },
  {
    id: "postgres",
    name: "PostgreSQL Database",
    subtitle: "Ledger + Outbox",
    category: "sync",
    description:
      "Transactional source of truth. Writes account balances, immutable journal entries, idempotency records, and outbox messages in a single transaction.",
    guarantees: [
      "Debit = Credit double-entry ledger balance",
      "Transactional outbox committed atomically with payment",
      "Lease expiration timestamp and lease token fencing",
    ],
    icon: (
      <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
        <ellipse cx="12" cy="5" rx="9" ry="3" />
        <path d="M3 5v14c0 1.66 4 3 9 3s9-1.34 9-3V5" />
        <path d="M3 12c0 1.66 4 3 9 3s9-1.34 9-3" />
      </svg>
    ),
  },
  {
    id: "outbox-worker",
    name: "Background Worker",
    subtitle: "Outbox Message Claimer",
    category: "async",
    description:
      "Independent background worker. Polls PostgreSQL outbox using atomic lease claims, verifies lease ownership via fencing, and publishes integration events to RabbitMQ.",
    guarantees: [
      "At-least-once outbox message dispatch",
      "Conditional UPDATE fencing (stale workers cannot complete)",
      "Durable retry backoff on broker interruption",
    ],
    icon: (
      <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
        <path d="M21 12a9 9 0 0 0-9-9 9.75 9.75 0 0 0-6.74 2.74L3 8" />
        <path d="M3 3v5h5" />
        <path d="M3 12a9 9 0 0 0 9 9 9.75 9.75 0 0 0 6.74-2.74L21 16" />
        <path d="M16 21h5v-5" />
      </svg>
    ),
  },
  {
    id: "rabbitmq",
    name: "RabbitMQ Broker",
    subtitle: "AMQP Message Transport",
    category: "async",
    description:
      "Decoupled message broker routing TransferCompleted integration events from the outbox publisher to audit consumers.",
    guarantees: [
      "Topic exchange routing with durable bindings",
      "Decouples payment settlement latency from audit delivery",
      "Transport-level retries and redelivery handling",
    ],
    icon: (
      <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
        <rect width="18" height="18" x="3" y="3" rx="2" />
        <path d="m9 8 6 4-6 4Z" />
      </svg>
    ),
  },
  {
    id: "durable-inbox",
    name: "Durable Inbox & Audit",
    subtitle: "Deduplicated Consumer",
    category: "async",
    description:
      "MassTransit consumer guarded by DurableInbox table. Detects duplicate deliveries by (ConsumerName, MessageId) and guarantees exactly one audit receipt.",
    guarantees: [
      "Exactly-one semantic audit receipt",
      "Idempotent message absorption on duplicate AMQP delivery",
      "Immutable transfer audit receipts table",
    ],
    icon: (
      <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
        <polyline points="20 6 9 17 4 12" />
      </svg>
    ),
  },
  {
    id: "cardsim-ml",
    name: "CardSim Advisory ML",
    subtitle: "Frozen Calibrated Model",
    category: "ml",
    description:
      "In-process machine learning inference using HistGradientBoosting calibrated with Sigmoid Platt Scaling on CardSim synthetic card payment features.",
    guarantees: [
      "Advisory only — strictly fail-open architecture",
      "Frozen, versioned artifact evaluated on synthetic data",
      "Unavailable assessment never prevents payment completion",
    ],
    icon: (
      <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
        <path d="m12 3-1.912 5.813a2 2 0 0 1-1.275 1.275L3 12l5.813 1.912a2 2 0 0 1 1.275 1.275L12 21l1.912-5.813a2 2 0 0 1 1.275-1.275L21 12l-5.813-1.912a2 2 0 0 1-1.275-1.275L12 3Z" />
      </svg>
    ),
  },
  {
    id: "azure-cloud",
    name: "Azure Infrastructure",
    subtitle: "Container Apps + Postgres",
    category: "cloud",
    badge: "Design only",
    description:
      "Infrastructure-as-Code (Bicep) definitions for Container Apps Environment, managed PostgreSQL Flexible Server, and migration jobs.",
    guarantees: [
      "Undeployed in local development ($0 cloud spend)",
      "Strict secret redaction in deploy-azure-demo.sh",
      "Migration job terminal verification gate",
    ],
    icon: (
      <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
        <path d="M17.5 19H9a7 7 0 1 1 6.71-9h1.79a4.5 4.5 0 1 1 0 9Z" />
      </svg>
    ),
  },
]

export function ArchitectureDiagram() {
  const [selectedNodeId, setSelectedNodeId] = useState<string>("postgres")
  const selectedNode =
    ARCHITECTURE_NODES.find((node) => node.id === selectedNodeId) ?? ARCHITECTURE_NODES[2]

  return (
    <section className="diagram-section" aria-labelledby="architecture-diagram-heading">
      <div style={{ textAlign: "center" }}>
        <span className="kicker">SYSTEM ARCHITECTURE MAP</span>
        <h2 id="architecture-diagram-heading" style={{ fontSize: "1.85rem", letterSpacing: "-0.03em", color: "var(--plum-950)", marginTop: "0.3rem" }}>
          Synchronous Settlement &amp; Asynchronous Audit
        </h2>
        <p className="diagram-caption">
          Select any node to inspect failure boundaries, idempotency safeguards, and verification evidence.
        </p>
      </div>

      <div className="architecture-diagram" role="region" aria-label="Interactive architecture flow">
        {/* Track 1: Synchronous Financial Posting */}
        <div>
          <div className="diagram-track-label">
            <span>Synchronous Financial Posting Track (ACID Transaction)</span>
          </div>
          <div className="architecture-primary-flow">
            {ARCHITECTURE_NODES.slice(0, 3).map((node, index) => (
              <div key={node.id} style={{ display: "contents" }}>
                <button
                  type="button"
                  className={`diagram-node ${selectedNodeId === node.id ? "active-node" : ""}`}
                  onClick={() => setSelectedNodeId(node.id)}
                  aria-pressed={selectedNodeId === node.id}
                  aria-label={`${node.name}: ${node.subtitle}`}
                >
                  <span>{node.icon}</span>
                  <b>{node.name}</b>
                  <small>{node.subtitle}</small>
                </button>
                {index < 2 && (
                  <div className="diagram-connector">
                    <small>{index === 0 ? "HTTPS (Idempotency-Key)" : "Single ACID Tx"}</small>
                    <span>
                      <i />
                      <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5">
                        <polyline points="9 18 15 12 9 6" />
                      </svg>
                    </span>
                  </div>
                )}
              </div>
            ))}
          </div>
        </div>

        {/* Track 2: Asynchronous Event Delivery */}
        <div>
          <div className="diagram-track-label">
            <span>Asynchronous Event Delivery &amp; Audit Receipt Track</span>
          </div>
          <div className="architecture-worker-flow">
            {ARCHITECTURE_NODES.slice(3, 6).map((node, index) => (
              <div key={node.id} style={{ display: "contents" }}>
                <button
                  type="button"
                  className={`diagram-node ${selectedNodeId === node.id ? "active-node" : ""}`}
                  onClick={() => setSelectedNodeId(node.id)}
                  aria-pressed={selectedNodeId === node.id}
                  aria-label={`${node.name}: ${node.subtitle}`}
                >
                  <span>{node.icon}</span>
                  <b>{node.name}</b>
                  <small>{node.subtitle}</small>
                </button>
                {index < 2 && (
                  <div className="diagram-connector">
                    <small>{index === 0 ? "AMQP Publish" : "Durable Deduplication"}</small>
                    <span>
                      <i />
                      <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5">
                        <polyline points="9 18 15 12 9 6" />
                      </svg>
                    </span>
                  </div>
                )}
              </div>
            ))}
          </div>
        </div>

        {/* Track 3: Advisory ML & Cloud Infrastructure */}
        <div>
          <div className="diagram-track-label">
            <span>Advisory Intelligence &amp; Cloud Deployment Preparation</span>
          </div>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "1rem" }}>
            {ARCHITECTURE_NODES.slice(6, 8).map((node) => (
              <button
                key={node.id}
                type="button"
                className={`diagram-node ${selectedNodeId === node.id ? "active-node" : ""} ${
                  node.badge ? "diagram-node--design-only" : ""
                }`}
                onClick={() => setSelectedNodeId(node.id)}
                aria-pressed={selectedNodeId === node.id}
                aria-label={`${node.name}: ${node.subtitle}`}
              >
                <span>{node.icon}</span>
                <b>{node.name}</b>
                <small>{node.subtitle}</small>
                {node.badge && <span className="badge-design-only">{node.badge}</span>}
              </button>
            ))}
          </div>
        </div>
      </div>

      {/* Selected Node Inspector Card */}
      <div className="node-inspector-card" role="region" aria-label={`Details for ${selectedNode.name}`}>
        <h4>
          <span>{selectedNode.icon}</span>
          {selectedNode.name}
          {selectedNode.badge && <span className="badge-design-only">{selectedNode.badge}</span>}
        </h4>
        <p>{selectedNode.description}</p>
        <div style={{ marginTop: "0.35rem" }}>
          <b style={{ fontSize: "0.82rem", textTransform: "uppercase", letterSpacing: "0.06em", color: "var(--plum-600)" }}>
            Enforced Guarantees &amp; Verification
          </b>
          <ul style={{ paddingLeft: "1.2rem", marginTop: "0.35rem", fontSize: "0.88rem", color: "var(--plum-700)" }}>
            {selectedNode.guarantees.map((item, idx) => (
              <li key={idx} style={{ marginBottom: "0.2rem" }}>{item}</li>
            ))}
          </ul>
        </div>
      </div>

      <div style={{ fontSize: "0.78rem", color: "var(--plum-500)", textAlign: "center" }}>
        Note: Animated flows and tracks are illustrative architectural models, not live broker telemetry.
      </div>
    </section>
  )
}
