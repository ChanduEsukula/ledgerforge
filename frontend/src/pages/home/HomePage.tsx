import { lazy, Suspense } from "react"
import { Brand, Button, GITHUB_REPOSITORY, Icon, type Page } from "../../components/ui/Primitives"
import { MagneticWrap, RevealSection } from "../../motion/MotionPrimitives"
import evaluationArtifacts from "../../data/evaluationArtifacts.json"
import styles from "./HomePage.module.css"

const HeroScene3D = lazy(() => import("../../components/three/HeroScene3D"))
const primaryHgb = evaluationArtifacts.supervisedModels.find((m) => m.key === "hist_gradient_boosting")
const aeModel = evaluationArtifacts.unsupervisedAnomalyModels.find((m) => m.key === "autoencoder")
const isoModel = evaluationArtifacts.unsupervisedAnomalyModels.find((m) => m.key === "isolation_forest")

function HeroFallbackSvg() {
  return (
    <div className="hero-3d-fallback">
      <svg viewBox="0 0 440 280" width="100%" height="100%" aria-hidden="true">
        <defs>
          <linearGradient id="lfCardFallback" x1="0%" y1="0%" x2="100%" y2="100%">
            <stop offset="0%" stopColor="#1e2433" stopOpacity="0.96" />
            <stop offset="55%" stopColor="#121620" stopOpacity="0.98" />
            <stop offset="100%" stopColor="#0d131a" stopOpacity="0.96" />
          </linearGradient>
        </defs>
        <path d="M 32 195 Q 140 50, 235 120 T 408 110" fill="none" stroke="#2dd4a3" strokeWidth="1.6" opacity="0.5" />
        <rect x="92" y="54" width="256" height="162" rx="16" fill="url(#lfCardFallback)" stroke="#94a3b8" strokeOpacity="0.32" strokeWidth="1.2" />
        <rect x="118" y="88" width="38" height="28" rx="5" fill="#cbd5e1" fillOpacity="0.72" />
        <rect x="118" y="152" width="128" height="6" rx="3" fill="#cbd5e1" fillOpacity="0.45" />
        <circle cx="32" cy="195" r="5" fill="#2dd4a3" />
        <circle cx="408" cy="110" r="6" fill="#e2e8f0" />
      </svg>
    </div>
  )
}

