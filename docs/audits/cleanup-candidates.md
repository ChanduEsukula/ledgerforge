# Cleanup candidates

Audit date: 2026-10-14. Investigation only: nothing deleted, renamed, or refactored. Scope is tests/performance/documentation plus corroborating runtime files; other source/configuration candidates are covered by the architecture, security and inventory reports. Source references alone do not prove safe removal. Preserve commit authorship and legitimate attribution.

| Classification | Candidate | Evidence and recommended action | Validation before change |
|---|---|---|---|
| KEEP | `tests/**` | Every tracked test and support file contributes to compilation/discovery or fixture setup. Retain valuable domain/integration work | Run baseline after any test reorganization |
| IMPROVE | `tests/Banking.IntegrationTests/OutboxTests.cs` | Shared DB queries can match earlier operations; narrow assertions to current operation | Regression deliberately omitting an enqueue must fail |
| MERGE | `tests/Banking.ArchitectureTests/CleanArchitectureTests.cs` third rule | Domain→Infrastructure prohibition is already in the first rule; consolidate duplicate coverage or replace with meaningful Worker/API boundary rule | Verify required boundary failures still detected |
| IMPROVE | `tests/Banking.IntegrationTests/DepositsApiTests.cs` | Includes missing-key transfer test under deposits, obscuring discovery | Move to transfer test class in approved change; preserve coverage |
| IMPROVE | `performance/k6-transfer-test.js`, `performance/k6-statement-test.js` | Valuable starters; lack isolated run IDs, setup validation, dataset seeding and invariant verification | Reproducible load report, repeated runs, distinguish conflicts/replay/postings |
| KEEP / IMPROVE | `performance/results.md` | Honest statement that no benchmark is captured; keep targets distinct from measurements | Attach measured workload/environment/raw results before changing claims |
| IMPROVE | `README.md` | Useful diagrams/endpoints/setup. Redis diagram/stack and trade-off text imply usage not implemented in DI; readiness does not probe dependencies; financial guarantees exceed suite's bounded scenarios | Rewrite capability table as implemented/tested/planned; match code and fresh execution; link limitations |
| IMPROVE | `docs/api/banking-api.http` | Open-account example has a `name` body although controller binds no body/name. Constant sample keys and fixed registration identity make repeated demos collide | Remove unsupported field, add per-run identity/key convention and explicit response-variable capture instructions; verify example against running API |
| KEEP / IMPROVE | `docs/learning-journal.md` | Historical learning/commit evidence, links `plano.md`; contains useful known gaps. Current language overstates comprehensive invariant proof and describes older environment/revision | Clearly label historical snapshot, keep evidence/inference distinction, link current audits; do not overwrite legitimate history |
| KEEP / IMPROVE | `docs/local-run-evidence.md` | Explicit dated environment/revision, observed workflow and safe volume-preserving shutdown; historical Windows evidence valuable | Add current baseline link; distinguish startup health gating from guarantees under runtime failures |
| KEEP / REVIEW | `plano.md` | Historical first-stage plan referenced by learning journal, not current implementation instructions | Optionally move to historical docs with link updates after approval; no automatic removal |
| IMPROVE | `docs/adr/0001`–`0008` Markdown files | Preserve decisions; revise claims and add precise evidence/limitations rather than replace with generic pattern prose | See `../engineering/technical-decisions.md`; record superseding decision when behavior changes |
| REMOVE candidate | `docs/adr/.gitkeep` | Directory contains eight tracked ADRs, so placeholder no longer needed; Git/Markdown placeholder, no runtime role | Reference search and inventory before approved deletion; no code/test impact expected |
| KEEP / REVIEW | `docs/diagrams/.gitkeep` | Keeps planned diagrams directory; README already contains Mermaid diagrams, journal suggests future files | Retain until standalone diagrams added, or remove empty directory placeholder after roadmap decision |
| REVIEW | Untracked `test-results.txt` | Pre-existing raw test output includes developer filesystem paths and Docker fixture failures, without reliable current-run provenance. Header/error/result summaries inspected; full secret scan not completed here | Preserve user work; privately archive or ignore after review. Publish sanitized, dated baseline report instead; never delete automatically |
| KEEP | coverlet.collector test package references | Supports optional coverage collection despite CI not currently collecting it; absence of invocation is not proof dependency unused | Enable deliberate collection/artifact publishing rather than remove speculatively |

No genuine collaborator attribution removal is proposed. Test/example identities are synthetic fixtures, technical package/organization names are legitimate dependency references. Credentials are discussed by category rather than copied into reports.

## Cleanup sequence after approval

First repair misleading evidence and examples, then strengthen test assertions, then review historical-document organization and the redundant placeholder. Do not delete migration files, Testcontainers support, runtime configuration or service interfaces merely because they appear verbose. Changes to dependencies and infrastructure require the runtime/CI checks described in the baseline and modernization reports.
