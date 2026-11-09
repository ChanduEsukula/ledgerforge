#!/usr/bin/env bash
# LedgerForge — Minimal Azure Container Apps Portfolio Deployment Runbook Script
# Default mode is --dry-run (prints exact commands and checks prerequisites without creating resources).
# Usage:
#   bash deploy/azure/deploy-azure-demo.sh --dry-run
#   bash deploy/azure/deploy-azure-demo.sh --check-prereqs
#   bash deploy/azure/deploy-azure-demo.sh --execute
#   bash deploy/azure/deploy-azure-demo.sh --stop
#   bash deploy/azure/deploy-azure-demo.sh --start
#   bash deploy/azure/deploy-azure-demo.sh --rollback <revision-name>
#   bash deploy/azure/deploy-azure-demo.sh --teardown

set -Eeuo pipefail

MODE="${1:---dry-run}"
ARG2="${2:-}"

AZURE_LOCATION="${AZURE_LOCATION:-eastus2}"
AZURE_RESOURCE_GROUP="${AZURE_RESOURCE_GROUP:-rg-ledgerforge-demo}"
ACA_ENVIRONMENT_NAME="${ACA_ENVIRONMENT_NAME:-cae-ledgerforge-demo}"
POSTGRES_SERVER_NAME="${POSTGRES_SERVER_NAME:-pg-ledgerforge-demo}"
POSTGRES_DB_NAME="${POSTGRES_DB_NAME:-banking_api}"
POSTGRES_ADMIN_USER="${POSTGRES_ADMIN_USER:-banking}"
API_APP_NAME="${API_APP_NAME:-ledgerforge-api}"
WORKER_APP_NAME="${WORKER_APP_NAME:-ledgerforge-worker}"
RABBITMQ_APP_NAME="${RABBITMQ_APP_NAME:-rabbitmq}"
MIGRATE_JOB_NAME="${MIGRATE_JOB_NAME:-ledgerforge-migrate}"
API_IMAGE="${API_IMAGE:-ghcr.io/chanduesukula/ledgerforge-api:latest}"
WORKER_IMAGE="${WORKER_IMAGE:-ghcr.io/chanduesukula/ledgerforge-worker:latest}"
USE_INTERNAL_RABBITMQ="${USE_INTERNAL_RABBITMQ:-true}"
RABBITMQ_HOST="${RABBITMQ_HOST:-rabbitmq}"
RABBITMQ_PORT="${RABBITMQ_PORT:-5672}"
RABBITMQ_VHOST="${RABBITMQ_VHOST:-/}"
RABBITMQ_USE_SSL="${RABBITMQ_USE_SSL:-false}"
MONEY_ASSISTANT_ENABLED="${MONEY_ASSISTANT_ENABLED:-false}"
MONEY_ASSISTANT_ENDPOINT="${MONEY_ASSISTANT_ENDPOINT:-https://api.openai.com/v1}"
MONEY_ASSISTANT_MODEL="${MONEY_ASSISTANT_MODEL:-gpt-4o-mini}"

sanitize_cmd() {
  local cmd="$*"
  # Mask passwords, connection strings, and secret values in output logs
  cmd="$(printf '%s' "$cmd" | sed -E \
    -e 's/(--admin-password)[= ][^ ]+/\1 [REDACTED]/g' \
    -e 's/(pg-conn=)[^ "]+/\1[REDACTED]/g' \
    -e 's/(jwt-key=)[^ "]+/\1[REDACTED]/g' \
    -e 's/(rmq-pass=)[^ "]+/\1[REDACTED]/g' \
    -e 's/(openai-key=)[^ "]+/\1[REDACTED]/g' \
    -e 's/(Password=)[^;]+;/\1[REDACTED];/g')"
  printf '%s' "$cmd"
}

run_cmd() {
  local sanitized
  sanitized="$(sanitize_cmd "$@")"
  if [[ "$MODE" == "--dry-run" ]]; then
    printf '[DRY-RUN] %s\n' "$sanitized"
  else
    printf '[EXEC] %s\n' "$sanitized"
    "$@"
  fi
}

