import { useState, type FormEvent } from 'react'
import { bankingApi, type TransferEvidenceBundle } from '../../services/bankingApi'
import { ArchitectureDiagram } from '../../components/ArchitectureDiagram'
import { FaqSection } from '../../components/FaqSection'
import { Brand, Button, Field, GITHUB_REPOSITORY, Icon, type Page } from '../../components/ui/Primitives'
import styles from './ArchitecturePage.module.css'

export function ArchitecturePage({ navigate }: { navigate: (page: Page) => void }) {
  return (
    <div className="architecture-page">
      <div className="decorative-backdrop" aria-hidden="true">
        <div className="decorative-orb decorative-orb--1" />
        <div className="decorative-orb decorative-orb--2" />
        <div className="decorative-orb decorative-orb--3" />
      </div>
      <header className="marketing-nav">
        <Brand />
        <nav>
          <button onClick={() => navigate("home")}>Overview</button>
          <button className="nav-active">Architecture</button>
          <button onClick={() => navigate("dashboard")}>Demo</button>
        </nav>
        <Button onClick={() => navigate("dashboard")} variant="secondary">
          Open demo <Icon name="arrow" size={17} />
        </Button>
      </header>
      <main id="main-content" tabIndex={-1}>
        <section className="architecture-hero">
          <span className="kicker">SYSTEM ARCHITECTURE</span>
          <h1>
            Correctness, from request
            <br />
            to event delivery.
          </h1>
          <p>
            LedgerForge separates interactive requests from background message
            publishing to demonstrate database transactions and the
            transactional outbox pattern.
          </p>
          <div className="safety-note">
            <Icon name="shield" size={16} /> Educational architecture. Not a
            production banking platform.
          </div>
        </section>
        <ArchitectureDiagram />
        <section className="section architecture-content">
          <div className="section-heading">
            <span className="kicker">THE IMPORTANT DESIGN CONCEPTS</span>
            <h2>Engineering decisions explored by the project.</h2>
          </div>
          <div className="explanation-grid">
            {[
              [
                "01",
                "Why database transactions matter",
                "A simulated transfer changes more than one balance. Grouping those changes in one database transaction is the design used to avoid committing only part of the operation.",
              ],
              [
                "02",
                "Preventing duplicate transfers",
                "The backend design uses an idempotency key to recognize a repeated simulated command and return its earlier result rather than intentionally applying it again.",
              ],
              [
                "03",
                "Handling concurrent requests",
                "PostgreSQL account locks serialize balance changes, while event-version checks and transaction-scoped idempotency locks protect concurrent operations.",
              ],
              [
                "04",
                "Why the outbox exists",
                "Publishing directly after a database commit leaves a gap if the process stops. An outbox row records the pending message in the same transaction so a separate worker can publish committed messages afterward.",
              ],
              [
                "05",
                "How tests verify correctness",
                "The automated test suite exercises containerized dependencies, repeated commands, conflicting updates, and worker restarts to check that the educational implementation follows its stated rules.",
              ],
              [
                "06",
                "Bounded agentic transfer investigation",
                "An admin-only, read-only investigation agent inspects transfer projection, outbox/inbox delivery, operation-local USD journals, and redacted idempotency metadata with server-fixed scope and mandatory evidence citations.",
              ],
            ].map(([number, title, text]) => (
              <article key={number}>
                <span>{number}</span>
                <div>
                  <h3>{title}</h3>
                  <p>{text}</p>
                </div>
              </article>
            ))}
          </div>
        </section>
        <section className="performance-section">
          <div>
            <span className="kicker">MEASURED PERFORMANCE</span>
            <h2>
              Fast enough to measure.
              <br />
              Honest enough to qualify.
            </h2>
            <p>
              The recorded local benchmark used 10 virtual users for one minute on
              an Apple M4 with containerized dependencies. These are historical
              backend measurements, not browser or deployed-system guarantees.
            </p>
            <div className="benchmark-note">
              <Icon name="warning" size={18} />
              <span>
                <b>Local measurements only.</b> These are not production
                performance guarantees.
              </span>
            </div>
          </div>
          <div className="metric-grid">
            <article>
              <small>TRANSFER LATENCY</small>
              <strong>51.11 ms</strong>
              <p>Transfer p95 · local k6 workload</p>
            </article>
            <article>
              <small>CONCURRENT LOAD</small>
              <strong>9.71/s</strong>
              <p>590 successful transfers / minute</p>
            </article>
            <article>
              <small>EVENT DELIVERY</small>
              <strong>Retryable</strong>
              <p>Retries can publish duplicate messages</p>
            </article>
            <article>
              <small>HISTORICAL TEST CHECKPOINT</small>
              <strong>333 .NET + 95 ML</strong>
              <p>Local run · October 31, 2026</p>
            </article>
          </div>
        </section>
        <FaqSection />
        <AdminInvestigationPanel />
        <section className="testing-band">
          <div>
            <Icon name="shield" size={30} />
          </div>
          <span>
            <small>TESTING &amp; RELIABILITY</small>
            <h2>Failures are part of the design.</h2>
            <p>
              The automated tests cover happy paths, insufficient
              fictional funds, duplicated commands, concurrent updates, worker
              restarts, and broker downtime.
            </p>
          </span>
          <Button onClick={() => navigate("dashboard")} variant="light">
            Explore the demo <Icon name="arrow" size={17} />
          </Button>
        </section>
      </main>
      <footer>
        <Brand inverse />
        <p>Independent graduate engineering project.</p>
        <button onClick={() => navigate("home")}>Project overview</button>
        <a href={GITHUB_REPOSITORY} rel="noreferrer" target="_blank">
          <Icon name="github" size={18} /> View on GitHub
        </a>
      </footer>
    </div>
  )
}

