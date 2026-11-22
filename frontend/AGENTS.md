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

# Run the complete 63-test Playwright regression suite
npm --prefix frontend test
```

## 4. API Proxy Conventions (`vite.config.ts`)
- `/api/v1/ml/*` → Python FastAPI ML Service (`ML_API_PROXY_TARGET || http://127.0.0.1:8001`)
- `/api/*` → .NET 10 Banking API (`API_PROXY_TARGET || http://127.0.0.1:5088`)
