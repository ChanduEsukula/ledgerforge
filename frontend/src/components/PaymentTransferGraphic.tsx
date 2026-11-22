import { type ReactNode } from "react"

export type TransferGraphicState =
  | "idle"
  | "submitting"
  | "uncertain"
  | "completed"
  | "rejected"
  | "unavailable_risk"

interface PaymentTransferGraphicProps {
  sourceName: string
  destinationName: string
  amountFormatted: string
  state: TransferGraphicState
  statusMessage?: string
  receiptId?: string
}

export function PaymentTransferGraphic({
  sourceName,
  destinationName,
  amountFormatted,
  state,
  statusMessage,
  receiptId,
}: PaymentTransferGraphicProps) {
  const getStatusBadge = (): { text: string; className: string; icon: ReactNode } => {
    switch (state) {
      case "submitting":
        return {
          text: "Submitting to ledger...",
          className: "payment-graphic__status-label--submitting",
          icon: <span className="live-dot" style={{ background: "var(--violet-600)" }} />,
        }
      case "uncertain":
        return {
          text: "Checking payment status...",
          className: "payment-graphic__status-label--uncertain",
          icon: <span className="live-dot" style={{ background: "var(--amber-600)" }} />,
        }
      case "completed":
        return {
          text: "Server-confirmed commit",
          className: "payment-graphic__status-label--completed",
          icon: <span className="live-dot" style={{ background: "var(--green-600)" }} />,
        }
      case "unavailable_risk":
        return {
          text: "Payment completed · Advisory unavailable",
          className: "payment-graphic__status-label--uncertain",
          icon: <span className="live-dot" style={{ background: "var(--amber-600)" }} />,
        }
      case "rejected":
        return {
          text: statusMessage || "Request rejected by ledger",
          className: "payment-graphic__status-label--rejected",
          icon: <span className="live-dot" style={{ background: "var(--red-600)" }} />,
        }
      case "idle":
      default:
        return {
          text: "Ready to submit",
          className: "",
          icon: null,
        }
    }
  }

  const badge = getStatusBadge()

  return (
    <div
      className="payment-graphic"
      role="region"
      aria-label="Payment transfer flow visualizer"
    >
      <div className="payment-graphic__nodes">
        {/* Source Node */}
        <div className="payment-graphic__node">
          <div className="payment-graphic__node-icon">
            <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
              <rect width="20" height="14" x="2" y="5" rx="2" />
              <line x1="2" x2="22" y1="10" y2="10" />
            </svg>
          </div>
          <div>
            <small>Source</small>
            <b title={sourceName}>{sourceName}</b>
          </div>
        </div>

        {/* Center Track & Connector */}
        <div className="payment-graphic__connector">
          <span className="payment-graphic__amount-pill">
            {amountFormatted || "0.00 USD"}
          </span>
          <div
            className={`payment-graphic__track payment-graphic__track--${state}`}
            role={state === "submitting" || state === "uncertain" ? "progressbar" : undefined}
            aria-label={state === "submitting" || state === "uncertain" ? badge.text : undefined}
            aria-hidden={state !== "submitting" && state !== "uncertain" ? true : undefined}
          />
          <span role="status" className={`payment-graphic__status-label ${badge.className}`}>
            {badge.icon}
            {badge.text}
          </span>
        </div>

        {/* Destination Node */}
        <div className="payment-graphic__node">
          <div className="payment-graphic__node-icon">
            <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
              <path d="M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2" />
              <circle cx="12" cy="7" r="4" />
            </svg>
          </div>
          <div>
            <small>Destination</small>
            <b title={destinationName}>{destinationName}</b>
          </div>
        </div>
      </div>

      {receiptId && (state === "completed" || state === "unavailable_risk") && (
        <div style={{ fontSize: "0.78rem", color: "var(--plum-600)", textAlign: "center", fontVariantNumeric: "tabular-nums" }}>
          Authoritative transfer ID: <code>{receiptId}</code>
        </div>
      )}
    </div>
  )
}
