# Transfer value-stream refinement

Scope: replace the moving diamond only on `feat/cinematic-transfer-animation`, preserving the approved dark-glass stage, rail, cards, typography, layout, financial receipt and posting/recovery contracts. Existing unrelated pending changes were retained.

## Implementation

`frontend/src/components/transfer/ValueStream.tsx` encapsulates three fine cyan/electric-blue/violet light strands, 24 small particles with varied radius/lane/opacity, a soft tapered glow and a bright compact leading pulse. All geometry follows the existing cubic corridor, driven by the existing Motion value without React per-frame state updates, a new canvas, WebGL context or package. Glow is limited to a small SVG blur and radial pulse.

`EnergyRibbonTransfer.tsx` replaces the diamond markup with that stream. Pending waves accelerate/decelerate and dissolve inside the corridor before restarting at the source. Only a server-confirmed state can travel the final segment; arrival uses a short expanding circular ripple and the stream settles to low opacity. Uncertain outcomes freeze the stream and retain recovery guidance; rejected requests show no arrival. Reduced motion, pause and offscreen visibility stop continuous motion and use static geometry.

The parent state, backend/API client, idempotency handling, balances, accounting signals, receipt and forms were not changed. No unrelated page or stylesheet was redesigned in this refinement. The existing lifecycle capture script gained a validated evidence-phase setting so the new recording does not overwrite the previous diamond recording, plus brief idle/rejection dwell time for review.

## Review evidence

Evidence location: `TestResults/visual-review-0dd4646/flowing-value/`. Earlier diamond recordings remain under `interaction/`. The capture uses actual fictional .NET transfers, actual insufficient-funds rejection, and a dropped actual commit response followed by same-key recovery; no fulfilled fake financial success. A controlled 2400ms response-delivery delay makes the pending state visible and is not a backend-latency measurement. Saved evidence excludes credentials, idempotency keys, cookies and storage states.

## Results

- `npm --prefix frontend run build`: **passed** (TypeScript and production build; existing Three.js/ECharts chunk-size warnings remain).
- `npm --prefix frontend test -- tests/cinematic-transfer.spec.ts tests/demo.spec.ts tests/lavender.spec.ts --reporter=line`: **50 passed (1.3m)**. Includes real posting, duplicate/lost-response recovery, failed-refresh recovery, risk-state separation, mobile layout and reduced motion.
- `VISUAL_BASE_URL=http://127.0.0.1:5175 VISUAL_EVIDENCE_PHASE=flowing-value node frontend/scripts/record-transfer-review.mjs`: **passed**, **11.52-second recording** with zero page errors. The existing portfolio stack rejected new session provisioning under its existing limit; successful capture used the same real .NET implementation in the disposable PostgreSQL-backed test host. Existing server limits/data were untouched.
- Recording assertions: actual 17.25 USD transfer yielded authoritative 982.75 / 17.25 balances and a receipt; actual insufficient funds rejected 100 USD; lost response after an actual 2.75 USD commit followed by same-key retry yielded 980 / 20, once; history showed initial funding plus exactly two transfer operations and successful inspection.
- Additional real-browser check at 390×844 with reduced motion: stream path/particle coordinates stayed identical over 300ms while a real response was held; no document overflow; actual confirmation and reference still displayed. [Static mobile evidence](../../TestResults/visual-review-0dd4646/flowing-value/07-reduced-motion-mobile.png).
- `node --check frontend/scripts/record-transfer-review.mjs` and `git diff --check`: **passed**.

[New complete lifecycle recording](../../TestResults/visual-review-0dd4646/flowing-value/transfer-lifecycle.webm) · [Processing close-up](../../TestResults/visual-review-0dd4646/flowing-value/02-processing.png) · [Confirmed](../../TestResults/visual-review-0dd4646/flowing-value/03-confirmed.png) · [Rejected](../../TestResults/visual-review-0dd4646/flowing-value/04-rejected.png) · [Uncertain](../../TestResults/visual-review-0dd4646/flowing-value/05-uncertain.png) · [Recovered](../../TestResults/visual-review-0dd4646/flowing-value/06-recovered.png) · [Assertions](../../TestResults/visual-review-0dd4646/flowing-value/results.json).

Reviewed full-size processing evidence and temporal frames from the recording: the head advances along the existing rail with a tapered, fine particle/strand wake; it dissolves before reaching the destination while pending, then completes with a restrained ripple after confirmation. No polygon/token icon remains. The recording is the visual acceptance artifact, not a claim of universal GPU/frame performance. No new packages, backend changes, commits, pushes or deployment.
