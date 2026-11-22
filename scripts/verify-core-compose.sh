#!/usr/bin/env bash
set -Eeuo pipefail
cd "$(dirname "$0")/.."
command -v docker >/dev/null
command -v python3 >/dev/null
docker info >/dev/null
# A unique project ensures cleanup cannot target the developer's existing containers or data.
core_project="ledgerforge-core-check-$(date -u +%Y%m%d%H%M%S)-$$"
export API_PORT=15901 POSTGRES_PORT=15902 REDIS_PORT=15903 RABBITMQ_PORT=15904 RABBITMQ_MANAGEMENT_PORT=15905
export JWT_SIGNING_KEY="$(openssl rand -base64 48)"
# Bounded local evidence polling for the verification's combined backlog; normal development defaults to ten.
export CORE_EVIDENCE_PER_MINUTE=60
core_compose=(docker compose -p "$core_project" -f docker-compose.yml -f deploy/local/compose.core.yml)
cleanup() { "${core_compose[@]}" down --volumes --remove-orphans; }
trap cleanup EXIT
"${core_compose[@]}" up --build --detach --wait --wait-timeout 180
CORE_SMOKE_URL="http://127.0.0.1:${API_PORT}" python3 -B scripts/smoke-core-http.py
"${core_compose[@]}" stop worker rabbitmq
CORE_SMOKE_URL="http://127.0.0.1:${API_PORT}" python3 -B scripts/smoke-core-http.py
"${core_compose[@]}" up --detach --wait --wait-timeout 180 rabbitmq worker
CORE_SMOKE_URL="http://127.0.0.1:${API_PORT}" CORE_SMOKE_WAIT_FOR_AUDIT=true python3 -B scripts/smoke-core-http.py
