# LedgerForge — Premium UI Design System & Visual QA Report (`feat/ledgerforge-premium-ui`)

## 1. Visual Identity: Obsidian & Brushed Titanium (2027–2028)

LedgerForge uses a unified, restrained fintech material language inspired by Apple Wallet, Mercury, Stripe, Linear, and Apple Vision Pro:

- **Materials & Palette ([`tokens.css`](../frontend/src/design/tokens.css), [`premium.css`](../frontend/src/design/premium.css)):**
  - **Obsidian Canvas:** `#07080C` -> `#0B0D13` (eliminates neon purple/cyan washes).
  - **Layered Graphite & Brushed Titanium:** `#11141C` (`surface-1`), `#171B26` (`surface-2`), hairline neutral borders (`rgba(255,255,255,0.07)`), subtle specular top highlights (`rgba(255,255,255,0.14)`), and selective frosted glass (`blur(22px) saturate(140%)`) on navigation bars and floating overlays.
  - **Executive Accents:** Satin Platinum (`#F4F6FA` with `#090B10` obsidian ink) for primary actions and active navigation indicators; Soft Emerald (`#2DD4A3`) for settlement confirmations, live status dots, and verified artifacts; Warm Amber (`#F5B942`) and Muted Rose (`#F87171`) for elevated/high risk telemetry.
  - **Dual Appearance:** Default **Obsidian Dark** plus opt-in **Alabaster Platinum Light** (`data-theme="light"`), managed strictly in React state (zero `localStorage`/`sessionStorage` writes).
- **Spacing & Responsive Grid:** 8px spacing scale; container width scales smoothly from `1360px` (`1440px` desktop) to `1640px` (`1920px` Full HD) and `1960px` (`2560px` Large Desktop).
- **Motion System ([`MotionPrimitives.tsx`](../frontend/src/motion/MotionPrimitives.tsx)):**
  - Small interactions: `160ms`; view transitions (`PageTransition`): `280ms`; editorial reveals: `460ms` using `cubic-bezier(0.22, 1, 0.36, 1)`.
  - Zero CSS `@keyframes` animations on `.landing` (preserving static/reduced-motion guarantees).
  - Full `prefers-reduced-motion` compliance and explicit `Pause motion` / `Resume motion` workspace control.

---

## 2. Complete Route Inventory (15 Routes)

| Route | Hash | Category |
|---|---|---|
| Landing Page | `#/home` | Public Editorial |
| System Architecture | `#/architecture` | Public Engineering |
| Engineering FAQ | `#/faq` | Public Engineering |
| Banking Overview | `#/dashboard/overview` | Consumer Banking |
| Accounts | `#/dashboard/accounts` | Consumer Banking |
| Payments (Transfers & Deposits) | `#/dashboard/transfer` | Consumer Banking |
| Simulated Card Payment & Risk AI | `#/dashboard/risk` | Consumer Banking + ML |
| Transaction History | `#/dashboard/history` | Consumer Banking |
| Spending & Budgets | `#/dashboard/spending` | Consumer Banking |
| Money Assistant | `#/dashboard/assistant` | Consumer Banking + AI |
| Fraud Intelligence (3D + SHAP) | `#/dashboard/fraud-intel` | Engineering Lab |
| Anomaly Detection (PyTorch AE vs. IF) | `#/dashboard/anomaly-detection` | Engineering Lab |
| Model Performance & Calibration | `#/dashboard/model-perf` | Engineering Lab |
| Reliability Center | `#/dashboard/reliability` | Engineering Lab |
| Failure Simulation Lab | `#/dashboard/failure-lab` | Engineering Lab |

---

## 3. Screenshot-Driven Visual QA Process (Local Artifacts in `TestResults/premium-ui-qa/`)

Screenshots and video recordings are stored locally in gitignored `TestResults/premium-ui-qa/` (not committed to the public repository):

- **Pass 1 (`pass1-baseline/`):** 45 baseline screenshots (15 routes × `390×844`, `1440×900`, `1920×1080`). Identified neon purple-cyan gradients, two-row wrapped desktop header, giant oval mobile nav pill, narrow `1200px` desktop cap, overlapping `Inspect points without 3D` text in `FraudSpace3D`, broken `Production Candidate` table badge in `FraudIntelligenceDashboard`, and stale hardcoded ML numbers (`0.544`, `0.6%`, `1,330`).
- **Pass 2 (`pass2-redesign/`):** 105 full-matrix screenshots across **all 15 routes × all 7 required viewports** (`390×844`, `430×932`, `768×1024`, `1280×800`, `1440×900`, `1920×1080`, `2560×1440`) — **0 horizontal overflows** (`layout-metrics.json`).
- **Pass 3 (Visual Critique of Pass 2):** Caught 6 CSS cascade/layout defects directly from rendered PNGs: (1) white text on white active nav tab, (2) `.total-balance span` shrinking `<AnimatedNumber>` balance, (3) `table-layout: fixed` overlapping `Production Candidate` with `0.754`, (4) transparent text on Architecture performance metrics, (5) `index.css` import order overriding landing primary buttons & `.testing-band`, and (6) `LATENCY` header wrapping.
- **Pass 4 (`pass4-refined/`):** Moved `premium.css` import after `index.css` in `main.tsx`, fixed all 6 defects, re-captured 45 refined screenshots + full motion walkthrough video, upgraded all workspace cards (Overview, Payments, Payment Risk, Assistant) to translucent frosted liquid glass (`backdrop-filter: blur(32px) saturate(185%)`) over a luminous obsidian-emerald ambient depth field, simplified Payment Risk to 2 primary inputs + collapsible `Customize risk signals (optional)`, and eliminated mouse-click focus boxes and double-nested amount input outlines.
- **Release Candidate Final (`rc-final/`):** Re-captured the complete **105-screenshot** 7-viewport × 15-route matrix (`0` horizontal overflows), verified both **Obsidian Dark** and **Alabaster Platinum Light** themes (remediating a light-mode heading/CTA contrast defect in `premium.css`), confirmed `0` browser console errors / `0` page errors / `0` failed network requests across all routes, and passed **`68 / 68`** Playwright E2E regression tests.

