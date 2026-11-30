# Lavender Flow page review checklist

## Direction and boundary

One page per task, in the order below. Keep the purple/periwinkle palette, horizontal navigation, friendly system typography and existing stroke icons. Reuse tokens and buttons; prefer translucent material, thin highlights, restrained shadows, clear hierarchy and breathing room. Continuous decorative motion is optional, never required; if added, support pause and reduced motion. Never present illustrations as live data. Preserve financial, authorization, recovery, session and zero-spend safeguards.

Reference inspected in rendered Chromium: https://dav-ai.vercel.app/home (2026-11-10). Adapt spacing, hero balance and glass depth only; no branding, medical imagery or source implementation copied. Web text fetch failed; rendered browser inspection succeeded.

## Actual view inventory and approval sequence

Source inventory: `Page` and `DashboardView` in `frontend/src/App.tsx`, conditional components in `PaymentRiskWorkspace.tsx`, Architecture and FAQ components. These are in-app states, not separate URL routes. `Page="home"` means Landing; `DashboardView="overview"` means signed-in Home.

| Order | Page/view and included states | Current review status | Remaining work |
| --- | --- | --- | --- |
| 1 | Landing: hero, About, technology, footer; launch navigates to provisioning | **Ready for review — not approved** | Wait for user feedback; do not begin Home |
| 2 | Home (`overview`): selected account, assistant entry, recent activity, compact actions | Awaiting explicit approval to begin | Page-specific visual review; preserve real API data |
| 3 | Accounts (`accounts`): balances, missing/partial account state | Not started | Review only in a later approved task |
| 4 | Payments/Transfers (`transfer`): transfer/deposit, submitting/rejected/uncertain/completed | Not started | Preserve exact-key retry and authoritative outcome |
| 5 | Card Payment/Risk (`risk`): presets, review, receipt, unavailable advisory, history | Not started | Keep completed payment separate from advisory |
| 6 | Activity/Inspector (`history` + transaction inspector overlay) | Not started | Preserve real statements, receipt association, Escape |
| 7 | Spending/Budgets (`spending`): categories, budget editor, partial coverage | Not started | Keep provisional/partial wording |
| 8 | Assistant (`assistant`): empty/question/response/error, account context | Not started | Hosted models remain disabled; honest unavailable state |
| 9 | Architecture (`Page="architecture"`): diagram nodes, engineering detail, Admin evidence/report panel | Not started | Preserve Admin isolation and uncompiled/undeployed Azure disclosure |
| 10 | FAQ (expandable section within Architecture, `#faq`) | Not started | Later copy/interaction review |

Cross-cutting states inventoried: initial session provisioning/loading/error, session timer/expiry, Start Fresh, navigation disclosures, skip link, motion preference, Admin token memory-only input, deterministic investigation evidence, optional investigation report. Launch/loading/error belongs to the existing Dashboard boundary and will be exercised without redesigning it. No other page is approved by this inventory or by prior task test results.

## Landing review record

**2026-11-10: ready for review, not approved.** Only the Landing function and its stylesheet import in `App.tsx` changed in this task. New `frontend/src/Landing.css` scopes every style beneath `.landing`; no global token, shared Brand/Button/Icon, Dashboard, Architecture, FAQ, service, backend or launch handler was edited. Existing unrelated tracked/untracked work remains preserved. Branch `feat/phase0-baseline-and-cardsim-audit`, HEAD `fa293a0`.

### Decisions implemented

