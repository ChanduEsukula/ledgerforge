# LedgerForge development-agent policy

Owner: Chandu Esukula. Graduate portfolio project; target completion February 28, 2027.

## Authorized workflow

Agents may inspect the workspace, edit code for an explicitly requested task, and run relevant checks with existing prerequisites. Preserve all unrelated tracked and untracked changes. Use one writer per checkout and serialize builds/tests that share output directories. Complete one bounded task, then present a focused diff for review.

No commits, pushes, package/model downloads, installations, deployments, global configuration changes, paid API calls or modifications/migrations to existing application databases without separate user authorization. Never reset a database or delete user work to make tests pass. Do not read dotenv files, credentials, signing keys, raw logs containing tokens or personal data, or unrelated home-directory files for model context.

This policy is agent guidance, not an operating-system security sandbox. Keep Antigravity's sandbox/review controls enabled. Do not use unrestricted/eager command execution.

## Application boundaries

Keep financial posting authoritative in the existing .NET services and PostgreSQL transactions. Customer tools must enforce ownership server-side. Financial calculations use deterministic USD minor-unit arithmetic. Preserve journal, idempotency, outbox and inbox safeguards. Budget metadata must not silently change journal records. Preserve legitimate licenses, notices and authorship.

## Evidence

Record exactly which commands ran and what passed/failed/was blocked. A frontend build is not a browser test. A fake-provider orchestration test is not a live-model evaluation. A citation ID check does not prove that a natural-language claim follows from evidence. Describe partial spending coverage explicitly.

## Model routing and progress

Antigravity agents using `model: inherit` use the active Antigravity model and its account allowance; they do not automatically run through Ollama. The optional ADK starter uses an explicitly configured local Ollama endpoint and never falls back to cloud providers.

Update PROGRESS.md at stage boundaries; monitor native subagents through Antigravity's Agent Manager. No claim of continuous or unattended monitoring is valid when no agent process is running. Stop after two repair iterations, a missing prerequisite, or a permission boundary.
