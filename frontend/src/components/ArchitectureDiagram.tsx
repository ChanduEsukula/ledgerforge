import { useState, type ReactNode } from "react"
import { motion, useReducedMotion } from "motion/react"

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
  const [flowMode, setFlowMode] = useState<"all" | "sync" | "async" | "ml">("all")
  const prefersReduced = useReducedMotion()
  const selectedNode =
    ARCHITECTURE_NODES.find((node) => node.id === selectedNodeId) ?? ARCHITECTURE_NODES[2]

  return (
    <section className="diagram-section living-arch-canvas" aria-labelledby="architecture-diagram-heading">
      <div style={{ textAlign: "center" }}>
        <span className="kicker">LIVING SYSTEM ARCHITECTURE MAP</span>
        <h2 id="architecture-diagram-heading" style={{ fontSize: "1.85rem", letterSpacing: "-0.03em", color: "var(--plum-950)", marginTop: "0.3rem" }}>
          Synchronous Settlement &amp; Asynchronous Audit
        </h2>
        <p className="diagram-caption">
          Select any node to inspect failure boundaries, idempotency safeguards, and verification evidence.
        </p>
        <div style={{ display: "flex", flexWrap: "wrap", justifyContent: "center", alignItems: "center", gap: "0.65rem", marginTop: "0.85rem" }}>
          <span className="pill-badge pill-badge--primary">Conceptual Flow Animation · Not Live Telemetry</span>
          <div className="model-tabs-bar" style={{ margin: 0 }}>
            {([
              ["all", "All Flows"],
              ["sync", "Sync Ledger"],
              ["async", "Async Outbox / RabbitMQ"],
              ["ml", "Advisory ML (Fail-Open)"],
            ] as const).map(([key, label]) => (
              <button
                key={key}
                type="button"
                className={`model-tab-btn ${flowMode === key ? "active" : ""}`}
                onClick={() => setFlowMode(key)}
              >
                {label}
              </button>
            ))}
          </div>
        </div>
      </div>

      {/* Living Curved Signal Topology */}
      <div style={{ margin: "1.1rem 0", borderRadius: "16px", overflow: "hidden", border: "1px solid rgba(167,139,250,0.22)", background: "rgba(6,9,24,0.88)", padding: "0.65rem" }}>
        <svg viewBox="0 0 860 185" width="100%" height="168" aria-hidden="true">
          <defs>
            <linearGradient id="archSyncGrad" x1="0%" y1="0%" x2="100%" y2="0%">
              <stop offset="0%" stopColor="#38bdf8" />
              <stop offset="100%" stopColor="#818cf8" />
            </linearGradient>
            <linearGradient id="archAsyncGrad" x1="0%" y1="0%" x2="100%" y2="0%">
              <stop offset="0%" stopColor="#a855f7" />
              <stop offset="100%" stopColor="#34d399" />
            </linearGradient>
            <linearGradient id="archMlGrad" x1="0%" y1="0%" x2="100%" y2="0%">
              <stop offset="0%" stopColor="#f472b6" />
              <stop offset="100%" stopColor="#38bdf8" />
            </linearGradient>
          </defs>

          <path
            d="M 85 52 C 180 52, 200 52, 290 52 C 380 52, 400 52, 495 52"
            fill="none"
            stroke="url(#archSyncGrad)"
            strokeWidth={flowMode === "all" || flowMode === "sync" ? 3 : 1.2}
            opacity={flowMode === "all" || flowMode === "sync" ? 0.92 : 0.2}
          />
          {!prefersReduced && (flowMode === "all" || flowMode === "sync") && (
            <motion.circle
              r="5"
              fill="#38bdf8"
              initial={{ cx: 85, cy: 52 }}
              animate={{ cx: [85, 290, 495], cy: [52, 52, 52] }}
              transition={{ duration: 2.2, repeat: Infinity, ease: "easeInOut" }}
            />
          )}

          <path
            d="M 495 52 C 555 52, 555 135, 615 135 L 780 135"
            fill="none"
            stroke="url(#archAsyncGrad)"
            strokeWidth={flowMode === "all" || flowMode === "async" ? 2.6 : 1.2}
            strokeDasharray="6 4"
            opacity={flowMode === "all" || flowMode === "async" ? 0.88 : 0.2}
          />
          {!prefersReduced && (flowMode === "all" || flowMode === "async") && (
            <motion.circle
              r="4.5"
              fill="#34d399"
              initial={{ cx: 495, cy: 52 }}
              animate={{ cx: [495, 560, 660, 780], cy: [52, 112, 135, 135] }}
              transition={{ duration: 2.8, repeat: Infinity, ease: "easeInOut" }}
            />
          )}

          <path
            d="M 290 52 C 290 118, 350 135, 425 135"
            fill="none"
            stroke="url(#archMlGrad)"
            strokeWidth={flowMode === "all" || flowMode === "ml" ? 2.4 : 1.2}
            strokeDasharray="4 4"
            opacity={flowMode === "all" || flowMode === "ml" ? 0.88 : 0.2}
          />
          {!prefersReduced && (flowMode === "all" || flowMode === "ml") && (
            <motion.circle
              r="4.5"
              fill="#e879f9"
              initial={{ cx: 290, cy: 52 }}
              animate={{ cx: [290, 315, 425], cy: [52, 118, 135] }}
              transition={{ duration: 2.4, repeat: Infinity, ease: "easeInOut" }}
            />
          )}

          {[
            { id: "browser", x: 85, y: 52, label: "React SPA", color: "#38bdf8" },
            { id: "api", x: 290, y: 52, label: ".NET 10 API", color: "#818cf8" },
            { id: "postgres", x: 495, y: 52, label: "PostgreSQL", color: "#a855f7" },
            { id: "cardsim-ml", x: 425, y: 135, label: "FastAPI ML", color: "#e879f9" },
            { id: "rabbitmq", x: 645, y: 135, label: "RabbitMQ", color: "#fbbf24" },
            { id: "durable-inbox", x: 780, y: 135, label: "Inbox Audit", color: "#34d399" },
          ].map((n) => (
            <g key={n.id} style={{ cursor: "pointer" }} onClick={() => setSelectedNodeId(n.id)}>
              <rect
                x={n.x - 56}
                y={n.y - 20}
                width="112"
                height="40"
                rx="11"
                fill={selectedNodeId === n.id ? "rgba(56,189,248,0.22)" : "rgba(15,23,42,0.94)"}
                stroke={selectedNodeId === n.id ? "#38bdf8" : n.color}
                strokeWidth={selectedNodeId === n.id ? 2 : 1.3}
              />
              <text x={n.x} y={n.y + 4} textAnchor="middle" fill="#f8fafc" fontSize="12" fontWeight="650">
                {n.label}
              </text>
            </g>
          ))}
        </svg>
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
