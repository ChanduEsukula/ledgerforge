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
  type BankingSnapshot,
  type Transaction,
} from "./services/bankingApi"

type Page = "home" | "dashboard" | "architecture"
type DashboardView = "overview" | "accounts" | "transfer" | "history"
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
                      : "Your accounts"}
              </h1>
              <p>
                {view === "overview"
                  ? "A live view of your fictional accounts and recent activity."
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
            </>
          )}
        </main>
      </div>
    </div>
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
              <td>{accountName(transaction.destination)}</td>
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
              <strong>140 tests</strong>
              <p>Verified .NET suite at 023f5fc</p>
            </article>
          </div>
        </section>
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
