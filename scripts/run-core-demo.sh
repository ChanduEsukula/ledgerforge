#!/usr/bin/env bash
set -Eeuo pipefail
cd "$(dirname "$0")/.."
command -v dotnet >/dev/null
docker info >/dev/null
core_demo_dir="TestResults/core-demo-$(date -u +%Y%m%dT%H%M%SZ)-$$"
# Fresh disposable PostgreSQL, Redis and RabbitMQ. Never target a developer database.
dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj \
  --configuration Release --filter 'FullyQualifiedName~CoreWorkflowDemonstrationTests' \
  --logger 'console;verbosity=normal' --logger 'trx;LogFileName=core-demo.trx' \
  --results-directory "$core_demo_dir"
python3 - "$core_demo_dir/core-demo.trx" <<'PY'
import sys
import xml.etree.ElementTree as ET
root = ET.parse(sys.argv[1]).getroot()
counters = root.find("{*}ResultSummary/{*}Counters")
if counters is None or any(counters.get(key) != "1" for key in ("total", "executed", "passed")) or counters.get("failed") != "0":
    raise SystemExit("Expected exactly one completed, passing end-to-end demonstration")
print("Verified core end-to-end demonstration; evidence:", sys.argv[1])
PY
