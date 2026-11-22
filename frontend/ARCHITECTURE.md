# LedgerForge Intelligence — Frontend Architecture

## 1. Overview
The LedgerForge Intelligence frontend is a modular **React 19 + TypeScript + Vite** application organized by feature page boundaries. It pairs an **Obsidian-Violet Dark Glass** design language (inspired by Fluent 2 acrylic elevation and Material 3 Expressive spring motion) with lazy-loaded **Three.js / React Three Fiber** 3D visualizations, **Motion for React** choreography, and tree-shaken **Apache ECharts** analytics.

## 2. Directory Ownership & Module Boundaries

```text
frontend/src/
├── App.tsx                             # ~47-line lightweight shell (routing + MotionProvider)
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
│   ├── transfer/EnergyRibbonTransfer.tsx # Signature luminous braided energy-ribbon transfer visualizer
│   ├── three/
│   │   ├── useWebGLSupport.ts          # WebGL detection, prefers-reduced-motion, viewport pause hook
│   │   ├── HeroScene3D.tsx             # Lazy-loaded 3D landing hero (card + light trails + nodes)
│   │   └── FraudSpace3D.tsx            # Lazy-loaded 3D fraud feature space (Amount/Distance/Hour)
│   └── EChartWrapper.tsx               # Tree-shaken Apache ECharts wrapper with ResizeObserver & disposal
└── pages/
    ├── home/                           # HomePage.tsx + HomePage.module.css
    ├── faq/                            # FaqPage.tsx + FaqPage.module.css (categorized accordions)
    ├── dashboard/                      # DashboardPage.tsx + DashboardPage.module.css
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
