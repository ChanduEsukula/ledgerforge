import { useState } from "react"

interface FaqItem {
  id: string
  question: string
  answer: string
  details?: string
}

const FAQ_ITEMS: FaqItem[] = [
  {
    id: "real-money",
    question: "Is real money involved?",
    answer:
      "No. LedgerForge is strictly a non-commercial graduate portfolio project operating with fictional USD units in an isolated sandbox. No real bank accounts, cards, or funds are connected or at risk.",
  },
  {
    id: "problem-demonstrated",
    question: "What problem does LedgerForge demonstrate?",
    answer:
      "LedgerForge demonstrates reliable, auditable payments in distributed systems. It showcases balanced double-entry ledger bookkeeping, transactional outbox pattern with lease fencing, durable inbox deduplication, authoritative idempotency, and fail-open advisory fraud-risk scoring.",
    details:
      "Financial invariants: total debits equal total credits for every transfer, account balances cannot be overdrawn, and background worker failures never corrupt or double-apply financial state.",
  },
  {
    id: "lost-response",
    question: "What happens if a payment response is lost?",
    answer:
      "The client retains the exact original Idempotency-Key and calls the authoritative reconciliation endpoint GET /api/v1/risk/simulated-card-transactions/reconcile. The server resolves the committed record from PostgreSQL without double-debiting.",
    details:
      "Replaying the identical request returns the original transfer outcome. Submitting a conflicting payload with the same key returns HTTP 409 Conflict with zero extra financial effect.",
  },
  {
    id: "risk-blocking",
    question: "Does a high risk score block the payment?",
    answer:
      "No. Risk assessment in LedgerForge is strictly advisory and fails open. Payments commit to the double-entry ledger first; the in-process CPU model then evaluates the advisory assessment.",
    details:
      "Even if a transaction receives a High Risk rating or the advisory assessment is unavailable, the payment settles as Completed. The advisory verdict recommends manual review rather than blocking user funds.",
  },
  {
    id: "assistant-llm",
    question: "Is the assistant always using an LLM?",
    answer:
      "No. Transaction assessment explanations have a deterministic fallback. Admin investigation evidence also has a separate model-independent endpoint. The general Money Assistant can be disabled or unavailable; it does not automatically become a local chatbot.",
    details:
      "The interface displays an explicit Explanation Provenance badge distinguishing 'Live Agentic LLM (N turns · M calls)' from 'Deterministic Evidence Synthesis (0 LLM turns · 1 tool call)'.",
  },
  {
    id: "session-expiry",
    question: "What happens when the demo session expires or the page reloads?",
    answer:
      "Demo sessions have a 15-minute lifetime and a server-enforced attempt budget. Tokens and pending request keys live only in the browser tab. When the countdown reaches zero or the page is refreshed, in-memory tokens clear and clicking 'Start Fresh' provisions a clean isolated session with $1,000 baseline funds.",
  },
  {
    id: "azure-deployment",
    question: "Is the application deployed to Azure?",
    answer:
      "No. LedgerForge runs locally. Azure Bicep is an undeployed engineering design; the compiler is unavailable, so the templates remain uncompiled. No subscription or Azure runtime has been verified.",
    details:
      "The project follows a strict zero-cloud-spend policy. Offline consistency checks and local Docker tests are not Azure validation.",
  },
]

export function FaqSection() {
  const [expandedId, setExpandedId] = useState<string | null>(FAQ_ITEMS[0].id)

  const toggle = (id: string) => {
    setExpandedId((current) => (current === id ? null : id))
  }

  return (
    <section className="faq-section" aria-labelledby="faq">
      <div className="faq-header">
        <span className="kicker">FREQUENTLY ASKED QUESTIONS</span>
        <h2 id="faq">Engineering &amp; System Disclosures</h2>
        <p>
          Authoritative answers based on verified repository implementation and
          documented boundaries.
        </p>
      </div>

      <div className="faq-list" role="region" aria-label="Questions and answers">
        {FAQ_ITEMS.map((item) => {
          const isExpanded = expandedId === item.id
          return (
            <div
              key={item.id}
              className={`faq-item ${isExpanded ? "faq-item--expanded" : ""}`}
            >
              <button
                type="button"
                className="faq-trigger"
                onClick={() => toggle(item.id)}
                aria-expanded={isExpanded}
                aria-controls={`faq-answer-${item.id}`}
                id={`faq-trigger-${item.id}`}
              >
                <span>{item.question}</span>
                <span className="faq-trigger__icon" aria-hidden="true">
                  <svg
                    width="14"
                    height="14"
                    viewBox="0 0 24 24"
                    fill="none"
                    stroke="currentColor"
                    strokeWidth="2.5"
                    strokeLinecap="round"
                    strokeLinejoin="round"
                  >
                    <polyline points="6 9 12 15 18 9" />
                  </svg>
                </span>
              </button>
              {isExpanded && (
                <div
                  id={`faq-answer-${item.id}`}
                  role="region"
                  aria-labelledby={`faq-trigger-${item.id}`}
                  className="faq-answer"
                >
                  <p>{item.answer}</p>
                  {item.details && <p style={{ fontSize: "0.85rem", color: "var(--plum-500)" }}>{item.details}</p>}
                </div>
              )}
            </div>
          )
        })}
      </div>
    </section>
  )
}
