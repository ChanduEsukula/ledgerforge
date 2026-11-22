import {
  useCallback,
  useEffect,
  useState,
  useRef,
  useSyncExternalStore,
  type FormEvent,
  type ReactNode,
} from "react"
import {
  bankingApi,
  type Account,
  type AccountId,
  type AssistantHistoryItem,
  type AssistantResponse,
  type BankingSnapshot,
  type MonthlySpendingSummary,
  type PaymentRiskAssessment,
  type Transaction,
  type TransferEvidenceBundle,
} from "./services/bankingApi"
import {
  PaymentRiskView,
  RiskStatusBadge,
  TransactionDetailInspector,
} from "./components/PaymentRiskWorkspace"
import { PaymentTransferGraphic } from "./components/PaymentTransferGraphic"
import { FaqSection } from "./components/FaqSection"
import { ArchitectureDiagram } from "./components/ArchitectureDiagram"
import { FraudIntelligenceDashboard } from "./components/FraudIntelligenceDashboard"
import { AnomalyDetectionDashboard } from "./components/AnomalyDetectionDashboard"
import { ModelPerformanceDashboard } from "./components/ModelPerformanceDashboard"
import { ReliabilityCenterDashboard } from "./components/ReliabilityCenterDashboard"
import { FailureSimulationLab } from "./components/FailureSimulationLab"
import "./Landing.css"

type Page = "home" | "dashboard" | "architecture"
type DashboardView =
  | "overview"
  | "accounts"
  | "transfer"
  | "history"
  | "spending"
  | "risk"
  | "assistant"
  | "fraud-intel"
  | "anomaly-detection"
  | "model-perf"
  | "reliability"
  | "failure-lab"
const GITHUB_REPOSITORY = "https://github.com/ChanduEsukula/ledgerforge"

const formatUnits = (value: number) =>
  new Intl.NumberFormat("en-US", { maximumFractionDigits: 2 }).format(value)

const accountName = (id: AccountId | null) =>
  id === "checking"
    ? "Demo Checking"
    : id === "savings"
      ? "Demo Savings"
      : "External demo source"

function Icon({ name, size = 20 }: { name: string; size?: number }) {
  const paths: Record<string, ReactNode> = {
    arrow: (
      <>
        <path d="M5 12h14" />
        <path d="m13 6 6 6-6 6" />
      </>
    ),
    check: <path d="m5 12 4 4L19 6" />,
    chevron: <path d="m9 18 6-6-6-6" />,
    clock: (
      <>
        <circle cx="12" cy="12" r="9" />
        <path d="M12 7v5l3 2" />
      </>
    ),
    code: (
      <>
        <path d="m8 9-3 3 3 3" />
        <path d="m16 9 3 3-3 3" />
        <path d="m14 5-4 14" />
      </>
    ),
    database: (
      <>
        <ellipse cx="12" cy="5" rx="8" ry="3" />
        <path d="M4 5v6c0 1.7 3.6 3 8 3s8-1.3 8-3V5" />
        <path d="M4 11v6c0 1.7 3.6 3 8 3s8-1.3 8-3v-6" />
      </>
    ),
    deposit: (
      <>
        <path d="M12 3v12" />
        <path d="m7 10 5 5 5-5" />
        <path d="M5 21h14" />
      </>
    ),
    github: (
      <>
        <path
          d="M15 22v-3.9c.04-1-.35-1.97-1.1-2.7 3.6-.4 7.4-1.77 7.4-8A6.2 6.2 0 0 0 19.65 3c.15-.42.15-1.8-.63-3 0 0-1.3-.42-4.46 1.66a15.4 15.4 0 0 0-8.12 0C3.28-.42 1.98 0 1.98 0c-.78 1.2-.78 2.58-.63 3A6.2 6.2 0 0 0-.3 7.4c0 6.22 3.8 7.6 7.4 8-.74.72-1.13 1.7-1.1 2.7V22"
          transform="translate(1 1) scale(.92)"
        />
        <path d="M7 19c-3 .92-3-1.5-4.2-2" />
      </>
    ),
    home: (
      <>
        <path d="m3 11 9-8 9 8" />
        <path d="M5 10v10h14V10" />
        <path d="M9 20v-6h6v6" />
      </>
    ),
    layers: (
      <>
        <path d="m12 2 9 5-9 5-9-5 9-5Z" />
        <path d="m3 12 9 5 9-5" />
        <path d="m3 17 9 5 9-5" />
      </>
    ),
    menu: (
      <>
        <path d="M4 7h16" />
        <path d="M4 12h16" />
        <path d="M4 17h16" />
      </>
    ),
    refresh: (
      <>
        <path d="M20 7h-6V1" />
        <path d="M20 7a9 9 0 1 0 1 8" />
      </>
    ),
    shield: (
      <>
        <path d="M12 22s8-3.5 8-10V5l-8-3-8 3v7c0 6.5 8 10 8 10Z" />
        <path d="m9 12 2 2 4-5" />
      </>
    ),
    spark: (
      <path d="m12 2 1.8 6.2L20 10l-6.2 1.8L12 18l-1.8-6.2L4 10l6.2-1.8L12 2Z" />
    ),
    transfer: (
      <>
        <path d="M4 8h14" />
        <path d="m14 4 4 4-4 4" />
        <path d="M20 16H6" />
        <path d="m10 12-4 4 4 4" />
      </>
    ),
    wallet: (
      <>
        <path d="M4 6h14a2 2 0 0 1 2 2v10H4a2 2 0 0 1-2-2V6a3 3 0 0 1 3-3h11" />
        <path d="M16 11h6v4h-6a2 2 0 0 1 0-4Z" />
      </>
    ),
    warning: (
      <>
        <path d="M12 3 2 21h20L12 3Z" />
        <path d="M12 9v5" />
        <path d="M12 18h.01" />
      </>
    ),
  }
  return (
    <svg
      aria-hidden="true"
      className="icon"
      fill="none"
      height={size}
      viewBox="0 0 24 24"
      width={size}
    >
      {paths[name] ?? paths.spark}
    </svg>
  )
}

function NavDisclosure({ label, children, active = false }: { label: string; children: ReactNode; active?: boolean }) {
  const ref = useRef<HTMLDetailsElement>(null)
  return <details className={`nav-disclosure ${active ? "active" : ""}`} ref={ref}
    onBlur={event => { if (!event.currentTarget.contains(event.relatedTarget as Node)) event.currentTarget.removeAttribute("open") }}
    onKeyDown={event => {
      if (event.key === "Escape") {
        event.preventDefault()
        ref.current?.removeAttribute("open")
        ref.current?.querySelector("summary")?.focus()
      }
    }}>
    <summary>{label}<span aria-hidden="true">⌄</span></summary>
    <div className="nav-disclosure__panel" onClick={event => {
      if ((event.target as HTMLElement).closest("button, a")) {
        ref.current?.removeAttribute("open")
        ref.current?.querySelector("summary")?.focus()
      }
    }}>{children}</div>
  </details>
}

function Brand({ inverse = false }: { inverse?: boolean }) {
  return (
    <button
      className={`brand ${inverse ? "brand--inverse" : ""}`}
      onClick={() => window.scrollTo({ top: 0, behavior: "smooth" })}
    >
      <span className="brand__mark" aria-hidden="true">
        <svg
          width="18"
          height="18"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          strokeWidth="2.4"
          strokeLinecap="round"
          strokeLinejoin="round"
        >
          <polygon points="12 2 2 7 12 12 22 7 12 2" />
          <polyline points="2 17 12 22 22 17" />
          <polyline points="2 12 12 17 22 12" />
        </svg>
      </span>
      <span>LedgerForge</span>
    </button>
  )
}

