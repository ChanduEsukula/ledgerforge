import { type ReactNode } from "react"
import { motion, useReducedMotion } from "motion/react"

export type TransferRibbonState =
  | "idle"
  | "submitting"
  | "uncertain"
  | "completed"
  | "rejected"
  | "unavailable_risk"

interface EnergyRibbonTransferProps {
  sourceName: string
  destinationName: string
  amountFormatted: string
  state: TransferRibbonState
  statusMessage?: string
  receiptId?: string
}

/**
 * Signature Money Transfer Visualization (Phase 6)
 * Inspired by luminous cyan-to-amber braided energy ribbons between two translucent glass account nodes.
 * Strictly synchronized with real backend states:
 * - State 1 (idle): Live amount connection preview.
 * - State 2 (submitting / uncertain): Animated braided energy wave + indeterminate progressbar (no premature success).
 * - State 3 (completed / unavailable_risk): Energy resolves into destination + synchronized DEBIT & CREDIT ledger signals.
 * - State 4 (rejected): Crimson fault indicator without success animation.
 */
export function EnergyRibbonTransfer({
  sourceName,
  destinationName,
  amountFormatted,
  state,
  statusMessage,
  receiptId,
}: EnergyRibbonTransferProps) {
  const prefersReduced = useReducedMotion()
  const isConfirmed = state === "completed" || state === "unavailable_risk"
  const isInFlight = state === "submitting" || state === "uncertain"
  const hasAmount = Boolean(amountFormatted && !amountFormatted.startsWith("0.00"))

  const getStatusBadge = (): { text: string; className: string; icon: ReactNode } => {
    switch (state) {
      case "submitting":
        return {
          text: "Submitting to ledger...",
          className: "payment-graphic__status-label--submitting",
          icon: <span className="live-dot" style={{ background: "#38bdf8" }} />,
        }
      case "uncertain":
        return {
          text: "Checking payment status...",
          className: "payment-graphic__status-label--uncertain",
          icon: <span className="live-dot" style={{ background: "#fbbf24" }} />,
        }
      case "completed":
        return {
          text: "Server-confirmed commit",
          className: "payment-graphic__status-label--completed",
          icon: <span className="live-dot" style={{ background: "#34d399" }} />,
        }
      case "unavailable_risk":
        return {
          text: "Payment completed · Advisory unavailable",
          className: "payment-graphic__status-label--uncertain",
          icon: <span className="live-dot" style={{ background: "#fbbf24" }} />,
        }
      case "rejected":
        return {
          text: statusMessage || "Request rejected by ledger",
          className: "payment-graphic__status-label--rejected",
          icon: <span className="live-dot" style={{ background: "#fb7185" }} />,
        }
      case "idle":
      default:
        return {
          text: hasAmount ? "Ready to transmit" : "Ready to submit",
          className: "",
          icon: null,
        }
    }
  }

  const badge = getStatusBadge()

  return (
    <div
      className="payment-graphic energy-ribbon-stage"
      role="region"
      aria-label="Payment transfer flow visualizer"
    >
      <div className="payment-graphic__nodes">
        {/* Source Glass Node (Electric Cyan Accent) */}
        <motion.div
          className="payment-graphic__node energy-node--source"
          animate={
            prefersReduced
              ? undefined
              : {
                  scale: isInFlight ? 1.03 : hasAmount ? 1.01 : 1,
                  boxShadow: isInFlight
                    ? "0 0 28px -4px rgba(56, 189, 248, 0.55)"
                    : "0 0 18px -6px rgba(56, 189, 248, 0.25)",
                }
          }
          transition={{ type: "spring", stiffness: 280, damping: 24 }}
        >
          <div className="payment-graphic__node-icon" style={{ color: "#38bdf8" }}>
            <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
              <rect width="20" height="14" x="2" y="5" rx="2" />
              <line x1="2" x2="22" y1="10" y2="10" />
            </svg>
          </div>
          <div>
            <small>Source Account</small>
            <b title={sourceName}>{sourceName}</b>
          </div>
        </motion.div>

        {/* Center Braided Luminous Energy Ribbon */}
        <div className="payment-graphic__connector">
          <motion.span
            className="payment-graphic__amount-pill"
            animate={prefersReduced ? undefined : { scale: isConfirmed ? [1, 1.09, 1] : 1 }}
            transition={{ duration: 0.4 }}
          >
            {amountFormatted || "0.00 USD"}
          </motion.span>

          {/* Luminous Energy Wave SVG */}
          <div
            className={`payment-graphic__track payment-graphic__track--${state}`}
            role={isInFlight ? "progressbar" : undefined}
            aria-label={isInFlight ? badge.text : undefined}
            aria-hidden={!isInFlight ? true : undefined}
            style={{
              height: "34px",
              background: "transparent",
              position: "relative",
              overflow: "visible",
            }}
          >
            <svg viewBox="0 0 260 34" width="100%" height="34" preserveAspectRatio="none" aria-hidden="true">
              <defs>
                <linearGradient id="lfEnergyGrad" x1="0%" y1="0%" x2="100%" y2="0%">
                  <stop offset="0%" stopColor="#38bdf8" />
                  <stop offset="50%" stopColor="#e879f9" />
                  <stop offset="100%" stopColor={state === "rejected" ? "#fb7185" : "#fb923c"} />
                </linearGradient>
                <linearGradient id="lfConfirmGrad" x1="0%" y1="0%" x2="100%" y2="0%">
                  <stop offset="0%" stopColor="#38bdf8" />
                  <stop offset="55%" stopColor="#34d399" />
                  <stop offset="100%" stopColor="#fb923c" />
                </linearGradient>
              </defs>

              {/* Base braided sine waves */}
              <path
                d="M 4 17 Q 48 3, 92 17 T 180 17 T 256 17"
                fill="none"
                stroke={isConfirmed ? "url(#lfConfirmGrad)" : "url(#lfEnergyGrad)"}
                strokeWidth={isInFlight || isConfirmed ? 2.6 : hasAmount ? 1.8 : 1.1}
                opacity={isInFlight || isConfirmed ? 0.95 : hasAmount ? 0.65 : 0.3}
              />
              <path
                d="M 4 17 Q 48 31, 92 17 T 180 17 T 256 17"
                fill="none"
                stroke="#818cf8"
                strokeWidth={isInFlight || isConfirmed ? 1.8 : 1}
                opacity={isInFlight || isConfirmed ? 0.78 : 0.25}
              />

              {/* Animated luminous energy particles while submitting/uncertain */}
              {!prefersReduced && isInFlight && (
                <>
                  <motion.circle
                    r="4.5"
                    fill="#38bdf8"
                    initial={{ cx: 6, cy: 17 }}
                    animate={{ cx: [6, 92, 180, 254], cy: [17, 7, 27, 17] }}
                    transition={{ duration: 1.05, repeat: Infinity, ease: "easeInOut" }}
                  />
                  <motion.circle
                    r="3.5"
                    fill="#e879f9"
                    initial={{ cx: 6, cy: 17 }}
                    animate={{ cx: [6, 92, 180, 254], cy: [17, 27, 7, 17] }}
                    transition={{ duration: 1.05, delay: 0.35, repeat: Infinity, ease: "easeInOut" }}
                  />
                  <motion.circle
                    r="3.5"
                    fill="#fb923c"
                    initial={{ cx: 6, cy: 17 }}
                    animate={{ cx: [6, 92, 180, 254], cy: [17, 10, 24, 17] }}
                    transition={{ duration: 1.05, delay: 0.68, repeat: Infinity, ease: "easeInOut" }}
                  />
                </>
              )}

              {/* Resolved confirmation wave burst */}
              {!prefersReduced && isConfirmed && (
                <motion.circle
                  r="5.5"
                  fill="#34d399"
                  initial={{ cx: 10, cy: 17, opacity: 1 }}
                  animate={{ cx: 252, cy: 17, opacity: [1, 1, 0.85] }}
                  transition={{ duration: 0.55, ease: [0.22, 1, 0.36, 1] }}
                />
              )}
            </svg>
          </div>

          <span role="status" className={`payment-graphic__status-label ${badge.className}`}>
            {badge.icon}
            {badge.text}
          </span>
        </div>

        {/* Destination Glass Node (Warm Amber / Coral-Violet Accent) */}
        <motion.div
          className="payment-graphic__node energy-node--dest"
          animate={
            prefersReduced
              ? undefined
              : {
                  scale: isConfirmed ? 1.04 : 1,
                  boxShadow: isConfirmed
                    ? "0 0 32px -4px rgba(52, 211, 153, 0.55)"
                    : "0 0 18px -6px rgba(251, 146, 60, 0.28)",
                }
          }
          transition={{ type: "spring", stiffness: 260, damping: 22 }}
        >
          <div className="payment-graphic__node-icon" style={{ color: isConfirmed ? "#34d399" : "#fb923c" }}>
            <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
              <path d="M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2" />
              <circle cx="12" cy="7" r="4" />
            </svg>
          </div>
          <div>
            <small>Destination</small>
            <b title={destinationName}>{destinationName}</b>
          </div>
        </motion.div>
      </div>

      {/* Synchronized Double-Entry Ledger Signals (ONLY on backend confirmation) */}
      {isConfirmed && (
        <motion.div
          initial={prefersReduced ? false : { opacity: 0, y: 8 }}
          animate={{ opacity: 1, y: 0 }}
          transition={{ duration: 0.35 }}
          style={{
            display: "flex",
            flexWrap: "wrap",
            justifyContent: "center",
            alignItems: "center",
            gap: "0.6rem",
            marginTop: "0.65rem",
            paddingTop: "0.6rem",
            borderTop: "1px solid rgba(148, 163, 184, 0.16)",
            fontSize: "0.76rem",
          }}
        >
          <span className="pill-badge" style={{ borderColor: "rgba(56, 189, 248, 0.45)", color: "#7dd3fc" }}>
            DEBIT −{amountFormatted}
          </span>
          <span style={{ color: "#34d399", fontWeight: 700 }}>⇌ Δ $0.00 Balanced</span>
          <span className="pill-badge" style={{ borderColor: "rgba(251, 146, 60, 0.45)", color: "#fdba74" }}>
            CREDIT +{amountFormatted}
          </span>
          {receiptId && (
            <span style={{ color: "#94a3b8", fontVariantNumeric: "tabular-nums" }}>
              Ref: <code style={{ color: "#38bdf8" }}>{receiptId}</code>
            </span>
          )}
        </motion.div>
      )}
    </div>
  )
}
