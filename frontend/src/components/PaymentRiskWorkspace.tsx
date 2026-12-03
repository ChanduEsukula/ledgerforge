import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type FormEvent,
} from "react"
import {
  bankingApi,
  type AssistantResponse,
  type JournalEntryDetail,
  type PaymentRiskAssessment,
  type Transaction,
} from "../services/bankingApi"
import { PaymentTransferGraphic } from "./PaymentTransferGraphic"

export const formatUsd = (value: number) =>
  new Intl.NumberFormat("en-US", {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(value)

export interface ConfirmedCardReceipt {
  operationId: string
  amount: number
  status: string
  description: string
  occurredOn: string
  assessment: PaymentRiskAssessment
}

export const CARDSIM_SCENARIO_PRESETS = [
  {
    label: "Routine Local POS (Low Risk)",
    tier: "Low",
    amount: "28.50",
    creditCard: "0",
    remote: "0",
    hour: "14",
    distance: "3.2",
    merchant: "Neighborhood Market POS",
    summary: "Daytime in-person debit card purchase near cardholder baseline",
  },
  {
    label: "Late-Night Remote Debit (Medium Risk)",
    tier: "Medium",
    amount: "31.95",
    creditCard: "0",
    remote: "1",
    hour: "3",
    distance: "80.0",
    merchant: "Digital Subscription Portal",
    summary: "03:00 UTC card-not-present debit at moderate Euclidean distance",
  },
  {
    label: "High-Amount Nocturnal CNP (High Risk)",
    tier: "High",
    amount: "240.00",
    creditCard: "1",
    remote: "1",
    hour: "2",
    distance: "45.0",
    merchant: "Nocturnal Electronics Store",
    summary: "02:00 UTC high-value remote credit-card purchase",
  },
] as const

export function RiskStatusBadge({
  assessment,
}: {
  assessment: PaymentRiskAssessment
}) {
  const isFailOpen =
    assessment.status !== "evaluated" ||
    assessment.riskScore === null ||
    assessment.riskCategory === "Unavailable"

  if (isFailOpen) {
    return (
      <span
        aria-label="Risk assessment status"
        className="status-badge status-badge--failopen"
      >
        <i />
        Risk Status: Unavailable (Fail-Open) · {assessment.advisoryDecision}
      </span>
    )
  }

  const modifier =
    assessment.riskCategory === "High"
      ? "high"
      : assessment.riskCategory === "Medium"
        ? "medium"
        : "low"

  return (
    <span
      aria-label="Risk assessment status"
      className={`status-badge status-badge--${modifier}`}
    >
      <i />
      Risk Status: {assessment.riskCategory} Risk · {assessment.advisoryDecision}
    </span>
  )
}

export function ExplanationProvenanceBadge({
  explanation,
}: {
  explanation: AssistantResponse
}) {
  const isDeterministic = explanation.modelTurns === 0
  return (
    <span
      aria-label="Explanation provenance mode"
      className="status-badge status-badge--provenance"
    >
      <i />
      {isDeterministic
        ? `Deterministic Evidence Synthesis · 0 LLM turns · ${explanation.toolCalls} tool ${explanation.toolCalls === 1 ? "call" : "calls"}`
        : `Live Agentic LLM Output · ${explanation.modelTurns} model ${explanation.modelTurns === 1 ? "turn" : "turns"} · ${explanation.toolCalls} tool ${explanation.toolCalls === 1 ? "call" : "calls"}`}
    </span>
  )
}

export function TransactionDetailInspector({
  transaction,
  assessment,
  onClose,
  onOpenRiskWorkspace,
}: {
  transaction: Transaction
  assessment: PaymentRiskAssessment | null
  onClose: () => void
  onOpenRiskWorkspace: (operationId: string) => void
}) {
  const [explanation, setExplanation] = useState<AssistantResponse | null>(null)
  const [explaining, setExplaining] = useState(false)
  const [detailError, setDetailError] = useState("")
  const [journalEntry, setJournalEntry] = useState<JournalEntryDetail | null>(null)
  const [journalLoading, setJournalLoading] = useState(false)
  const [journalError, setJournalError] = useState("")
  const closeButtonRef = useRef<HTMLButtonElement | null>(null)

  useEffect(() => {
    setExplanation(null)
    setDetailError("")
    setJournalEntry(null)
    setJournalError("")
    closeButtonRef.current?.focus()

    const accountKey =
      transaction.source === "checking" || transaction.source === "savings"
        ? transaction.source
        : transaction.destination === "checking" || transaction.destination === "savings"
          ? transaction.destination
          : null

    if (!accountKey) return
    let active = true
    setJournalLoading(true)
    bankingApi
      .getLedgerJournalForOperation(accountKey, transaction.id)
      .then((entry) => {
        if (active) {
          setJournalEntry(entry)
          setJournalLoading(false)
        }
      })
      .catch(() => {
        if (active) {
          setJournalError("Could not load double-entry journal postings for this operation.")
          setJournalLoading(false)
        }
      })

    return () => {
      active = false
    }
  }, [transaction.id, transaction.source, transaction.destination])

  useEffect(() => {
    function handleKeyDown(event: KeyboardEvent) {
      if (event.key === "Escape") {
        onClose()
      }
    }
    window.addEventListener("keydown", handleKeyDown)
    return () => window.removeEventListener("keydown", handleKeyDown)
  }, [onClose])

  async function loadExplanation() {
    if (!assessment) return
    setDetailError("")
    setExplaining(true)
    try {
      const response = await bankingApi.explainRiskAssessment(
        assessment.operationId,
        `Why did simulated card transaction ${assessment.operationId} receive its ${assessment.riskCategory} (${assessment.advisoryDecision}) advisory risk assessment?`,
      )
      setExplanation(response)
    } catch (caught) {
      setDetailError(
        caught instanceof Error
          ? caught.message
          : "Could not load the evidence-backed explanation.",
      )
    } finally {
      setExplaining(false)
    }
  }

  return (
    <aside
      aria-label="Transaction detail panel"
      className="transaction-detail-panel"
    >
      <div className="section-bar">
        <div>
          <span className="kicker">TRANSACTION &amp; RISK INSPECTOR</span>
          <h3>
            Simulated {transaction.type} · {formatUsd(transaction.amount)} USD
          </h3>
          <small>
            Operation Reference: <code>{transaction.id}</code>
          </small>
        </div>
        <div className="badge-row">
          <span
            aria-label="Payment settlement status"
            className="status-badge status-badge--settlement"
          >
            <i />
            Payment Status: {transaction.status}
          </span>
          {assessment && <RiskStatusBadge assessment={assessment} />}
          <button
            className="table-action-btn"
            onClick={onClose}
            ref={closeButtonRef}
            type="button"
          >
            Close details
          </button>
        </div>
      </div>

      <div className="receipt-grid">
        <div>
          <small>Operation ID</small>
          <b>
            <code>{transaction.id}</code>
          </b>
        </div>
        <div>
          <small>Timestamp</small>
          <b>{new Date(transaction.createdAt).toLocaleString("en-US")}</b>
        </div>
        <div>
          <small>Source Account</small>
          <b>
            {transaction.source === "checking"
              ? "Demo Checking"
              : transaction.source === "savings"
                ? "Demo Savings"
                : "External demo funding"}
          </b>
        </div>
        <div>
          <small>Destination</small>
          <b>
            {transaction.destination === null
              ? "Fictional card merchant counterparty"
              : transaction.destination === "checking"
                ? "Demo Checking"
                : "Demo Savings"}
          </b>
        </div>
        <div>
          <small>Settled Amount (USD)</small>
          <b className="tabular-nums">
            {transaction.type === "Deposit" ? "+" : "−"}
            {formatUsd(transaction.amount)} USD
          </b>
        </div>
        <div>
          <small>Ledger Settlement</small>
          <b>
            {journalEntry
              ? `${transaction.status} · ${journalEntry.isBalanced ? "Balanced (Σ Debits = Σ Credits)" : "Imbalanced"}`
              : `${transaction.status} (Double-Entry Journal)`}
          </b>
        </div>
      </div>

      <div className="review-summary-card" aria-label="Double-entry journal postings">
        <div className="section-bar">
          <div>
            <span className="kicker">DOUBLE-ENTRY JOURNAL (LIVE LEDGER API)</span>
            <h4>
              {journalLoading
                ? "Loading journal postings…"
                : journalEntry
                  ? `${journalEntry.operationType} · ${journalEntry.isBalanced ? "Balanced" : "Unbalanced"}`
                  : "Journal Postings"}
            </h4>
            {journalEntry ? (
              <small>
                Journal ID: <code>{journalEntry.journalEntryId}</code> · Debits:{" "}
                <strong className="tabular-nums">{formatUsd(journalEntry.totalDebits)}</strong> · Credits:{" "}
                <strong className="tabular-nums">{formatUsd(journalEntry.totalCredits)}</strong> ({journalEntry.currency})
              </small>
            ) : null}
          </div>
          {journalEntry ? (
            <span className="pill-badge pill-badge--primary">
              {journalEntry.isBalanced ? "Σ D = Σ C Verified" : "Balance Mismatch"}
            </span>
          ) : null}
        </div>

        {journalError ? <p className="detail-error">{journalError}</p> : null}

        {!journalLoading && !journalError && journalEntry ? (
          <div className="receipt-grid">
            {journalEntry.postings.map((posting) => (
              <div key={posting.postingId}>
                <small>
                  {posting.direction.toUpperCase()} · {posting.accountType}
                </small>
                <b className="tabular-nums">
                  {posting.direction === "Debit" ? "DR " : "CR "}
                  {formatUsd(posting.amount)} {posting.currency}
                </b>
                <small>
                  Ledger Acct: <code>{posting.ledgerAccountId.slice(0, 8)}…</code>
                </small>
              </div>
            ))}
          </div>
        ) : null}

        {!journalLoading && !journalError && !journalEntry ? (
          <p className="empty-copy">
            No matching double-entry journal entry was returned for this operation.
          </p>
        ) : null}
      </div>

      {assessment ? (
        <div className="review-summary-card">
          <div className="section-bar">
            <div>
              <span className="kicker">LINKED ADVISORY RISK ASSESSMENT</span>
              <h4>
                {assessment.status === "evaluated"
                  ? `${assessment.riskCategory} Risk · ${assessment.advisoryDecision}`
                  : `Unavailable (Fail-Open) · ${assessment.advisoryDecision}`}
              </h4>
              <small>
                Model: <code>{assessment.modelVersion}</code> · Evaluated:{" "}
                {assessment.evaluatedAt
                  ? new Date(assessment.evaluatedAt).toLocaleTimeString("en-US")
                  : "Unavailable"}
              </small>
            </div>
            <div className="badge-row">
              <button
                className="button button--secondary"
                disabled={explaining}
                onClick={() => void loadExplanation()}
                type="button"
              >
                {explaining
                  ? "Gathering evidence…"
                  : "Ask AI why this transaction was assessed"}
              </button>
              <button
                className="table-action-btn"
                onClick={() => onOpenRiskWorkspace(assessment.operationId)}
                type="button"
              >
                Open in Payment Risk AI
              </button>
            </div>
          </div>

          <div className="receipt-grid">
            <div>
              <small>Calibrated Probability</small>
              <b>
                {assessment.riskScore !== null
                  ? `${(assessment.riskScore * 100).toFixed(2)}% (${assessment.riskScore.toFixed(4)})`
                  : "Unavailable (Fail-Open)"}
              </b>
            </div>
            <div>
              <small>CardSim Features</small>
              <b>
                {assessment.features
                  ? `${assessment.features.creditCard === 1 ? "Credit (1)" : "Debit (0)"} · ${assessment.features.remote === 1 ? "Remote CNP (1)" : "In-Person POS (0)"} · ${String(assessment.features.hour).padStart(2, "0")}:00 UTC · ${assessment.features.distance.toFixed(1)} km`
                  : "Original scenario details unavailable."}
              </b>
            </div>
            <div>
              <small>Advisory Thresholds</small>
              <b>
                Elevated &ge; {assessment.elevatedThreshold.toFixed(2)} · Review &ge;{" "}
                {assessment.reviewThreshold.toFixed(2)}
              </b>
            </div>
          </div>

          <p className="field-note">{assessment.explanationSummary}</p>

          {detailError && (
            <div className="alert alert--error" role="alert">
              <span>{detailError}</span>
            </div>
          )}

          {explanation && (
            <div
              aria-label="Contextual transaction AI explanation"
              className="form-card"
              style={{ marginTop: "0.4rem" }}
            >
              <div className="section-bar">
                <div>
                  <span className="kicker">CITED EVIDENCE EXPLANATION</span>
                  <h4>Grounded Transaction &amp; Risk Summary</h4>
                </div>
                <ExplanationProvenanceBadge explanation={explanation} />
              </div>
              <p>{explanation.reply}</p>
              {explanation.findings.length > 0 && (
                <ul>
                  {explanation.findings.map((finding, idx) => (
                    <li key={idx}>
                      {finding.claim}{" "}
                      <code>[{finding.evidenceIds.join(", ")}]</code>
                    </li>
                  ))}
                </ul>
              )}
              {explanation.assumptionsAndUncertainties.length > 0 && (
                <p className="field-note">
                  <b>Scope &amp; Limitations:</b>{" "}
                  {explanation.assumptionsAndUncertainties.join(" · ")}
                </p>
              )}
            </div>
          )}
        </div>
      ) : transaction.destination === null ? (
        <div className="review-summary-card">
          <div className="section-bar">
            <div>
              <span className="kicker">LINKED ADVISORY RISK ASSESSMENT</span>
              <h4>Unavailable (Fail-Open) · Advisory Record Not Found</h4>
              <small>
                Committed ledger operation <code>{transaction.id}</code>
              </small>
            </div>
            <span
              aria-label="Risk assessment status"
              className="status-badge status-badge--failopen"
            >
              <i />
              Risk Status: Unavailable (Fail-Open) · UnavailableFailOpen
            </span>
          </div>
          <p className="field-note">
            This card payment settled in the double-entry ledger (
            <b>Payment Status: {transaction.status}</b>), while no advisory risk
            assessment record was found. LedgerForge never interprets a missing
            or unavailable risk assessment as a failed payment.
          </p>
        </div>
      ) : (
        <p className="field-note">
          This ledger operation is a standard simulated {transaction.type.toLowerCase()} without a CardSim card-payment risk evaluation. Use <b>Payment Risk AI</b> to simulate a card transaction with post-transaction advisory fraud-risk scoring.
        </p>
      )}
    </aside>
  )
}

export function PaymentRiskView({
  initialOperationId,
  onTransactionCreated,
}: {
  initialOperationId?: string | null
  onTransactionCreated?: () => void
}) {
  const [assessments, setAssessments] = useState<PaymentRiskAssessment[]>([])
  const [selectedAssessment, setSelectedAssessment] =
    useState<PaymentRiskAssessment | null>(null)
  const [latestReceipt, setLatestReceipt] =
    useState<ConfirmedCardReceipt | null>(null)
  const [receiptIsCurrentIntent, setReceiptIsCurrentIntent] = useState(false)
  const receiptEpoch = useRef(0)
  const [explanation, setExplanation] = useState<AssistantResponse | null>(null)
  const [loading, setLoading] = useState(true)
  const [submitting, setSubmitting] = useState(false)
  const [reconciling, setReconciling] = useState(false)
  const [explaining, setExplaining] = useState(false)
  const [isReviewing, setIsReviewing] = useState(false)
  const [hasUncertainOutcome, setHasUncertainOutcome] = useState(() =>
    bankingApi.hasPendingRiskIntent(),
  )
  const [riskError, setRiskError] = useState("")
  const [riskNotice, setRiskNotice] = useState("")

  const [amountInput, setAmountInput] = useState("240.00")
  const [creditCardInput, setCreditCardInput] = useState("1")
  const [remoteInput, setRemoteInput] = useState("1")
  const [hourInput, setHourInput] = useState("2")
  const [distanceInput, setDistanceInput] = useState("45.0")
  const [merchantInput, setMerchantInput] = useState(
    "Nocturnal Electronics Store",
  )

  const amountFieldRef = useRef<HTMLInputElement | null>(null)
  const submitButtonRef = useRef<HTMLButtonElement | null>(null)

  const loadAssessments = useCallback(async () => {
    const epoch = receiptEpoch.current
    setLoading(true)
    setRiskError("")
    try {
      const items = await bankingApi.getMyRiskAssessments()
      setAssessments(items)
      if (items.length > 0) {
        const chosen =
          (initialOperationId
            ? items.find((item) => item.operationId === initialOperationId)
            : undefined) ?? items[0]
        if (epoch === receiptEpoch.current) setSelectedAssessment((current) => current ?? chosen)
        // Historical receipt data must come from the actual transfer, never an inferred assessment/timestamp.
        const confirmed = await bankingApi.getConfirmedTransfer(chosen.operationId).catch(() => null)
        if (confirmed?.status === "Completed" && epoch === receiptEpoch.current) {
          setLatestReceipt(current => current ?? { operationId: confirmed.transferId, amount: confirmed.amount,
            status: confirmed.status, description: confirmed.description, occurredOn: confirmed.occurredOn, assessment: chosen })
        }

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
  }, [initialOperationId])

  useEffect(() => {
    void loadAssessments()
  }, [loadAssessments])

  useEffect(() => {
    if (!initialOperationId || assessments.length === 0) return
    const matched = assessments.find(
      (item) => item.operationId === initialOperationId,
    )
    if (matched) {
      setSelectedAssessment(matched)
    }
  }, [initialOperationId, assessments])

  function clearPreviousOutcome() {
    receiptEpoch.current++
    setReceiptIsCurrentIntent(false)
    setSelectedAssessment(null)
    setLatestReceipt(null)
    setExplanation(null)
    setRiskNotice("")
    setRiskError("")
  }

  function applyPreset(preset: (typeof CARDSIM_SCENARIO_PRESETS)[number]) {
    clearPreviousOutcome()
    setAmountInput(preset.amount)
    setCreditCardInput(preset.creditCard)
    setRemoteInput(preset.remote)
    setHourInput(preset.hour)
    setDistanceInput(preset.distance)
    setMerchantInput(preset.merchant)
    setIsReviewing(false)
    setRiskError("")
  }

  function validateInputs(): {
    amount: number
    creditCard: number
    remote: number
    hour: number
    distance: number
  } | null {
    const amount = Number(amountInput)
    const creditCard = Number(creditCardInput)
    const remote = Number(remoteInput)
    const hour = Number(hourInput)
    const distance = Number(distanceInput)

    if (!Number.isFinite(amount) || amount <= 0 || amount > 1000) {
      setRiskError("Enter a transaction amount between 0.01 and 1,000.00 USD.")
      return null
    }
    if (!Number.isInteger(hour) || hour < 0 || hour > 23) {
      setRiskError("Enter a transaction hour between 0 and 23 UTC.")
      return null
    }
    if (!Number.isFinite(distance) || distance < 0 || distance > 5000) {
      setRiskError("Enter a merchant Euclidean distance between 0 and 5,000 km.")
      return null
    }
    return { amount, creditCard, remote, hour, distance }
  }

  function beginReviewStep() {
    clearPreviousOutcome()
    if (!validateInputs()) return
    setIsReviewing(true)
    window.requestAnimationFrame(() => {
      submitButtonRef.current?.focus()
    })
  }

  function editScenarioInputs() {
    setIsReviewing(false)
    window.requestAnimationFrame(() => {
      amountFieldRef.current?.focus()
    })
  }

  async function submitSimulatedCardTransaction(event: FormEvent) {
    event.preventDefault()
    if (submitting) return
    setRiskError("")
    setRiskNotice("")
    setExplanation(null)
    // Never show a prior receipt as the result of this new intent.
    receiptEpoch.current++
    setReceiptIsCurrentIntent(false)
    setLatestReceipt(null)

    const validated = validateInputs()
    if (!validated) return

    setSubmitting(true)
    try {
      const result = await bankingApi.simulateCardTransaction({
        ...validated,
        merchantDescriptor: merchantInput,
      })

      setHasUncertainOutcome(false)
      setIsReviewing(false)
      setReceiptIsCurrentIntent(true)
      setLatestReceipt({
        operationId: result.transfer.transferId,
        amount: result.transfer.amount,
        status: result.transfer.status,
        description: result.transfer.description,
        occurredOn: result.transfer.occurredOn,
        assessment: result.riskAssessment,
      })
      setSelectedAssessment(result.riskAssessment)
      setAssessments((current) => [
        result.riskAssessment,
        ...current.filter(
          (item) => item.operationId !== result.riskAssessment.operationId,
        ),
      ])
      setRiskNotice(
        result.riskAssessment.status === "evaluated"
          ? `Committed simulated card transaction (${formatUsd(result.transfer.amount)} USD, ref ${result.transfer.transferId.slice(0, 8)}…) with ${result.riskAssessment.riskCategory} advisory risk.`
          : `Payment completed (${formatUsd(result.transfer.amount)} USD). Advisory assessment unavailable; payment was not reversed.`,
      )
      onTransactionCreated?.()
    } catch (caught) {
      setHasUncertainOutcome(bankingApi.hasPendingRiskIntent())
      setRiskError(
        caught instanceof Error
          ? caught.message
          : "Simulated card transaction could not be completed.",
      )
    } finally {
      setSubmitting(false)
    }
  }

  async function reconcileUncertainTransaction() {
    if (reconciling || submitting) return
    setReconciling(true)
    setRiskError("")
    try {
      const reconciled =
        await bankingApi.reconcilePendingSimulatedCardTransaction()
      if (reconciled) {
        setHasUncertainOutcome(false)
        setIsReviewing(false)
        setReceiptIsCurrentIntent(true)
        setLatestReceipt({
          operationId: reconciled.transfer.transferId,
          amount: reconciled.transfer.amount,
          status: reconciled.transfer.status,
          description: reconciled.transfer.description,
          occurredOn: reconciled.transfer.occurredOn,
          assessment: reconciled.riskAssessment,
        })
        setSelectedAssessment(reconciled.riskAssessment)
        const all = await bankingApi.getMyRiskAssessments().catch(() => [])
        setAssessments([
          reconciled.riskAssessment,
          ...all.filter(
            (item) =>
              item.operationId !== reconciled.riskAssessment.operationId,
          ),
        ])
        setRiskNotice(
          `Reconciled committed transaction ${reconciled.transfer.transferId} via authoritative Idempotency-Key lookup without re-posting.`,
        )
        onTransactionCreated?.()
      } else {
        setHasUncertainOutcome(bankingApi.hasPendingRiskIntent())
        setRiskError(
          "No committed transaction was found for this request's Idempotency-Key. Click Submit simulated card transaction to retry safely with the same Idempotency-Key.",
        )
      }
    } catch (caught) {
      setRiskError(
        caught instanceof Error
          ? caught.message
          : "Could not reconcile transaction status.",
      )
    } finally {
      setReconciling(false)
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

  const parsedAmount = Number(amountInput)
  const formattedPreviewAmount =
    Number.isFinite(parsedAmount) && parsedAmount > 0
      ? formatUsd(parsedAmount)
      : "0.00"

  return (
    <section
      className="recent-card"
      aria-label="Payment Risk and AI Investigation"
    >
      <div className="section-bar">
        <div>
          <h2>Simulated Card Transaction &amp; Advisory Fraud-Risk AI</h2>
          <p>Review a fictional card payment, then inspect its receipt and advisory risk separately.</p>
          <details><summary>How payment and risk work</summary><p>The ledger commits first. CardSim evaluates five scenario features on CPU afterwards; an unavailable assessment never reverses the payment. Explanations identify their evidence and provider mode.</p></details>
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
        {CARDSIM_SCENARIO_PRESETS.map((preset) => (
          <button
            className="button button--secondary"
            disabled={submitting || explaining}
            key={preset.label}
            onClick={() => applyPreset(preset)}
            type="button"
          >
            {preset.label}
          </button>
        ))}
      </div>

      {riskError && (
        <div
          className="alert alert--error"
          role="alert"
          style={{ marginBottom: "1rem" }}
        >
          <span>{riskError}</span>
          {hasUncertainOutcome && (
            <button
              disabled={reconciling || submitting}
              onClick={() => void reconcileUncertainTransaction()}
              type="button"
            >
              {reconciling ? "Reconciling…" : "Reconcile from ledger"}
            </button>
          )}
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
          <span>{riskNotice}</span>
          <button onClick={() => setRiskNotice("")} type="button">
            Dismiss
          </button>
        </div>
      )}

      <form onChange={clearPreviousOutcome}
        className="form-card risk-form-card"
        onSubmit={(event) => void submitSimulatedCardTransaction(event)}
        style={{ marginBottom: "1.25rem" }}
      >
        <div className="form-row--two risk-primary-row">
          <label className="field">
            <span>Amount (USD)</span>
            <input
              aria-label="Simulated card amount"
              disabled={submitting || isReviewing}
              max="1000"
              min="0.01"
              ref={amountFieldRef}
              required
              step="0.01"
              type="number"
              value={amountInput}
              onChange={(event) => setAmountInput(event.target.value)}
            />
          </label>
          <label className="field">
            <span>Merchant</span>
            <input
              aria-label="Simulated merchant memo"
              disabled={submitting || isReviewing}
              maxLength={64}
              type="text"
              value={merchantInput}
              onChange={(event) => setMerchantInput(event.target.value)}
            />
          </label>
        </div>

        <details className="risk-advanced-disclosure">
          <summary>
            <span>Customize risk signals (optional)</span>
            <small>
              {creditCardInput === "1" ? "Credit" : "Debit"} ·{" "}
              {remoteInput === "1" ? "Remote CNP" : "In-Person POS"} ·{" "}
              {String(hourInput).padStart(2, "0")}:00 UTC · {distanceInput} km
            </small>
          </summary>
          <div className="form-row--two risk-advanced-grid">
            <label className="field">
              <span>Card instrument</span>
              <select
                aria-label="Card instrument"
                disabled={submitting || isReviewing}
                value={creditCardInput}
                onChange={(event) => setCreditCardInput(event.target.value)}
              >
                <option value="0">Debit Card (0)</option>
                <option value="1">Credit Card (1)</option>
              </select>
            </label>
            <label className="field">
              <span>Channel (Remote / POS)</span>
              <select
                aria-label="Transaction channel"
                disabled={submitting || isReviewing}
                value={remoteInput}
                onChange={(event) => setRemoteInput(event.target.value)}
              >
                <option value="0">In-Person POS Terminal (0)</option>
                <option value="1">Remote Card-Not-Present (1)</option>
              </select>
            </label>
            <label className="field">
              <span>Hour of day (0–23 UTC)</span>
              <input
                aria-label="Transaction hour UTC"
                disabled={submitting || isReviewing}
                max="23"
                min="0"
                required
                step="1"
                type="number"
                value={hourInput}
                onChange={(event) => setHourInput(event.target.value)}
              />
            </label>
            <label className="field">
              <span>Merchant Euclidean distance</span>
              <input
                aria-label="Merchant Euclidean distance"
                disabled={submitting || isReviewing}
                max="5000"
                min="0"
                required
                step="0.1"
                type="number"
                value={distanceInput}
                onChange={(event) => setDistanceInput(event.target.value)}
              />
            </label>
          </div>
        </details>

        <div
          aria-label="Pre-submission payment review"
          className={`review-summary-card ${isReviewing ? "review-summary-card--active" : ""}`}
        >
          <div className="section-bar">
            <div>
              <span className="kicker">
                {isReviewing
                  ? "STEP 2 OF 2 · REVIEW & CONFIRM BEFORE SUBMITTING"
                  : "STEP 1 OF 2 · PAYMENT SUMMARY"}
              </span>
              <h3>
                {formattedPreviewAmount} USD ·{" "}
                {merchantInput.trim() || "Simulated Card Merchant"}
              </h3>
            </div>
            {!isReviewing ? (
              <button
                className="button button--secondary"
                disabled={submitting}
                onClick={beginReviewStep}
                type="button"
              >
                Review payment details
              </button>
            ) : (
              <button
                className="button button--secondary"
                disabled={submitting}
                onClick={editScenarioInputs}
                type="button"
              >
                Edit scenario details
              </button>
            )}
          </div>
          <div className="review-summary-grid review-summary-grid--compact">
            <div>
              <small>From Account</small>
              <b>Demo Checking (Fictional USD)</b>
            </div>
            <div>
              <small>Amount</small>
              <b className="tabular-nums">{formattedPreviewAmount} USD</b>
            </div>
            <div>
              <small>Merchant</small>
              <b>{merchantInput.trim() || "Simulated Card Merchant"}</b>
            </div>
          </div>
          {isReviewing && (
            <div className="review-summary-grid review-summary-grid--compact" style={{ marginTop: "0.75rem", paddingTop: "0.75rem", borderTop: "1px solid rgba(255, 255, 255, 0.08)" }}>
              <div>
                <small>Card &amp; Channel</small>
                <b>
                  {creditCardInput === "1" ? "Credit Card" : "Debit Card"} ·{" "}
                  {remoteInput === "1" ? "Remote CNP" : "In-Person POS"}
                </b>
              </div>
              <div>
                <small>Time &amp; Distance</small>
                <b>
                  {String(hourInput).padStart(2, "0")}:00 UTC · {distanceInput} km
                </b>
              </div>
              <div>
                <small>Advisory Risk Mode</small>
                <b>Post-transaction fail-open</b>
              </div>
            </div>
          )}
        </div>

        <PaymentTransferGraphic
          sourceName="Demo Checking"
          destinationName={merchantInput.trim() || "Simulated Card Merchant"}
          amountFormatted={`${latestReceipt && receiptIsCurrentIntent ? formatUsd(latestReceipt.amount) : formattedPreviewAmount} USD`}
          state={submitting ? "submitting" : hasUncertainOutcome ? "uncertain" : latestReceipt && receiptIsCurrentIntent ? latestReceipt.assessment.status === "evaluated" ? "completed" : "unavailable_risk" : riskError ? "rejected" : "idle"}
          statusMessage={riskError}
          receiptId={receiptIsCurrentIntent ? latestReceipt?.operationId : undefined}
        />

        <div className="risk-submit-bar">
          <button
            className="button button--primary"
            disabled={submitting}
            ref={submitButtonRef}
            type="submit"
          >
            {submitting
              ? "Evaluating risk & posting ledger transfer…"
              : "Submit simulated card transaction"}
          </button>
          <span className="field-note">
            Protected by per-intent <code>Idempotency-Key</code>. Ledger commits first; advisory risk never blocks settlement.
          </span>
        </div>
      </form>

      {latestReceipt && (
        <article
          aria-label="Confirmed payment receipt"
          className="receipt-card"
          style={{ marginBottom: "1.25rem" }}
        >
          <div className="section-bar">
            <div>
              <span className="kicker">{receiptIsCurrentIntent ? "SERVER-CONFIRMED PAYMENT RECEIPT" : "PREVIOUS SERVER-CONFIRMED PAYMENT RECEIPT"}</span>
              <h3>
                {formatUsd(latestReceipt.amount)} USD ·{" "}
                {latestReceipt.description}
              </h3>
              <small>
                Operation Reference: <code>{latestReceipt.operationId}</code> ·{" "}
                Committed:{" "}
                {new Date(latestReceipt.occurredOn).toLocaleString("en-US")}
              </small>
            </div>
            <div className="badge-row">
              <span
                aria-label="Payment settlement status"
                className="status-badge status-badge--settlement"
              >
                <i />
                Payment Status: {latestReceipt.status}
              </span>
              <RiskStatusBadge assessment={latestReceipt.assessment} />
            </div>
          </div>
          <div className="receipt-grid">
            <div>
              <small>Operation / Transfer ID</small>
              <b>
                <code>{latestReceipt.operationId}</code>
              </b>
            </div>
            <div>
              <small>Debited Account</small>
              <b>Demo Checking</b>
            </div>
            <div>
              <small>Settled Amount</small>
              <b className="tabular-nums">
                {formatUsd(latestReceipt.amount)} USD
              </b>
            </div>
            <div>
              <small>Payment Settlement Status</small>
              <b>{latestReceipt.status} (Double-Entry Ledger)</b>
            </div>
            <div>
              <small>Post-Transaction Risk Status</small>
              <b>
                {latestReceipt.assessment.status === "evaluated"
                  ? `${latestReceipt.assessment.riskCategory} Risk (${latestReceipt.assessment.advisoryDecision})`
                  : `Unavailable — Fail-Open (${latestReceipt.assessment.advisoryDecision})`}
              </b>
            </div>
          </div>
        </article>
      )}

      {loading && assessments.length === 0 && (
        <p role="status" style={{ marginBottom: "1rem" }}>
          Loading payment risk assessments…
        </p>
      )}

      {!loading && assessments.length === 0 && !selectedAssessment && (
        <div className="empty-state" style={{ marginBottom: "1.25rem" }}>
          <h3>No simulated card payments evaluated yet</h3>
          <p>
            Choose a Low, Medium, or High risk preset above, review the scenario
            details, and submit to record an idempotent ledger transfer and
            post-transaction CardSim risk assessment.
          </p>
        </div>
      )}

      {selectedAssessment && (
        <div
          className={explanation ? "contextual-split-grid" : ""}
          style={{ marginBottom: "1.25rem" }}
        >
          <article
            aria-label="Selected payment risk assessment"
            className="form-card"
          >
            <div className="section-bar">
              <div>
                <span className="kicker">ADVISORY RISK ASSESSMENT</span>
                <h3>
                  {selectedAssessment.status === "evaluated"
                    ? `${selectedAssessment.riskCategory} Risk · ${selectedAssessment.advisoryDecision}`
                    : `Unavailable (Fail-Open) · ${selectedAssessment.advisoryDecision}`}
                </h3>
                <small>
                  Operation ID: <code>{selectedAssessment.operationId}</code> ·
                  Model: <code>{selectedAssessment.modelVersion}</code> ·
                  Evaluated:{" "}
                  {selectedAssessment.evaluatedAt
                    ? new Date(selectedAssessment.evaluatedAt).toLocaleTimeString("en-US")
                    : "Unavailable"}
                </small>
              </div>
              <button
                className="button button--primary"
                disabled={explaining}
                onClick={() => void askAiWhyFlagged(selectedAssessment)}
                type="button"
              >
                {explaining
                  ? "Gathering evidence…"
                  : "Ask AI why this transaction was assessed"}
              </button>
            </div>

            <div className="badge-row">
              <span
                aria-label="Payment settlement status"
                className="status-badge status-badge--settlement"
              >
                <i />
                Payment Status: Completed
              </span>
              <RiskStatusBadge assessment={selectedAssessment} />
            </div>

            <div
              className="account-grid"
              style={{ marginTop: "0.35rem", marginBottom: "0.35rem" }}
            >
              <div
                className="empty-state"
                style={{ padding: "0.85rem", textAlign: "left" }}
              >
                <small>CALIBRATED RISK PROBABILITY</small>
                <strong style={{ display: "block", fontSize: "1.35rem" }}>
                  {selectedAssessment.riskScore !== null
                    ? `${(selectedAssessment.riskScore * 100).toFixed(2)}% (${selectedAssessment.riskScore.toFixed(4)})`
                    : "Unavailable (Fail-Open)"}
                </strong>
                <small>
                  Thresholds: Elevated &ge;{" "}
                  {selectedAssessment.elevatedThreshold.toFixed(2)} · Review
                  &ge; {selectedAssessment.reviewThreshold.toFixed(2)}
                </small>
              </div>

              <div
                className="empty-state"
                style={{ padding: "0.85rem", textAlign: "left" }}
              >
                <small>FINANCIAL OPERATION &amp; LEDGER STATUS</small>
                <strong style={{ display: "block", fontSize: "1.35rem" }}>
                  {formatUsd(selectedAssessment.amount)} USD · Completed
                </strong>
                <small>
                  Fail-open advisory mode: risk scoring never auto-blocks or
                  alters double-entry journal postings.
                </small>
              </div>
            </div>

            <div
              className="receipt-grid"
              style={{ marginTop: "0.5rem", marginBottom: "0.5rem" }}
            >
              <div>
                <small>CardSim Scenario Details</small>
                <b>
                  {selectedAssessment.features
                    ? `${selectedAssessment.features.creditCard === 1 ? "Credit (1)" : "Debit (0)"} · ${selectedAssessment.features.remote === 1 ? "Remote CNP (1)" : "In-Person POS (0)"} · ${String(selectedAssessment.features.hour).padStart(2, "0")}:00 UTC · ${selectedAssessment.features.distance.toFixed(1)} km`
                    : "Original scenario details unavailable."}
                </b>
              </div>
            </div>

            <p>{selectedAssessment.explanationSummary}</p>

            {selectedAssessment.featureContributions.length > 0 ? (
              <div className="table-scroll">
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
            ) : (
              <div className="alert alert--warning" role="status">
                <span>
                  <b>Advisory risk evaluation unavailable (fail-open):</b> The
                  double-entry transfer completed safely in PostgreSQL, while
                  counterfactual feature attributions were skipped because ML
                  inference reported status{" "}
                  <code>{selectedAssessment.status}</code>.
                </span>
              </div>
            )}

            <div className="field-note">
              <b>Model &amp; Simulation Limitations:</b>{" "}
              {selectedAssessment.limitations.join(" · ")}
            </div>
          </article>

          {explanation && (
            <article
              aria-label="AI risk explanation"
              className="form-card"
              style={{ overflowWrap: "anywhere" }}
            >
              <div className="section-bar">
                <div>
                  <span className="kicker">
                    EVIDENCE-GROUNDED AI EXPLANATION
                  </span>
                  <h3>Why was this simulated transaction flagged/assessed?</h3>
                </div>
                <span className="status-complete">
                  <i />
                  {explanation.status} · Cited Evidence
                </span>
              </div>

              <div className="badge-row">
                <ExplanationProvenanceBadge explanation={explanation} />
              </div>

              <p style={{ marginTop: "0.25rem" }}>{explanation.reply}</p>

              {explanation.findings.length > 0 && (
                <div style={{ marginTop: "0.5rem" }}>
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
                <div className="field-note" style={{ marginTop: "0.35rem" }}>
                  <b>Uncertainties &amp; Limitations:</b>{" "}
                  {explanation.assumptionsAndUncertainties.join(" · ")}
                </div>
              )}

              {explanation.evidenceCards.length > 0 && (
                <div
                  style={{
                    display: "grid",
                    gap: "0.5rem",
                    marginTop: "0.5rem",
                  }}
                >
                  <b>
                    Observed Evidence Cards ({explanation.evidenceCards.length})
                  </b>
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
        </div>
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
                  <th>Payment Status</th>
                  <th>Score</th>
                  <th>Risk Category</th>
                  <th>Advisory Decision</th>
                  <th>Action</th>
                </tr>
              </thead>
              <tbody>
                {assessments.map((item) => (
                  <tr key={item.assessmentId}>
                    <td>
                      {item.evaluatedAt
                        ? new Date(item.evaluatedAt).toLocaleTimeString("en-US")
                        : "Unavailable"}
                    </td>
                    <td>
                      <code>{item.operationId.slice(0, 8)}…</code>
                    </td>
                    <td className="tabular-nums">
                      {formatUsd(item.amount)} USD
                    </td>
                    <td>
                      <span className="status-badge status-badge--settlement">
                        <i />
                        Completed
                      </span>
                    </td>
                    <td className="tabular-nums">
                      {item.riskScore !== null
                        ? item.riskScore.toFixed(4)
                        : "N/A (Fail-Open)"}
                    </td>
                    <td>
                      <b>{item.riskCategory}</b>
                    </td>
                    <td>{item.advisoryDecision}</td>
                    <td>
                      <button
                        className="table-action-btn"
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
