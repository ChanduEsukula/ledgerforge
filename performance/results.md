# Local Performance Results

## Measured run — October 15, 2026

Measurements used the existing local Docker Compose services at `http://localhost:5001`.
`/health/ready` returned HTTP 200 before setup and during financial verification;
PostgreSQL, Redis, RabbitMQ and API containers were healthy, and the worker was running.
No database was reset or deleted. The load generator and services shared one machine.

| Environment | Observed value |
| --- | --- |
| Hardware | MacBook Air Mac16,13; Apple M4, 10 CPU cores; 16 GB RAM |
| Host | macOS 27.0.1, build 26A434, ARM64 |
| Docker | Engine 29.4.3; VM 10 CPUs, 8,321,712,128 bytes memory (~7.75 GiB) |
| API runtime | ASP.NET Core / .NET 10.0.13; Compose Dockerfile uses Release publishing |
| Dependencies | PostgreSQL 16 Alpine, Redis 7 Alpine, RabbitMQ 3 Management Alpine |
| k6 | v2.3.0 (`commit/devel`, Go 1.27.1, darwin/arm64); existing installed binary |
| Checkout | `main`, `a98b5bc`, with the benchmark changes described here |
| API image | `sha256:9786340751044186ad6de6d1e7e75dff23a8d98c047c81afeced4a5e8afa8e00` |
| Worker image | `sha256:8fa5f2ab9f09e51ae7d8a8dfcd99ac8d656e3276360e47356488f5570ae5d346` |

Existing container images were reused; their source commit was not independently verified.
No .NET tests ran concurrently with either workload.

## Workloads and actual results

Each VU sends one synchronous request, then sleeps for one second. Both full workloads
ran sequentially for one minute with default graceful completion. Smoke tests used
one VU for five seconds. All four k6 commands exited 0 and passed every threshold.

Latency is k6 `http_req_duration`, in milliseconds: sending + server wait + receiving.
It excludes the one-second sleep, connection setup, and client-side JSON checks.
p50 is the summary's `med`; p95 and p99 were explicitly enabled. Throughput below is
k6's reported request rate, including final iteration completion, rather than count / 60.
Successful-response latency is measured separately so fast rejection responses cannot
make the success latency target appear to pass.

| Workload | VUs / duration | Requests | Requests/s | p50 ms | p95 ms | p99 ms | HTTP error rate | Successful transfers | HTTP 409 conflicts | Unexpected responses |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Transfer smoke | 1 / 5s | 5 | 0.9702 | 27.72 | 35.81 | 37.42 | 0% | 5 | 0 | 0 |
| Statement smoke | 1 / 5s | 5 | 0.9903 | 7.50 | 9.61 | 9.67 | 0% | N/A | 0 | 0 |
| Transfer full | 10 / 1m | 590 | 9.7107 | 27.58 | 51.11 | 80.79 | 0% | 590 | 0 | 0 |
| Statement full | 20 / 1m | 1,200 | 19.7382 | 11.11 | 19.57 | 23.05 | 0% | N/A | 0 | 0 |

- Full transfer requests completed October 15, 13:26:55–13:27:54 America/Chicago (CDT).
  Every response was HTTP 201; transfer success rate was **100%**.
- Full statement requests completed 13:28:13–13:29:13 CDT. All 1,200 responses were
  HTTP 200 with the expected account, pagination fields and entries array.
- Successful-only p95 values equal the all-response values above because no requests
  failed. There are no conflict latency samples in this run.

## Targets versus evidence

| Target | Result |
| --- | --- |
| Transfers p95 <500 ms | **PASS**, 51.11 ms overall and for successful transfers |
| Statement page reads p95 <300 ms on measured data | **PASS**, 19.57 ms overall and for HTTP 200 responses |
| Statement p95 <300 ms with 10,000 account records | **NOT TESTED**; recipient had exactly 595 records, verified through all API pages |
| Transfer HTTP failure rate <5%, success rate >95% | **PASS**, 0% failure / 100% success |
| Statement HTTP failure rate <1% | **PASS**, 0% |
| No unexpected responses | **PASS**, zero for both workloads |
| Nonnegative balances and conserved funds | **PASS** at each reconciliation boundary, with matching transfer operation IDs |
| Duplicate prevention under retries / exactly-once processing | **NOT TESTED**; this workload uses new keys and performs no retries |

