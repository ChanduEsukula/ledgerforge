#!/usr/bin/env python3
"""Automated Docker container smoke test for LedgerForge ML Intelligence Service.

Verifies:
1. Container runs as non-root user (appuser).
2. /health/live and /health/ready return HTTP 200 with loaded models.
3. Production auth fails closed (401) without valid X-API-Key.
4. Authenticated /api/v1/ml/fraud/predict and /api/v1/ml/anomaly/predict return real predictions.
5. Per-IP rate limiting returns HTTP 429 when exceeded.
"""

from __future__ import annotations

import json
import subprocess
import sys
import time
import urllib.error
import urllib.request

IMAGE = "ledgerforge-ml:local-smoke"
CONTAINER = "ledgerforge-ml-smoke-test"
PORT = 18001
API_KEY = "smoke-test-secret-key-2027"
BASE = f"http://127.0.0.1:{PORT}"


def req(path: str, method: str = "GET", body: dict | None = None, api_key: str | None = None) -> tuple[int, dict]:
    headers = {"Content-Type": "application/json"}
    if api_key is not None:
        headers["X-API-Key"] = api_key
    data = json.dumps(body).encode("utf-8") if body is not None else None
    r = urllib.request.Request(BASE + path, data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(r, timeout=10) as resp:
            return resp.status, json.loads(resp.read().decode("utf-8"))
    except urllib.error.HTTPError as err:
        raw = err.read().decode("utf-8")
        return err.code, json.loads(raw) if raw else {}


def main() -> None:
    subprocess.run(["docker", "rm", "-f", CONTAINER], capture_output=True)
    try:
        print(f"Starting container {CONTAINER} from {IMAGE}...")
        subprocess.run(
            [
                "docker", "run", "-d", "--name", CONTAINER,
                "-p", f"{PORT}:8001",
                "-e", "LEDGERFORGE_ML_ENV=production",
                "-e", f"LEDGERFORGE_ML_API_KEY={API_KEY}",
                "-e", "LEDGERFORGE_ML_RATE_LIMIT_PER_MIN=4",
                IMAGE,
            ],
            check=True,
        )

        # Verify non-root user
        who = subprocess.run(["docker", "exec", CONTAINER, "id", "-u"], capture_output=True, text=True, check=True)
        uid = who.stdout.strip()
        assert uid != "0", f"Container ran as root (uid={uid})!"
        print(f"[PASS] Non-root execution verified (uid={uid}).")

        # Wait for readiness
        ready_ok = False
        for _ in range(30):
            try:
                code, data = req("/health/ready")
                if code == 200 and data.get("status") == "healthy":
                    ready_ok = True
                    print(f"[PASS] /health/ready HTTP 200: models={data['loaded_models']}, device={data['device']}")
                    break
            except Exception:
                pass
            time.sleep(0.5)
        assert ready_ok, "Container failed to become ready within 15s."

        # Check /health/live
        code, live = req("/health/live")
        assert code == 200 and live["status"] == "alive"
        print("[PASS] /health/live HTTP 200.")

        # Check unauthenticated request rejected (401)
        fraud_payload = {
            "transaction_id": "DOCKER-SMOKE-001",
            "amount": 320.0,
            "credit_card": 1,
            "remote": 1,
            "hour": 3,
            "distance": 75.0,
            "model_preference": "hist_gradient_boosting",
        }
        code, _ = req("/api/v1/ml/fraud/predict", method="POST", body=fraud_payload)
        assert code == 401, f"Expected 401 without API key, got {code}"
        print("[PASS] Unauthenticated fraud inference rejected with HTTP 401.")

        # Check authenticated fraud inference
        code, fraud = req("/api/v1/ml/fraud/predict", method="POST", body=fraud_payload, api_key=API_KEY)
        assert code == 200, f"Expected 200, got {code}: {fraud}"
        assert fraud["is_advisory_only"] is True
        assert fraud["authoritative_accounting_impact"] == "NONE"
        assert len(fraud["top_contributing_features"]) > 0
        print(f"[PASS] Authenticated fraud prediction: prob={fraud['fraud_probability']:.3f}, band={fraud['risk_band']}, latency={fraud['inference_latency_ms']}ms")

        # Check authenticated anomaly inference (PyTorch Autoencoder)
        anom_payload = {
            "transaction_id": "DOCKER-SMOKE-002",
            "amount": 410.0,
            "credit_card": 1,
            "remote": 1,
            "hour": 2,
            "distance": 95.0,
            "method": "autoencoder",
        }
        code, anom = req("/api/v1/ml/anomaly/predict", method="POST", body=anom_payload, api_key=API_KEY)
        assert code == 200 and anom["reconstruction_error"] is not None
        print(f"[PASS] Authenticated PyTorch autoencoder anomaly: score={anom['anomaly_score']:.3f}, mse={anom['reconstruction_error']:.4f}")

        # Check rate limit (limit=4, 2 already used -> next 2 ok, 5th returns 429)
        assert req("/api/v1/ml/fraud/predict", method="POST", body=fraud_payload, api_key=API_KEY)[0] == 200
        assert req("/api/v1/ml/fraud/predict", method="POST", body=fraud_payload, api_key=API_KEY)[0] == 200
        rl_code, _ = req("/api/v1/ml/fraud/predict", method="POST", body=fraud_payload, api_key=API_KEY)
        assert rl_code == 429, f"Expected 429 on 5th call, got {rl_code}"
        print("[PASS] Rate limit enforced (HTTP 429 on 5th inference call).")

        print("ALL ML CONTAINER SMOKE TESTS PASSED.")
    finally:
        subprocess.run(["docker", "rm", "-f", CONTAINER], capture_output=True)


if __name__ == "__main__":
    main()
