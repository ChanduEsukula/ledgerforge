import {
  useCallback,
  useEffect,
  useState,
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
} from "./services/bankingApi"

type Page = "home" | "dashboard" | "architecture"
type DashboardView =
  | "overview"
  | "accounts"
  | "transfer"
  | "history"
  | "spending"
  | "risk"
  | "assistant"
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

function Brand({ inverse = false }: { inverse?: boolean }) {
  return (
    <button
      className={`brand ${inverse ? "brand--inverse" : ""}`}
      onClick={() => window.scrollTo({ top: 0, behavior: "smooth" })}
    >
      <span className="brand__mark">
        <span />
        <span />
        <span />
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
  const challenges = [
    {
      icon: "shield",
      title: "Transaction boundaries",
      text: "The project explores how a simulated transfer can update both accounts inside one database transaction.",
    },
    {
      icon: "transfer",
      title: "Concurrency strategies",
      text: "The backend design evaluates how conflicting requests can be detected instead of silently overwriting changes.",
    },
    {
      icon: "layers",
      title: "Outbox processing",
      text: "A transactional outbox demonstrates how committed data and pending messages can be recorded together.",
    },
  ]

  return (
    <div className="landing">
      <header className="marketing-nav">
        <Brand />
        <nav aria-label="Main navigation">
          <button
            onClick={() =>
              document
                .querySelector("#about")
                ?.scrollIntoView({ behavior: "smooth" })
            }
          >
            About
          </button>
          <button onClick={() => navigate("architecture")}>Architecture</button>
          <button
            onClick={() =>
              document
                .querySelector("#stack")
                ?.scrollIntoView({ behavior: "smooth" })
            }
          >
            Technology
          </button>
        </nav>
        <Button onClick={() => navigate("dashboard")} variant="secondary">
          Open demo <Icon name="arrow" size={17} />
        </Button>
      </header>

      <main>
        <section className="hero">
          <div className="hero__content">
            <div className="eyebrow">
              <span className="eyebrow__dot" /> Engineering portfolio project
            </div>
            <h1>
              Banking Systems,
              <br />
              <span>Built for Reliability.</span>
            </h1>
            <p>
              Explore an interactive banking simulation that demonstrates
              transaction consistency, concurrency control, outbox messaging,
              and background processing concepts.
            </p>
            <div className="hero__actions">
              <Button icon="arrow" onClick={() => navigate("dashboard")}>
                Launch Interactive Demo
              </Button>
              <Button
                onClick={() => navigate("architecture")}
                variant="secondary"
              >
                Explore Architecture
              </Button>
            </div>
            <div className="safety-note">
              <Icon name="shield" size={16} /> Educational simulation. No real
              money.
            </div>
          </div>
          <div
            className="hero__visual"
            aria-label="LedgerForge demo interface preview"
          >
            <div className="preview-glow" />
            <div className="preview-shell">
              <div className="preview-top">
                <Brand />
                <span className="status-pill">
                  <i /> Demo live
                </span>
              </div>
              <div className="preview-body">
                <div className="preview-side">
                  <span className="preview-side__active">
                    <Icon name="home" size={17} />
                  </span>
                  <span>
                    <Icon name="wallet" size={17} />
                  </span>
                  <span>
                    <Icon name="transfer" size={17} />
                  </span>
                  <span>
                    <Icon name="layers" size={17} />
                  </span>
                </div>
                <div className="preview-main">
                  <small>Total simulated balance</small>
                  <strong>
                    1,000 <em>units</em>
                  </strong>
                  <div className="preview-accounts">
                    <div>
                      <span>Demo Checking</span>
                      <b>1,000.00</b>
                      <small>LF • 1048</small>
                    </div>
                    <div>
                      <span>Demo Savings</span>
                      <b>0.00</b>
                      <small>LF • 2093</small>
                    </div>
                  </div>
                  <div className="preview-summary">
                    <span>
                      <Icon name="shield" size={14} /> Fictional funds only
                    </span>
                    <span>
                      <Icon name="clock" size={14} /> 15-minute demo session
                    </span>
                  </div>
                </div>
              </div>
            </div>
            <div className="floating-card floating-card--top">
              <span>
                <Icon name="check" size={16} />
              </span>
              <div>
                <b>Simulated transfer recorded</b>
                <small>Fictional funds only</small>
              </div>
            </div>
            <div className="floating-card floating-card--bottom">
              <span>
                <Icon name="shield" size={16} />
              </span>
              <div>
                <b>Educational workflow</b>
                <small>Designed for backend exploration</small>
              </div>
            </div>
          </div>
        </section>

        <section className="trust-strip" aria-label="Technology stack summary">
          <span>ENGINEERED WITH</span>
          {["C# / .NET 10", "PostgreSQL", "RabbitMQ", "Docker", "React"].map(
            (item) => (
              <b key={item}>{item}</b>
            ),
          )}
        </section>

        <section className="section intro-section" id="about">
          <div className="section-heading section-heading--center">
            <span className="kicker">BEHIND THE SIMULATION</span>
            <h2>
              A banking sandbox built to explore
              <br />
              serious engineering.
            </h2>
            <p>
              LedgerForge makes backend engineering concepts tangible through a
              safe, interactive simulation using fictional funds.
            </p>
          </div>
          <div className="process-grid">
            {[
              [
                "01",
                "Create a demo session",
                "Start with two fictional accounts and a 15-minute isolated workspace.",
              ],
              [
                "02",
                "Move simulated funds",
                "Make simulated deposits and transfers with fictional units and clear feedback.",
              ],
              [
                "03",
                "Inspect the design",
                "See how transactions, events, and tests are intended to support correctness behind the scenes.",
              ],
            ].map(([number, title, text], index) => (
              <article className="process-card" key={number}>
                <span className="process-card__number">{number}</span>
                <div className="process-card__icon">
                  <Icon
                    name={
                      index === 0 ? "clock" : index === 1 ? "transfer" : "code"
                    }
                  />
                </div>
                <h3>{title}</h3>
                <p>{text}</p>
                {index < 2 && (
                  <span className="process-arrow">
                    <Icon name="chevron" />
                  </span>
                )}
              </article>
            ))}
          </div>
        </section>

        <section className="dark-section">
          <div className="section">
            <div className="section-heading section-heading--light">
              <span className="kicker">ENGINEERING CHALLENGES</span>
              <h2>Reliability is the subject.</h2>
              <p>
                The project focuses on the failure modes that make financial
                systems technically demanding.
              </p>
            </div>
            <div className="challenge-grid">
              {challenges.map((item) => (
                <article className="challenge-card" key={item.title}>
                  <span>
                    <Icon name={item.icon} />
                  </span>
                  <h3>{item.title}</h3>
                  <p>{item.text}</p>
                  <i>
                    <Icon name="check" size={15} /> Designed for automated
                    verification
                  </i>
                </article>
              ))}
            </div>
          </div>
        </section>

        <section className="section split-section" id="stack">
          <div>
            <span className="kicker">TECHNOLOGY STACK</span>
            <h2>
              Modern tools.
              <br />
              Deliberate choices.
            </h2>
            <p>
              Each technology has a focused role in a system designed to be
              understandable, testable, and ready to evolve.
            </p>
            <Button
              onClick={() => navigate("architecture")}
              variant="secondary"
            >
              View system architecture <Icon name="arrow" size={17} />
            </Button>
          </div>
          <div className="stack-list">
            {[
              ["code", "React + TypeScript", "Responsive interactive client"],
              ["layers", ".NET 10", "REST API and application logic"],
              ["database", "PostgreSQL", "Transactional source of truth"],
              ["transfer", "RabbitMQ", "Asynchronous event delivery"],
              [
                "shield",
                "Docker + automated tests",
                "Repeatable development environments",
              ],
            ].map(([icon, title, text]) => (
              <div className="stack-item" key={title}>
                <span>
                  <Icon name={icon} />
                </span>
                <div>
                  <b>{title}</b>
                  <small>{text}</small>
                </div>
                <Icon name="check" size={18} />
              </div>
            ))}
          </div>
        </section>

        <section className="cta-section">
          <div>
            <span className="kicker">TRY IT YOURSELF</span>
            <h2>
              Explore backend concepts
              <br />
              in motion.
            </h2>
            <p>
              Launch an isolated demo session. No signup, no real money, just
              the engineering.
            </p>
          </div>
          <Button
            icon="arrow"
            onClick={() => navigate("dashboard")}
            variant="light"
          >
            Launch Interactive Demo
          </Button>
        </section>
      </main>
      <footer>
        <Brand inverse />
        <p>Independent graduate engineering project.</p>
        <button onClick={() => navigate("architecture")}>Architecture</button>
        <a href={GITHUB_REPOSITORY} rel="noreferrer" target="_blank">
          <Icon name="github" size={18} /> View on GitHub
        </a>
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
        <button onClick={onReset}>Start Fresh</button>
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
  const pageSize = 5

  const load = useCallback(async () => {
    setLoading(true)
    setError("")
    try {
      setSnapshot(await bankingApi.launch())
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "The demo data could not be loaded. Please try again.")
    } finally {
      setLoading(false)
    }
  }, [])
  const refreshSnapshot = useCallback(async () => {
    try {
      setSnapshot(await bankingApi.getSnapshot())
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
    setSubmitting("transfer")
    try {
      const updated = await bankingApi.transfer(
        source,
        destination,
        Number(transfer.amount),
      )
      setSnapshot(updated)
      setTransfer((current) => ({ ...current, amount: "" }))
      setNotice("Simulated transfer completed with fictional funds.")
      setView("overview")
    } catch (caught) {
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

  return (
    <div className="app-shell">
      <aside className="sidebar">
        <div className="sidebar__brand">
          <Brand inverse />

        </div>
        <nav aria-label="Dashboard navigation">
          {[
            ["overview", "home", "Overview"],
            ["accounts", "wallet", "Accounts"],
            ["transfer", "transfer", "Simulated Transfer"],
            ["history", "layers", "Transaction History"],
            ["spending", "database", "Spending & Budgets"],
            ["risk", "shield", "Payment Risk AI"],
            ["assistant", "spark", "Money Assistant"],
          ].map(([id, icon, label]) => (
            <button
              className={view === id ? "active" : ""}
              key={id}
              onClick={() => setView(id as DashboardView)}
            >
              <Icon name={icon} />
              <span>{label}</span>
            </button>
          ))}
          <span className="sidebar__label">PROJECT</span>
          <button onClick={() => navigate("architecture")}>
            <Icon name="code" />
            <span>Architecture</span>
          </button>
        </nav>
        <div className="sidebar__footer">
          <button disabled={loading || !!submitting} onClick={() => void startFresh()}>
            <Icon name="refresh" />
            <span>Start Fresh</span>
          </button>
          <div className="simulation-label">
            <Icon name="shield" size={16} />
            <span>
              <b>Educational simulation</b>
              <small>No real money</small>
            </span>
          </div>
        </div>
      </aside>

      <div className="dashboard-area">
        <header className="dashboard-topbar">
          <div className="mobile-brand">
            <Brand />
          </div>
          <div className="breadcrumbs">
            <span>LedgerForge</span>
            <Icon name="chevron" size={14} />
            <b>
              {view === "history"
                ? "Transaction History"
                : view === "spending"
                  ? "Spending & Budgets"
                  : view === "risk"
                    ? "Payment Risk AI"
                    : view === "assistant"
                      ? "Money Assistant"
                      : view[0].toUpperCase() + view.slice(1)}
            </b>
          </div>
          <div className="topbar-actions">
            <SessionTimer seconds={seconds} onReset={() => { if (!loading && !submitting) void startFresh() }} />
            <button
              aria-label="Start a fresh demo session"
              className="topbar-reset"
              disabled={loading || !!submitting}
              onClick={() => void startFresh()}
            >
              <Icon name="refresh" size={18} />
              <span>Start Fresh</span>
            </button>
            <a href={GITHUB_REPOSITORY} target="_blank" rel="noreferrer">
              <Icon name="github" size={18} />
              <span>GitHub</span>
            </a>
            <span className="avatar">LF</span>
          </div>
        </header>
        <main className="dashboard-main">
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
                  ? "Good morning, explorer."
                  : view === "history"
                    ? "Transaction history"
                    : view === "transfer"
                      ? "Simulated transfer"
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
            <Button onClick={() => setView("transfer")}>
              <Icon name="transfer" size={18} /> New simulated transfer
            </Button>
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
            <>
              {(view === "overview" || view === "accounts") && (
                <section className="balance-section">
                  <div className="total-balance">
                    <div>
                      <span>TOTAL SIMULATED BALANCE</span>
                      <strong>
                        {formatUnits(total)} <small>units</small>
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

              {(view === "overview" || view === "transfer") && (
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
                            setTransfer(current => {
                              const source = e.target.value as AccountId
                              return { ...current, source,
                                destination: accounts.find(account => account.id !== source)?.id ?? current.destination }
                            })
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
                            setTransfer({
                              ...transfer,
                              destination: e.target.value as AccountId,
                            })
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
                            setTransfer({ ...transfer, amount: e.target.value })
                          }
                        />
                        <span>units</span>
                      </div>
                    </Field>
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

              {(view === "overview" || view === "history") && (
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
                    {view === "overview" && (
                      <button onClick={() => setView("history")}>
                        View all <Icon name="arrow" size={16} />
                      </button>
                    )}
                  </div>
                  <TransactionTable
                    transactions={
                      view === "overview" ? transactions.slice(0, 4) : paginated
                    }
                  />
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
                  key={accounts.map((a) => a.number).join(":")}
                  onTransactionCreated={() => void refreshSnapshot()}
                />
              )}

              {view === "assistant" && (
                <MoneyAssistantView
                  key={accounts.map((a) => a.number).join(":")}
                />
              )}
            </>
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

function PaymentRiskView({
  onTransactionCreated,
}: {
  onTransactionCreated?: () => void
}) {
  const [assessments, setAssessments] = useState<PaymentRiskAssessment[]>([])
  const [selectedAssessment, setSelectedAssessment] =
    useState<PaymentRiskAssessment | null>(null)
  const [explanation, setExplanation] = useState<AssistantResponse | null>(null)
  const [loading, setLoading] = useState(true)
  const [submitting, setSubmitting] = useState(false)
  const [explaining, setExplaining] = useState(false)
  const [riskError, setRiskError] = useState("")
  const [riskNotice, setRiskNotice] = useState("")

  const [amountInput, setAmountInput] = useState("240.00")
  const [creditCardInput, setCreditCardInput] = useState("1")
  const [remoteInput, setRemoteInput] = useState("1")
  const [hourInput, setHourInput] = useState("2")
  const [distanceInput, setDistanceInput] = useState("45.0")
  const [merchantInput, setMerchantInput] = useState("Nocturnal Electronics Store")

  const presets = [
    {
      label: "Routine Local POS (Low Risk)",
      amount: "28.50",
      creditCard: "0",
      remote: "0",
      hour: "14",
      distance: "3.2",
      merchant: "Neighborhood Market POS",
    },
    {
      label: "Late-Night Remote Debit (Medium Risk)",
      amount: "31.95",
      creditCard: "0",
      remote: "1",
      hour: "3",
      distance: "80.0",
      merchant: "Digital Subscription Portal",
    },
    {
      label: "High-Amount Nocturnal CNP (High Risk)",
      amount: "240.00",
      creditCard: "1",
      remote: "1",
      hour: "2",
      distance: "45.0",
      merchant: "Nocturnal Electronics Store",
    },
  ]

  const loadAssessments = useCallback(async () => {
    setLoading(true)
    setRiskError("")
    try {
      const items = await bankingApi.getMyRiskAssessments()
      setAssessments(items)
      if (items.length > 0) {
        setSelectedAssessment((current) => current ?? items[0])
      }
    } catch (caught) {
      setRiskError(
        caught instanceof Error
          ? caught.message
          : "Payment risk assessments could not be loaded.",
      )
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    void loadAssessments()
  }, [loadAssessments])

  function applyPreset(preset: (typeof presets)[number]) {
    setAmountInput(preset.amount)
    setCreditCardInput(preset.creditCard)
    setRemoteInput(preset.remote)
    setHourInput(preset.hour)
    setDistanceInput(preset.distance)
    setMerchantInput(preset.merchant)
  }

  async function submitSimulatedCardTransaction(event: FormEvent) {
    event.preventDefault()
    setRiskError("")
    setRiskNotice("")
    setExplanation(null)

    const amount = Number(amountInput)
    const creditCard = Number(creditCardInput)
    const remote = Number(remoteInput)
    const hour = Number(hourInput)
    const distance = Number(distanceInput)

    if (!Number.isFinite(amount) || amount <= 0 || amount > 1000) {
      setRiskError("Enter a transaction amount between 0.01 and 1,000.00 USD.")
      return
    }

    setSubmitting(true)
    try {
      const result = await bankingApi.simulateCardTransaction({
        amount,
        creditCard,
        remote,
        hour,
        distance,
        merchantDescriptor: merchantInput,
      })

      setSelectedAssessment(result.riskAssessment)
      setAssessments((current) => [
        result.riskAssessment,
        ...current.filter(
          (item) => item.operationId !== result.riskAssessment.operationId,
        ),
      ])
      setRiskNotice(
        `Committed simulated card transaction (${formatUnits(result.transfer.amount)} USD, ref ${result.transfer.transferId.slice(0, 8)}…) and recorded ${result.riskAssessment.riskCategory} advisory risk assessment (${result.riskAssessment.advisoryDecision}).`,
      )
      onTransactionCreated?.()
    } catch (caught) {
      setRiskError(
        caught instanceof Error
          ? caught.message
          : "Simulated card transaction could not be completed.",
      )
    } finally {
      setSubmitting(false)
    }
  }

  async function askAiWhyFlagged(assessment: PaymentRiskAssessment) {
    setRiskError("")
    setExplaining(true)
    try {
      const response = await bankingApi.explainRiskAssessment(
        assessment.operationId,
        `Why did simulated card transaction ${assessment.operationId} receive a ${assessment.riskCategory} (${assessment.advisoryDecision}) fraud-risk assessment?`,
      )
      setExplanation(response)
    } catch (caught) {
      setRiskError(
        caught instanceof Error
          ? caught.message
          : "Could not retrieve AI risk explanation.",
      )
    } finally {
      setExplaining(false)
    }
  }

  return (
    <section
      className="recent-card"
      aria-label="Payment Risk and AI Investigation"
    >
      <div className="section-bar">
        <div>
          <h2>Simulated Card Transaction &amp; Advisory Fraud-Risk AI</h2>
          <p>
            End-to-end educational workflow: Double-entry ledger transfer
            committed first → Post-transaction advisory CardSim
            HistGradientBoosting risk evaluation on CPU (fail-open, using 5
            pre-authorization-compatible features) → Evidence-grounded AI
            explanation.
          </p>
        </div>
        <span className="status-complete">
          <i />
          Model: cardsim-hgb-baseline-sigmoid-v1 · Post-transaction advisory
        </span>
      </div>

      <div
        className="hero__actions"
        style={{ marginTop: "1rem", marginBottom: "1rem", flexWrap: "wrap" }}
      >
        {presets.map((preset) => (
          <Button
            disabled={submitting || explaining}
            key={preset.label}
            onClick={() => applyPreset(preset)}
            type="button"
            variant="secondary"
          >
            {preset.label}
          </Button>
        ))}
      </div>

      {riskError && (
        <div
          className="alert alert--error"
          role="alert"
          style={{ marginBottom: "1rem" }}
        >
          <Icon name="warning" size={18} />
          <span>{riskError}</span>
          <button onClick={() => setRiskError("")} type="button">
            Dismiss
          </button>
        </div>
      )}

      {riskNotice && (
        <div
          className="alert alert--success"
          role="status"
          style={{ marginBottom: "1rem" }}
        >
          <Icon name="check" size={18} />
          <span>{riskNotice}</span>
          <button onClick={() => setRiskNotice("")} type="button">
            Dismiss
          </button>
        </div>
      )}

      <form
        className="form-card"
        onSubmit={(event) => void submitSimulatedCardTransaction(event)}
        style={{ marginBottom: "1.25rem" }}
      >
        <div className="form-row">
          <Field
            label="Amount (USD)"
            hint="Debited from Demo Checking via idempotent double-entry transfer"
          >
            <input
              aria-label="Simulated card amount"
              disabled={submitting}
              max="1000"
              min="0.01"
              required
              step="0.01"
              type="number"
              value={amountInput}
              onChange={(event) => setAmountInput(event.target.value)}
            />
          </Field>
          <Field label="Card instrument">
            <select
              aria-label="Card instrument"
              disabled={submitting}
              value={creditCardInput}
              onChange={(event) => setCreditCardInput(event.target.value)}
            >
              <option value="0">Debit Card (0)</option>
              <option value="1">Credit Card (1)</option>
            </select>
          </Field>
          <Field label="Channel (Remote / POS)">
            <select
              aria-label="Transaction channel"
              disabled={submitting}
              value={remoteInput}
              onChange={(event) => setRemoteInput(event.target.value)}
            >
              <option value="0">In-Person POS Terminal (0)</option>
              <option value="1">Remote Card-Not-Present (1)</option>
            </select>
          </Field>
        </div>

        <div className="form-row">
          <Field label="Hour of day (0–23 UTC)">
            <input
              aria-label="Transaction hour UTC"
              disabled={submitting}
              max="23"
              min="0"
              required
              step="1"
              type="number"
              value={hourInput}
              onChange={(event) => setHourInput(event.target.value)}
            />
          </Field>
          <Field label="Merchant Euclidean distance">
            <input
              aria-label="Merchant Euclidean distance"
              disabled={submitting}
              max="5000"
              min="0"
              required
              step="0.1"
              type="number"
              value={distanceInput}
              onChange={(event) => setDistanceInput(event.target.value)}
            />
          </Field>
          <Field label="Simulated merchant memo">
            <input
              aria-label="Simulated merchant memo"
              disabled={submitting}
              maxLength={64}
              type="text"
              value={merchantInput}
              onChange={(event) => setMerchantInput(event.target.value)}
            />
          </Field>
        </div>

        <Button disabled={submitting} icon="shield" type="submit">
          {submitting
            ? "Evaluating risk & posting ledger transfer…"
            : "Submit simulated card transaction"}
        </Button>
      </form>

      {selectedAssessment && (
        <article
          aria-label="Selected payment risk assessment"
          className="form-card"
          style={{ marginBottom: "1.25rem" }}
        >
          <div className="section-bar">
            <div>
              <span className="kicker">ADVISORY RISK ASSESSMENT</span>
              <h3>
                {selectedAssessment.riskCategory} Risk ·{" "}
                {selectedAssessment.advisoryDecision}
              </h3>
              <small>
                Operation ID: <code>{selectedAssessment.operationId}</code> ·
                Model: <code>{selectedAssessment.modelVersion}</code>
              </small>
            </div>
            <Button
              disabled={explaining}
              icon="spark"
              onClick={() => void askAiWhyFlagged(selectedAssessment)}
              type="button"
            >
              {explaining
                ? "Gathering evidence…"
                : "Ask AI why this transaction was assessed"}
            </Button>
          </div>

          <div
            className="account-grid"
            style={{ marginTop: "0.85rem", marginBottom: "0.85rem" }}
          >
            <div className="empty-state" style={{ padding: "0.85rem", textAlign: "left" }}>
              <small>CALIBRATED RISK PROBABILITY</small>
              <strong style={{ display: "block", fontSize: "1.35rem" }}>
                {selectedAssessment.riskScore !== null
                  ? `${(selectedAssessment.riskScore * 100).toFixed(2)}% (${selectedAssessment.riskScore.toFixed(4)})`
                  : "Unavailable (Fail-Open)"}
              </strong>
              <small>
                Thresholds: Elevated &ge;{" "}
                {selectedAssessment.elevatedThreshold.toFixed(2)} · Review &ge;{" "}
                {selectedAssessment.reviewThreshold.toFixed(2)}
              </small>
            </div>

            <div className="empty-state" style={{ padding: "0.85rem", textAlign: "left" }}>
              <small>FINANCIAL OPERATION &amp; LEDGER STATUS</small>
              <strong style={{ display: "block", fontSize: "1.35rem" }}>
                {formatUnits(selectedAssessment.amount)} USD · Completed
              </strong>
              <small>
                Fail-open advisory mode: risk scoring never auto-blocks or
                alters double-entry journal postings.
              </small>
            </div>
          </div>

          <p style={{ marginBottom: "0.75rem" }}>
            {selectedAssessment.explanationSummary}
          </p>

          {selectedAssessment.featureContributions.length > 0 && (
            <div className="table-scroll" style={{ marginBottom: "0.75rem" }}>
              <table aria-label="Counterfactual feature contributions">
                <thead>
                  <tr>
                    <th>Feature</th>
                    <th>Transaction Value</th>
                    <th>Non-Fraud Median Baseline</th>
                    <th>Counterfactual Score Delta</th>
                    <th>Effect</th>
                  </tr>
                </thead>
                <tbody>
                  {selectedAssessment.featureContributions.map((fc) => (
                    <tr key={fc.feature}>
                      <td>
                        <code>{fc.feature}</code>
                      </td>
                      <td>{fc.value}</td>
                      <td>{fc.referenceValue}</td>
                      <td>
                        {fc.scoreDelta >= 0 ? "+" : ""}
                        {fc.scoreDelta.toFixed(6)}
                      </td>
                      <td>{fc.direction}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}

          <div className="field-note">
            <b>Model &amp; Simulation Limitations:</b>{" "}
            {selectedAssessment.limitations.join(" · ")}
          </div>
        </article>
      )}

      {explanation && (
        <article
          aria-label="AI risk explanation"
          className="form-card"
          style={{ marginBottom: "1.25rem", overflowWrap: "anywhere" }}
        >
          <div className="section-bar">
            <div>
              <span className="kicker">EVIDENCE-GROUNDED AI EXPLANATION</span>
              <h3>Why was this simulated transaction flagged/assessed?</h3>
            </div>
            <span className="status-complete">
              <i />
              {explanation.status} · Cited Evidence
            </span>
          </div>

          <p style={{ marginTop: "0.5rem" }}>{explanation.reply}</p>

          {explanation.findings.length > 0 && (
            <div style={{ marginTop: "0.75rem" }}>
              <b>Verified Findings</b>
              <ul>
                {explanation.findings.map((finding, idx) => (
                  <li key={idx}>
                    {finding.claim}{" "}
                    <code>[{finding.evidenceIds.join(", ")}]</code>
                  </li>
                ))}
              </ul>
            </div>
          )}

          {explanation.assumptionsAndUncertainties.length > 0 && (
            <div className="field-note" style={{ marginTop: "0.5rem" }}>
              <b>Uncertainties &amp; Limitations:</b>{" "}
              {explanation.assumptionsAndUncertainties.join(" · ")}
            </div>
          )}

          {explanation.evidenceCards.length > 0 && (
            <div
              style={{ display: "grid", gap: "0.5rem", marginTop: "0.75rem" }}
            >
              <b>Observed Evidence Cards ({explanation.evidenceCards.length})</b>
              {explanation.evidenceCards.map((card, idx) => (
                <div
                  className="empty-state"
                  key={`${card.evidenceId}-${idx}`}
                  style={{ padding: "0.75rem 1rem", textAlign: "left" }}
                >
                  <div>
                    <code>[{card.evidenceId}]</code> <b>{card.title}</b>{" "}
                    <small>({card.tool})</small>
                  </div>
                  <p style={{ margin: "0.25rem 0" }}>{card.summary}</p>
                </div>
              ))}
            </div>
          )}
        </article>
      )}

      {!loading && assessments.length > 0 && (
        <div>
          <h3>Session Risk Assessments ({assessments.length})</h3>
          <div className="table-scroll" style={{ marginTop: "0.5rem" }}>
            <table aria-label="Session payment risk assessments">
              <thead>
                <tr>
                  <th>Evaluated At</th>
                  <th>Operation Ref</th>
                  <th>Amount</th>
                  <th>Score</th>
                  <th>Category</th>
                  <th>Advisory Decision</th>
                  <th>Action</th>
                </tr>
              </thead>
              <tbody>
                {assessments.map((item) => (
                  <tr key={item.assessmentId}>
                    <td>
                      {new Date(item.evaluatedAt).toLocaleTimeString("en-US")}
                    </td>
                    <td>
                      <code>{item.operationId.slice(0, 8)}…</code>
                    </td>
                    <td>{formatUnits(item.amount)} USD</td>
                    <td>
                      {item.riskScore !== null
                        ? item.riskScore.toFixed(4)
                        : "N/A"}
                    </td>
                    <td>
                      <b>{item.riskCategory}</b>
                    </td>
                    <td>{item.advisoryDecision}</td>
                    <td>
                      <button
                        onClick={() => {
                          setSelectedAssessment(item)
                          setExplanation(null)
                        }}
                        type="button"
                      >
                        Inspect
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </section>
  )
}

function AccountCard({
  account,
  onTransfer,
}: {
  account: Account
  onTransfer: () => void
}) {
  return (
    <article className={`account-card account-card--${account.accent}`}>
      <div className="account-card__top">
        <span>
          <Icon name="wallet" size={19} />
        </span>

      </div>
      <small>{account.name}</small>
      <strong>
        {formatUnits(account.balance)} <em>units</em>
      </strong>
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

function TransactionTable({ transactions }: { transactions: Transaction[] }) {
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
    <div className="table-scroll">
      <table>
        <thead>
          <tr>
            <th>Transaction type</th>
            <th>Date &amp; time</th>
            <th>Source account</th>
            <th>Destination account</th>
            <th>Amount</th>
            <th>Status</th>
          </tr>
        </thead>
        <tbody>
          {transactions.map((transaction) => (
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
                <b>Simulated {transaction.type}</b>
              </td>
              <td>
                {new Date(transaction.createdAt).toLocaleDateString("en-US", {
                  month: "short",
                  day: "numeric",
                })}
                <small>
                  {new Date(transaction.createdAt).toLocaleTimeString("en-US", {
                    hour: "numeric",
                    minute: "2-digit",
                  })}
                </small>
              </td>
              <td>{accountName(transaction.source)}</td>
              <td>
                {transaction.destination === null
                  ? "Fictional demo counterparty"
                  : accountName(transaction.destination)}
              </td>
              <td className={transaction.type === "Deposit" ? "positive" : ""}>
                {transaction.type === "Deposit" ? "+" : "−"}
                {formatUnits(transaction.amount)} units
              </td>
              <td>
                <span className="status-complete">
                  <i />
                  {transaction.status}
                </span>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function Architecture({ navigate }: { navigate: (page: Page) => void }) {
  return (
    <div className="architecture-page">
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
      <main>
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
        <section className="diagram-section">
          <div
            className="architecture-diagram"
            aria-label="The browser calls the .NET API, which writes accounts and outbox messages to PostgreSQL. A separate worker reads committed outbox messages and publishes them through RabbitMQ."
          >
            <div className="architecture-primary-flow">
              <div className="diagram-node">
                <span>
                  <Icon name="code" />
                </span>
                <b>Browser</b>
                <small>React interface</small>
              </div>
              <div className="diagram-connector">
                <small>HTTPS request</small>
                <span>
                  <i />
                  <Icon name="arrow" size={18} />
                </span>
              </div>
              <div className="diagram-node">
                <span>
                  <Icon name="layers" />
                </span>
                <b>.NET API</b>
                <small>Validates demo commands</small>
              </div>
              <div className="diagram-connector">
                <small>one transaction</small>
                <span>
                  <i />
                  <Icon name="arrow" size={18} />
                </span>
              </div>
              <div className="diagram-node diagram-node--database">
                <span>
                  <Icon name="database" />
                </span>
                <b>PostgreSQL</b>
                <small>Accounts + outbox rows</small>
              </div>
            </div>
            <div className="architecture-worker-flow">
              <div className="worker-origin">
                <span />
                <small>reads committed outbox messages</small>
              </div>
              <div className="diagram-node">
                <span>
                  <Icon name="refresh" />
                </span>
                <b>Background Worker</b>
                <small>Processes pending rows</small>
              </div>
              <div className="diagram-connector">
                <small>publishes message</small>
                <span>
                  <i />
                  <Icon name="arrow" size={18} />
                </span>
              </div>
              <div className="diagram-node">
                <span>
                  <Icon name="transfer" />
                </span>
                <b>RabbitMQ</b>
                <small>Message broker</small>
              </div>
            </div>
          </div>
          <p>
            The API writes the simulated account change and its outbox message
            in one database transaction. Only after that transaction commits
            does the separate worker publish the message to RabbitMQ.
          </p>
        </section>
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
              <small>TEST COVERAGE</small>
              <strong>333 .NET + 95 ML</strong>
              <p>Verified Release &amp; pytest suites</p>
            </article>
          </div>
        </section>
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
  const [panelError, setPanelError] = useState("")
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
        <h2>Read-Only Transfer Investigation Agent</h2>
        <p>
          Requires an authenticated <code>Admin</code> JWT and server-side{" "}
          <code>Investigations:Enabled=true</code>. Demo session tokens are rejected.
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
        <Button disabled={busy} type="submit">
          {busy ? "Investigating…" : "Run Read-Only Investigation"}
        </Button>
        {panelError && (
          <p className="field-note" role="status">
            {panelError}
          </p>
        )}
        {report && (
          <div className="empty-state" style={{ textAlign: "left", marginTop: "1rem" }}>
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
