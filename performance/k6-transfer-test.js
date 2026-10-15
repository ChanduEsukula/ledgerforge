import http from "k6/http";
import { check, sleep } from "k6";
import exec from "k6/execution";
import { Counter, Rate, Trend } from "k6/metrics";
import { baseUrl, required, requestId, trendStats } from "./k6-common.js";

const token = required("TOKEN");
const sourceAccountId = required("SOURCE_ACCOUNT_ID");
const destinationAccountId = required("DESTINATION_ACCOUNT_ID");
if (sourceAccountId === destinationAccountId) throw new Error("Transfer accounts must differ");

const succeeded = new Counter("transfers_succeeded");
const conflicts = new Counter("business_conflicts");
const unexpected = new Counter("unexpected_responses");
const successRate = new Rate("transfer_success_rate");
const unexpectedRate = new Rate("unexpected_response_rate");
const successDuration = new Trend("transfer_success_duration", true);
const conflictDuration = new Trend("transfer_conflict_duration", true);

// 409 is a failed transfer, even when it is an understood business outcome.
http.setResponseCallback(http.expectedStatuses(201));

export const options = {
  vus: 10,
  duration: "1m",
  summaryTrendStats: trendStats,
  thresholds: {
    http_req_failed: ["rate<0.05"],
    http_req_duration: ["p(95)<500"],
    transfer_success_duration: ["p(95)<500"],
    transfer_success_rate: ["rate>0.95"],
    unexpected_response_rate: ["rate==0"],
  },
};

export default function () {
  const payload = JSON.stringify({
    sourceAccountId,
    destinationAccountId,
    amount: 1.0,
    description: "LedgerForge benchmark transfer",
  });

  const response = http.post(`${baseUrl}/api/v1/transfers`, payload, {
    redirects: 0,
    timeout: "10s",
    headers: {
      Authorization: `Bearer ${token}`,
      "Content-Type": "application/json",
      "Idempotency-Key": requestId(),
      "X-Correlation-ID": requestId(),
    },
  });

  let body;
  try { body = response.json(); } catch (_) { /* Count malformed responses below. */ }
  const valid = response.status === 201 && body?.status === "Completed"
    && body.amount === 1 && body.sourceAccountId === sourceAccountId
    && body.destinationAccountId === destinationAccountId && !!body.transferId;
  const conflict = response.status === 409;
  succeeded.add(valid ? 1 : 0);
  conflicts.add(conflict ? 1 : 0);
  unexpected.add(!valid && !conflict ? 1 : 0);
  successRate.add(valid);
  unexpectedRate.add(!valid && !conflict);
  if (valid) successDuration.add(response.timings.duration);
  if (conflict) conflictDuration.add(response.timings.duration);
  check(response, { "transfer completed": () => valid });

  if (response.status === 201 && !valid) {
    exec.test.abort("Transfer response violated the expected financial contract; inspect balances before continuing");
  }
  if (conflict && body?.title !== "Concurrency conflict") {
    exec.test.abort("Unexpected business conflict; inspect benchmark accounts before continuing");
  }

  sleep(1);
}