export function HomePage({ navigate }: { navigate: (p: Page) => void }) {
  const scrollToSection = (id: string) => {
    const section = document.getElementById(id)
    const reducedMotion = window.matchMedia?.("(prefers-reduced-motion: reduce)").matches
    section?.scrollIntoView({ behavior: reducedMotion ? "auto" : "smooth", block: "start" })
    section?.focus({ preventScroll: true })
  }

  return (
    <div className={`landing ${styles.homeShell}`}>
      <header className="marketing-nav">
        <Brand />
        <nav aria-label="Main navigation">
          <button onClick={() => scrollToSection("about")}>About</button>
          <button onClick={() => navigate("architecture")}>Architecture</button>
          <button onClick={() => scrollToSection("stack")}>Technology</button>
        </nav>
        <Button onClick={() => navigate("dashboard")} variant="secondary">
          Open demo <Icon name="arrow" size={17} />
        </Button>
      </header>

      <main id="main-content" tabIndex={-1}>
        <section className="hero" aria-labelledby="landing-title">
          <div className="hero__content">
            <span className="kicker">A GRADUATE ENGINEERING PORTFOLIO</span>
            <h1 id="landing-title">
              Move money.<br />
              <span>Explore reliability.</span>
            </h1>
            <p>
              Follow a fictional payment from account to ledger, explore fraud models and anomaly detection, and explore how distributed systems recover from uncertain outcomes.
            </p>
            <div className="hero__actions">
              <MagneticWrap>
                <Button icon="arrow" onClick={() => navigate("dashboard")}>
                  Launch Interactive Demo
                </Button>
              </MagneticWrap>
              <Button onClick={() => navigate("architecture")} variant="secondary">
                Explore Architecture
              </Button>
            </div>
            <div className="safety-note">
              <Icon name="shield" size={16} /> Educational simulation. No real money.
            </div>
          </div>

          <figure className="landing-payment">
            <div className="landing-payment__art" aria-hidden="true">
              <div className="landing-payment__glass">
                <div className="landing-payment__heading">
                  <Icon name="transfer" size={20} />
                  <span>LedgerForge 3D Transaction Core</span>
                  <Icon name="shield" size={20} />
                </div>
                <Suspense fallback={<HeroFallbackSvg />}>
                  <HeroScene3D />
                </Suspense>
                <div className="landing-payment__foot">
                  <Icon name="layers" size={18} />
                  <span>Double-entry ledger · Advisory ML · Outbox reliability</span>
                </div>
              </div>
            </div>
            <figcaption>Decorative payment illustration · not live activity</figcaption>
          </figure>
        </section>

        <section className="landing-stack" id="stack" tabIndex={-1} aria-labelledby="landing-stack-title">
          <h2 id="landing-stack-title">Built with</h2>
          <ul>
            {["C# / .NET 10", "PostgreSQL", "RabbitMQ", "Docker", "React + TypeScript"].map((item) => (
              <li key={item}>{item}</li>
            ))}
          </ul>
        </section>

        <RevealSection className="landing-about" id="about" tabIndex={-1} aria-labelledby="landing-about-title">
          <div className="landing-section-heading">
            <span className="kicker">INSIDE THE DEMO</span>
            <h2 id="landing-about-title">
              A small sandbox.<br />Real engineering questions.
            </h2>
            <p>
              Two accounts. A 15-minute session. No signup. Real PostgreSQL double-entry accounting with optional local Python ML inference.
            </p>
          </div>
          <div className="landing-steps">
            {[
              ["01", "transfer", "Move fictional funds", "Use isolated accounts to try a simulated deposit, transfer or card payment with exact idempotency."],
              ["02", "database", "Inspect the ledger", "Compare account activity with balanced double-entry journal postings and server-confirmed receipts."],
              ["03", "shield", "Explore recovery", "See how an original request key resolves uncertainty without posting a second payment."],
            ].map(([number, icon, title, text]) => (
              <article key={number}>
                <div className="landing-steps__label">
                  <span>{number}</span>
                  <Icon name={icon} size={22} />
                </div>
                <h3>{title}</h3>
                <p>{text}</p>
              </article>
            ))}
          </div>
          <div className="landing-boundary">
            <Icon name="code" size={20} />
            <p>Independent, non-commercial student project. Fictional funds only; no connection to real bank accounts.</p>
          </div>
        </RevealSection>

        <RevealSection className="landing-showcase" aria-labelledby="landing-capabilities-title">
          <div className="landing-section-heading">
            <span className="kicker">INTELLIGENCE &amp; DISTRIBUTED SYSTEMS</span>
            <h2 id="landing-capabilities-title">
              Real ML models.<br />Zero-compromise ledger safety.
            </h2>
            <p>Every intelligence capability is strictly read-only and fail-open—advisory probabilities never block or mutate double-entry postings.</p>
          </div>
          <div className="showcase-grid">
            <article className="showcase-card">
              <span className="showcase-card__tag showcase-card__tag--violet">Supervised Fraud AI</span>
              <h3>CardSim Gradient Boosting &amp; SHAP</h3>
              <p>Platt-calibrated HistGradientBoosting trained on chronological synthetic card streams with interactive 3D feature exploration. Live inference and SHAP require the local ML service.</p>
              <div className="showcase-metrics">
                <span className="showcase-metric-pill">PR-AUC <strong>{primaryHgb?.prAuc.toFixed(3) ?? "0.754"}</strong></span>
                <span className="showcase-metric-pill">ROC-AUC <strong>{primaryHgb?.rocAuc.toFixed(3) ?? "0.995"}</strong></span>
                <span className="showcase-metric-pill">Test Split <strong>N={evaluationArtifacts.metadata.splits.testSamples}</strong></span>
              </div>
            </article>
            <article className="showcase-card">
              <span className="showcase-card__tag">Deep Learning Anomaly</span>
              <h3>PyTorch Tabular Autoencoder vs. Isolation Forest</h3>
              <p>7-layer bottleneck autoencoder trained exclusively on legitimate transactions, empirically benchmarked against tree partitioning with explicitly labeled reconstruction illustrations.</p>
              <div className="showcase-metrics">
                <span className="showcase-metric-pill">Autoencoder ROC <strong>{aeModel?.rocAuc.toFixed(3) ?? "0.925"}</strong></span>
                <span className="showcase-metric-pill">IsoForest ROC <strong>{isoModel?.rocAuc.toFixed(3) ?? "0.968"}</strong></span>
                <span className="showcase-metric-pill">Parameters <strong>569</strong></span>
              </div>
            </article>
            <article className="showcase-card">
              <span className="showcase-card__tag">Distributed Reliability</span>
              <h3>Outbox Lease Fencing &amp; Durable Inbox</h3>
              <p>PostgreSQL transactional outbox with SKIP LOCKED lease fencing, RabbitMQ publication retries, and idempotent inbox deduplication that absorbs duplicate broker deliveries.</p>
              <div className="showcase-metrics">
                <span className="showcase-metric-pill">Trial Balance <strong>Δ $0.00</strong></span>
                <span className="showcase-metric-pill">Fail-Open <strong>HTTP 201</strong></span>
                <span className="showcase-metric-pill">Checks <strong>Regression-tested</strong></span>
              </div>
            </article>
            <article className="showcase-card">
              <span className="showcase-card__tag showcase-card__tag--emerald">Living Architecture</span>
              <h3>Interactive System Topology</h3>
              <p>Inspect every boundary from React SPA and .NET 10 Minimal API to PostgreSQL Event Store, RabbitMQ broker, background workers, and FastAPI ML inference.</p>
              <div className="showcase-metrics">
                <span className="showcase-metric-pill">Layers <strong>9 Components</strong></span>
                <span className="showcase-metric-pill">Auth <strong>X-API-Key + JWT</strong></span>
              </div>
            </article>
          </div>
        </RevealSection>

        <section className="landing-final-cta" aria-label="Launch interactive demo">
          <div>
            <h2>Ready to inspect the live system?</h2>
            <p>Launch a disposable 15-minute sandbox with isolated fictional accounts, model artifacts, and conceptual failure walkthroughs. Live predictions require the local ML service.</p>
          </div>
          <div className="landing-final-cta__actions">
            <Button icon="arrow" onClick={() => navigate("dashboard")}>Start Sandbox Session</Button>
            <Button variant="secondary" onClick={() => navigate("faq")}>Read Engineering FAQ</Button>
          </div>
        </section>
      </main>
      <footer>
        <Brand />
        <p>Built by Chandu Esukula · Graduate portfolio</p>
        <a href={GITHUB_REPOSITORY} rel="noreferrer" target="_blank">
          <Icon name="github" size={18} /> View on GitHub <span className="sr-only">(opens in a new tab)</span>
          <span aria-hidden="true">↗</span>
        </a>
      </footer>
    </div>
  )
}
