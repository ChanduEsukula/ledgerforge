#!/usr/bin/env bash
set -Eeuo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$script_dir/.."

command -v docker >/dev/null || {
  echo "Error: Docker is not installed."
  exit 1
}

if ! docker info >/dev/null 2>&1; then
  echo "Error: Docker is not running. Start Docker Desktop first."
  exit 1
fi

export API_PORT="${API_PORT:-5001}"

if [[ -z "${JWT_SIGNING_KEY:-}" ]]; then
  export JWT_SIGNING_KEY="$(openssl rand -base64 48)"
  echo "Generated a temporary JWT signing key for this session."
fi

echo "Starting LedgerForge..."
COMPOSE_BUILD=1 "$script_dir/project-local.sh" start --compose

echo ""
echo "LedgerForge started."
echo "API:     http://localhost:${API_PORT}"
echo "Swagger: http://localhost:${API_PORT}/swagger"
echo "Health:  http://localhost:${API_PORT}/health/ready"
echo ""
echo "Check services: docker compose ps"