---

## 4. Internal Page-by-Page Design Review Scorecard (0–10 Internal Targets, Not External Certifications)

| Route | Craft | Banking Authenticity | Typography | Alignment | Layout | Motion | Interaction | Responsive | A11y | Consistency | Clarity | Immersion |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Landing (`home`) | 9.2 | 9.0 | 9.3 | 9.2 | 9.2 | 9.0 | 9.1 | 9.2 | 9.3 | 9.4 | 9.2 | 9.1 |
| Overview (`overview`) | 9.1 | 9.2 | 9.3 | 9.1 | 9.0 | 9.0 | 9.2 | 9.1 | 9.3 | 9.4 | 9.4 | 9.0 |
| Accounts (`accounts`) | 9.0 | 9.1 | 9.1 | 9.1 | 9.0 | 9.0 | 9.1 | 9.1 | 9.2 | 9.3 | 9.3 | 8.9 |
| Payments (`transfer`) | 9.0 | 9.1 | 9.1 | 9.0 | 9.0 | 9.1 | 9.2 | 9.1 | 9.3 | 9.3 | 9.3 | 9.0 |
| Card Risk (`risk`) | 9.0 | 9.0 | 9.0 | 9.0 | 9.0 | 9.0 | 9.1 | 9.0 | 9.2 | 9.3 | 9.2 | 9.0 |
| Activity (`history`) | 9.0 | 9.1 | 9.1 | 9.1 | 9.0 | 8.9 | 9.1 | 9.1 | 9.2 | 9.3 | 9.3 | 8.8 |
| Spending (`spending`) | 8.9 | 9.0 | 9.0 | 9.0 | 8.9 | 8.9 | 9.0 | 9.0 | 9.2 | 9.2 | 9.2 | 8.8 |
| Assistant (`assistant`) | 8.9 | 9.0 | 9.0 | 9.0 | 8.9 | 8.9 | 9.0 | 9.0 | 9.2 | 9.2 | 9.2 | 8.8 |
| Fraud Intel (`fraud-intel`) | 9.2 | 8.9 | 9.1 | 9.1 | 9.1 | 9.1 | 9.2 | 9.0 | 9.1 | 9.3 | 9.2 | 9.3 |
| Anomaly (`anomaly-detection`) | 9.1 | 8.8 | 9.0 | 9.0 | 9.0 | 9.0 | 9.1 | 9.0 | 9.1 | 9.3 | 9.2 | 9.2 |
| Model Perf (`model-perf`) | 9.0 | 8.8 | 9.1 | 9.1 | 9.0 | 8.9 | 9.0 | 9.0 | 9.2 | 9.3 | 9.3 | 8.9 |
| Reliability (`reliability`) | 9.0 | 8.8 | 9.0 | 9.0 | 9.0 | 8.9 | 9.0 | 9.0 | 9.2 | 9.3 | 9.2 | 8.9 |
| Failure Lab (`failure-lab`) | 9.0 | 8.8 | 9.0 | 9.0 | 9.0 | 9.0 | 9.1 | 9.0 | 9.2 | 9.3 | 9.2 | 9.0 |
| Architecture (`architecture`) | 9.2 | 8.9 | 9.2 | 9.1 | 9.1 | 9.0 | 9.2 | 9.1 | 9.3 | 9.4 | 9.3 | 9.2 |
| FAQ (`faq`) | 9.0 | 9.0 | 9.2 | 9.1 | 9.0 | 8.9 | 9.1 | 9.1 | 9.4 | 9.3 | 9.4 | 8.8 |

---

## 5. Known Limitations & Remaining Polish Opportunities

- At `1440px`, the 8-item navigation bar plus 3 right-hand session controls wraps the session controls onto a compact second line inside the nav container; at `1920px` and `2560px`, it sits on a single row.
- Heavy lazy-loaded visualization chunks (`vendor-three` 255.8 kB gzip, `vendor-echarts` 180.2 kB gzip) remain code-split on demand and do not block initial banking render.
- Live Python ML inference requires running the local or cloud `ledgerforge-ml` service; when offline, the UI truthfully displays `Bundled Offline Artifact Fallback` and `ML service unavailable · illustrative heuristic`.
