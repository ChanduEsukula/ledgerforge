# LedgerForge Frontend — Guide for Future Coding Agents

## 1. Golden Rules
1. **Smallest Scope First:** Modify only the target page module under `frontend/src/pages/<feature>/` and its scoped `*.module.css`. Avoid broad edits to `App.tsx` or unrelated pages.
2. **Never Fabricate Financial or ML Truth:**
   - Never display a completed transfer or updated balance before the `.NET 10` backend confirms commit.
   - Never overwrite measured metrics in `src/data/evaluationArtifacts.json` with hardcoded guesses.
   - Always label conceptual visualizations (e.g., neural topology, architecture data flows) as conceptual.
3. **Preserve Security & Privacy Invariants:**
   - Keep demo session tokens and pending `Idempotency-Key` values strictly in memory (`src/services/bankingApi.ts`). Never write them to `localStorage` or `sessionStorage`.
4. **Preserve Accessibility & Reduced Motion:**
   - Keep `prefers-reduced-motion` static/instant across Motion, Three.js, and CSS.
   - Maintain visible focus indicators (`outline: 2px solid #38bdf8`), semantic headings, and keyboard navigation (`Escape` closes nav disclosures, `Enter` activates controls).
   - Never place `<Html>` portals from `@react-three/drei` inside R3F `<Canvas>` under React 19 (causes synchronous unmount warnings); render HUD overlays in semantic HTML outside `<Canvas>`.

## 2. How to Modify a Single Page
1. Locate the page directory: `frontend/src/pages/<page-name>/`.
2. Edit `<PageName>.tsx` and `<PageName>.module.css` (reuse tokens from `src/design/tokens.css` and UI components from `src/components/ui/Primitives.tsx`).
3. Keep `src/App.tsx` purely as the routing shell.

## 3. Targeted Verification Commands
Run from the repository root:

```bash
# Typecheck + production bundle & chunk size verification
npm --prefix frontend run build

# Run a targeted Playwright test file
npm --prefix frontend test -- tests/landing.spec.ts
npm --prefix frontend test -- tests/intelligence.spec.ts
npm --prefix frontend test -- tests/lavender.spec.ts

# Run the complete Playwright regression suite
npm --prefix frontend test
```

## 4. API Proxy Conventions (`vite.config.ts`)
- `/api/v1/ml/*` → Python FastAPI ML Service (`ML_API_PROXY_TARGET || http://127.0.0.1:8001`)
- `/api/*` → .NET 10 Banking API (`API_PROXY_TARGET || http://127.0.0.1:5088`)

## 5. Review invariants added 2026-11-21
- Keep payment presentation in `pages/payments/`; preserve existing financial handlers and `bankingApi.ts` recovery semantics. A receipt derived from returned statements is display metadata, never a replacement for exact-key reconciliation.
- Use `services/navigation.ts` for validated hash views and back/forward. Reloads require explicit session launch; never persist demo credentials to enable deep links.
- Transfer pending motion is indeterminate and stays inside the corridor. Arrival/rings/receipt require confirmed server state. Unknown outcomes must keep the original pending intent; no automatic reposts.
- Consume `MotionPauseContext` as well as reduced-motion preferences for new continuous effects. Keep HTML point selection for 3D analytical data.
- Label offline heuristics, conceptual curves/topology, configured policy and unqueried telemetry. Do not convert a walkthrough timer into a verification claim or invent missing raw ROC/PR curves.
- Run `tests/cinematic-transfer.spec.ts` for transfer/receipt/history routing and narrow non-WebGL views. The current full suite has 67 tests; keep this count descriptive, not a fixed product claim.
- Preserve `TestResults/visual-review-0dd4646/before/`. Use the existing-dependency scripts under `frontend/scripts/` for new review phases and a real-demo transfer recording. Browser artifacts are ignored local files; link them in the audit report without assuming they are committed.