check_prereqs() {
  echo "=== Checking Azure CLI & Prerequisite Providers (Redacted) ==="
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
  for ns in Microsoft.App Microsoft.DBforPostgreSQL Microsoft.OperationalInsights Microsoft.CostManagement; do
    state="$(az provider show --namespace "$ns" --query "registrationState" -o tsv 2>/dev/null || echo "Unknown")"
    printf 'Provider %-32s : %s\n' "$ns" "$state"
  done
}

case "$MODE" in
  --check-prereqs)
    check_prereqs
    ;;

  --dry-run|--execute)
    if [[ "$MODE" == "--execute" ]]; then
      check_prereqs
      : "${POSTGRES_ADMIN_PASSWORD:?Set POSTGRES_ADMIN_PASSWORD before running --execute}"
      : "${JWT_SIGNING_KEY:?Set JWT_SIGNING_KEY (base64 >=32 bytes) before running --execute}"
      : "${RABBITMQ_USERNAME:?Set RABBITMQ_USERNAME before running --execute}"
      : "${RABBITMQ_PASSWORD:?Set RABBITMQ_PASSWORD before running --execute}"
    else
      echo "=== DRY-RUN MODE: No Azure resources will be created or modified ==="
    fi

    PG_CONN="Host=${POSTGRES_SERVER_NAME}.postgres.database.azure.com;Port=5432;Database=${POSTGRES_DB_NAME};Username=${POSTGRES_ADMIN_USER};Password=${POSTGRES_ADMIN_PASSWORD:-<REDACTED_PG_PASSWORD>};SslMode=Require"

    echo "--- Step 1: Register Required Resource Providers ---"
    for ns in Microsoft.App Microsoft.DBforPostgreSQL Microsoft.OperationalInsights Microsoft.CostManagement; do
      run_cmd az provider register --namespace "$ns" --wait
    done

    echo "--- Step 2: Create Resource Group (${AZURE_RESOURCE_GROUP} in ${AZURE_LOCATION}) ---"
    run_cmd az group create --name "$AZURE_RESOURCE_GROUP" --location "$AZURE_LOCATION"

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
      --database-name "$POSTGRES_DB_NAME" \
      --public-access 0.0.0.0

    echo "--- Step 4: Create Azure Container Apps Consumption Environment ---"
    run_cmd az containerapp env create \
      --resource-group "$AZURE_RESOURCE_GROUP" \
      --name "$ACA_ENVIRONMENT_NAME" \
      --location "$AZURE_LOCATION"

    if [[ "$USE_INTERNAL_RABBITMQ" == "true" ]]; then
      echo "--- Step 5: Deploy Internal RabbitMQ Container App (TCP 5672, No External Exposure) ---"
      echo "NOTE on Broker Persistence:"
      echo "  - Internal RabbitMQ runs as an ephemeral container (rabbitmq:3-alpine) to eliminate broker hosting costs."
      echo "  - Unconsumed messages in RabbitMQ memory would not survive container restart without persistent volumes."
      echo "  - LedgerForge's transactional outbox guarantees that payment events remain durably persisted in PostgreSQL"
      echo "    until published and acknowledged. For high-availability production, swap with managed AMQPS (CloudAMQP)."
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
      --secrets "pg-conn=${PG_CONN}" "jwt-key=${JWT_SIGNING_KEY:-<REDACTED_JWT_KEY>}" \
      --env-vars \
        "ASPNETCORE_ENVIRONMENT=Production" \
        "ConnectionStrings__Postgres=secretref:pg-conn" \
        "Database__ApplyMigrationsOnStartup=false" \
        "Jwt__Issuer=Banking.Api" \
        "Jwt__Audience=Banking.Api" \
        "Jwt__SigningKey=secretref:jwt-key" \
      --command "dotnet" --args "Banking.Api.dll" "--migrate-only"

    run_cmd az containerapp job start \
      --resource-group "$AZURE_RESOURCE_GROUP" \
      --name "$MIGRATE_JOB_NAME"

    echo "Awaiting migration job terminal status (Succeeded)..."
    if [[ "$MODE" == "--dry-run" ]]; then
      printf '[DRY-RUN] az containerapp job execution list --resource-group "%s" --name "%s" --query "[0].properties.status" (poll until "Succeeded")\n' "$AZURE_RESOURCE_GROUP" "$MIGRATE_JOB_NAME"
    else
      timeout_seconds=300
      elapsed=0
      status=""
      while (( elapsed < timeout_seconds )); do
        status="$(az containerapp job execution list \
          --resource-group "$AZURE_RESOURCE_GROUP" \
          --name "$MIGRATE_JOB_NAME" \
          --query "[0].properties.status" -o tsv 2>/dev/null || echo "Running")"
        if [[ "$status" == "Succeeded" ]]; then
          echo "Database migration job succeeded."
          break
        elif [[ "$status" == "Failed" ]]; then
          echo "ERROR: Migration job failed! Aborting rollout before deploying services." >&2
          exit 1
        fi
        sleep 5
        elapsed=$(( elapsed + 5 ))
      done
      if [[ "$status" != "Succeeded" ]]; then
        echo "ERROR: Migration job timed out after ${timeout_seconds}s (last status: ${status}). Aborting rollout." >&2
        exit 1
      fi
    fi

    echo "--- Step 7: Deploy Single-Origin React UI + .NET 10 API + In-Process CardSim Model ---"
    run_cmd az containerapp create \
      --resource-group "$AZURE_RESOURCE_GROUP" \
      --name "$API_APP_NAME" \
      --environment "$ACA_ENVIRONMENT_NAME" \
      --image "$API_IMAGE" \
      --cpu 0.5 --memory 1.0Gi \
      --min-replicas 0 --max-replicas 2 \
      --ingress external --target-port 8080 --transport auto \
      --secrets \
        "pg-conn=${PG_CONN}" \
        "jwt-key=${JWT_SIGNING_KEY:-<REDACTED_JWT_KEY>}" \
        "openai-key=${MONEY_ASSISTANT_API_KEY:-none}" \
      --env-vars \
        "ASPNETCORE_ENVIRONMENT=Production" \
        "ASPNETCORE_URLS=http://+:8080" \
        "ConnectionStrings__Postgres=secretref:pg-conn" \
        "Database__ApplyMigrationsOnStartup=false" \
        "Demo__Enabled=true" \
        "Demo__MaxSessionsPerDay=100" \
        "Demo__MaxSessionsPerIpPerHour=10" \
        "Jwt__Issuer=Banking.Api" \
        "Jwt__Audience=Banking.Api" \
        "Jwt__SigningKey=secretref:jwt-key" \
        "MoneyAssistant__Enabled=${MONEY_ASSISTANT_ENABLED}" \
        "MoneyAssistant__Endpoint=${MONEY_ASSISTANT_ENDPOINT}" \
        "MoneyAssistant__Model=${MONEY_ASSISTANT_MODEL}" \
        "MoneyAssistant__ApiKey=secretref:openai-key"

    echo "--- Step 8: Deploy Background Outbox & Audit Worker ---"
    run_cmd az containerapp create \
      --resource-group "$AZURE_RESOURCE_GROUP" \
      --name "$WORKER_APP_NAME" \
      --environment "$ACA_ENVIRONMENT_NAME" \
      --image "$WORKER_IMAGE" \
      --cpu 0.25 --memory 0.5Gi \
      --min-replicas 1 --max-replicas 1 \
      --secrets \
        "pg-conn=${PG_CONN}" \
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
    echo "=== Stopping Compute Between Demonstrations to Minimize Azure Spend ==="
    echo "NOTE ON RESIDUAL COSTS & LIFECYCLE:"
    echo "  - Azure Database for PostgreSQL Flexible Server will automatically restart after 7 days if left stopped."
    echo "  - Storage allocation (32 GiB managed disk) and container images continue to incur nominal storage charges."

    # Scale API down to 0 replicas (HTTP consumption app scales cleanly to 0)
    run_cmd az containerapp update --resource-group "$AZURE_RESOURCE_GROUP" --name "$API_APP_NAME" --min-replicas 0

    # For non-HTTP apps (worker & rabbitmq), deactivating the active revision stops all running replicas without schema errors
    apps_to_deactivate=("$WORKER_APP_NAME")
    if [[ "$USE_INTERNAL_RABBITMQ" == "true" ]]; then
      apps_to_deactivate+=("$RABBITMQ_APP_NAME")
    fi

    for app in "${apps_to_deactivate[@]}"; do
      if [[ "$MODE" == "--dry-run" ]]; then
        printf '[DRY-RUN] az containerapp revision deactivate --resource-group "%s" --name "%s" --revision <active-revision>\n' "$AZURE_RESOURCE_GROUP" "$app"
      else
        active_revs="$(az containerapp revision list --resource-group "$AZURE_RESOURCE_GROUP" --name "$app" --query "[?properties.active].name" -o tsv 2>/dev/null || true)"
        if [[ -n "$active_revs" ]]; then
          for rev in $active_revs; do
            az containerapp revision deactivate --resource-group "$AZURE_RESOURCE_GROUP" --name "$app" --revision "$rev"
          done
        fi
      fi
    done

    run_cmd az postgres flexible-server stop --resource-group "$AZURE_RESOURCE_GROUP" --name "$POSTGRES_SERVER_NAME"
    ;;

  --start)
    check_prereqs
    echo "=== Starting Portfolio Environment Before Interview Demonstration ==="
    run_cmd az postgres flexible-server start --resource-group "$AZURE_RESOURCE_GROUP" --name "$POSTGRES_SERVER_NAME"

    # Reactivate revisions for worker and rabbitmq
    apps_to_activate=("$WORKER_APP_NAME")
    if [[ "$USE_INTERNAL_RABBITMQ" == "true" ]]; then
      apps_to_activate+=("$RABBITMQ_APP_NAME")
    fi

    for app in "${apps_to_activate[@]}"; do
      if [[ "$MODE" == "--dry-run" ]]; then
        printf '[DRY-RUN] az containerapp revision activate --resource-group "%s" --name "%s" --revision <latest-revision>\n' "$AZURE_RESOURCE_GROUP" "$app"
      else
        latest_rev="$(az containerapp revision list --resource-group "$AZURE_RESOURCE_GROUP" --name "$app" --query "[-1].name" -o tsv 2>/dev/null || true)"
        if [[ -n "$latest_rev" ]]; then
          az containerapp revision activate --resource-group "$AZURE_RESOURCE_GROUP" --name "$app" --revision "$latest_rev"
        fi
      fi
    done

    run_cmd az containerapp update --resource-group "$AZURE_RESOURCE_GROUP" --name "$API_APP_NAME" --min-replicas 1 --max-replicas 2
    ;;

  --rollback)
    check_prereqs
    : "${ARG2:?Pass the target revision name: bash deploy/azure/deploy-azure-demo.sh --rollback <revision-name>}"
    run_cmd az containerapp ingress traffic set \
      --resource-group "$AZURE_RESOURCE_GROUP" \
      --name "$API_APP_NAME" \
      --revision-weight "${ARG2}=100"
    ;;

  --teardown)
    check_prereqs
    echo "=== Deleting Resource Group (${AZURE_RESOURCE_GROUP}) and All Paid Resources ==="
    run_cmd az group delete --name "$AZURE_RESOURCE_GROUP" --yes --no-wait
    ;;

  *)
    echo "Usage: $0 [--dry-run | --check-prereqs | --execute | --stop | --start | --rollback <rev> | --teardown]"
    exit 1
    ;;
esac
