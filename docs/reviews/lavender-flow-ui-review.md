# Lavender Flow refinement review

Date: **2026-11-10 (America/Chicago)**. Branch `feat/phase0-baseline-and-cardsim-audit`, baseline `fa293a0`; changes remain uncommitted. Chandu Esukula's non-commercial graduate portfolio, graduation December 2027. Direct execution; no subagents.

**Ready for user review at [http://127.0.0.1:5173/](http://127.0.0.1:5173/).** Vite serves current workspace source and proxies `/api` to the existing dedicated portfolio API at `127.0.0.1:5088`. Its operator profile is on `5089`. The container's older bundled frontend is not the redesigned preview. Correct commands, actual Compose services and port distinctions are in [frontend README](../../frontend/README.md).

Policy, progress, pasted review, source/test configuration and git state were inspected first. Existing Azure/Bicep/local-demo work and other uncommitted changes were preserved. No financial/backend authorization changes, shared-database migrations/resets, installations, downloads, paid models, cloud resources, image publishing, commits, pushes or deployment. Browser verification used new disposable fixture databases; directed preview checks created fresh fictional sessions and used the authorized local operator path without changing existing financial records.

## Corrections implemented

- **Navigation:** brand/session controls occupy one row; concise horizontal destinations occupy another. Native Payments and More disclosures expose card simulation, transfer/deposit, budgets, Architecture, FAQ and GitHub. Header controls wrap at small widths and are tested for visibility, bounds and actual hit targets, rather than merely hiding document overflow. Enter/Space/Tab/Escape work; Escape returns focus to the summary. Native skip navigation targets the current main landmark. Session controls stay outside menus.
- **Composition:** Home is an account/assistant/activity/actions grid. Account selection uses real API records and a pressed state; its selected account is reflected in the contextual assistant entry. The large engineering journey banner and full forms are removed from Home. Full forms live in Payments. Activity is compact on Home with the same inspect action and real payment/advisory status. USD labels/amounts are explicit. Technical detail remains on Architecture or expandable risk details.
- **Outcome truth:** indeterminate progress has a progressbar role without `aria-valuenow`; static idle/completed/rejected tracks do not imply percentage completion. A deposit notice cannot complete a transfer graphic. The transfer service exposes only whether a pending write exists so uncertain outcomes retain the same retry identity. Card graphics require a current intent outcome; historical receipts come from the actual transfer endpoint, never an advisory assessment or invented timestamp. An epoch guard prevents a late history read from replacing a new operation's state. Presets/field edits/review clear previous outcome feedback while leaving service-owned recovery keys intact.
- **Unavailable risk:** confirmed payment and unavailable advisory remain distinct. The graphic explicitly says “Payment completed · Advisory unavailable”; receipt and advisory statuses remain separate. Presentation fixtures are labeled as such; no natural model outage is claimed.
- **Visual details:** darker muted plum token, readable account names in container-responsive transfer graphics, wrapped Admin JSON, and a dedicated evidence wrapper instead of an icon-sized empty-state treatment. Decorative motion outside the workspace is static; workspace motion has pause/resume and reduced-motion support.
- **Accuracy:** FAQ now distinguishes in-process post-commit scoring, deterministic explanation/evidence routes, optional unavailable chat, memory-only intent boundaries and uncompiled/undeployed Azure design. Historical test counts are dated. The prior universal 8.5:1 / WCAG AAA claim is withdrawn.
- **Portable captures:** `screenshots.spec.ts` uses `testInfo.outputPath` for PNG/video, contains no personal artifact directory, and labels capture as capture rather than a baseline visual comparison. Scroll-to-top prevents sticky-header artifacts in full-page outcome captures.

## Coverage matrix

Views were inventoried from `Page` / `DashboardView`, conditional receipt/inspector/assistant/admin components and native disclosures. This is bounded coverage of the routes/states below, not exhaustive proof of every possible interaction.

| View/state | Viewport / evidence | Finding and correction | Result |
| --- | --- | --- | --- |
| Landing / launch / provisioning error | Live preview desktop/mobile captures; existing provisioning-limit browser test | Kept fictional-data scope, native launch and useful provisioning error; skip link now focus-only | Inspected; launch/proxy 201 verified |
| Home / API loading / accounts | 1440×900, 390×844 screenshots; header tests 320/390/768/1024/1440 | Replaced old full-form/dashboard arrangement; selected account drives contextual entry; real initial funding is an activity entry, not a fabricated empty state | Passed composition/account-selection assertions; images inspected |
| Accounts | Existing real API navigation/account tests; desktop/mobile layout source review | Same authoritative account cards; no new money state or hidden navigation | Reachable; partial/missing-account guards retained |
| Payments: transfer/deposit | Desktop/mobile captures; real HTTP and intercepted-error browser tests | Forms moved here; real balances and activity remain available; independent transfer outcome prevents deposit/stale success; narrow graphic labels wrap | Success/rejection/unknown/refresh-retry/quota/validation cases passed |
| Card payment / review / double click | Existing low/medium/high, review/focus and response-loss tests | Main explanation concise; detailed semantics expandable; no optimistic completion or invented percentage | Passed; CardSim scores compared with real API |
| Pending / uncertain / prior receipt | New held-response assertion and existing exact-key dropped-response tests | Previous receipt cleared from current intent; original key recovery preserved; late history read gated | Passed; indeterminate capture inspected |
| Completed payment + unavailable advisory | Existing fixture test plus real-commit/advisory-response fixture | Distinct green payment outcome and unavailable advisory; fixture removes stale score/contributions | Passed; critical-state capture inspected; this is controlled UI failure injection |
| Activity / transaction inspector / receipt history | Existing real API tests; narrow journey test | Compact Home summary preserves inspect control; expanded status is scoped to the actual transfer; Escape closes inspector | Passed; server-derived historical receipt retained |
| Spending/categories/budgets / partial coverage | Existing real fixture and intercepted partial-period tests; responsive navigation checks | Moved to More; partial/provisional wording and backend-owned accounting unchanged | Passed; no blanket Within budget for partial coverage |
| Money Assistant: empty / response / unavailable | Desktop/mobile captures; scripted test provider; actual preview HTTP 503 | Account-scoped entry, honest disabled/unavailable response; no claim of a universal local chatbot fallback | Passed; actual unavailable capture inspected; no paid/live-model evaluation |
| Architecture / node selection / FAQ | Desktop/mobile captures; keyboard node and FAQ tests | Details remain here; static decorative background, Azure design-only and uncompiled limits explicit | Keyboard assertions passed; screenshots inspected |
| Admin evidence / authorization / long facts | Authorized operator login on 5089; evidence GET through 5088; directed browser inspection at 1440 and 390 | Wrapped long JSON/inputs and removed inappropriate empty-state layout; token cleared before capture | GET 200 with five observations; anonymous 401/Demo 403; expanded bounds passed |
| Header / session controls / secondary menus | 320/390/768/1024/1440, 1000px test height | Replaced clipped single row; controls within viewport and center hit targets unobscured; all destinations reachable | Passed, including Payments/forms, budgets and card workspace overflow checks |
| Keyboard / motion | Native menus, FAQ, architecture node, review focus, inspector Escape; reduced-motion emulation | Focus outline retained; continuous orbs pause; reduced preference stops continuous motion | Passed in Chromium; not a screen-reader conformance audit |

## Verification evidence and limits

| Command/check | Exact outcome |
| --- | --- |
| `npm --prefix frontend run build` | Final build passed: TypeScript + Vite 8.3.4, no build warnings/errors. Local existing dependencies only. |
| `dotnet build frontend/tests/BackendHost/BackendHost.csproj --no-restore -p:UseSharedCompilation=false -p:BuildInParallel=false -m:1 -nr:false` | Passed, 0 warnings/errors. This compiled the disposable browser host; it was not a backend test-suite run. |
| `TESTCONTAINERS_RYUK_DISABLED=true DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true npm test -- --reporter=line` from `frontend/` | **49 passed, 0 failed, 55.3s** on the final full run: 37 retained functional/recovery tests + 9 focused Lavender checks + 3 capture tests. An initial run had 47 pass/2 mobile-overflow failures; grid correction resolved them. Initial edit-time JSX type errors were corrected before successful builds. |
| Final Admin presentation follow-up | After full suite, the evidence wrapper class was corrected; final production build and directed authorized desktop/mobile evidence checks passed. No financial/request behavior changed. |
| Capture-only rerun after direct-DLL test-host shutdown change | **3 capture tests passed, 14.2s**; separate rerun, not additional unique functional coverage. No labeled test containers or listeners on 15001/15173 remained afterwards. Directly launching the compiled host delivers SIGTERM to its cleanup handler without a `dotnet run` wrapper. |
| Direct preview checks | Root 200; anonymous proxied accounts 401; dedicated backend readiness 200. Real Assistant request returned 503 without model execution. Admin evidence 200/anonymous 401/Demo 403: [bounded status record](lavender-flow-live-checks.json). |
| Expanded Admin bounds | [Measured panel/control bounds](lavender-flow-admin-layout.json): viewport 1440 → panel 1200px, viewport 390 → panel 358px; no panel scroll-width expansion and input/button/pre rectangles remained within panel. Token never persisted in artifacts. |

All runs used installed Chromium/Playwright 1.64.1 and cached PostgreSQL/Redis/RabbitMQ images. The optional Ryuk image was absent, so only that cleanup helper was disabled. One intermediate fixture batch survived wrapper shutdown; its exact three IDs/session labels/creation time were verified and only those disposable fixtures plus their anonymous volumes were removed. No global prune/shared resource deletion. The final host command runs the compiled DLL directly; cleanup verification is recorded in progress. The running portfolio backend was reused without rebuilding/restarting it.

The scripted browser-test assistant verifies orchestration/UI, not LLM quality. Controlled 4xx/5xx, unavailable-risk and partial-coverage responses are explicitly fixtures; real local HTTP/database posting/replay checks are separate. Core backend unit/integration suites were not rerun because no backend behavior changed. Native browser zoom, screen readers, other engines/platform fonts and every possible long-label/data combination were not audited. Full activity tables use an internal horizontal scroll area on small screens; Home activity is compact. No cloud/Azure verification or universal accessibility certification is claimed. Bicep remains uncompiled and untouched by this UI pass.

## Representative contrast measurements

[Machine-readable measurements](lavender-flow-contrast.json). Chromium at 1440×900, DPR 1, reduced motion. For each actual rendered element, its opaque computed foreground color was recorded, then text/descendant/pseudo-text/placeholder foregrounds were hidden solely to capture the real composited background (including glass, gradients and backdrop). Relative sRGB luminance ratios were calculated at 15 interior pixel points per element using existing Pillow 11.3.0. These are spatial samples, not an exhaustive map of all glyph locations, animation positions, states or viewports. Non-text border/focus/disabled/hover contrast is not certified by this measurement.

| Sample | Lowest–highest sampled text ratio |
| --- | --- |
| Home heading / secondary text | 13.79–15.09 / 5.29–5.59 |
| Assistant contextual note | 6.24–6.29 |
| Selected-account control | 5.58–6.36 |
| Active navigation | 5.73–6.49 |
| Primary action / secondary action | 5.75–6.51 / 16.29 |
| Payment input / field label / help note | 17.80 / 9.20 / 6.29–6.39 |
| Assistant description | 15.67–15.80 |
| Architecture heading / caption / selected-node description | 13.91–15.35 / 5.76–5.85 / 6.20–6.31 |

All **sampled** pairs exceeded 4.5:1. Several are below 8.5:1, so the original universal claim was wrong. This does **not** establish WCAG AA/AAA conformance for the application. Contrast depends on the actual surface, text, state and device; opaque fallbacks remain in place but were not separately measured in another browser engine.

## Fresh artifacts

Stable local copies are under `artifacts/lavender-review/`; test originals use portable Playwright output paths. These files are generated local review artifacts, not committed baseline images. PNG capture is not a visual assertion; screenshots were separately inspected by the assistant. The short video captures navigation only, not a complete accessibility/payment proof.

| Page | Desktop | Mobile |
| --- | --- | --- |
| Home | [PNG](../../artifacts/lavender-review/screenshots/lavender-home-desktop.png) | [PNG](../../artifacts/lavender-review/screenshots/lavender-home-mobile.png) |
| Payments | [PNG](../../artifacts/lavender-review/screenshots/lavender-payments-desktop.png) | [PNG](../../artifacts/lavender-review/screenshots/lavender-payments-mobile.png) |
| Card simulation | [PNG](../../artifacts/lavender-review/screenshots/lavender-card-payment-desktop.png) | [PNG](../../artifacts/lavender-review/screenshots/lavender-card-payment-mobile.png) |
| Money Assistant | [PNG](../../artifacts/lavender-review/screenshots/lavender-assistant-desktop.png) | [PNG](../../artifacts/lavender-review/screenshots/lavender-assistant-mobile.png) |
| Architecture | [PNG](../../artifacts/lavender-review/screenshots/lavender-architecture-desktop.png) | [PNG](../../artifacts/lavender-review/screenshots/lavender-architecture-mobile.png) |
| Landing (dedicated preview) | [PNG](../../artifacts/lavender-review/screenshots/preview-landing-desktop.png) | [PNG](../../artifacts/lavender-review/screenshots/preview-landing-mobile.png) |
| Authorized Admin evidence | [PNG](../../artifacts/lavender-review/screenshots/admin-evidence-1440.png) | [PNG](../../artifacts/lavender-review/screenshots/admin-evidence-390.png) |

Critical captures: [indeterminate request](../../artifacts/lavender-review/screenshots/payment-indeterminate.png), [completed payment/advisory unavailable](../../artifacts/lavender-review/screenshots/payment-completed-advisory-unavailable.png), [actual disabled Assistant](../../artifacts/lavender-review/screenshots/assistant-unavailable-preview.png), [navigation video](../../artifacts/lavender-review/lavender-flow-interaction.webm).

The preview remains running for review on 5173. Test servers use independent 15001/15173 ports and shut down after tests. Port 4173 is the optional production-preview configuration and was not started. No change was committed or pushed; stop here for user review.