function AdminInvestigationPanel() {
  const [adminToken, setAdminToken] = useState("")
  const [transferId, setTransferId] = useState("")
  const [question, setQuestion] = useState(
    "The transfer succeeded but its notification is missing. Investigate and recommend the next checks.",
  )
  const [busy, setBusy] = useState(false)
  const [inspectingEvidence, setInspectingEvidence] = useState(false)
  const [panelError, setPanelError] = useState("")
  const [evidenceBundle, setEvidenceBundle] = useState<TransferEvidenceBundle | null>(null)
  const [report, setReport] = useState<{
    investigationId: string
    transferId: string
    status: string
    isReadOnly: boolean
    modelTurns: number
    toolCalls: number
    findings: { claim: string; evidenceIds: string[] }[]
    unknowns: string[]
    recommendedChecks: string[]
    evidence: { id: string; tool: string; observedAt: string }[]
  } | null>(null)

  async function inspectDeterministicEvidence() {
    setPanelError("")
    if (!adminToken.trim() || !transferId.trim()) {
      setPanelError("Provide an Admin JWT bearer token and a transfer UUID.")
      return
    }
    setInspectingEvidence(true)
    try {
      const bundle = await bankingApi.getTransferEvidence(transferId.trim(), adminToken.trim())
      setEvidenceBundle(bundle)
    } catch (caught) {
      setPanelError(caught instanceof Error ? caught.message : "Could not fetch transfer evidence.")
    } finally {
      setInspectingEvidence(false)
    }
  }

  async function runInvestigation(event: FormEvent) {
    event.preventDefault()
    setPanelError("")
    setReport(null)
    if (!adminToken.trim() || !transferId.trim() || !question.trim()) {
      setPanelError("Provide an Admin JWT bearer token, a transfer UUID, and a question.")
      return
    }
    setBusy(true)
    try {
      const response = await fetch(
        `/api/v1/investigations/transfers/${encodeURIComponent(transferId.trim())}`,
        {
          method: "POST",
          credentials: "omit",
          cache: "no-store",
          signal: AbortSignal.timeout(30_000),
          headers: {
            "Content-Type": "application/json",
            Authorization: `Bearer ${adminToken.trim()}`,
            "X-Correlation-ID": crypto.randomUUID(),
          },
          body: JSON.stringify({ question: question.trim() }),
        },
      )
      if (!response.ok) {
        setPanelError(
          response.status === 401
            ? "HTTP 401: Admin authentication failed or token expired."
            : response.status === 403
            ? "HTTP 403: Admin role is required for transfer investigations."
            : response.status === 503
            ? "HTTP 503: AI investigation assistant is disabled in this environment."
            : `HTTP ${response.status}: Investigation request could not be completed.`,
        )
        return
      }
      setReport(await response.json())
    } catch {
      setPanelError("Could not reach the investigation endpoint.")
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="section architecture-content" aria-label="Admin transfer reliability investigation">
      <div className="section-heading">
        <span className="kicker">ADMIN-ONLY RELIABILITY TOOLING</span>
        <h2>Read-Only Transfer Investigation &amp; Evidence Baseline</h2>
        <p>
          Requires an authenticated <code>Admin</code> JWT. Demo session tokens are rejected.
          Deterministic evidence retrieval operates with zero LLM dependency; optional agentic narrative requires server-side <code>Investigations:Enabled=true</code>.
        </p>
      </div>
      <form className="form-card" onSubmit={(e) => void runInvestigation(e)}>
        <div className="form-row">
          <Field label="Admin Bearer Token (memory only)">
            <input
              type="password"
              autoComplete="off"
              placeholder="eyJhbGciOi..."
              value={adminToken}
              onChange={(e) => setAdminToken(e.target.value)}
            />
          </Field>
          <Field label="Transfer ID (UUID)">
            <input
              type="text"
              placeholder="00000000-0000-0000-0000-000000000000"
              value={transferId}
              onChange={(e) => setTransferId(e.target.value)}
            />
          </Field>
        </div>
        <Field label="Investigation Question (1–1000 chars)">
          <input
            type="text"
            maxLength={1000}
            value={question}
            onChange={(e) => setQuestion(e.target.value)}
          />
        </Field>
        <div style={{ display: "flex", gap: "0.75rem", flexWrap: "wrap", alignItems: "center" }}>
          <Button disabled={busy || inspectingEvidence} type="submit">
            {busy ? "Investigating…" : "Run Read-Only Investigation"}
          </Button>
          <button
            className="button button--secondary"
            disabled={busy || inspectingEvidence}
            onClick={() => void inspectDeterministicEvidence()}
            type="button"
          >
            {inspectingEvidence ? "Inspecting evidence…" : "Inspect Deterministic Evidence"}
          </button>
        </div>
        {panelError && (
          <p className="field-note" role="status">
            {panelError}
          </p>
        )}

        {evidenceBundle && (
          <div className="operator-evidence-card">
            <span className="kicker">DETERMINISTIC RELIABILITY EVIDENCE (ZERO-LLM BASELINE)</span>
            <h3>Transfer: <code>{evidenceBundle.transferId}</code> · Generated: {new Date(evidenceBundle.generatedAt).toLocaleTimeString("en-US")}</h3>
            <p style={{ marginTop: "0.5rem", marginBottom: "0.5rem" }}>{evidenceBundle.deterministicSummary}</p>
            <div style={{ marginTop: "0.5rem", marginBottom: "0.5rem" }}>
              <small><b>Recommended operator checks:</b></small>
              <div style={{ display: "flex", gap: "0.35rem", flexWrap: "wrap", marginTop: "0.25rem" }}>
                {evidenceBundle.recommendedOperatorChecks.map(check => (
                  <code key={check} style={{ padding: "0.2rem 0.4rem", borderRadius: "4px", background: "var(--bg-subtle, #f0f0f0)" }}>
                    {check}
                  </code>
                ))}
              </div>
            </div>
            <div style={{ marginTop: "0.5rem", marginBottom: "0.75rem" }}>
              <small><b>Enforced Invariants:</b></small>
              <ul style={{ margin: "0.25rem 0 0 1.25rem", padding: 0 }}>
                {evidenceBundle.invariantsEnforced.map((inv, idx) => (
                  <li key={idx}><small>{inv}</small></li>
                ))}
              </ul>
            </div>
            <small><b>Authoritative Tool Observations ({evidenceBundle.observations.length}):</b></small>
            <div style={{ display: "grid", gap: "0.5rem", marginTop: "0.35rem" }}>
              {evidenceBundle.observations.map(obs => (
                <div key={obs.tool} style={{ padding: "0.5rem", borderRadius: "4px", border: "1px solid var(--border-color, #e0e0e0)", fontSize: "0.85rem" }}>
                  <div style={{ display: "flex", justifyContent: "space-between", marginBottom: "0.25rem" }}>
                    <strong><code>{obs.tool}</code></strong>
                    <small>{new Date(obs.observedAt).toLocaleTimeString("en-US")}</small>
                  </div>
                  <pre style={{ margin: 0, padding: "0.35rem", overflowX: "auto", fontSize: "0.75rem", background: "var(--bg-card, #fafafa)" }}>
                    {JSON.stringify(obs.facts, null, 2)}
                  </pre>
                </div>
              ))}
            </div>
          </div>
        )}

        {report && (
          <div className="operator-evidence-card">
            <span className="kicker">BOUNDED AGENTIC INVESTIGATION REPORT</span>
            <h3>
              Status: {report.status} · Read-only: {String(report.isReadOnly)} · Turns:{" "}
              {report.modelTurns} · Tool calls: {report.toolCalls}
            </h3>
            <p>
              <b>Recommended checks:</b> {report.recommendedChecks.join(", ")}
            </p>
            <ul>
              {report.findings.map((finding, idx) => (
                <li key={idx}>
                  {finding.claim} <code>[{finding.evidenceIds.join(", ")}]</code>
                </li>
              ))}
            </ul>
            {report.unknowns.length > 0 && (
              <p>
                <b>Unknowns:</b> {report.unknowns.join(" | ")}
              </p>
            )}
          </div>
        )}
      </form>
    </section>
  )
}
