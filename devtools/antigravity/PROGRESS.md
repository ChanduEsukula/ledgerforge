# LedgerForge agent progress

- Task: Accuracy Correction for Missing-Assessment Fallbacks & Scenario Provenance.
- Stage: Completed and verified end-to-end.
- Subagent status: Direct execution only (no subagents used).
- Deliverables & Verification Summary:
  1. **Grounding & Provenance Correction for Missing Assessments (`src/Banking.Application/Risk/PaymentRiskContracts.cs`, `src/Banking.Infrastructure/Risk/PaymentRiskAssessmentService.cs`, `frontend/src/services/bankingApi.ts`, `frontend/src/components/PaymentRiskWorkspace.tsx`):**
     - Eliminated fabricated fallback values (`new CardSimTransactionFeatures(transfer.Amount, 0, 0, 12, 0.0)`) in `PaymentRiskAssessmentService` (`BuildUnavailableFailOpenDto`, `ReconcileSimulatedCardTransactionAsync`, and `ExplainAssessmentEvidenceAsync`).
     - Stored feature values (`CardSimTransactionFeatures? Features`) and evaluation timestamps (`DateTimeOffset? EvaluatedAt`) are now nullable. They are returned only when recoverable from an authoritative stored record (`record.FeaturesJson` or in-flight command).
     - When no assessment record exists, `Features` is `null`, `EvaluatedAt` is `null`, `ModelName` is `"Unavailable"`, `ModelVersion` is `"Unavailable"`, `FeatureSchemaVersion` is `"Unavailable"`, and `FeatureContributions` is `[]`. No evaluation timestamp, model execution, or feature attribution is fabricated.
     - Updated deserialization fallback (`DeserializeOrDefault`) in `PaymentRiskAssessmentService.cs` to return `null` if JSON is missing, corrupted, or lacks positive transaction amount (never defaulting to debit/POS/12:00/0.0km).
     - Explanations (`ExplainAssessmentEvidenceAsync`) explicitly distinguish confirmed payment facts (completed ledger transfer) from unavailable assessment information ("Pre-authorization card scenario details are unavailable because no advisory risk assessment record exists for this operation."), never citing fabricated default feature values.
     - Updated frontend consumers in `PaymentRiskWorkspace.tsx` (`TransactionDetailInspector`, `PaymentRiskView` receipt, and `selectedAssessment` view) to explicitly display `"Original scenario details unavailable."` and `Evaluated: Unavailable` whenever scenario features or evaluation dates are absent, while preserving the confirmed payment amount, operation reference, and `Completed` settlement status.
  2. **Automated Verification & Focused Regression Tests:**
     - Frontend production build (`npm --prefix frontend run build`): **Passed** (`0` errors, `0` warnings).
     - .NET Unit Tests (`Banking.UnitTests`): **186 passed, 0 failed** (including unit assertions verifying `FeaturesJson` corruption/missing fallback to `null` and `BuildUnavailableFailOpenDto` non-invention).
     - PostgreSQL Integration Tests (`Banking.IntegrationTests`): **236 passed, 0 failed** (including dedicated regression test `should_reconcile_non_default_scenario_with_missing_assessment_without_fabricating_defaults_in_response_or_explanation` which submits a non-default scenario `(Credit=1, Remote=1, Hour=3, Distance=48.7)`, removes the assessment record, reconciles by exact `Idempotency-Key`, and confirms the payment remains completed while response and AI explanations contain no fabricated defaults).
     - Playwright End-to-End Browser Suite (`npm --prefix frontend test`): **37 passed, 0 failed** (including new browser regression test `reconciliation with missing advisory risk assessment preserves confirmed payment and displays original scenario details unavailable without fabricated defaults` asserting the UI shows `"Original scenario details unavailable."`, `Evaluated: Unavailable`, and no `12:00 UTC` or `0.0 km` defaults).
- Status: **COMPLETE — Ready for user review before Azure deployment**.
