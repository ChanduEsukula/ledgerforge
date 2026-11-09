#!/usr/bin/env bash
# LedgerForge — Payment Reliability & Investigation Demonstration Runner
# Executes focused tests verifying 7 payment reliability guarantees on isolated test infrastructure.
# Precise Boundaries:
#   - Response Loss: In-memory delegating handler drops HTTP response after confirmed PostgreSQL commit (simulating socket disconnect).
#   - Worker Interruption: Persisted PostgreSQL lease claim with simulated worker crash/interruption via lease expiration.
#   - Lease Fencing: Enforced at database level via conditional predicate (WHERE lease_token = @token).
#   - Duplicate Delivery: Real transport message redelivery via RabbitMQ confirmed via MassTransit IConsumeObserver and deduplicated by DurableInbox.
#   - Investigation: Model-independent deterministic evidence synthesis without external LLM provider dependencies.

set -Eeuo pipefail

cd "$(dirname "$0")/.."

echo "========================================================================"
echo " LedgerForge Payment Reliability & Bounded Investigation Demonstration"
echo "========================================================================"

# Check prerequisites
if ! command -v dotnet >/dev/null 2>&1; then
  echo "ERROR: .NET 10 SDK ('dotnet') is required but not installed." >&2
  exit 1
fi

if ! command -v docker >/dev/null 2>&1; then
  echo "ERROR: Docker CLI ('docker') is required for test containers." >&2
  exit 1
fi

if ! docker info >/dev/null 2>&1; then
  echo "ERROR: Docker daemon is not running. Please start Docker." >&2
  exit 1
fi

echo "Prerequisites verified (.NET SDK + Docker daemon active)."
echo "Executing supporting reliability and lease-fencing test suites..."
echo ""

FILTER="FullyQualifiedName~PaymentReliabilityDemonstrationTests|FullyQualifiedName~OutboxMessageClaimerTests.should_reject_completion_from_old_lease_owner"

OUTPUT_FILE="$(mktemp /tmp/ledgerforge-reliability-run.XXXXXX)"
trap 'rm -f "$OUTPUT_FILE"' EXIT

set +e
dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj \
  -c Release \
  --filter "$FILTER" \
  --logger "console;verbosity=normal" 2>&1 | tee "$OUTPUT_FILE"
TEST_EXIT="${PIPESTATUS[0]}"
set -e

if [[ "$TEST_EXIT" -ne 0 ]]; then
  echo ""
  echo "ERROR: Demonstration test suite execution failed (exit code: $TEST_EXIT)." >&2
  exit "$TEST_EXIT"
fi

# Verify matching tests actually executed
PASSED_COUNT=$(grep -oE "Passed:[[:space:]]+[0-9]+" "$OUTPUT_FILE" | awk '{print $2}' | tail -n 1 || echo "0")

if [[ -z "$PASSED_COUNT" || "$PASSED_COUNT" -lt 2 ]]; then
  echo ""
  echo "ERROR: Expected at least 2 matching verification tests to execute, but found: ${PASSED_COUNT:-0}." >&2
  exit 1
fi

cat << EOF

========================================================================
 Reliability Guarantees Verified (${PASSED_COUNT} tests passed):
 [x] 1. Exact-Key Recovery:
        Boundary: Simulated transport connection reset / dropped response after server database commit.
        Behavior: Recovered via retained original Idempotency-Key lookup from server idempotency store.
        Supporting Test: PaymentReliabilityDemonstrationTests
 [x] 2. Single Financial Effect:
        Boundary: Exact double-entry ledger balance with minor-unit precision.
        Behavior: No double debit on retry (\$1,000.00 baseline -> \$943.00 balance for two \$28.50 payments).
        Supporting Test: PaymentReliabilityDemonstrationTests
 [x] 3. Disjoint Idempotency:
        Boundary: Server-side uniqueness and request scoping.
        Behavior: Pre-commit lookup for uncommitted key returns 404, never collides with identical payment.
        Supporting Test: PaymentReliabilityDemonstrationTests
 [x] 4. Worker Interruption & Outbox State:
        Boundary: Outbox claim persisted in PostgreSQL; worker interruption simulated via lease expiration.
        Behavior: Outbox message safely retained in Processing state; retry count incremented.
        Supporting Test: PaymentReliabilityDemonstrationTests
 [x] 5. Lease Fencing & Stale-Owner Rejection:
        Boundary: Database-level conditional UPDATE predicate (WHERE lease_token = @token).
        Behavior: Reclaimed lease assigns new token; stale worker completion rejected (0 rows updated).
        Supporting Tests: PaymentReliabilityDemonstrationTests & OutboxMessageClaimerTests.should_reject_completion_from_old_lease_owner
 [x] 6. Observable Duplicate Delivery Absorption:
        Boundary: RabbitMQ transport message redelivery confirmed consumed via MassTransit IConsumeObserver.
        Behavior: DurableInbox deduplicates on (consumer, message_id) -> exactly 1 audit receipt.
        Supporting Test: PaymentReliabilityDemonstrationTests
 [x] 7. Model-Independent Investigation:
        Boundary: Zero-LLM dependency; server-side role authorization.
        Behavior: Admin-only endpoint aggregates Payment, Delivery, Journal, Idempotency, and Risk tools.
        Supporting Test: PaymentReliabilityDemonstrationTests
========================================================================
EOF
