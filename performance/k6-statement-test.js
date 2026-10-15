import http from "k6/http";
import { check, sleep } from "k6";
import { Counter, Rate } from "k6/metrics";
import { baseUrl, required, requestId, trendStats } from "./k6-common.js";

const token = required(__ENV.STATEMENT_TOKEN ? "STATEMENT_TOKEN" : "TOKEN");
const accountId = required("ACCOUNT_ID");
const unexpected = new Counter("unexpected_responses");
const unexpectedRate = new Rate("unexpected_response_rate");
const succeeded = new Counter("statements_succeeded");
http.setResponseCallback(http.expectedStatuses(200));

export const options = {
  vus: 20,
  duration: "1m",
  summaryTrendStats: trendStats,
  thresholds: {
    http_req_failed: ["rate<0.01"],
    http_req_duration: ["p(95)<300"],
    "http_req_duration{status:200}": ["p(95)<300"],
    unexpected_response_rate: ["rate==0"],
  },
};

export default function () {
  const response = http.get(
    `${baseUrl}/api/v1/accounts/${accountId}/statement?page=1&pageSize=20`,
    {
      redirects: 0,
      timeout: "10s",
      headers: {
        Authorization: `Bearer ${token}`,
        "X-Correlation-ID": requestId(),
      },
    },
  );

  let body;
  try { body = response.json(); } catch (_) { /* Count malformed responses below. */ }
  const valid = response.status === 200 && body?.accountId === accountId
    && body.page === 1 && body.pageSize === 20 && Array.isArray(body.entries);
  succeeded.add(valid ? 1 : 0);
  unexpected.add(valid ? 0 : 1);
  unexpectedRate.add(!valid);
  check(response, { "statement returned successfully": () => valid });

  sleep(1);
}
