#!/usr/bin/env bash
set -Eeuo pipefail

cd "$(dirname "$0")/.."

if (( $# > 1 )); then
  echo "Usage: bash scripts/verify-release.sh [run-id]" >&2
  exit 2
fi
RUN_ID="${1-$(date -u +%Y%m%dT%H%M%SZ)}"
RESULTS_DIR="TestResults/release-${RUN_ID}"

if [[ ! "$RUN_ID" =~ ^[A-Za-z0-9_-]{1,100}$ ]]; then
  echo "Invalid run identifier (use 1-100 letters, digits, underscores or hyphens)" >&2
  exit 2
fi

# Python is required for evidence validation; fail before allocating a run if absent.
command -v python3 >/dev/null || { echo "Python 3 is required" >&2; exit 2; }
mkdir -p TestResults
# mkdir without -p atomically reserves the run, including against concurrent invocations.
if ! mkdir "$RESULTS_DIR"; then
  echo "Cannot create evidence directory (it may already exist): $RESULTS_DIR" >&2
  exit 2
fi
RESULTS_DIR="$(cd "$RESULTS_DIR" && pwd)"

START_TIME="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
START_EPOCH="$(date +%s)"

run_stage() {
  local name="$1"
  shift

  printf '\n=== %s ===\n' "$name"

  local -a statuses
  local status
  set +e
  "$@" 2>&1 | tee "$RESULTS_DIR/${name}.log"
  statuses=("${PIPESTATUS[@]}")
  set -e
  status=${statuses[0]}
  # A successful command with a failed tee did not preserve its evidence.
  if (( status == 0 && statuses[1] != 0 )); then
    status=${statuses[1]}
  fi
  printf '%s=%s\n' "$name" "$status" >> "$RESULTS_DIR/stages.txt"
  if (( status != 0 )); then
    printf '\nFAILED: %s (exit %s)\n' "$name" "$status" >&2
    return "$status"
  fi
}

summarize() {
  local exit_code="$1"
  local finish_time
  finish_time="$(date -u +%Y-%m-%dT%H:%M:%SZ)"

  printf 'finish_utc=%s\n' "$finish_time" >> "$RESULTS_DIR/environment.txt" || return 1
  printf 'duration_seconds=%s\n' "$(( $(date +%s) - START_EPOCH ))" >> "$RESULTS_DIR/environment.txt" || return 1

  # Keep Python as the final command: its status must reach the EXIT handler.
  python3 - "$RESULTS_DIR" "$exit_code" <<'PY'
from pathlib import Path
import json
import sys
import xml.etree.ElementTree as ET

directory = Path(sys.argv[1])
exit_code = int(sys.argv[2])

names = ("unit", "architecture", "integration")
required_stages = ("sdk", "docker", "restore", "build", "format", *names)
stages = {}
stage_file = directory / "stages.txt"
if stage_file.exists():
    for line in stage_file.read_text(encoding="utf-8").splitlines():
        name, code = line.split("=", 1)
        stages[name] = int(code)

summary = {
    "status": "incomplete",
    "verification_exit_code": exit_code,
    "stages": {name: stages.get(name) for name in required_stages},
    "projects": {},
    "totals": {"total": 0, "executed": 0, "passed": 0, "failed": 0, "not_executed": 0},
}
errors = []
for name in names:
    path = directory / f"{name}.trx"
    if not path.is_file():
        summary["projects"][name] = {"status": "missing"}
        errors.append(f"{name}: missing TRX")
        continue
    try:
        root = ET.parse(path).getroot()
        if root.tag != "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}TestRun":
            raise ValueError("Invalid TRX root or namespace")
        result_summary = root.find("{*}ResultSummary")
        counters = root.find("{*}ResultSummary/{*}Counters")
        if counters is None or result_summary is None:
            raise ValueError("Missing test counters or result summary")
        counts = {key: int(value) for key, value in counters.attrib.items()}
        if any(value < 0 for value in counts.values()):
            raise ValueError("Negative test counters")
        values = {key: counts[key] for key in ("total", "executed", "passed", "failed")}
        values["not_executed"] = counts["notExecuted"]
        # Preserve parsed counts even when the evidence reports a failing run.
        summary["projects"][name] = {"status": "invalid", **values}
        for key, value in values.items():
            summary["totals"][key] += value
        if not (values["total"] == values["executed"] == values["passed"] > 0):
            raise ValueError("Empty, skipped, failed or inconsistent test counters")
        if any(value != 0 for key, value in counts.items()
               if key not in ("total", "executed", "passed", "completed")):
            raise ValueError("Unexpected non-passing test counters")
        if result_summary.get("outcome") != "Completed":
            raise ValueError("Test run did not complete successfully")
        results = root.findall("{*}Results/{*}UnitTestResult")
        if len(results) != values["total"] or any(r.get("outcome") != "Passed" for r in results):
            raise ValueError("Test results disagree with passing counters")
        summary["projects"][name]["status"] = "passed"
    except (ET.ParseError, ValueError, KeyError, OSError) as error:
        summary["projects"].setdefault(name, {})
        summary["projects"][name].update(status="invalid", error=str(error))
        errors.append(f"{name}: {error}")

complete = all(name in stages for name in required_stages)
if exit_code != 0 or any(code != 0 for code in stages.values()) or errors:
    summary["status"] = "failed" if complete or any(stages.values()) else "incomplete"
elif complete:
    summary["status"] = "passed"
if summary["status"] != "passed" and exit_code == 0:
    exit_code = 1
summary["verification_exit_code"] = exit_code
summary["evidence_errors"] = errors
# Atomic replacement prevents a truncated JSON document appearing complete.
temporary = directory / "summary.json.tmp"
temporary.write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
temporary.replace(directory / "summary.json")
print("\n=== VERIFICATION SUMMARY ===")
print(json.dumps(summary, indent=2))
sys.exit(exit_code)
PY
}

on_exit() {
  local status="$1"
  trap - EXIT INT TERM
  set +e
  local summary_status
  summarize "$status"
  summary_status=$?
  if (( summary_status != 0 )); then
    printf 'Verification summary returned nonzero (exit %s)\n' "$summary_status" >&2
    if (( status == 0 )); then status=$summary_status; fi
  fi
  printf '\nEvidence directory: %s\n' "$RESULTS_DIR"
  exit "$status"
}

trap 'on_exit "$?"' EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

printf 'Release verification started: %s\n' "$START_TIME"
{
  printf 'start_utc=%s\n' "$START_TIME"
  printf 'run_id=%s\n' "$RUN_ID"
  printf 'commit=%s\n' "$(git rev-parse HEAD)"
  printf 'branch=%s\n' "$(git branch --show-current)"
  printf 'working_tree_dirty=%s\n' "$(test -z "$(git status --porcelain)" && echo false || echo true)"
  printf 'bash=%s\n' "$BASH_VERSION"
  printf 'python=%s\n' "$(python3 --version 2>&1)"
  printf 'os=%s\n' "$(uname -s)"
  printf 'architecture=%s\n' "$(uname -m)"
} > "$RESULTS_DIR/environment.txt"
# Do not dump environment variables, remote URLs, or Docker connection settings.
run_stage sdk dotnet --version
run_stage docker docker version --format '{{.Server.Version}}'

run_stage restore dotnet restore Banking.sln

run_stage build dotnet build Banking.sln \
  --configuration Release --no-restore

run_stage format dotnet format Banking.sln \
  --verify-no-changes --no-restore

run_stage unit dotnet test \
  tests/Banking.UnitTests/Banking.UnitTests.csproj \
  --configuration Release \
  --no-build \
  --diag "$RESULTS_DIR/unit-diagnostics.log" \
  --logger "trx;LogFileName=unit.trx" \
  --results-directory "$RESULTS_DIR"

run_stage architecture dotnet test \
  tests/Banking.ArchitectureTests/Banking.ArchitectureTests.csproj \
  --configuration Release \
  --no-build \
  --diag "$RESULTS_DIR/architecture-diagnostics.log" \
  --logger "trx;LogFileName=architecture.trx" \
  --results-directory "$RESULTS_DIR"

run_stage integration dotnet test \
  tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj \
  --configuration Release \
  --no-build \
  --diag "$RESULTS_DIR/integration-diagnostics.log" \
  --logger "trx;LogFileName=integration.trx" \
  --results-directory "$RESULTS_DIR"