## Financial impact and dataset verification

Setup registered two dedicated customer users with emails beginning
`ledgerforge-benchmark-source-` / `ledgerforge-benchmark-destination-` and a random
run suffix. It created two accounts and deposited **1,000 local test units** into the
source. Funding and transfer descriptions explicitly identify benchmark data.
Passwords were generated randomly in memory and were not printed or saved.

The planned impact was confirmed before transfer execution: one unit per successful
request, at most five smoke transfers plus 600 full-load transfers with the configured
one-second pause. Setup verified a reserve of at least 605 units; after smoke,
verification confirmed 995 remaining units and a reserve of at least 600.

| Verification boundary | Cumulative successful transfers | Source balance | Destination balance | Source statement rows | Destination statement rows |
| --- | ---: | ---: | ---: | ---: | ---: |
| Setup | 0 | 1,000 | 0 | 1 | 0 |
| Transfer smoke | 5 | 995 | 5 | 6 | 5 |
| Full transfer | 595 | 405 | 595 | 596 | 595 |
| After full statement | 595 | 405 | 595 | 596 | 595 |

Verification paginated the API at 100 records per page. It reconciled balances with
the cumulative `transfers_succeeded` counts from both transfer summaries, checked
one funding deposit, one-unit debit/credit entries, unique transfer operation IDs
within each account, and equal operation-ID sets across accounts. Total funds
remained 1,000. A failed reconciliation stops the workflow; do not run the next load.
No unexpected financial invariant failed. Generated data remains in the database.

## Contracts and measurement corrections

- Transfers require the source owner's bearer access token, distinct source and
  destination account IDs, and an idempotency key. Only HTTP 201 with the expected
  completed transfer fields counts as success. HTTP 409 is counted separately as a
  business conflict **and** a failed transfer. Other statuses, including 3xx, 401,
  403, 429 and 5xx, are unexpected failures. Malformed success bodies also fail
  custom checks. Non-concurrency 409s abort this controlled workload for inspection.
- Statements require the account owner's token and account ID; only HTTP 200 with
  the expected response shape passes. Setup exports `STATEMENT_TOKEN` for the
  recipient; manually supplied environments may use `TOKEN` as the fallback.
- Missing required variables fail during initialization. Both scripts default to
  localhost:5001 and reject non-loopback base URLs. Redirects are disabled.
- The old transfer check accepted 409s and reused `__VU`/`__ITER` keys between runs;
  this could confuse conflicts or stored HTTP 201 replays with new transfer work.
  UUID correlation IDs and idempotency keys now differ for every request and run.
- Both accounts are locked in a consistent order; concurrent requests on this one
  account pair serialize. Conflicts and event-history growth may affect other runs.
  Application idempotency can replay a stored 201 response; no replay/retry guarantee
  is established by this benchmark.