- Balanced two-column hero at 768/1024/1440, stacked on narrow screens: one short headline, one sentence, one primary and one secondary hero action. Header keeps horizontal destinations reachable on mobile in a second row.
- One translucent payment illustration, with a thin highlight, 8px blur and restrained shadow over a contrasting lavender/periwinkle gradient. Reuses the existing wallet/transfer/layers/shield stroke icons. No nested preview panels, fake balances, fake account numbers, fabricated receipt, “Demo live” status or invented success.
- Illustration content is decorative (`aria-hidden`); visible caption explicitly says it is not live activity. No continuous animation on Landing, so no pause control is needed here. Reduced-motion media rules remain active; Landing section scrolling explicitly honors reduced motion.
- Consolidated repeated engineering/technology explanations into one spaced technology list and three concise steps. Removed the duplicate engineering card grid, role-by-role stack cards and bottom launch banner. Technical details remain on their existing page, untouched.
- About/Technology anchors now move keyboard focus to their sections. Kept existing demo navigation/provisioning semantics, skip link, GitHub destination/new-tab disclosure, fictional-money/educational/non-commercial statements and author attribution.

### Every visible word/control reviewed

| Area | Content and interaction review |
| --- | --- |
| Header | LedgerForge brand scrolls to top; About/Technology scroll and focus sections; Architecture opens the existing view; Open demo uses the unchanged dashboard/provisioning path. All visible at 320–1440. |
| Hero | Graduate portfolio eyebrow; “Move money. Explore reliability.”; one sentence about a fictional payment/uncertainty; Launch Interactive Demo; Explore Architecture; “Educational simulation. No real money.” No live balance/status claims. |
| Illustration | Payment flow; Account → Ledger; “One payment. A traceable path.”; explicit decorative/not-live caption. No focusable illustration controls or status role. |
| Technology | Built with; C# / .NET 10; PostgreSQL; RabbitMQ; Docker; React + TypeScript. Separate list items with wrapping/gaps; measured non-overlap. |
| About | Inside the demo; small sandbox/engineering questions; two accounts/15-minute session/no signup; three numbered steps on fictional funds, ledger/receipt, original-key recovery. Corrected the step copy so card payments/deposits are not described as transfers between two accounts. |
| Boundary/footer | Independent non-commercial student project, fictional funds/no real bank connection; LedgerForge top control; Chandu Esukula graduate portfolio attribution; GitHub link with new-tab announcement. |
| Loading/error | Landing itself has no asynchronous content; launch enters the unchanged dashboard loading state. Tests hold provisioning, verify no invented accounts, then inject 429 and verify actionable provisioning error. Successful launch separately uses a real isolated HTTP 201. No loading/error redesign outside Landing. |

### Automated verification (separate from visual inspection)

- `npm --prefix frontend run build`: **passed**, TypeScript + Vite 8.3.4, final build 76ms; no compiler/build warnings/errors.
- From `frontend`: `TESTCONTAINERS_RYUK_DISABLED=true DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true npm test -- landing.spec.ts --reporter=line`: **9 passed, 0 failed, 13.4s** final run. Five viewport cases plus keyboard/anchors/hover/navigation, static/reduced motion, held loading/429, and actual isolated provisioning. Node emitted the pre-existing FORCE_COLOR/NO_COLOR environment warning; no test failure.
- Assertions cover actual viewport bounds and center hit targets, technology non-overlap, desktop two-column/narrow stacked composition, no arrival session request, no live illustration status, document overflow, skip link/focus outline, section focus, CTA hover, footer top action, GitHub URL and Architecture navigation. Real isolated launch returns **201**, Checking displays **1,000**, session timer appears, local/session storage stays empty.
- Initial test run: **3 passed, 6 failed, 43.8s**. Five failures were an overly broad `aria-hidden` locator counting nested decorative SVGs; one used the wrong existing skip-link name. Corrected selectors, not product semantics. Independent capture exposed a rotated illustration pseudo-element overflowing narrower widths; bounded the decoration instead of hiding document overflow. Intermediate run passed 9/9 in 13.3s; final run after the accuracy copy correction is the 13.4s result above.
- Existing cached Chromium, node modules, compiled test host and PostgreSQL/Redis/RabbitMQ images used. No dependency install/restore, browser/image download or external model call. Fixture databases are disposable and separate from the portfolio stack. Final test ports **15001/15173 released**; no new testcontainers remained. Three stopped fixtures dated **2026-10-31** pre-existed and were preserved; no prune/removal performed.
- `git diff --check`: passed. Historical 49-test results from the earlier multi-page task are not a fresh full-suite run for this task. No backend unit/integration suite run is claimed.

