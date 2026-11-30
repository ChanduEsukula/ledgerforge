# LedgerForge Intelligence — Frontend Architecture

## 1. Overview
The LedgerForge Intelligence frontend is a modular **React 19 + TypeScript + Vite** application organized by feature page boundaries. It pairs an **Obsidian-Violet Dark Glass** design language (inspired by Fluent 2 acrylic elevation and Material 3 Expressive spring motion) with lazy-loaded **Three.js / React Three Fiber** 3D visualizations, **Motion for React** choreography, and tree-shaken **Apache ECharts** analytics.

## 2. Directory Ownership & Module Boundaries

```text
frontend/src/
├── App.tsx                             # Lightweight shell (routing + MotionProvider)
├── design/
│   └── tokens.css                      # Canonical color, elevation, typography & spacing tokens
├── motion/
│   └── MotionPrimitives.tsx            # Spring presets, AnimatedNumber, RevealSection, MagneticWrap
├── services/
│   └── bankingApi.ts                   # Memory-only session tokens, idempotency, .NET & FastAPI ML clients
├── data/
│   └── evaluationArtifacts.json        # Synchronized offline ML evaluation metrics + SHA-256 hashes
├── components/
│   ├── ui/Primitives.tsx               # Shared Brand, Button, Icon, Field, NavDisclosure, SessionTimer
│   ├── transfer/EnergyRibbonTransfer.tsx # SVG value corridor and truthful transfer lifecycle
│   ├── three/
│   │   ├── useWebGLSupport.ts          # WebGL detection, prefers-reduced-motion, viewport pause hook
│   │   ├── HeroScene3D.tsx             # Lazy-loaded 3D landing hero (card + light trails + nodes)
│   │   └── FraudSpace3D.tsx            # Lazy-loaded 3D fraud feature space (Amount/Distance/Hour)
│   └── EChartWrapper.tsx               # Tree-shaken Apache ECharts wrapper with ResizeObserver & disposal
└── pages/
    ├── home/                           # HomePage.tsx + HomePage.module.css
    ├── faq/                            # FaqPage.tsx + FaqPage.module.css (categorized accordions)
    ├── dashboard/                      # DashboardPage.tsx + DashboardPage.module.css
    ├── payments/                       # Controlled payment/deposit presentation + scoped CSS
    ├── transactions/                   # TransactionsPage.tsx + TransactionsPage.module.css
    ├── fraud-intelligence/             # FraudIntelligencePage.tsx + FraudIntelligencePage.module.css
    ├── anomaly-detection/              # AnomalyDetectionPage.tsx + AutoencoderNetworkVisual.tsx
    ├── model-performance/              # ModelPerformancePage.tsx + ModelPerformancePage.module.css
    ├── reliability-center/             # ReliabilityCenterPage.tsx + ReliabilityCenterPage.module.css
    ├── failure-lab/                    # FailureLabPage.tsx + FailureLabPage.module.css
    └── architecture/                   # ArchitecturePage.tsx + ArchitecturePage.module.css
```

## 3. Design System Tokens (`src/design/tokens.css`)
- **Foundations:** Obsidian & midnight-blue (`--lf-bg-canvas: #050611`, `--lf-bg-surface-1..3`).
- **Accents:** Violet (`#7c3aed`), Indigo (`#4f46e5`), Electric Cyan (`#38bdf8`), Restrained Magenta (`#e879f9`), Warm Amber (`#fb923c`).
- **Acrylic Glass Surfaces:** Translucent dark panels (`rgba(14, 19, 42, 0.78)`) with `1px solid` specular violet/cyan borders.

## 4. Motion & 3D Performance Rules
- **Single Motion Engine:** Use `motion/react` via `MotionPrimitives.tsx`. Do not mix competing animation frameworks on the same element.
- **Reduced Motion:** Root `<MotionProvider>` enforces `reducedMotion="user"`. Landing `.landing` CSS uses zero continuous `@keyframes` animations.
- **Lazy Loading & Disposal:** All Three.js / R3F modules are loaded via `React.lazy` and split into `vendor-three` (`vite.config.ts`). Canvases pause (`frameloop="demand"`) when off-screen and render non-WebGL fallbacks when WebGL is unavailable.
- **Truthfulness Invariant:** Financial animations (`EnergyRibbonTransfer`) never report success before backend HTTP 201 confirmation; conceptual neural/architecture animations are explicitly labeled as conceptual.