See the official k6 documentation for [expected HTTP statuses](https://grafana.com/docs/k6/latest/javascript-api/k6-http/set-response-callback/)
and [HTTP duration metrics](https://grafana.com/docs/k6/latest/using-k6/metrics/reference/).

## Reproduce locally

Prerequisites: local Compose services, Python 3, installed k6, and no other clients
using the dedicated accounts. If services are stopped, run `./scripts/start-local.sh`;
the startup script selects port 5001 and generates a signing key without printing it.
The measurements above reused running services and did not invoke startup/rebuild.

Run from the repository root in Bash or Zsh. These commands use a fresh environment
file and output directory; choose new names for a new dataset. Existing environment
files are never overwritten. `.env.*` and `artifacts/` are already ignored by Git.
Never enable shell tracing or k6 HTTP debug logging with real tokens.

```bash
set -e
curl -fsS http://localhost:5001/health/ready
k6 version
python3 scripts/benchmark-local.py prepare --env-file .env.benchmark
source .env.benchmark
results_dir=artifacts/performance/local-run
mkdir -p artifacts/performance
mkdir "$results_dir"

# Smoke first. Always reconcile even if k6 reports a threshold failure.
transfer_exit=0
k6 run --quiet --vus 1 --duration 5s --summary-mode full \
  --summary-export "$results_dir/transfer-smoke.json" \
  --out "json=$results_dir/transfer-smoke.samples.json" \
  performance/k6-transfer-test.js || transfer_exit=$?
python3 scripts/benchmark-local.py verify \
  --summary "$results_dir/transfer-smoke.json" --reserve 600
test "$transfer_exit" -eq 0
k6 run --quiet --vus 1 --duration 5s --summary-mode full \
  --summary-export "$results_dir/statement-smoke.json" \
  --out "json=$results_dir/statement-smoke.samples.json" \
  performance/k6-statement-test.js

# Defaults: 10 VUs for 1m; one unit per successful transfer.
transfer_exit=0
k6 run --quiet --summary-mode full \
  --summary-export "$results_dir/transfer.json" \
  --out "json=$results_dir/transfer.samples.json" \
  performance/k6-transfer-test.js || transfer_exit=$?
python3 scripts/benchmark-local.py verify \
  --summary "$results_dir/transfer-smoke.json" --summary "$results_dir/transfer.json"
test "$transfer_exit" -eq 0

# Defaults: 20 VUs for 1m; read only, using STATEMENT_TOKEN and ACCOUNT_ID.
statement_exit=0
k6 run --quiet --summary-mode full \
  --summary-export "$results_dir/statement.json" \
  --out "json=$results_dir/statement.samples.json" \
  performance/k6-statement-test.js || statement_exit=$?
# If verification gets HTTP 429, wait for the one-minute window to reset,
# then repeat verification. Do not repeat the transfer workload automatically.
python3 scripts/benchmark-local.py verify \
  --summary "$results_dir/transfer-smoke.json" --summary "$results_dir/transfer.json"
test "$statement_exit" -eq 0
```

The measured commands used the same options with literal output directory
`artifacts/performance/2026-10-15`. Setup was `python3 scripts/benchmark-local.py prepare`
with the default environment path. Both smoke commands included `--vus 1 --duration 5s`;
full commands used script defaults. Raw summaries, timestamped metric samples, and
TRX results remain locally in that ignored directory; bearer tokens are not included.
Keep the private mode-0600 environment file out of shared reports. Access tokens
expire after 15 minutes under the default configuration; use fresh setup data for
later sessions. No automatic retries, refreshes, funding top-ups, or deletion occur.

## Automated verification

```bash
python3 -m unittest discover -s scripts -p 'test_benchmark_local.py' -v
dotnet test Banking.sln --logger trx --results-directory artifacts/performance/2026-10-15/tests
git diff --check
```

Script safety tests: **8 passed**, covering loopback restrictions, missing k6 inputs,
overwrite protection, valid reconciliation, incorrect balances, insufficient reserves,
and mismatched statement operations. The initial negative-input harness had six
failing subcases because `k6 inspect` does not inherit system environment variables
by default; explicitly passing test inputs with `-e` corrected the harness, and the
same eight tests then passed. No live benchmark result depended on that harness.

Full .NET suite: **92 passed, 0 failed, 0 skipped** (66 integration, 22 unit,
4 architecture). `git diff --check` and whitespace review of all six changed/new
files passed. The standalone Python safety tests are additional to those 92 tests.

## Limitations

- This is one warm, local run, not a capacity estimate or a production SLO. Both
  workloads sleep one second per VU; there is no constant-arrival-rate or saturation test.
- Statement load repeatedly reads page 1, size 20, from **595** recipient records.
  No 10,000-record dataset was created. Large/deep pagination remains unmeasured.
- The per-user limiter permits 1,000 requests per fixed one-minute window. A 20-VU
  workload can approach 1,200 requests/minute and encounter 429s depending on window
  alignment and prior traffic. None occurred here. Separate source/recipient tokens
  avoid sharing transfer and statement quotas, but do not remove this limit. Report
  429s as failures and preserve threshold exit codes on subsequent runs.
- Unique idempotency keys mean fresh banking mutations, not a retry benchmark.
  The source can fund this smoke + full run once; reruns need a newly verified reserve
  and cumulative summaries, or fresh dedicated data. Never rerun failed/ambiguous
  transfer requests before reconciling balances and statement records.
- End-of-run financial reconciliation does not prove continuous nonnegative balances,
  exactly-once processing, or RabbitMQ/outbox delivery completion. API request latency
  includes transactional persistence, but asynchronous worker delivery was not timed.
- No production code, Compose file, existing demo script, or unrelated feature changed.
  No commit, push, deployment, or database cleanup was performed.
