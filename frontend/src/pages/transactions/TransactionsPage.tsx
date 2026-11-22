import type { PaymentRiskAssessment, Transaction } from '../../services/bankingApi'
import { RiskStatusBadge } from '../../components/PaymentRiskWorkspace'
import { accountName, formatUnits, Icon } from '../../components/ui/Primitives'
import styles from './TransactionsPage.module.css'

export function TransactionTable({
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
    <div className={`${styles.table} table-scroll ${compact ? "compact-activity" : ""}`}>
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
                <td data-label="Transaction">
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
                {!compact && <><td data-label="Date & time">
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
                <td data-label="Source account">{accountName(transaction.source)}</td>
                <td data-label="Destination">
                  {transaction.destination === null
                    ? "Fictional demo counterparty"
                    : accountName(transaction.destination)}
                </td></>}
                <td data-label="Amount (USD)"
                  className={
                    transaction.type === "Deposit"
                      ? "positive tabular-nums"
                      : "tabular-nums"
                  }
                >
                  {transaction.type === "Deposit" ? "+" : "−"}
                  {transaction.amount.toFixed(2)}
                </td>
                {!compact && <td data-label="Payment & risk">{badges}</td>}
                <td data-label="Details">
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


export function TransactionsPage(props: Parameters<typeof TransactionTable>[0]) {
  return (
    <div className={styles.transactionsWrap}>
      <TransactionTable {...props} />
    </div>
  )
}
