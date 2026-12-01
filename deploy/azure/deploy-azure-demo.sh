#!/usr/bin/env bash
# LedgerForge — Minimal Azure Container Apps Portfolio Deployment Runbook Script
# Supports hybrid external-neon (default, $0 Neon Free PostgreSQL) and optional azure-postgres.
# Default --dry-run prints operation names only and never invokes Azure.
# Usage:
#   bash deploy/azure/deploy-azure-demo.sh --dry-run
#   bash deploy/azure/deploy-azure-demo.sh --check-prereqs
#   bash deploy/azure/deploy-azure-demo.sh --execute
#   bash deploy/azure/deploy-azure-demo.sh --stop
#   bash deploy/azure/deploy-azure-demo.sh --start
#   bash deploy/azure/deploy-azure-demo.sh --rollback <revision-name>
#   bash deploy/azure/deploy-azure-demo.sh --teardown

set +x # Never trace secret-bearing arguments, even under bash -x.
set -Eeuo pipefail

MODE="${1:---dry-run}"
ARG2="${2:-}"

AZURE_LOCATION="${AZURE_LOCATION:-northcentralus}"
AZURE_RESOURCE_GROUP="${AZURE_RESOURCE_GROUP:-rg-ledgerforge-prod}"
ACA_ENVIRONMENT_NAME="${ACA_ENVIRONMENT_NAME:-cae-ledgerforge-demo}"
DATABASE_MODE="${DATABASE_MODE:-external-neon}"
POSTGRES_SERVER_NAME="${POSTGRES_SERVER_NAME:-pg-ledgerforge-demo}"
POSTGRES_DB_NAME="${POSTGRES_DB_NAME:-banking_api}"
POSTGRES_ADMIN_USER="${POSTGRES_ADMIN_USER:-banking}"
API_APP_NAME="${API_APP_NAME:-ledgerforge-api}"
WORKER_APP_NAME="${WORKER_APP_NAME:-ledgerforge-worker}"
ML_APP_NAME="${ML_APP_NAME:-ledgerforge-ml}"
RABBITMQ_APP_NAME="${RABBITMQ_APP_NAME:-rabbitmq}"
MIGRATE_JOB_NAME="${MIGRATE_JOB_NAME:-ledgerforge-migrate}"
API_IMAGE="${API_IMAGE:-ghcr.io/chanduesukula/ledgerforge-api:latest}"
WORKER_IMAGE="${WORKER_IMAGE:-ghcr.io/chanduesukula/ledgerforge-worker:latest}"
ML_IMAGE="${ML_IMAGE:-}"
ML_API_KEY="${ML_API_KEY:-}"
USE_INTERNAL_RABBITMQ="${USE_INTERNAL_RABBITMQ:-true}"
RABBITMQ_HOST="${RABBITMQ_HOST:-rabbitmq}"
RABBITMQ_PORT="${RABBITMQ_PORT:-5672}"
RABBITMQ_VHOST="${RABBITMQ_VHOST:-/}"
RABBITMQ_USE_SSL="${RABBITMQ_USE_SSL:-false}"

case "$DATABASE_MODE" in
  external-neon|azure-postgres) ;;
  *) echo "ERROR: DATABASE_MODE must be 'external-neon' or 'azure-postgres'." >&2; exit 1 ;;
esac

# Do not attempt regex redaction of arbitrary passwords (spaces/quotes are valid).
# Suppress CLI bodies/errors too: provisioning responses can contain secret values.
run_cmd() {
  printf '[%s] %s %s %s (arguments/output withheld)\n' "${MODE#--}" "$1" "${2:-}" "${3:-}"
  if [[ "$MODE" != "--dry-run" ]]; then
    if ! "$@" --only-show-errors --output none >/dev/null 2>&1; then
      echo "ERROR: Azure operation failed; inspect resource status securely (do not enable shell/CLI debug)." >&2
      return 1
    fi
  fi
}

# Only use for queries whose result is a non-secret identifier or state.
az_read() {
  if ! az "$@" --only-show-errors -o tsv 2>/dev/null; then
    echo "ERROR: Azure state query failed; refusing to continue." >&2
    return 1
  fi
}