function Button({
  children,
  variant = "primary",
  icon,
  ...props
}: React.ButtonHTMLAttributes<HTMLButtonElement> & {
  variant?: "primary" | "secondary" | "ghost" | "light"
  icon?: string
}) {
  return (
    <button className={`button button--${variant}`} {...props}>
      {children}
      {icon && <Icon name={icon} size={18} />}
    </button>
  )
}

function Landing({ navigate }: { navigate: (page: Page) => void }) {
  const scrollToSection = (id: string) => {
    const section = document.getElementById(id)
    section?.scrollIntoView({ behavior: window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth" })
    section?.focus({ preventScroll: true })
  }
  return (
    <div className="landing">
      <header className="marketing-nav">
        <Brand />
        <nav aria-label="Main navigation">
          <button onClick={() => scrollToSection("about")}>About</button>
          <button onClick={() => navigate("architecture")}>Architecture</button>
          <button onClick={() => scrollToSection("stack")}>Technology</button>
        </nav>
        <Button onClick={() => navigate("dashboard")} variant="secondary">
          Open demo <Icon name="arrow" size={17} />
        </Button>
      </header>

      <main id="main-content" tabIndex={-1}>
        <section className="hero" aria-labelledby="landing-title">
          <div className="hero__content">
            <span className="kicker">A GRADUATE ENGINEERING PORTFOLIO</span>
            <h1 id="landing-title">Move money.<br /><span>Explore reliability.</span></h1>
            <p>Follow a fictional payment from account to ledger, then explore how the system handles an uncertain outcome.</p>
            <div className="hero__actions">
              <Button icon="arrow" onClick={() => navigate("dashboard")}>Launch Interactive Demo</Button>
              <Button onClick={() => navigate("architecture")} variant="secondary">Explore Architecture</Button>
            </div>
            <div className="safety-note"><Icon name="shield" size={16} /> Educational simulation. No real money.</div>
          </div>

          <figure className="landing-payment">
            <div className="landing-payment__art" aria-hidden="true">
              <div className="landing-payment__glass">
                <div className="landing-payment__heading"><Icon name="transfer" size={22} /><span>Payment flow</span><Icon name="shield" size={22} /></div>
                <div className="landing-payment__symbol"><Icon name="wallet" size={64} /></div>
                <div className="landing-payment__route">
                  <span>Account</span><span className="landing-payment__line"><Icon name="arrow" size={22} /></span><span>Ledger</span>
                </div>
                <div className="landing-payment__foot"><Icon name="layers" size={18} /><span>One payment. A traceable path.</span></div>
              </div>
            </div>
            <figcaption>Decorative payment illustration · not live activity</figcaption>
          </figure>
        </section>

        <section className="landing-stack" id="stack" tabIndex={-1} aria-labelledby="landing-stack-title">
          <h2 id="landing-stack-title">Built with</h2>
          <ul>{["C# / .NET 10", "PostgreSQL", "RabbitMQ", "Docker", "React + TypeScript"].map(item => <li key={item}>{item}</li>)}</ul>
        </section>

        <section className="landing-about" id="about" tabIndex={-1} aria-labelledby="landing-about-title">
          <div className="landing-section-heading">
            <span className="kicker">INSIDE THE DEMO</span>
            <h2 id="landing-about-title">A small sandbox.<br />Real engineering questions.</h2>
            <p>Two accounts. A 15-minute session. No signup.</p>
          </div>
          <div className="landing-steps">
            {[
              ["01", "transfer", "Move fictional funds", "Use isolated accounts to try a simulated deposit, transfer or card payment."],
              ["02", "database", "Inspect the ledger", "Compare account activity with the server-confirmed payment receipt."],
              ["03", "shield", "Explore recovery", "See how an original request key resolves uncertainty without posting a second payment."],
            ].map(([number, icon, title, text]) => (
              <article key={number}>
                <div className="landing-steps__label"><span>{number}</span><Icon name={icon} size={22} /></div>
                <h3>{title}</h3><p>{text}</p>
              </article>
            ))}
          </div>
          <div className="landing-boundary"><Icon name="code" size={20} /><p>Independent, non-commercial student project. Fictional funds only; no connection to real bank accounts.</p></div>
        </section>
      </main>
      <footer>
        <Brand />
        <p>Built by Chandu Esukula · Graduate portfolio</p>
        <a href={GITHUB_REPOSITORY} rel="noreferrer" target="_blank"><Icon name="github" size={18} /> View on GitHub <span className="sr-only">(opens in a new tab)</span><span aria-hidden="true">↗</span></a>
      </footer>
    </div>
  )
}

function SessionTimer({
  seconds,
  onReset,
}: {
  seconds: number
  onReset: () => void
}) {
  const minutes = Math.floor(seconds / 60)
    .toString()
    .padStart(2, "0")
  const remainder = (seconds % 60).toString().padStart(2, "0")
  return (
    <div
      className={`session-timer ${
        seconds < 120 ? "session-timer--warning" : ""
      }`}
    >
      <span className="live-dot" />
      <span>Demo session</span>
      <b>
        {minutes}:{remainder}
      </b>
      {seconds < 120 && seconds > 0 && (
        <button aria-label="Reset expiring demo session" onClick={onReset}>Start Fresh</button>
      )}
    </div>
  )
}

function Field({
  label,
  children,
  hint,
}: {
  label: string
  children: ReactNode
  hint?: string
}) {
  return (
    <label className="field">
      <span>{label}</span>
      {children}
      {hint && <small>{hint}</small>}
    </label>
  )
}

function Dashboard({
  navigate,
  seconds,
}: {
  navigate: (page: Page) => void
  seconds: number
}) {
  const [view, setView] = useState<DashboardView>("overview")
  const [snapshot, setSnapshot] = useState<BankingSnapshot | null>(null)
  const [riskAssessments, setRiskAssessments] = useState<
    PaymentRiskAssessment[]
  >([])
  const [inspectedTransactionId, setInspectedTransactionId] = useState<
    string | null
  >(null)
  const [focusedRiskOperationId, setFocusedRiskOperationId] = useState<
    string | null
  >(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState("")
  const [notice, setNotice] = useState("")
  const [submitting, setSubmitting] = useState<"transfer" | "deposit" | "">("")
  const [transfer, setTransfer] = useState({
    source: "checking" as AccountId,
    destination: "savings" as AccountId,
    amount: "",
  })
  const [deposit, setDeposit] = useState({
    destination: "checking" as AccountId,
    amount: "",
  })
  const [page, setPage] = useState(1)
  const [motionPaused, setMotionPaused] = useState(false)
  const [activeAccountIndex, setActiveAccountIndex] = useState(0)
  const [transferOutcome, setTransferOutcome] = useState<"idle" | "completed" | "rejected" | "uncertain">("idle")
  const [confirmedTransfer, setConfirmedTransfer] = useState<{ amount: string; source: AccountId; destination: AccountId } | null>(null)
  const pageSize = 5

  const load = useCallback(async () => {
    setLoading(true)
    setError("")
    try {
      const nextSnapshot = await bankingApi.launch()
      setSnapshot(nextSnapshot)
      const assessments = await bankingApi
        .getMyRiskAssessments()
        .catch(() => [])
      setRiskAssessments(assessments)
    } catch (caught) {
      setError(
        caught instanceof Error
          ? caught.message
          : "The demo data could not be loaded. Please try again.",
      )
    } finally {
      setLoading(false)
    }
  }, [])
  const refreshSnapshot = useCallback(async () => {
    try {
      const [nextSnapshot, assessments] = await Promise.all([
        bankingApi.getSnapshot(),
        bankingApi.getMyRiskAssessments().catch(() => []),
      ])
      setSnapshot(nextSnapshot)
      setRiskAssessments(assessments)
    } catch {
      // Keep current snapshot if background refresh fails.
    }
  }, [])
  useEffect(() => {
    void load()
  }, [load])

  const accounts = snapshot?.accounts ?? []
  const source = accounts.some(account => account.id === transfer.source) ? transfer.source : accounts[0]?.id ?? ""
  const destinations = source ? accounts.filter(account => account.id !== source) : []
  const depositDestination = accounts.some(account => account.id === deposit.destination)
    ? deposit.destination : accounts[0]?.id ?? ""
  const destination = destinations.some(account => account.id === transfer.destination)
    ? transfer.destination : destinations[0]?.id ?? ""

  const submitTransfer = async (event: FormEvent) => {
    event.preventDefault()
    setError("")
    setNotice("")
    if (!source || !destination) {
      setError("No other account is available for this transfer.")
      return
    }
    setTransferOutcome("idle")
    setConfirmedTransfer(null)
    setSubmitting("transfer")
    try {
      const updated = await bankingApi.transfer(
        source,
        destination,
        Number(transfer.amount),
      )
      setSnapshot(updated)
      setTransfer((current) => ({ ...current, amount: "" }))
      setConfirmedTransfer({ amount: transfer.amount, source, destination })
      setTransferOutcome("completed")
      setNotice("Simulated transfer completed with fictional funds.")
    } catch (caught) {
      setTransferOutcome(bankingApi.hasPendingWrite() ? "uncertain" : "rejected")
      setError(
        caught instanceof Error
          ? caught.message
          : "The simulated transfer could not be completed.",
      )
    } finally {
      setSubmitting("")
    }
  }

  const submitDeposit = async (event: FormEvent) => {
    event.preventDefault()
    setError("")
    setNotice("")
    if (!depositDestination) {
      setError("No account is available for this deposit.")
      return
    }
    setSubmitting("deposit")
    try {
      const updated = await bankingApi.deposit(
        depositDestination,
        Number(deposit.amount),
      )
      setSnapshot(updated)
      setDeposit((current) => ({ ...current, amount: "" }))
      setNotice("Simulated deposit completed with fictional funds.")
    } catch (caught) {
      setError(
        caught instanceof Error
          ? caught.message
          : "The simulated deposit could not be completed.",
      )
    } finally {
      setSubmitting("")
    }
  }

  const startFresh = async () => {
    setLoading(true)
    setError("")
    setNotice("")
    setSnapshot(null)
    setRiskAssessments([])
    setInspectedTransactionId(null)
    setFocusedRiskOperationId(null)
    setTransferOutcome("idle")
    setConfirmedTransfer(null)
    setActiveAccountIndex(0)
    try {
      setSnapshot(await bankingApi.startFresh())
      setPage(1)
      setView("overview")
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "A new session could not be started.")
    } finally {
      setLoading(false)
    }
  }

  if (seconds <= 0) {
    return (
      <div className="expired">
        <div className="expired__mark">
          <Icon name="clock" size={30} />
        </div>
        <span className="kicker">DEMO SESSION COMPLETE</span>
        <h1>Your session has expired.</h1>
        <p>
          Your session is no longer active. Start a new isolated
          session whenever you&apos;re ready.
        </p>
        {error && <p role="alert">{error}</p>}
        <Button disabled={loading} onClick={() => void startFresh()} icon="arrow">
          Launch another demo
        </Button>
        <button onClick={() => navigate("home")}>
          Return to project overview
        </button>
      </div>
    )
  }

  const transactions = snapshot?.transactions ?? []
  const total = accounts.reduce((sum, account) => sum + account.balance, 0)
  const paginated = transactions.slice((page - 1) * pageSize, page * pageSize)
  const pageCount = Math.max(1, Math.ceil(transactions.length / pageSize))
  const assessmentsByOperationId = new Map(
    riskAssessments.map((item) => [item.operationId, item]),
  )
  const inspectedTransaction = inspectedTransactionId
    ? transactions.find((tx) => tx.id === inspectedTransactionId) ?? null
    : null

  return (
    <div className="app-shell" data-motion={motionPaused ? "paused" : "normal"}>
      <div className="decorative-backdrop" aria-hidden="true">
        <div className="decorative-orb decorative-orb--1" />
        <div className="decorative-orb decorative-orb--2" />
        <div className="decorative-orb decorative-orb--3" />
      </div>

      {/* Horizontal Glass Navigation Bar (Option 03) */}
      <header className="horizontal-nav-shell">
        <nav className="horizontal-nav-bar" aria-label="Primary navigation">
          <div className="horizontal-nav-bar__brand">
            <Brand />
          </div>

          <div className="horizontal-nav-tabs" aria-label="Dashboard views">
            <button className={`nav-tab ${view === "overview" ? "active" : ""}`} aria-current={view === "overview" ? "page" : undefined} onClick={() => setView("overview")}><Icon name="home" size={16} />Home</button>
            <button className={`nav-tab ${view === "accounts" ? "active" : ""}`} aria-current={view === "accounts" ? "page" : undefined} onClick={() => setView("accounts")}>Accounts</button>
            <NavDisclosure label="Payments" active={view === "transfer" || view === "risk"}>
              <button onClick={() => setView("risk")}>Payment Risk AI</button>
              <button onClick={() => setView("transfer")}>Simulated Transfer</button>
            </NavDisclosure>
            <NavDisclosure label="Intelligence" active={view === "fraud-intel" || view === "anomaly-detection" || view === "model-perf"}>
              <button onClick={() => setView("fraud-intel")}>Fraud Intelligence</button>
              <button onClick={() => setView("anomaly-detection")}>Anomaly Detection</button>
              <button onClick={() => setView("model-perf")}>Model Performance</button>
            </NavDisclosure>
            <NavDisclosure label="Reliability" active={view === "reliability" || view === "failure-lab"}>
              <button onClick={() => setView("reliability")}>Reliability Center</button>
              <button onClick={() => setView("failure-lab")}>Failure Simulation Lab</button>
            </NavDisclosure>
            <button className={`nav-tab ${view === "history" ? "active" : ""}`} aria-current={view === "history" ? "page" : undefined} onClick={() => setView("history")}>Activity</button>
            <button className={`nav-tab ${view === "assistant" ? "active" : ""}`} aria-current={view === "assistant" ? "page" : undefined} onClick={() => setView("assistant")}>Money Assistant</button>
            <NavDisclosure label="More" active={view === "spending"}>
              <button onClick={() => setView("spending")}>Spending &amp; Budgets</button>
              <button onClick={() => navigate("architecture")}>Architecture</button>
              <button onClick={() => { navigate("architecture"); window.setTimeout(() => document.getElementById("faq")?.scrollIntoView(), 0) }}>FAQ</button>
              <a href={GITHUB_REPOSITORY} target="_blank" rel="noreferrer">GitHub ↗</a>
            </NavDisclosure>
          </div>

          <div className="nav-actions">
            <span className="nav-fictional-pill">
              <i className="live-dot" /> Demo · No real money
            </span>
            <SessionTimer
              seconds={seconds}
              onReset={() => {
                if (!loading && !submitting) void startFresh()
              }}
            />
            <button
              className="topbar-reset"
              disabled={loading || !!submitting}
              onClick={() => void startFresh()}
              title="Start a fresh demo session"
            >
              <Icon name="refresh" size={16} />
              <span>Start Fresh</span>
            </button>
          </div>
        </nav>
      </header>

      <div className="sub-nav-shell">
        <p className="workspace-context">Fictional USD · Your session stays in this tab</p>
        <button
          type="button"
          className="motion-toggle"
          onClick={() => setMotionPaused((p) => !p)}
          title="Toggle decorative floating background motion"
          aria-pressed={motionPaused}
        >
          <span>{motionPaused ? "▶ Resume motion" : "⏸ Pause motion"}</span>
        </button>
      </div>

      <div className="dashboard-area">
        <main id="main-content" tabIndex={-1} className="dashboard-main">
          {seconds < 120 && (
            <div className="warning-banner" role="alert">
              <Icon name="warning" size={18} />
              <span>
                <b>Your demo session ends soon.</b> Start fresh to keep
                exploring.
              </span>
              <button disabled={loading || !!submitting} onClick={() => void startFresh()}>Start fresh</button>
            </div>
          )}
          <div className="dashboard-heading">
            <div>
              <span className="kicker">
                {view === "overview"
                  ? "INTERACTIVE BANKING DEMO"
                  : "DEMO WORKSPACE"}
              </span>
              <h1>
                {view === "overview"
                  ? "Your money, at a glance."
                  : view === "history"
                    ? "Transaction history"
                    : view === "transfer"
                      ? "Payments"
                      : view === "spending"
                        ? "Spending & Budgets"
                        : view === "risk"
                          ? "Payment Risk & AI Investigation"
                          : view === "assistant"
                            ? "Money Assistant"
                            : "Your accounts"}
              </h1>
              <p>
                {view === "overview"
                  ? "A live view of your fictional accounts and recent activity."
                  : view === "spending"
                    ? "Customer-editable spending categories and monthly category budgets in USD minor units."
                    : view === "risk"
                      ? "Simulate card transactions, evaluate calibrated CardSim fraud-risk probabilities, and inspect evidence-backed AI explanations."
                      : view === "assistant"
                        ? "Ask evidence-backed questions about your balances, transactions, and monthly budgets."
                        : "Explore the simulation with safe, fictional units."}
              </p>
            </div>
            {view !== "overview" && <div className="dashboard-heading__actions">
              <Button onClick={() => setView("risk")} variant="secondary">
                <Icon name="shield" size={18} /> Simulate card payment &amp; risk check
              </Button>
              <Button onClick={() => setView("transfer")}>
                <Icon name="transfer" size={18} /> New simulated transfer
              </Button>
            </div>}
          </div>

          {error && (
            <div className="alert alert--error" role="alert">
              <Icon name="warning" size={18} />
              <span>{error}</span>
              <button disabled={loading || !!submitting} onClick={() => void load()}>Reload account data</button>
              <button onClick={() => setError("")}>Dismiss</button>
            </div>
          )}
          {notice && (
            <div className="alert alert--success" role="status">
              <Icon name="check" size={18} />
              <span>{notice}</span>
              <button onClick={() => setNotice("")}>Dismiss</button>
            </div>
          )}

          {loading ? (
            <DashboardSkeleton />
          ) : !snapshot ? (
            <p role="status">Account data is unavailable. Use Reload account data to try again.</p>
          ) : (
            <div className={view === "overview" ? "home-flow" : "workspace-flow"}>
              {(view === "overview" || view === "accounts" || view === "transfer") && (
                <section className="balance-section">
                  <div className="total-balance">
                    <div>
                      <span>TOTAL SIMULATED BALANCE</span>
                      <strong>
                        {new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" }).format(total)} <small>USD</small>
                      </strong>
                      <p>Across {accounts.length} fictional accounts</p>
                    </div>
                    <div className="balance-glyph">
                      <i />
                      <i />
                      <i />
                    </div>
                  </div>
                  <div className="account-grid">
                    {accounts.map((account) => (
                      <AccountCard
                        account={account}
                        key={account.id}
                        selected={view === "overview" ? activeAccountIndex === accounts.indexOf(account) : undefined}
                        onSelect={view === "overview" ? () => setActiveAccountIndex(accounts.indexOf(account)) : undefined}
                        onTransfer={() => {
                          setTransfer((current) => ({
                            ...current,
                            source: account.id,
                            destination: accounts.find(other => other.id !== account.id)?.id ?? current.destination,
                          }))
                          setView("transfer")
                        }}
                      />
                    ))}
                  </div>
                </section>
              )}

              {view === "overview" && <>
                <aside className="home-assistant glass-panel" aria-label="Contextual Money Assistant">
                  <span className="kicker"><Icon name="spark" size={18} /> MONEY ASSISTANT</span>
                  <h2>A little clarity for your day.</h2>
                  <p>Your selected account: <b>{accounts[activeAccountIndex]?.name ?? "No account selected"}</b>.</p>
                  <p>Explore your balances, activity and budgets with account-scoped questions.</p>
                  <Button variant="secondary" onClick={() => setView("assistant")}>Open Money Assistant <Icon name="arrow" size={16} /></Button>
                  <small>Hosted chat may be unavailable. Transaction evidence and explanations have a separate model-free path.</small>
                </aside>
                <section className="home-actions glass-panel" aria-label="Simulated card payment journey entry">
                  <span className="kicker">MAKE A MOVE · FICTIONAL USD</span>
                  <Button icon="shield" onClick={() => setView("risk")}>Launch simulated card payment</Button>
                  <Button variant="secondary" onClick={() => setView("transfer")}>Transfer or deposit</Button>
                  <button className="text-link" onClick={() => navigate("architecture")}>How payments stay reliable <Icon name="arrow" size={16} /></button>
                </section>
              </>}

              {view === "transfer" && (
                <section
                  className={`forms-grid ${
                    view === "transfer" ? "forms-grid--focused" : ""
                  }`}
                >
                  <form className="form-card" onSubmit={submitTransfer}>
                    <div className="card-heading">
                      <span>
                        <Icon name="transfer" />
                      </span>
                      <div>
                        <h2>Simulated transfer</h2>
                        <p>Move fictional funds between demo accounts.</p>
                      </div>
                    </div>
                    <div className="form-row">
                      <Field label="From account">
                        <select
                          value={source}
                          onChange={(e) =>
                            { setTransferOutcome("idle"); setConfirmedTransfer(null); setTransfer(current => {
                              const source = e.target.value as AccountId
                              return { ...current, source,
                                destination: accounts.find(account => account.id !== source)?.id ?? current.destination }
                            }) }
                          }
                        >
                          {accounts.map((account) => (
                            <option key={account.id} value={account.id}>
                              {account.name} · {formatUnits(account.balance)}
                            </option>
                          ))}
                        </select>
                      </Field>
                      <span className="transfer-arrow">
                        <Icon name="arrow" />
                      </span>
                      <Field label="To account">
                        <select
                          value={destination}
                          disabled={!destinations.length}
                          onChange={(e) =>
                            { setTransferOutcome("idle"); setConfirmedTransfer(null); setTransfer({
                              ...transfer,
                              destination: e.target.value as AccountId,
                            }) }
                          }
                        >
                          {!destinations.length && <option value="">No other account available</option>}
                          {destinations.map((account) => (
                            <option key={account.id} value={account.id}>
                              {account.name}
                            </option>
                          ))}
                        </select>
                      </Field>
                    </div>
                    <Field label="Amount">
                      <div className="amount-input">
                        <input
                          aria-label="Transfer amount"
                          min="0.01"
                          max="100"
                          placeholder="0.00"
                          required
                          step="0.01"
                          type="number"
                          value={transfer.amount}
                          onChange={(e) =>
                            { setTransferOutcome("idle"); setConfirmedTransfer(null); setTransfer({ ...transfer, amount: e.target.value }) }
                          }
                        />
                        <span>units</span>
                      </div>
                    </Field>
                    <PaymentTransferGraphic
                      sourceName={accounts.find(a => a.id === (confirmedTransfer?.source ?? source))?.name ?? "Source account"}
                      destinationName={accounts.find(a => a.id === (confirmedTransfer?.destination ?? destination))?.name ?? "Destination account"}
                      amountFormatted={`${Number(confirmedTransfer?.amount ?? transfer.amount ?? 0).toFixed(2)} USD`}
                      state={submitting === "transfer" ? "submitting" : transferOutcome}
                      statusMessage={error}
                    />
                    {!destination && <p role="status">No other account is available for this transfer.</p>}
                    <Button disabled={!!submitting || loading || !destination} type="submit">
                      {submitting === "transfer"
                        ? "Processing simulated transfer…"
                        : "Submit simulated transfer"}
                      <Icon name="arrow" size={17} />
                    </Button>
                    <div className="fictional-note">
                      <Icon name="shield" size={15} /> This simulated transfer
                      uses fictional funds only.
                    </div>
                  </form>
                  <form className="form-card" onSubmit={submitDeposit}>
                    <div className="card-heading">
                      <span className="card-heading__green">
                        <Icon name="deposit" />
                      </span>
                      <div>
                        <h2>Simulated deposit</h2>
                        <p>Add fictional funds to a demo account.</p>
                      </div>
                    </div>
                    <Field label="Deposit to">
                      <select
                        value={depositDestination}
                        onChange={(e) =>
                          setDeposit({
                            ...deposit,
                            destination: e.target.value as AccountId,
                          })
                        }
                      >
                        {accounts.map((account) => (
                          <option key={account.id} value={account.id}>
                            {account.name}
                          </option>
                        ))}
                      </select>
                    </Field>
                    <Field
                      label="Amount"
                      hint="Maximum 100 units per operation · 20 financial attempts per session"
                    >
                      <div className="amount-input">
                        <input
                          aria-label="Deposit amount"
                          max="100"
                          min="0.01"
                          placeholder="0.00"
                          required
                          step="0.01"
                          type="number"
                          value={deposit.amount}
                          onChange={(e) =>
                            setDeposit({ ...deposit, amount: e.target.value })
                          }
                        />
                        <span>units</span>
                      </div>
                    </Field>
                    <Button
                      disabled={!!submitting || loading || !depositDestination}
                      type="submit"
                      variant="secondary"
                    >
                      {submitting === "deposit"
                        ? "Adding fictional funds…"
                        : "Submit simulated deposit"}
                      <Icon name="deposit" size={17} />
                    </Button>
                    <div className="fictional-note">
                      <Icon name="shield" size={15} /> All amounts are fictional
                      and have no monetary value.
                    </div>
                  </form>
                </section>
              )}

              {(view === "overview" || view === "history" || view === "transfer") && (
                <section className="transactions-card">
                  <div className="transactions-heading">
                    <div>
                      <h2>
                        {view === "overview"
                          ? "Recent transactions"
                          : "All transactions"}
                      </h2>
                      <p>Activity from this demo session</p>
                    </div>
                    {view !== "history" && (
                      <button onClick={() => setView("history")}>
                        View all <Icon name="arrow" size={16} />
                      </button>
                    )}
                  </div>
                  <TransactionTable
                    compact={view === "overview"}
                    assessmentsByOperationId={assessmentsByOperationId}
                    inspectedTransactionId={inspectedTransactionId}
                    onInspectTransaction={(tx) =>
                      setInspectedTransactionId((current) =>
                        current === tx.id ? null : tx.id,
                      )
                    }
                    transactions={
                      view === "overview" ? transactions.slice(0, 4) : paginated
                    }
                  />
                  {inspectedTransaction && (
                    <div style={{ marginTop: "1rem" }}>
                      <TransactionDetailInspector
                        assessment={
                          assessmentsByOperationId.get(
                            inspectedTransaction.id,
                          ) ?? null
                        }
                        onClose={() => setInspectedTransactionId(null)}
                        onOpenRiskWorkspace={(opId) => {
                          setFocusedRiskOperationId(opId)
                          setView("risk")
                        }}
                        transaction={inspectedTransaction}
                      />
                    </div>
                  )}
                  {view === "history" && (
                    <div className="pagination">
                      <span>
                        Showing{" "}
                        {transactions.length ? (page - 1) * pageSize + 1 : 0}–
                        {Math.min(page * pageSize, transactions.length)} of{" "}
                        {transactions.length}
                      </span>
                      <div>
                        <button
                          aria-label="Previous page"
                          disabled={page === 1}
                          onClick={() => setPage((current) => current - 1)}
                        >
                          ‹
                        </button>
                        <b>{page}</b>
                        <button
                          aria-label="Next page"
                          disabled={page === pageCount}
                          onClick={() => setPage((current) => current + 1)}
                        >
                          ›
                        </button>
                      </div>
                    </div>
                  )}
                </section>
              )}

              {view === "spending" && (
                <SpendingBudgetsView
                  key={accounts.map((a) => a.number).join(":")}
                  onScenarioLoaded={() => void refreshSnapshot()}
                />
              )}

              {view === "risk" && (
                <PaymentRiskView
                  initialOperationId={focusedRiskOperationId}
                  key={accounts.map((a) => a.number).join(":")}
                  onTransactionCreated={() => void refreshSnapshot()}
                />
              )}

              {view === "assistant" && (
                <MoneyAssistantView
                  key={accounts.map((a) => a.number).join(":")}
                />
              )}

              {view === "fraud-intel" && (
                <FraudIntelligenceDashboard
                  assessments={riskAssessments}
                  transactions={transactions}
                  onInspectTransaction={(id) => setInspectedTransactionId(id)}
                />
              )}

              {view === "anomaly-detection" && (
                <AnomalyDetectionDashboard
                  onInspectTransaction={(id) => setInspectedTransactionId(id)}
                />
              )}

              {view === "model-perf" && (
                <ModelPerformanceDashboard />
              )}

              {view === "reliability" && (
                <ReliabilityCenterDashboard />
              )}

              {view === "failure-lab" && (
                <FailureSimulationLab />
              )}
            </div>
          )}
        </main>
      </div>
    </div>
  )
}

function SpendingBudgetsView({
  onScenarioLoaded,
}: {
  onScenarioLoaded?: () => void
}) {
  const [summary, setSummary] = useState<MonthlySpendingSummary | null>(null)
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [planError, setPlanError] = useState("")
  const [planNotice, setPlanNotice] = useState("")
  const [selectedCategory, setSelectedCategory] = useState("Groceries")
  const [budgetInput, setBudgetInput] = useState("250.00")

  const loadSummary = useCallback(async (month?: string) => {
    setLoading(true)
    setPlanError("")
    try {
      const response = await bankingApi.getSpendingSummary(month)
      setSummary(response)
    } catch (caught) {
      setPlanError(
        caught instanceof Error
          ? caught.message
          : "Monthly spending summary could not be loaded.",
      )
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    void loadSummary()
  }, [loadSummary])

  const budgetableCategories = (
    summary?.supportedCategories ?? [
      "Housing",
      "Groceries",
      "Dining",
      "Utilities",
      "Transport",
      "Healthcare",
      "Entertainment",
      "Shopping",
      "Education",
      "Other",
    ]
  ).filter((category) => category !== "Uncategorized")

  async function loadFictionalScenario() {
    setPlanError("")
    setPlanNotice("")
    setBusy(true)
    try {
      const updated = await bankingApi.loadFictionalSpendingScenario(
        summary?.period,
      )
      setSummary(updated)
      setPlanNotice(
        `Loaded isolated fictional spending scenario for ${updated.period}: Groceries budget 150 USD (95 USD spent, 55 USD remaining), Dining budget 80 USD (42 USD spent, 38 USD remaining), 18 USD Uncategorized, and 50 USD own-account transfer excluded from spending.`,
      )
      onScenarioLoaded?.()
    } catch (caught) {
      setPlanError(
        caught instanceof Error
          ? caught.message
          : "Fictional spending scenario could not be loaded.",
      )
    } finally {
      setBusy(false)
    }
  }

  async function submitBudget(event: FormEvent) {
    event.preventDefault()
    if (!summary) return
    setPlanError("")
    setPlanNotice("")
    const amount = Number(budgetInput)
    if (!Number.isFinite(amount) || amount <= 0 || amount > 1_000_000) {
      setPlanError("Enter a monthly budget between 0.01 and 1,000,000.00 USD.")
      return
    }
    setBusy(true)
    try {
      const updated = await bankingApi.upsertMonthlyBudget(
        summary.period,
        selectedCategory,
        amount,
      )
      setSummary(updated)
      setPlanNotice(
        `Saved ${selectedCategory} monthly budget (${formatUnits(amount)} USD) for ${updated.period}.`,
      )
    } catch (caught) {
      setPlanError(
        caught instanceof Error
          ? caught.message
          : "Monthly budget could not be updated.",
      )
    } finally {
      setBusy(false)
    }
  }

  async function changeTransactionCategory(
    operationId: string,
    category: string,
  ) {
    if (!summary) return
    setPlanError("")
    setPlanNotice("")
    setBusy(true)
    try {
      const updated = await bankingApi.assignTransactionCategory(
        operationId,
        category,
        summary.period,
      )
      setSummary(updated)
      setPlanNotice(`Updated transaction category to ${category}.`)
    } catch (caught) {
      setPlanError(
        caught instanceof Error
          ? caught.message
          : "Transaction category could not be updated.",
      )
    } finally {
      setBusy(false)
    }
  }

  if (loading && !summary) {
    return (
      <section className="recent-card" aria-label="Spending and budgets">
        <p role="status">Loading monthly spending summary…</p>
      </section>
    )
  }

  return (
    <section className="recent-card" aria-label="Spending and budgets">
      <div className="section-bar">
        <div>
          <h2>Monthly Spending &amp; Category Budgets</h2>
          <p>
            Deterministic USD minor-unit calculations. Own-account transfers and
            deposits are excluded from spending; uncategorized spending is
            preserved explicitly.
          </p>
        </div>
        <div style={{ display: "flex", gap: "0.75rem", alignItems: "center", flexWrap: "wrap" }}>
          <Button
            disabled={busy}
            onClick={() => void loadFictionalScenario()}
            type="button"
            variant="secondary"
          >
            {busy ? "Working…" : "Load fictional spending scenario"}
          </Button>
          {summary && (
            <span className="status-complete">
              <i />
              Period: {summary.period} UTC ·{" "}
              {summary.coverage.isCompletePeriodCoverage
                ? "Complete period coverage"
                : "Partial period coverage"}
            </span>
          )}
        </div>
      </div>

      {planError && (
        <div
          className="alert alert--error"
          role="alert"
          style={{ marginTop: "1rem" }}
        >
          <Icon name="warning" size={18} />
          <span>{planError}</span>
          <button onClick={() => setPlanError("")} type="button">
            Dismiss
          </button>
        </div>
      )}

      {planNotice && (
        <div
          className="alert alert--success"
          role="status"
          style={{ marginTop: "1rem" }}
        >
          <Icon name="check" size={18} />
          <span>{planNotice}</span>
          <button onClick={() => setPlanNotice("")} type="button">
            Dismiss
          </button>
        </div>
      )}

      {summary && !summary.coverage.isCompletePeriodCoverage && (
        <div
          className="warning-banner"
          role="alert"
          style={{ marginTop: "1rem" }}
        >
          <Icon name="warning" size={18} />
          <span>
            <b>Incomplete month coverage — partial spending &amp; provisional remaining budgets:</b>{" "}
            {summary.incompleteCoverageWarning ??
              "Only a subset of monthly statement entries was evaluated. Spending totals are partial and remaining budget amounts are provisional."}
          </span>
        </div>
      )}

      {summary && (
        <>
          <div
            className="account-grid"
            style={{ marginTop: "1rem", marginBottom: "1rem" }}
          >
            <article className="form-card">
              <small>
                {summary.isPartialSpending
                  ? `PARTIAL SPENDING (${summary.period})`
                  : `ACTUAL SPENDING (${summary.period})`}
              </small>
              <strong style={{ display: "block", fontSize: "1.4rem" }}>
                {formatUnits(summary.totalSpending)} USD
                {summary.isPartialSpending ? " (partial)" : ""}
              </strong>
              <small>
                Uncategorized: {formatUnits(summary.uncategorizedSpending)} USD
                {summary.isPartialSpending ? " (partial)" : ""} · Evaluated
                spending debits:{" "}
                {summary.coverage.evaluatedSpendingTransactionCount}
              </small>
            </article>
            <article className="form-card">
              <small>
                {summary.areRemainingBudgetsProvisional
                  ? "MONTHLY BUDGETS & PROVISIONAL REMAINING"
                  : "MONTHLY BUDGETS & REMAINING"}
              </small>
              <strong style={{ display: "block", fontSize: "1.4rem" }}>
                {formatUnits(summary.totalBudgeted)} USD budgeted
              </strong>
              <small>
                {summary.areRemainingBudgetsProvisional
                  ? "Provisional remaining across budgeted categories: "
                  : "Remaining across budgeted categories: "}
                {formatUnits(summary.totalRemainingAcrossBudgetedCategories)}{" "}
                USD{summary.areRemainingBudgetsProvisional ? " (provisional)" : ""}
              </small>
            </article>
            <article className="form-card">
              <small>COVERAGE &amp; EXCLUDED OWN-ACCOUNT TRANSFERS</small>
              <strong style={{ display: "block", fontSize: "1.4rem" }}>
                {formatUnits(summary.excludedOwnAccountTransfers)} USD excluded
              </strong>
              <small>
                {summary.coverage.excludedOwnAccountTransferCount} own-account{" "}
                {summary.coverage.excludedOwnAccountTransferCount === 1
                  ? "transfer"
                  : "transfers"}{" "}
                · {summary.coverage.excludedCreditInflowCount}{" "}
                {summary.coverage.excludedCreditInflowCount === 1
                  ? "credit/deposit"
                  : "credits/deposits"}{" "}
                excluded · Window:{" "}
                {summary.coverage.periodStartUtc.slice(0, 10)} to{" "}
                {summary.coverage.periodEndExclusiveUtc.slice(0, 10)} UTC
              </small>
            </article>
          </div>

          <form
            className="form-card"
            onSubmit={(event) => void submitBudget(event)}
            style={{ marginBottom: "1rem" }}
          >
            <div className="form-row">
              <Field label="Budget category">
                <select
                  aria-label="Budget category"
                  disabled={busy}
                  value={selectedCategory}
                  onChange={(event) => setSelectedCategory(event.target.value)}
                >
                  {budgetableCategories.map((category) => (
                    <option key={category} value={category}>
                      {category}
                    </option>
                  ))}
                </select>
              </Field>
              <Field
                label="Monthly budget (USD)"
                hint={`Applies to ${summary.period} · Stored in USD minor units separate from ledger journal entries`}
              >
                <input
                  aria-label="Monthly budget amount"
                  disabled={busy}
                  max="1000000"
                  min="0.01"
                  step="0.01"
                  type="number"
                  value={budgetInput}
                  onChange={(event) => setBudgetInput(event.target.value)}
                />
              </Field>
            </div>
            <Button disabled={busy} type="submit">
              {busy ? "Saving budget…" : "Save monthly budget"}
            </Button>
          </form>

          <div className="table-scroll">
            <table aria-label="Category budgets and actual spending">
              <thead>
                <tr>
                  <th>Category</th>
                  <th>Actual spending</th>
                  <th>Monthly budget</th>
                  <th>Remaining amount</th>
                  <th>Transactions</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {summary.categories.map((row) => (
                  <tr key={row.category}>
                    <td>
                      <b>{row.category}</b>
                    </td>
                    <td>
                      {formatUnits(row.actualSpending)} USD
                      {row.isPartialSpending ? " (partial)" : ""}
                    </td>
                    <td>
                      {row.budgetAmount !== null
                        ? `${formatUnits(row.budgetAmount)} USD`
                        : "—"}
                    </td>
                    <td>
                      {row.remainingAmount !== null
                        ? `${formatUnits(row.remainingAmount)} USD${row.isRemainingAmountProvisional ? " (provisional)" : ""}`
                        : "—"}
                    </td>
                    <td>{row.transactionCount}</td>
                    <td>
                      {row.category === "Uncategorized"
                        ? "Explicit uncategorized bucket"
                        : row.budgetAmount === null
                          ? "No budget set"
                          : row.isOverBudget
                            ? row.isPartialSpending
                              ? "Over budget (partial history)"
                              : "Over budget"
                            : row.isRemainingAmountProvisional
                              ? "Provisional (incomplete coverage)"
                              : "Within budget"}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <div style={{ marginTop: "1rem" }}>
            <h3>Categorize Spending Transactions ({summary.period})</h3>
            {summary.spendingTransactions.length === 0 ? (
              <p className="field-note" style={{ marginTop: "0.35rem" }}>
                No external spending debits recorded in {summary.period}.
                Simulated transfers between your own Demo Checking and Demo
                Savings accounts are excluded from spending totals.
              </p>
            ) : (
              <div className="table-scroll" style={{ marginTop: "0.5rem" }}>
                <table aria-label="Spending transactions">
                  <thead>
                    <tr>
                      <th>Date</th>
                      <th>Account</th>
                      <th>Type</th>
                      <th>Amount</th>
                      <th>Assigned category</th>
                    </tr>
                  </thead>
                  <tbody>
                    {summary.spendingTransactions.map((tx) => (
                      <tr key={tx.transactionRef}>
                        <td>
                          {new Date(tx.occurredOn).toLocaleDateString("en-US")}
                        </td>
                        <td>
                          {tx.accountLabel} ({tx.accountRef})
                        </td>
                        <td>{tx.operationType}</td>
                        <td>−{formatUnits(tx.amount)} USD</td>
                        <td>
                          <select
                            aria-label={`Category for transaction ${tx.transactionRef}`}
                            disabled={busy}
                            value={tx.category}
                            onChange={(event) =>
                              void changeTransactionCategory(
                                tx.transactionRef,
                                event.target.value,
                              )
                            }
                          >
                            {summary.supportedCategories.map((category) => (
                              <option key={category} value={category}>
                                {category}
                              </option>
                            ))}
                          </select>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </>
      )}
    </section>
  )
}

function MoneyAssistantView() {
  const [question, setQuestion] = useState("")
  const [busy, setBusy] = useState(false)
  const [assistantError, setAssistantError] = useState("")
  const [turns, setTurns] = useState<
    { question: string; response: AssistantResponse }[]
  >([])

  const prompts = [
    "How much money do I have?",
    "Why did my balance change?",
    "Show my recent transactions.",
    "How am I doing against my monthly budgets?",
  ]

  async function submitQuestion(text: string) {
    const trimmed = text.trim()
    setAssistantError("")
    if (!trimmed || trimmed.length > 1000) {
      setAssistantError("Enter a question between 1 and 1,000 characters.")
      return
    }

    const history: AssistantHistoryItem[] = turns
      .slice(-3)
      .flatMap((turn) => [
        { role: "user" as const, content: turn.question.slice(0, 600) },
        { role: "assistant" as const, content: turn.response.reply.slice(0, 600) },
      ])

    setBusy(true)
    try {
      const response = await bankingApi.askAssistant(trimmed, history)
      setTurns((current) => [...current, { question: trimmed, response }])
      setQuestion("")
    } catch (caught) {
      setAssistantError(
        caught instanceof Error
          ? caught.message
          : "The Money Assistant could not complete the request.",
      )
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="recent-card" aria-label="Customer Money Assistant">
      <div className="section-bar">
        <div>
          <h2>Understand My Money</h2>
          <p>
            Read-only, tool-driven assistant scoped strictly to your own accounts
            and statement records.
          </p>
        </div>
        {turns.length > 0 && (
          <button
            disabled={busy}
            onClick={() => {
              setTurns([])
              setAssistantError("")
            }}
            type="button"
          >
            Clear conversation
          </button>
        )}
      </div>

      <div
        className="hero__actions"
        style={{ marginBottom: "1rem", flexWrap: "wrap" }}
      >
        {prompts.map((prompt) => (
          <Button
            disabled={busy}
            key={prompt}
            onClick={() => void submitQuestion(prompt)}
            type="button"
            variant="secondary"
          >
            {prompt}
          </Button>
        ))}
      </div>

      <form
        className="form-card"
        onSubmit={(event) => {
          event.preventDefault()
          void submitQuestion(question)
        }}
      >
        <Field
          label="Ask Money Assistant"
          hint="Treat answers as read-only summaries of your recorded accounts and transactions."
        >
          <input
            disabled={busy}
            maxLength={1000}
            placeholder="e.g., Why did my balance change after my last transfer?"
            type="text"
            value={question}
            onChange={(event) => setQuestion(event.target.value)}
          />
        </Field>
        <Button disabled={busy} icon="spark" type="submit">
          {busy ? "Gathering account evidence…" : "Send assistant question"}
        </Button>
      </form>

      {assistantError && (
        <div
          className="alert alert--error"
          role="alert"
          style={{ marginTop: "1rem" }}
        >
          <Icon name="warning" size={18} />
          <span>{assistantError}</span>
          <button onClick={() => setAssistantError("")} type="button">
            Dismiss
          </button>
        </div>
      )}

      {turns.length === 0 ? (
        <div className="empty-state" style={{ marginTop: "1rem" }}>
          <span>
            <Icon name="spark" />
          </span>
          <h3>Ask a question about your money</h3>
          <p>
            Select a starter prompt above or ask a custom question to inspect
            your balances and recent transactions with cited evidence cards.
          </p>
        </div>
      ) : (
        <div style={{ display: "grid", gap: "1rem", marginTop: "1rem" }}>
          {turns.map((turn, index) => (
            <article
              aria-label={`Assistant response ${index + 1}`}
              className="form-card"
              key={turn.response.responseId || index}
              style={{ overflowWrap: "anywhere" }}
            >
              <div className="section-bar">
                <div>
                  <span className="kicker">YOU ASKED</span>
                  <h3>{turn.question}</h3>
                </div>
                <span className="status-complete">
                  <i />
                  {turn.response.status} · Read-only
                </span>
              </div>

              <p style={{ marginTop: "0.5rem" }}>{turn.response.reply}</p>

              {turn.response.findings.length > 0 && (
                <div style={{ marginTop: "0.75rem" }}>
                  <b>Verified Findings</b>
                  <ul>
                    {turn.response.findings.map((finding, fIdx) => (
                      <li key={fIdx}>
                        {finding.claim}{" "}
                        <code>[{finding.evidenceIds.join(", ")}]</code>
                      </li>
                    ))}
                  </ul>
                </div>
              )}

              {turn.response.assumptionsAndUncertainties.length > 0 && (
                <div className="field-note" style={{ marginTop: "0.5rem" }}>
                  <b>Scope &amp; Assumptions:</b>{" "}
                  {turn.response.assumptionsAndUncertainties.join(" · ")}
                </div>
              )}

              {turn.response.evidenceCards.length > 0 && (
                <div
                  aria-label="Assistant evidence cards"
                  style={{ display: "grid", gap: "0.5rem", marginTop: "0.75rem" }}
                >
                  <b>
                    Evidence Cards ({turn.response.evidenceCards.length}) ·{" "}
                    {turn.response.modelTurns} model{" "}
                    {turn.response.modelTurns === 1 ? "turn" : "turns"} ·{" "}
                    {turn.response.toolCalls} tool{" "}
                    {turn.response.toolCalls === 1 ? "call" : "calls"}
                  </b>
                  {turn.response.evidenceCards.map((card, cIdx) => (
                    <div
                      className="empty-state"
                      key={`${card.evidenceId}-${cIdx}`}
                      style={{
                        padding: "0.85rem 1rem",
                        textAlign: "left",
                        overflowWrap: "anywhere",
                      }}
                    >
                      <div>
                        <code>[{card.evidenceId}]</code> <b>{card.title}</b>{" "}
                        <small>({card.tool})</small>
                      </div>
                      <p style={{ margin: "0.25rem 0" }}>{card.summary}</p>
                      <small>
                        {card.accountRef && <>Account: {card.accountRef} · </>}
                        {card.amount !== null && (
                          <>Amount: {formatUnits(card.amount)} USD · </>
                        )}
                        {card.transactionRef && (
                          <>Ref: {card.transactionRef} · </>
                        )}
                        {card.occurredOn && (
                          <>
                            Date:{" "}
                            {new Date(card.occurredOn).toLocaleString("en-US")}{" "}
                            ·{" "}
                          </>
                        )}
                        Observed:{" "}
                        {new Date(card.observedAt).toLocaleTimeString("en-US")}
                      </small>
                    </div>
                  ))}
                </div>
              )}
            </article>
          ))}
        </div>
      )}
    </section>
  )
}

function AccountCard({
  account,
  onTransfer,
  onSelect,
  selected,
}: {
  account: Account
  onSelect?: () => void
  selected?: boolean
  onTransfer: () => void
}) {
  return (
    <article className={`account-card account-card--${account.accent} ${selected ? "account-card--selected" : ""}`}>
      <div className="account-card__top">
        <span>
          <Icon name="wallet" size={19} />
        </span>

      </div>
      {onSelect ? <button className="account-select" aria-pressed={selected} onClick={onSelect}>Select {account.name}</button> : <small>{account.name}</small>}
      <strong>{new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" }).format(account.balance)} <em>USD</em></strong>
      <div>
        <span>{account.number}</span>
        <button onClick={onTransfer}>
          Simulated transfer <Icon name="arrow" size={14} />
        </button>
      </div>
    </article>
  )
}

function DashboardSkeleton() {
  return (
    <div
      aria-label="Loading account data"
      className="skeleton-wrap"
      role="status"
    >
      <div className="skeleton skeleton--balance" />
      <div className="skeleton-grid">
        <div className="skeleton skeleton--card" />
        <div className="skeleton skeleton--card" />
      </div>
      <span className="sr-only">Loading your demo accounts…</span>
    </div>
  )
}

function TransactionTable({
  compact = false,
  transactions,
  assessmentsByOperationId,
  inspectedTransactionId,
  onInspectTransaction,
}: {
  compact?: boolean
  transactions: Transaction[]
  assessmentsByOperationId: Map<string, PaymentRiskAssessment>
  inspectedTransactionId: string | null
  onInspectTransaction: (tx: Transaction) => void
}) {
  if (!transactions.length)
    return (
      <div className="empty-state">
        <span>
          <Icon name="layers" />
        </span>
        <h3>No transactions yet</h3>
        <p>Your simulated deposits and transfers will appear here.</p>
      </div>
    )
  return (
    <div className={`table-scroll ${compact ? "compact-activity" : ""}`}>
      <table>
        <thead>
          <tr>
            <th>Transaction type</th>
            {!compact && <><th>Date &amp; time</th><th>Source account</th><th>Destination account</th></>}
            <th>Amount (USD)</th>
            {!compact && <th>Payment &amp; Risk Status</th>}
            <th>Details</th>
          </tr>
        </thead>
        <tbody>
          {transactions.map((transaction) => {
            const linkedAssessment = assessmentsByOperationId.get(
              transaction.id,
            )
            const badges = (
                  <div className="badge-row">
                    <span className="status-complete">
                      <i />
                      {transaction.status}
                    </span>
                    {linkedAssessment ? (
                      <RiskStatusBadge assessment={linkedAssessment} />
                    ) : transaction.destination === null ? (
                      <span
                        aria-label="Risk assessment status"
                        className="status-badge status-badge--failopen"
                      >
                        <i />
                        Risk Status: Unavailable (Fail-Open) · UnavailableFailOpen
                      </span>
                    ) : null}
                  </div>
            )
            return (
              <tr key={transaction.id}>
                <td>
                  <span
                    className={`transaction-icon transaction-icon--${transaction.type.toLowerCase()}`}
                  >
                    <Icon
                      name={
                        transaction.type === "Transfer" ? "transfer" : "deposit"
                      }
                      size={16}
                    />
                  </span>
                  <div>
                    <b>{transaction.type === "Transfer" && transaction.destination === null ? "Card payment" : `Simulated ${transaction.type}`}</b>
                    <small>
                      Ref: <code>{transaction.id.slice(0, 8)}…</code>
                    </small>
                    {compact && badges}
                  </div>
                </td>
                {!compact && <><td>
                  {new Date(transaction.createdAt).toLocaleDateString("en-US", {
                    month: "short",
                    day: "numeric",
                  })}
                  <small>
                    {new Date(transaction.createdAt).toLocaleTimeString(
                      "en-US",
                      {
                        hour: "numeric",
                        minute: "2-digit",
                      },
                    )}
                  </small>
                </td>
                <td>{accountName(transaction.source)}</td>
                <td>
                  {transaction.destination === null
                    ? "Fictional demo counterparty"
                    : accountName(transaction.destination)}
                </td></>}
                <td
                  className={
                    transaction.type === "Deposit"
                      ? "positive tabular-nums"
                      : "tabular-nums"
                  }
                >
                  {transaction.type === "Deposit" ? "+" : "−"}
                  {transaction.amount.toFixed(2)}
                </td>
                {!compact && <td>{badges}</td>}
                <td>
                  <button
                    aria-expanded={inspectedTransactionId === transaction.id}
                    aria-label={`Inspect transaction ${transaction.id}`}
                    className="table-action-btn"
                    onClick={() => onInspectTransaction(transaction)}
                    type="button"
                  >
                    {inspectedTransactionId === transaction.id
                      ? "Hide details"
                      : "Inspect"}
                  </button>
                </td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}

function Architecture({ navigate }: { navigate: (page: Page) => void }) {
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
          headers: {
            "Content-Type": "application/json",
            Authorization: `Bearer ${adminToken.trim()}`,
          },
          body: JSON.stringify({ question: question.trim() }),
        },
      )
      if (!response.ok) {
        const problem = (await response.json().catch(() => null)) as {
          title?: string
          detail?: string
        } | null
        setPanelError(
          `HTTP ${response.status}: ${problem?.detail || problem?.title || "Investigation request failed."}`,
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

export default function App() {
  const [page, setPage] = useState<Page>("home")
  const expiresAt = useSyncExternalStore(bankingApi.subscribe, bankingApi.getExpiry)
  const [now, setNow] = useState(Date.now())
  useEffect(() => {
    const interval = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(interval)
  }, [])
  const seconds = expiresAt === null ? 15 * 60 : Math.max(0, Math.ceil((expiresAt - Math.max(now, Date.now())) / 1000))
  useEffect(() => { if (seconds === 0) bankingApi.expire() }, [seconds])
  const navigate = useCallback((destination: Page) => {
    setPage(destination)
    window.scrollTo({ top: 0, behavior: "smooth" })
  }, [])
  return page === "home" ? <Landing navigate={navigate} />
    : page === "dashboard" ? <Dashboard navigate={navigate} seconds={seconds} />
    : <Architecture navigate={navigate} />
}
