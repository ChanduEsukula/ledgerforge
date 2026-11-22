import { useCallback, useEffect, useState, useRef, type FormEvent } from 'react'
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
} from '../../services/bankingApi'
import { PaymentRiskView, TransactionDetailInspector } from '../../components/PaymentRiskWorkspace'
import { PaymentTransferGraphic } from '../../components/PaymentTransferGraphic'
import { AnimatedNumber } from '../../motion/MotionPrimitives'
import {
  accountName,
  Brand,
  Button,
  Field,
  formatCurrencyUsd,
  formatUnits,
  GITHUB_REPOSITORY,
  Icon,
  NavDisclosure,
  SessionTimer,
  type DashboardView,
  type Page,
} from '../../components/ui/Primitives'
import { FraudIntelligencePage } from '../fraud-intelligence/FraudIntelligencePage'
import { AnomalyDetectionPage } from '../anomaly-detection/AnomalyDetectionPage'
import { ModelPerformancePage } from '../model-performance/ModelPerformancePage'
import { ReliabilityCenterPage } from '../reliability-center/ReliabilityCenterPage'
import { FailureLabPage } from '../failure-lab/FailureLabPage'
import { TransactionTable } from '../transactions/TransactionsPage'

export function DashboardPage({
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
                        <AnimatedNumber value={total} format={formatCurrencyUsd} /> <small>USD</small>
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
                <FraudIntelligencePage
                  assessments={riskAssessments}
                  transactions={transactions}
                  onInspectTransaction={(id) => setInspectedTransactionId(id)}
                />
              )}

              {view === "anomaly-detection" && (
                <AnomalyDetectionPage
                  onInspectTransaction={(id) => setInspectedTransactionId(id)}
                />
              )}

              {view === "model-perf" && (
                <ModelPerformancePage />
              )}

              {view === "reliability" && (
                <ReliabilityCenterPage />
              )}

              {view === "failure-lab" && (
                <FailureLabPage />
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

