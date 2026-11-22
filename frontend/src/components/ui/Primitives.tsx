import { useRef, type ReactNode } from "react"
import type { AccountId } from "../../services/bankingApi"

export type Page = "home" | "dashboard" | "architecture" | "faq"
export type DashboardView =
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

export const GITHUB_REPOSITORY = "https://github.com/ChanduEsukula/ledgerforge"

export const formatCurrencyUsd = (v: number) =>
  new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" }).format(v)

export const formatUnits = (value: number) =>
  new Intl.NumberFormat("en-US", { maximumFractionDigits: 2 }).format(value)

export const accountName = (id: AccountId | null) =>
  id === "checking"
    ? "Demo Checking"
    : id === "savings"
      ? "Demo Savings"
      : "External demo source"

export function Icon({ name, size = 20 }: { name: string; size?: number }) {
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
    <svg aria-hidden="true" className="icon" fill="none" height={size} viewBox="0 0 24 24" width={size}>
      {paths[name] ?? paths.spark}
    </svg>
  )
}

export function NavDisclosure({ label, children, active = false }: { label: string; children: ReactNode; active?: boolean }) {
  const ref = useRef<HTMLDetailsElement>(null)
  return (
    <details
      className={`nav-disclosure ${active ? "active" : ""}`}
      ref={ref}
      onBlur={(event) => {
        if (!event.currentTarget.contains(event.relatedTarget as Node)) event.currentTarget.removeAttribute("open")
      }}
      onKeyDown={(event) => {
        if (event.key === "Escape") {
          event.preventDefault()
          ref.current?.removeAttribute("open")
          ref.current?.querySelector("summary")?.focus()
        }
      }}
    >
      <summary>
        {label}
        <span aria-hidden="true">⌄</span>
      </summary>
      <div
        className="nav-disclosure__panel"
        onClick={(event) => {
          if ((event.target as HTMLElement).closest("button, a")) {
            ref.current?.removeAttribute("open")
            ref.current?.querySelector("summary")?.focus()
          }
        }}
      >
        {children}
      </div>
    </details>
  )
}

export function Brand({ inverse = false }: { inverse?: boolean }) {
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

export function Button({
  children,
  onClick,
  variant = "primary",
  type = "button",
  disabled = false,
  icon,
}: {
  children: ReactNode
  onClick?: () => void
  variant?: "primary" | "secondary" | "light"
  type?: "button" | "submit"
  disabled?: boolean
  icon?: string
}) {
  return (
    <button
      className={`button button--${variant}`}
      disabled={disabled}
      onClick={onClick}
      type={type}
    >
      <span>{children}</span>
      {icon && <Icon name={icon} size={17} />}
    </button>
  )
}

export function SessionTimer({ seconds, onReset }: { seconds: number; onReset: () => void }) {
  const minutes = Math.floor(seconds / 60).toString().padStart(2, "0")
  const remainder = (seconds % 60).toString().padStart(2, "0")
  return (
    <div className={`session-timer ${seconds < 120 ? "session-timer--warning" : ""}`}>
      <span className="live-dot" />
      <span>Demo session</span>
      <b>
        {minutes}:{remainder}
      </b>
      {seconds < 120 && seconds > 0 && (
        <button aria-label="Reset expiring demo session" onClick={onReset}>
          Start Fresh
        </button>
      )}
    </div>
  )
}

export function Field({
  label,
  hint,
  children,
  htmlFor,
}: {
  label: string
  hint?: string
  children: ReactNode
  htmlFor?: string
}) {
  return (
    <label className="field" htmlFor={htmlFor}>
      <span>{label}</span>
      {children}
      {hint && <small>{hint}</small>}
    </label>
  )
}
