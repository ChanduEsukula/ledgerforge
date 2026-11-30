# LedgerForge in Antigravity

This setup is developer tooling, separate from the customer Money Assistant and the admin payment investigator. It does not change either application's model provider.

## Native Antigravity workflow

The five definitions in `agents/` are staged source files. Antigravity discovers them after they are copied to the project's `.agents/agents/` directory. The setup session registers these files separately because `.agents` has a restricted write boundary. No global settings need to change.

Open the LedgerForge folder in Antigravity. Start a new conversation so workspace customizations reload. Use the Agent Manager (or `/agents` where supported) and select `ledgerforge-coordinator`. Definitions use `model: inherit`: they use the active Antigravity model and account allowance, not Ollama. Verify discovery in the installed UI; filesystem registration alone does not prove the app loaded them.

Start with this **read-only** task:

```text
Read devtools/antigravity/POLICY.md and inspect git status.
Use ledgerforge-planner and ledgerforge-reviewer to review the current
Milestone 2A spending/budget changes. Do not edit application files yet.
Check incomplete period coverage, real fictional-spending demo data,
and the live-model evaluation placeholder. Return a small proposed task,
allowed files and acceptance checks. Record progress in
devtools/antigravity/PROGRESS.md. No installs, commits, downloads,
paid API calls or database modifications.
```

Once Chandu selects a task, run planner → one coder → tester → reviewer. Stop at the review checkpoint or after two repairs. The native Agent Manager shows active agent progress; PROGRESS.md records durable task results. Neither provides unattended monitoring while the app is stopped.

These instructions and tool lists are not an OS sandbox. Keep terminal sandbox/review controls enabled. Do not set unrestricted/eager execution. Read-only roles lack write/command tools; coder/tester command behavior also depends on the installed app's permissions.

## Optional local ADK starter (prepared, not installed)

`../adk_local/agent.py` defines a local read-only planning/review agent with bounded source-reading tools. It deliberately cannot write code, run tests, access banking data or commit. Native Antigravity handles implementation and verification. This avoids introducing an unrestricted shell agent or a second simultaneous code writer.

Local manifests were found for:
- `qwen3.5:4b-q4_K_M` (initial planner/reviewer candidate)
- `hf.co/Tesslate/OmniCoder-9B-GGUF:Q4_K_M` (coding-review candidate)
- `llama3.2:3b`

Inference quality and tool support have not been verified. There is no cloud fallback. The Ollama server was not running at inspection. Start it in a terminal when ready:

```sh
ollama serve
```

In another terminal, `ollama list` verifies the actual installed names. Do not pull a model as part of setup without approval. The ADK agent accepts only a loopback Ollama URL; avoid cloud model names.

ADK and LiteLLM were not found in the inspected Python environment. `requirements.in` is an uninstalled dependency proposal, not a lock file. After separately approving installation, create an isolated virtual environment, resolve compatible versions and record a lock/freeze before runtime verification. Do not use an existing project ML environment for this.

Once dependencies are installed, from the repository root:

```sh
export OLLAMA_API_BASE=http://127.0.0.1:11434
export LEDGERFORGE_OLLAMA_URL=http://127.0.0.1:11434
export LEDGERFORGE_LOCAL_MODEL=qwen3.5:4b-q4_K_M
adk web devtools --host 127.0.0.1 --port 8010
```

Select `adk_local` and request one small code review. A before-model callback limits each invocation to eight model rounds using ADK temporary state. A model can request multiple source tools in a round; the prompt's eight-tool-call instruction is advisory, while file sizes and directory listings have code-enforced limits. The callback/runtime compatibility and cancellation must be verified against the approved installed ADK version before unattended use. Local models may still struggle with tools or long source files.

Offline tool tests require only standard-library Python:

```sh
PYTHONDONTWRITEBYTECODE=1 python3 -m unittest devtools.adk_local.test_local_tools -v
```

## Status and sources

No application feature, database, dependency or model is changed by these files. Agent definitions and read-only tools can be checked offline. Antigravity discovery, model inference, ADK dependency compatibility and continuous workflow execution require separate runtime verification. Do not report the application as running through Ollama: its current adapters remain OpenAI-specific.

- [Antigravity custom agents and discovery](https://antigravity.google/docs/subagents/)
- [ADK with Ollama](https://adk.dev/agents/models/ollama/)