wait_for_migration() {
  local execution status deadline
  if [[ "$MODE" == "--dry-run" ]]; then
    echo '[dry-run] Start migration, capture returned name; poll execution show for that exact name; require Succeeded.'
    return
  fi
  execution="$(az_read containerapp job start --resource-group "$AZURE_RESOURCE_GROUP" \
    --name "$MIGRATE_JOB_NAME" --query name)"
  [[ "$execution" =~ ^[a-zA-Z0-9-]+$ ]] || { echo 'ERROR: Missing/invalid migration execution name.' >&2; return 1; }
  printf 'Migration execution: %s\n' "$execution"
  deadline=$((SECONDS + ${MIGRATION_TIMEOUT_SECONDS:-660}))
  while (( SECONDS < deadline )); do
    status="$(az_read containerapp job execution show --resource-group "$AZURE_RESOURCE_GROUP" \
      --name "$MIGRATE_JOB_NAME" --job-execution-name "$execution" --query properties.status)"
    case "$status" in
      Succeeded) echo 'Database migration succeeded; rollout gate passed.'; return ;;
      Failed|Stopped|Degraded|Canceled|Cancelled) echo 'ERROR: Migration terminated unsuccessfully; rollout refused.' >&2; return 1 ;;
      Running|Processing|Pending|'') ;;
      *) echo 'ERROR: Unknown migration status; rollout refused.' >&2; return 1 ;;
    esac
    sleep 5
  done
  echo 'ERROR: Migration deadline exceeded; rollout refused. Job may still be running; inspect before any retry.' >&2
  return 1
}

check_prereqs() {
  echo "=== Checking Azure CLI & Prerequisite Providers (Redacted; DATABASE_MODE=${DATABASE_MODE}) ==="
  if ! command -v az >/dev/null 2>&1; then
    echo "BLOCKED: Azure CLI ('az') is not installed on this machine."
    echo "Install on macOS via: brew install azure-cli"
    return 1
  fi

  if ! az account show >/dev/null 2>&1; then
    echo "BLOCKED: Not logged in to Azure CLI. Run: az login"
    return 1
  fi

  echo "Authenticated Azure account detected (subscription IDs intentionally redacted)."
  local providers=(Microsoft.App Microsoft.OperationalInsights)
  if [[ "$DATABASE_MODE" == "azure-postgres" ]]; then
    providers+=(Microsoft.DBforPostgreSQL)
  fi
  local ns state
  for ns in "${providers[@]}"; do
    state="$(az provider show --namespace "$ns" --query "registrationState" -o tsv 2>/dev/null || echo "Unknown")"
    printf 'Provider %-32s : %s\n' "$ns" "$state"
    if [[ "$MODE" == "--execute" && "$state" != Registered ]]; then
      echo 'BLOCKED: Required provider is not Registered; helper will not register it.' >&2
      return 1
    fi
  done
}

