#!/usr/bin/env bash
# Fail-closed Azure Container Apps one-shot migration execution gate.
# Starts the specified migration job, captures its exact execution name,
# and polls until terminal Succeeded status. Fails closed (exit 1) on
# timeout, empty/malformed execution name, empty status, unrecognized status,
# non-zero Azure CLI exit, or any terminal non-Succeeded status.

set +x
set -Eeuo pipefail

RESOURCE_GROUP="${1:?Usage: $0 <resource-group> <job-name> [timeout-seconds] [poll-interval-seconds]}"
JOB_NAME="${2:?Usage: $0 <resource-group> <job-name> [timeout-seconds] [poll-interval-seconds]}"
TIMEOUT_SECONDS="${3:-360}"
POLL_INTERVAL_SECONDS="${4:-5}"

if ! [[ "$TIMEOUT_SECONDS" =~ ^[1-9][0-9]*$ ]]; then
  echo "ERROR: timeout-seconds must be a positive integer." >&2
  exit 1
fi

if ! [[ "$POLL_INTERVAL_SECONDS" =~ ^[0-9]+$ ]]; then
  echo "ERROR: poll-interval-seconds must be a non-negative integer." >&2
  exit 1
fi

az_query() {
  local output
  if ! output="$(az "$@" --only-show-errors -o tsv 2>/dev/null)"; then
    echo "ERROR: Azure CLI query failed; refusing to continue." >&2
    return 1
  fi
  printf '%s' "$output" | tr -d '\r\n'
}

execution="$(az_query containerapp job start \
  --resource-group "$RESOURCE_GROUP" \
  --name "$JOB_NAME" \
  --query name)"

if ! [[ "$execution" =~ ^[a-zA-Z0-9-]+$ ]]; then
  echo "ERROR: Missing or invalid migration execution name; rollout refused." >&2
  exit 1
fi

echo "Started migration execution: ${execution}"

deadline=$((SECONDS + TIMEOUT_SECONDS))
succeeded=false

while (( SECONDS < deadline )); do
  status="$(az_query containerapp job execution show \
    --resource-group "$RESOURCE_GROUP" \
    --name "$JOB_NAME" \
    --job-execution-name "$execution" \
    --query properties.status)"

  case "$status" in
    Succeeded)
      echo "PASS: Migration job execution ${execution} succeeded."
      succeeded=true
      break
      ;;
    Failed|Stopped|Degraded|Canceled|Cancelled)
      echo "ERROR: Migration job execution ${execution} terminated with status '${status}'. Rollout refused." >&2
      exit 1
      ;;
    Running|Processing|Pending|Unknown)
      sleep "$POLL_INTERVAL_SECONDS"
      ;;
    '')
      echo "ERROR: Migration job execution ${execution} returned an empty status. Rollout refused." >&2
      exit 1
      ;;
    *)
      echo "ERROR: Migration job execution ${execution} returned unrecognized status '${status}'. Rollout refused." >&2
      exit 1
      ;;
  esac
done

if [[ "$succeeded" != "true" ]]; then
  echo "ERROR: Migration job execution ${execution} timed out after ${TIMEOUT_SECONDS}s without reaching Succeeded. Rollout refused." >&2
  exit 1
fi
