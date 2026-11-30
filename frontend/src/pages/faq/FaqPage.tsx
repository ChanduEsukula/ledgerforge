import { useState } from "react"
import { Brand, Button, GITHUB_REPOSITORY, Icon, type Page } from "../../components/ui/Primitives"
import styles from "./FaqPage.module.css"

interface FaqItem {
  category: string
  question: string
  answer: string
}

const FAQ_CATEGORIES = [
  "All",
  "Banking Simulation",
  "Fraud Detection",
  "Deep Learning",
  "Distributed Systems",
  "Data Privacy",
  "Technology Stack",
  "Project Limitations",
] as const

const FAQ_ITEMS: FaqItem[] = [
  {
    category: "Banking Simulation",
    question: "Is real money or any live banking network involved?",
    answer:
      "No. LedgerForge is a non-commercial graduate engineering portfolio operating strictly with fictional USD units inside isolated 15-minute demo sessions.",
  },
  {
    category: "Banking Simulation",
    question: "How is double-entry accounting enforced?",
    answer:
      "Every deposit and transfer writes balanced debit and credit journal postings in minor units inside a single PostgreSQL ACID transaction with row-level account locking, guaranteeing Sum(Debits) == Sum(Credits).",
  },
  {
    category: "Fraud Detection",
    question: "Does a high fraud risk score block or reverse a payment?",
    answer:
      "Never. All ML predictions are strictly read-only and advisory. Financial postings commit independently and fail open if the ML service is unavailable.",
  },
  {
    category: "Fraud Detection",
    question: "What dataset and model power fraud scoring?",
    answer:
      "A Platt-calibrated HistGradientBoosting classifier trained on chronological splits of the pinned open-source CardSim synthetic transaction stream (seed 42, 8,856 transactions, held-out test N=1,330, PR-AUC 0.544, ROC-AUC 0.994), accompanied by live SHAP TreeExplainer attributions.",
  },
  {
    category: "Deep Learning",
    question: "How does the PyTorch autoencoder compare to Isolation Forest?",
    answer:
      "The 7-layer PyTorch Tabular Autoencoder (5->16->4->16->5, 569 weights) is trained solely on legitimate transactions and flags high MSE reconstruction error. On our held-out test set, Isolation Forest achieved slightly higher ROC-AUC (0.938 vs. 0.920), illustrating honest empirical trade-offs on low-dimensional tabular data.",
  },
  {
    category: "Distributed Systems",
    question: "How does LedgerForge handle lost responses and duplicate deliveries?",
    answer:
      "Clients retain an Idempotency-Key in memory to reconcile uncertain writes without double posting. On the backend, transactional outbox rows use FOR UPDATE SKIP LOCKED lease fencing, and consumers enforce composite primary-key deduplication in a durable inbox.",
  },
  {
    category: "Data Privacy",
    question: "Are session tokens or personal data stored in browser storage?",
    answer:
      "No. Demo session tokens and pending idempotency keys live strictly in JavaScript memory (zero localStorage or sessionStorage writes) and expire automatically.",
  },
  {
    category: "Technology Stack",
    question: "What technologies power LedgerForge Intelligence?",
    answer:
      ".NET 10 (ASP.NET Core), PostgreSQL, RabbitMQ, Python FastAPI (scikit-learn, PyTorch, SHAP), React 19 + TypeScript, Three.js / React Three Fiber, Motion for React, Apache ECharts, and Playwright.",
  },
  {
    category: "Project Limitations",
    question: "Is the application currently deployed to Azure?",
    answer:
      "No. Azure Container Apps and PostgreSQL Flexible Server Bicep templates are authored and verified offline, while maintaining strict $0.00 cloud spending until explicitly authorized.",
  },
]

export function FaqPage({ navigate }: { navigate: (p: Page) => void }) {
  const [selectedCategory, setSelectedCategory] = useState<string>("All")
  const [openIndex, setOpenIndex] = useState<number | null>(0)

  const filtered =
    selectedCategory === "All"
      ? FAQ_ITEMS
      : FAQ_ITEMS.filter((item) => item.category === selectedCategory)

  return (
    <div className={styles.faqPage}>
      <header className="marketing-nav" style={{ width: "min(1160px, calc(100% - 3rem))", marginInline: "auto" }}>
        <Brand />
        <nav aria-label="FAQ navigation">
          <button onClick={() => navigate("home")}>Overview</button>
          <button onClick={() => navigate("architecture")}>Architecture</button>
          <button onClick={() => navigate("dashboard")}>Demo</button>
        </nav>
        <Button onClick={() => navigate("dashboard")} variant="secondary">
          Open demo <Icon name="arrow" size={17} />
        </Button>
      </header>

      <main id="main-content" tabIndex={-1} className={styles.faqMain}>
        <span className="kicker">TRANSPARENT ENGINEERING DISCLOSURES</span>
        <h1 className={styles.faqTitle}>Frequently Asked Questions</h1>
        <p className={styles.faqSubtitle}>
          Accurate technical answers covering banking simulation boundaries, ML/DL models, distributed systems guarantees, and privacy.
        </p>

        <div className="model-tabs-bar" role="tablist" aria-label="FAQ categories">
          {FAQ_CATEGORIES.map((cat) => (
            <button
              key={cat}
              type="button"
              role="tab"
              aria-selected={selectedCategory === cat}
              className={`model-tab-btn ${selectedCategory === cat ? "active" : ""}`}
              onClick={() => {
                setSelectedCategory(cat)
                setOpenIndex(0)
              }}
            >
              {cat}
            </button>
          ))}
        </div>

        <div className={styles.accordionList}>
          {filtered.map((item, idx) => {
            const isOpen = openIndex === idx
            return (
              <div key={item.question} className={styles.accordionItem}>
                <button
                  type="button"
                  className={styles.accordionTrigger}
                  aria-expanded={isOpen}
                  onClick={() => setOpenIndex(isOpen ? null : idx)}
                >
                  <div>
                    <span className={styles.catBadge}>{item.category}</span>
                    <h3>{item.question}</h3>
                  </div>
                  <span aria-hidden="true" className={styles.chevron}>
                    {isOpen ? "−" : "+"}
                  </span>
                </button>
                {isOpen && (
                  <div className={styles.accordionPanel} role="region" aria-label={item.question}>
                    <p>{item.answer}</p>
                  </div>
                )}
              </div>
            )
          })}
        </div>
      </main>

      <footer style={{ width: "min(1160px, calc(100% - 3rem))", marginInline: "auto", padding: "2rem 0", display: "flex", justifyContent: "space-between", alignItems: "center", flexWrap: "wrap", gap: "1rem", borderTop: "1px solid rgba(148,163,184,0.16)" }}>
        <Brand />
        <p style={{ color: "#94a3b8", fontSize: "0.85rem" }}>Built by Chandu Esukula · Graduate portfolio</p>
        <a href={GITHUB_REPOSITORY} rel="noreferrer" target="_blank" style={{ color: "#38bdf8" }}>
          <Icon name="github" size={18} /> View on GitHub ↗
        </a>
      </footer>
    </div>
  )
}