### Rendered visual inspection

Human-style inspection of actual PNGs (not baseline comparison): 320, **390, 768, 1024 and 1440px**, 900px viewport height, installed Chromium, reduced motion. Inspected typography/copy, page edges, alignments/spacing, glass depth, hero columns/stacking, technology wrapping, footer, focus and hover captures. All final captures show no horizontal document overflow; no clipped controls or overlapping technology names observed. Desktop hero remains two columns; mobile illustration follows the two actions and safety note. Native image files preserve full resolution even if the chat viewer scales tall images.

| Width | Before | After |
| --- | --- | --- |
| 320 | [PNG](../../artifacts/lavender-landing-review/before-320.png) | [PNG](../../artifacts/lavender-landing-review/after-320.png) |
| 390 | [PNG](../../artifacts/lavender-landing-review/before-390.png) | [PNG](../../artifacts/lavender-landing-review/after-390.png) |
| 768 | [PNG](../../artifacts/lavender-landing-review/before-768.png) | [PNG](../../artifacts/lavender-landing-review/after-768.png) |
| 1024 | [PNG](../../artifacts/lavender-landing-review/before-1024.png) | [PNG](../../artifacts/lavender-landing-review/after-1024.png) |
| 1440 | [PNG](../../artifacts/lavender-landing-review/before-1440.png) | [PNG](../../artifacts/lavender-landing-review/after-1440.png) |

Additional inspected captures: [skip focus](../../artifacts/lavender-landing-review/keyboard-focus.png), [CTA focus](../../artifacts/lavender-landing-review/cta-focus.png), [CTA hover](../../artifacts/lavender-landing-review/cta-hover.png). PNGs are local review artifacts, not committed image baselines. Capturing them alone asserts no visual correctness.

[Representative contrast measurements](lavender-landing-contrast.json): **13 elements, 15 background points each**, Chromium 1440×900/DPR1/reduced-motion. Recorded computed opaque foreground then hid text/descendant foregrounds to capture actual composited background, using existing Pillow and sRGB luminance. Sampled range **5.47:1–14.32:1**; all sampled pairs above 4.5. Covers headline/accent/body, primary/secondary CTA, fictional-money note, illustration heading/foot/caption, technology labels, step body and footer. Not an exhaustive glyph/state/viewport map, not nontext/focus/disabled-border evidence, and **not universal WCAG AA/AAA compliance**.

### Preview, restrictions and remaining work

- Verified existing preview **http://127.0.0.1:5173/** → `/api` proxy **http://127.0.0.1:5088**. Read-only root **200**, backend readiness **200**, anonymous proxied accounts **401**. Reused the running dedicated backend and Vite; no conflicting stack created. Initial sandbox network checks were inaccessible; an attempted Vite start refused occupied 5173 and changed no running service.
- **Additional live preview session creation was rejected by automatic approval review** because it would write the existing application database. That combined command did not run. Omitted that extra POST; launch success is demonstrated only against the isolated test backend. Contrast/focus capture scripts explicitly block non-GET requests. No existing application database writes/migrations, financial POSTs or shared-container modifications were made in this task.
- Remaining limitations: Chromium only; no exhaustive screen-reader/zoom/other-engine audit, no visual regression baseline, and no accessibility certification. New-session launch on the running portfolio database was deliberately not performed. Azure/Bicep state is unchanged; no Azure validation/deployment claim. Screenshot artifacts are generated locally and ignored by git.
- **Stop here.** Landing is ready for user review, not approved. Await explicit feedback before Home. No installation/download, paid service, cloud operation, commit, push or deployment; cloud spending remains $0.

Shared direction for later tasks: spacing steps .5/.75/1/1.5/2/3/4rem, existing plum/violet typography tokens, a single material plane instead of nested opaque cards, content width 1200px maximum. Apply these only when that page is explicitly approved. Landing overrides must remain under `.landing`; do not change global tokens or shared components for this pass.