case "$MODE" in
  --check-prereqs)
    check_prereqs
    ;;

  --dry-run|--execute)
    if [[ "$MODE" == "--execute" ]]; then
      check_prereqs
      : "${JWT_SIGNING_KEY:?Set JWT_SIGNING_KEY (base64 >=32 bytes) before running --execute}"
      : "${RABBITMQ_USERNAME:?Set RABBITMQ_USERNAME before running --execute}"
      : "${RABBITMQ_PASSWORD:?Set RABBITMQ_PASSWORD before running --execute}"
      : "${POSTGRES_RUNTIME_CONNECTION:?Set least-privilege runtime connection (TLS Require/VerifyFull)}"
      : "${POSTGRES_MIGRATION_CONNECTION:?Set dedicated migration connection (TLS Require/VerifyFull)}"
      if [[ "$DATABASE_MODE" == "azure-postgres" ]]; then
        : "${POSTGRES_ADMIN_PASSWORD:?Set POSTGRES_ADMIN_PASSWORD before running --execute with azure-postgres}"
        : "${POSTGRES_ALLOWED_IPS:?Set reviewed narrow PostgreSQL firewall addresses (no broad Azure-services rule)}"
        [[ "$POSTGRES_ALLOWED_IPS" != *0.0.0.0* ]] || { echo 'ERROR: Broad Azure-services firewall access refused.' >&2; exit 1; }
      else
        [[ "$POSTGRES_RUNTIME_CONNECTION" == *SslMode=Require* || "$POSTGRES_RUNTIME_CONNECTION" == *SslMode=VerifyFull* || "$POSTGRES_RUNTIME_CONNECTION" == *sslmode=require* || "$POSTGRES_RUNTIME_CONNECTION" == *sslmode=verify-full* ]] || { echo 'ERROR: External Neon runtime connection must enforce TLS (SslMode=Require or VerifyFull).' >&2; exit 1; }
        [[ "$POSTGRES_MIGRATION_CONNECTION" == *SslMode=Require* || "$POSTGRES_MIGRATION_CONNECTION" == *SslMode=VerifyFull* || "$POSTGRES_MIGRATION_CONNECTION" == *sslmode=require* || "$POSTGRES_MIGRATION_CONNECTION" == *sslmode=verify-full* ]] || { echo 'ERROR: External Neon migration connection must enforce TLS (SslMode=Require or VerifyFull).' >&2; exit 1; }
      fi
      [[ "$API_IMAGE" == *@sha256:* && "$WORKER_IMAGE" == *@sha256:* ]] || { echo 'ERROR: Pin API and worker images by digest.' >&2; exit 1; }
      if [[ -n "$ML_IMAGE" ]]; then
        [[ "$ML_IMAGE" == *@sha256:* ]] || { echo 'ERROR: Pin ML image by digest.' >&2; exit 1; }
        : "${ML_API_KEY:?Set ML_API_KEY before running --execute with ML_IMAGE}"
      fi
      [[ "$USE_INTERNAL_RABBITMQ" == false && "$RABBITMQ_USE_SSL" == true && "$RABBITMQ_PORT" == 5671 ]] || { echo 'ERROR: Use reviewed external AMQPS; internal ephemeral broker is dry-run only.' >&2; exit 1; }
    else
      echo "=== DRY-RUN MODE (DATABASE_MODE=${DATABASE_MODE}): No Azure resources will be created or modified ==="
    fi

    PG_CONN="Host=${POSTGRES_SERVER_NAME}.postgres.database.azure.com;Port=5432;Database=${POSTGRES_DB_NAME};Username=${POSTGRES_ADMIN_USER};Password=${POSTGRES_ADMIN_PASSWORD:-<REDACTED_PG_PASSWORD>};SslMode=VerifyFull"

    echo "--- Step 1: Provider registration must already be approved and complete (helper does not register). ---"

    echo "--- Step 2: Create Resource Group (${AZURE_RESOURCE_GROUP} in ${AZURE_LOCATION}) ---"
    run_cmd az group create --name "$AZURE_RESOURCE_GROUP" --location "$AZURE_LOCATION"

    if [[ "$DATABASE_MODE" == "azure-postgres" ]]; then
      echo "--- Step 3: Provision Azure Database for PostgreSQL Flexible Server (Standard_B1ms, PG 16) ---"
      run_cmd az postgres flexible-server create \
        --resource-group "$AZURE_RESOURCE_GROUP" \
        --name "$POSTGRES_SERVER_NAME" \
        --location "$AZURE_LOCATION" \
        --tier Burstable \
        --sku-name Standard_B1ms \
        --version 16 \
        --storage-size 32 \
        --storage-auto-grow Disabled \
        --backup-retention 7 \
        --admin-user "$POSTGRES_ADMIN_USER" \
        --admin-password "${POSTGRES_ADMIN_PASSWORD:-<REDACTED_PG_PASSWORD>}" \
        --public-access "${POSTGRES_ALLOWED_IPS:-None}"

      run_cmd az postgres flexible-server db create \
        --resource-group "$AZURE_RESOURCE_GROUP" \
        --server-name "$POSTGRES_SERVER_NAME" \
        --database-name "$POSTGRES_DB_NAME"
    else
      echo "--- Step 3: Using External Neon Free PostgreSQL over TLS (skipping Azure PostgreSQL provisioning) ---"
    fi

    echo "--- Step 4: Create Azure Container Apps Consumption Environment ---"
    run_cmd az containerapp env create \
      --resource-group "$AZURE_RESOURCE_GROUP" \
      --name "$ACA_ENVIRONMENT_NAME" \
      --location "$AZURE_LOCATION"

    if [[ "$USE_INTERNAL_RABBITMQ" == "true" ]]; then
      echo "--- Step 5: Deploy Internal RabbitMQ Container App (TCP 5672, No External Exposure) ---"
      run_cmd az containerapp create \
        --resource-group "$AZURE_RESOURCE_GROUP" \
        --name "$RABBITMQ_APP_NAME" \
        --environment "$ACA_ENVIRONMENT_NAME" \
        --image "rabbitmq:3-alpine" \
        --cpu 0.25 --memory 0.5Gi \
        --min-replicas 1 --max-replicas 1 \
        --ingress internal --target-port 5672 --transport tcp \
        --secrets "rmq-pass=${RABBITMQ_PASSWORD:-<REDACTED_RMQ_PASSWORD>}" \
        --env-vars "RABBITMQ_DEFAULT_USER=${RABBITMQ_USERNAME:-ledgerforge}" "RABBITMQ_DEFAULT_PASS=secretref:rmq-pass"
    fi

    echo "--- Step 6: Create & Execute One-Time EF Core Migration Job (--migrate-only) ---"
    run_cmd az containerapp job create \
      --resource-group "$AZURE_RESOURCE_GROUP" \
      --name "$MIGRATE_JOB_NAME" \
      --environment "$ACA_ENVIRONMENT_NAME" \
      --trigger-type Manual \
      --replica-timeout 300 \
      --replica-retry-limit 1 \
      --replica-completion-count 1 \
      --parallelism 1 \
      --image "$API_IMAGE" \
      --cpu 0.5 --memory 1.0Gi \
      --secrets "pg-conn=${POSTGRES_MIGRATION_CONNECTION:-$PG_CONN}" "jwt-key=${JWT_SIGNING_KEY:-<REDACTED_JWT_KEY>}" \
      --env-vars \
        "ASPNETCORE_ENVIRONMENT=Production" \
        "ConnectionStrings__Postgres=secretref:pg-conn" \
        "Database__ApplyMigrationsOnStartup=false" \
        "Jwt__Issuer=Banking.Api" \
        "Jwt__Audience=Banking.Api" \
        "Jwt__SigningKey=secretref:jwt-key" \
      --command "dotnet" --args "Banking.Api.dll" "--migrate-only"

    wait_for_migration

    ML_SECRETS=()
    ML_ENV=()
    if [[ -n "$ML_IMAGE" ]]; then
      echo "--- Step 6b: Deploy Internal-Only Python FastAPI ML Service (Scale-to-Zero) ---"
      run_cmd az containerapp create \
        --resource-group "$AZURE_RESOURCE_GROUP" \
        --name "$ML_APP_NAME" \
        --environment "$ACA_ENVIRONMENT_NAME" \
        --image "$ML_IMAGE" \
        --cpu 0.5 --memory 1.0Gi \
        --min-replicas 0 --max-replicas 1 \
        --ingress internal --target-port 8001 --transport auto \
        --secrets "ml-api-key=${ML_API_KEY:-<REDACTED_ML_KEY>}" \
        --env-vars \
          "LEDGERFORGE_ML_ENV=production" \
          "LEDGERFORGE_ML_API_KEY=secretref:ml-api-key" \
          "LEDGERFORGE_ML_RATE_LIMIT_PER_MIN=60"

      if [[ "$MODE" == "--dry-run" ]]; then
        ML_FQDN="${ML_APP_NAME}.internal.dry-run"
      else
        ML_FQDN="$(az_read containerapp show --resource-group "$AZURE_RESOURCE_GROUP" --name "$ML_APP_NAME" --query properties.configuration.ingress.fqdn)"
      fi
      ML_SECRETS=("ml-api-key=${ML_API_KEY:-<REDACTED_ML_KEY>}")
      ML_ENV=("MlService__BaseUrl=https://${ML_FQDN}" "MlService__ApiKey=secretref:ml-api-key")
    fi

    echo "--- Step 7: Deploy Single-Origin React UI + .NET 10 API + ML Proxy ---"
    api_secrets=("pg-conn=${POSTGRES_RUNTIME_CONNECTION:-$PG_CONN}" "jwt-key=${JWT_SIGNING_KEY:-<REDACTED_JWT_KEY>}")
    api_env=(
      "ASPNETCORE_ENVIRONMENT=Production"
      "ASPNETCORE_URLS=http://+:8080"
      "ConnectionStrings__Postgres=secretref:pg-conn"
      "Database__ApplyMigrationsOnStartup=false"
      "Demo__Enabled=true"
      "Demo__MaxSessionsPerDay=100"
      "Demo__MaxSessionsPerIpPerHour=10"
      "Jwt__Issuer=Banking.Api"
      "Jwt__Audience=Banking.Api"
      "Jwt__SigningKey=secretref:jwt-key"
      "Investigations__Enabled=false"
      "MoneyAssistant__Enabled=false"
    )
    if [[ ${#ML_SECRETS[@]} -gt 0 ]]; then
      api_secrets+=("${ML_SECRETS[@]}")
      api_env+=("${ML_ENV[@]}")
    fi

    run_cmd az containerapp create \
      --resource-group "$AZURE_RESOURCE_GROUP" \
      --name "$API_APP_NAME" \
      --environment "$ACA_ENVIRONMENT_NAME" \
      --image "$API_IMAGE" \
      --cpu 0.5 --memory 1.0Gi \
      --min-replicas 0 --max-replicas 2 \
      --ingress external --target-port 8080 --transport auto \
      --secrets "${api_secrets[@]}" \
      --env-vars "${api_env[@]}"

    echo "--- Step 8: Deploy Background Outbox & Audit Worker ---"
    run_cmd az containerapp create \
      --resource-group "$AZURE_RESOURCE_GROUP" \
      --name "$WORKER_APP_NAME" \
      --environment "$ACA_ENVIRONMENT_NAME" \
      --image "$WORKER_IMAGE" \
      --cpu 0.25 --memory 0.5Gi \
      --min-replicas 1 --max-replicas 1 \
      --secrets \
        "pg-conn=${POSTGRES_RUNTIME_CONNECTION:-$PG_CONN}" \
        "rmq-pass=${RABBITMQ_PASSWORD:-<REDACTED_RMQ_PASSWORD>}" \
      --env-vars \
        "DOTNET_ENVIRONMENT=Production" \
        "ConnectionStrings__Postgres=secretref:pg-conn" \
        "RabbitMq__Host=${RABBITMQ_HOST}" \
        "RabbitMq__Port=${RABBITMQ_PORT}" \
        "RabbitMq__VirtualHost=${RABBITMQ_VHOST}" \
        "RabbitMq__UseSsl=${RABBITMQ_USE_SSL}" \
        "RabbitMq__Username=${RABBITMQ_USERNAME:-ledgerforge}" \
        "RabbitMq__Password=secretref:rmq-pass"
    ;;

  --stop)
    check_prereqs
    echo "=== Stopping Compute Between Demonstrations to Minimize Azure Spend (DATABASE_MODE=${DATABASE_MODE}) ==="
    if [[ "$DATABASE_MODE" == "azure-postgres" ]]; then
      echo "NOTE ON RESIDUAL COSTS & LIFECYCLE:"
      echo "  - Azure Database for PostgreSQL Flexible Server will automatically restart after 7 days if left stopped."
      echo "  - Storage allocation (32 GiB managed disk) continues to incur nominal storage charges."
    else
      echo "NOTE: Neon Free PostgreSQL scales to zero automatically (\$0.00/mo when stopped)."
    fi

    # Deactivate API too: min=0 alone still permits public traffic to wake it.
    apps_to_deactivate=("$API_APP_NAME" "$WORKER_APP_NAME")
    if [[ -n "$ML_IMAGE" || -n "${ML_REVISION:-}" ]]; then
      apps_to_deactivate+=("$ML_APP_NAME")
    fi
    if [[ "$USE_INTERNAL_RABBITMQ" == "true" ]]; then
      apps_to_deactivate+=("$RABBITMQ_APP_NAME")
    fi
    for app in "${apps_to_deactivate[@]}"; do
      active_revs="$(az_read containerapp revision list --resource-group "$AZURE_RESOURCE_GROUP" --name "$app" --query "[?properties.active].name")"
      while IFS= read -r rev; do
        [[ -n "$rev" ]] || continue
        printf 'Stopping revision (retain in launch manifest): %s %s\n' "$app" "$rev"
        run_cmd az containerapp revision deactivate --resource-group "$AZURE_RESOURCE_GROUP" --name "$app" --revision "$rev"
      done <<< "$active_revs"
    done

    if [[ "$DATABASE_MODE" == "azure-postgres" ]]; then
      run_cmd az postgres flexible-server stop --resource-group "$AZURE_RESOURCE_GROUP" --name "$POSTGRES_SERVER_NAME"
    fi
    ;;

  --start)
    check_prereqs
    echo "=== Starting Portfolio Environment Before Interview Demonstration (DATABASE_MODE=${DATABASE_MODE}) ==="
    : "${API_REVISION:?Set API_REVISION from approved launch manifest}"
    : "${WORKER_REVISION:?Set WORKER_REVISION from approved launch manifest}"
    apps_to_activate=("$WORKER_APP_NAME" "$API_APP_NAME")
    revisions_to_activate=("$WORKER_REVISION" "$API_REVISION")
    if [[ -n "${ML_REVISION:-}" ]]; then
      apps_to_activate=("$ML_APP_NAME" "${apps_to_activate[@]}")
      revisions_to_activate=("$ML_REVISION" "${revisions_to_activate[@]}")
    fi
    if [[ "$USE_INTERNAL_RABBITMQ" == "true" ]]; then
      : "${RABBITMQ_REVISION:?Set retained broker revision from launch manifest}"
      apps_to_activate=("$RABBITMQ_APP_NAME" "${apps_to_activate[@]}")
      revisions_to_activate=("$RABBITMQ_REVISION" "${revisions_to_activate[@]}")
    fi
    # Validate every target before starting anything; never infer latest from list order.
    for i in "${!apps_to_activate[@]}"; do
      found="$(az_read containerapp revision show --resource-group "$AZURE_RESOURCE_GROUP" --name "${apps_to_activate[$i]}" --revision "${revisions_to_activate[$i]}" --query name)"
      [[ "$found" == "${revisions_to_activate[$i]}" ]] || { echo 'ERROR: Intended revision not found.' >&2; exit 1; }
      active_revs="$(az_read containerapp revision list --resource-group "$AZURE_RESOURCE_GROUP" --name "${apps_to_activate[$i]}" --query "[?properties.active].name")"
      while IFS= read -r rev; do
        [[ -z "$rev" || "$rev" == "$found" ]] || { echo 'ERROR: Unexpected active revision; resolve before start.' >&2; exit 1; }
      done <<< "$active_revs"
    done
    if [[ "$DATABASE_MODE" == "azure-postgres" ]]; then
      run_cmd az postgres flexible-server start --resource-group "$AZURE_RESOURCE_GROUP" --name "$POSTGRES_SERVER_NAME"
      state="$(az_read postgres flexible-server show --resource-group "$AZURE_RESOURCE_GROUP" --name "$POSTGRES_SERVER_NAME" --query state)"
      [[ "$state" == Ready ]] || { echo 'ERROR: Database is not Ready; application activation refused.' >&2; exit 1; }
    fi
    for i in "${!apps_to_activate[@]}"; do
      run_cmd az containerapp revision activate --resource-group "$AZURE_RESOURCE_GROUP" --name "${apps_to_activate[$i]}" --revision "${revisions_to_activate[$i]}"
    done
    echo 'Activation requested; verify API traffic target, probes, worker topology/progress and HTTPS before announcing availability.'
    ;;

  --rollback)
    check_prereqs
    : "${ARG2:?Pass the target revision name: bash deploy/azure/deploy-azure-demo.sh --rollback <revision-name>}"
    echo 'BLOCKED: API-only traffic rollback is unsafe without paired worker/schema compatibility review.' >&2
    echo 'Follow the coordinated rollback sequence in docs/engineering/azure-demo-plan.md.' >&2
    exit 1
    ;;

  --teardown)
    check_prereqs
    echo "=== Deleting Resource Group (${AZURE_RESOURCE_GROUP}) and All Paid Resources ==="
    run_cmd az group delete --name "$AZURE_RESOURCE_GROUP" --yes
    ;;

  *)
    echo "Usage: $0 [--dry-run | --check-prereqs | --execute | --stop | --start | --rollback <rev> | --teardown]"
    exit 1
    ;;
esac
