#!/usr/bin/env bash
set -Eeuo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$script_dir/.."

echo "Stopping LedgerForge..."

# Compose requires this variable even when stopping containers.
# The value is not used to authenticate or start the API.
export JWT_SIGNING_KEY="${JWT_SIGNING_KEY:-$(openssl rand -base64 48)}"
export API_PORT="${API_PORT:-5001}"

"$script_dir/project-local.sh" stop --compose

echo "LedgerForge stopped. Database volumes were preserved."