## 5. Visual review contracts (2026-11-21)

- **Navigation:** `services/navigation.ts` owns validated hash routes (`#/home`, `#/faq`, `#/architecture`, `#/dashboard/<view>`), browser history and in-memory scroll positions. App remains the routing/Motion/Suspense shell. Workspace deep links require explicit demo launch after a reload; no credentials or pending keys enter URLs or browser storage. FAQ has its own route. Dashboard and the five scientific/reliability pages are lazy-loaded; ECharts is requested when a chart page opens.
- **Payments:** `pages/payments/PaymentsPage.tsx` is a controlled presentation module with its own CSS. Dashboard retains financial handlers; `bankingApi.ts` remains the authority for memory-only write intent, exact-key retries, accepted-write/read-refresh recovery and authoritative snapshots. A new statement operation ID can be attached as a display receipt; display matching must never become a financial reconciliation mechanism.
- **Transfer animation:** `components/transfer/EnergyRibbonTransfer.tsx` renders an SVG corridor with a substantial packet, glass account nodes and one-shot arrival. Pending motion reverses inside the corridor and never reaches its destination. Only confirmed parent state permits arrival. Uncertain freezes, rejected has no packet/arrival, and reduced motion/pause/offscreen stops continuous movement. Receipt signals illustrate the posting contract; they are not an independently queried journal proof. Preserve the accessible region/status and indeterminate progressbar.
- **Motion pause:** Dashboard provides `MotionPauseContext`; shared numbers, charts, network illustration and 3D hooks consume it. OS reduced motion remains authoritative. Continuous Three.js rendering uses demand mode when reduced/paused/offscreen; temporary WebGL detection contexts are released. Fraud points are also selectable using ordinary HTML controls, including without WebGL.
- **Materials and type:** Canonical semantic additions in `design/tokens.css` include solid/raised surfaces, green/amber/red states, risk colors, title/body/label sizes, line height, durations/easing, chart grid and z-order. Violet/cyan remain identity accents. Forms/tables use stronger opaque surfaces; numerical amounts use tabular figures. Existing legacy global rules remain; new feature overrides live in CSS Modules rather than another global theme layer. CSS media/container queries encode the existing 600/640/900px layout transitions; CSS custom properties cannot be used directly in media-query conditions.
- **Scientific honesty:** Recorded artifact metrics remain unchanged. Offline heuristics, illustrative reference points/density curves, conceptual topology and configured retry defaults are labeled. No timer may claim verified recovery; reliability health is “not queried” until real authenticated evidence is available. Raw ROC/PR coordinates are absent, so the UI presents aggregate AUCs without inventing curves. The local ML service is optional; unavailability must remain visible.
- **Responsive data:** Transaction rows retain semantic table markup but render as labeled cards in narrow containers. Fraud benchmark rows become readable mobile metric cards. Shared intelligence grids may shrink below their former 420px minimum; controls must have `min-width: 0` and associated visible labels.

Visual evidence and measured limits: [`../docs/audits/frontend-visual-consistency-and-motion-review.md`](../docs/audits/frontend-visual-consistency-and-motion-review.md). Reproducible local browser scripts use existing dev dependencies:

```bash
VISUAL_BASE_URL=http://127.0.0.1:5173 node frontend/scripts/capture-visual-review.mjs review
VISUAL_BASE_URL=http://127.0.0.1:5173 node frontend/scripts/record-transfer-review.mjs
```

The recording provisions a fictional session and performs small real demo transfers (including a same-key recovery after dropping an actual commit response). Its 2400ms response-delivery delay is deliberately controlled for motion review. These scripts do not save tokens, idempotency keys, cookies, storage states or traces; screenshots/videos contain fictional display data only. Respect server provisioning limits; use the existing disposable browser-test host when the portfolio server reaches its budget.
