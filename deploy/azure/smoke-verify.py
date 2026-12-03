#!/usr/bin/env python3
"""Post-deployment smoke verification for LedgerForge Azure Container Apps.

Validates health endpoints, security headers, and the canonical POST /api/v1/demo/sessions
DemoSessionResponse contract without ever leaking bearer tokens or sensitive payload fields
in diagnostic output.
"""

from __future__ import annotations

import json
import sys
import time
import urllib.error
import urllib.request
import uuid
from typing import Any


def _is_valid_uuid(value: Any) -> bool:
    if not isinstance(value, str) or not value.strip():
        return False
    try:
        uuid.UUID(value)
        return True
    except (ValueError, AttributeError):
        return False


def _is_jwt_shape(value: Any) -> bool:
    if not isinstance(value, str):
        return False
    parts = value.strip().split(".")
    return len(parts) == 3 and all(len(part) > 0 for part in parts)


def validate_security_headers(headers: Any, endpoint: str) -> None:
    nosniff = headers.get("X-Content-Type-Options")
    frame_opts = headers.get("X-Frame-Options")
    if nosniff != "nosniff":
        raise AssertionError(
            f"Security header check failed on {endpoint}: expected X-Content-Type-Options=nosniff, got {nosniff!r}"
        )
    if frame_opts != "DENY":
        raise AssertionError(
            f"Security header check failed on {endpoint}: expected X-Frame-Options=DENY, got {frame_opts!r}"
        )


def validate_demo_session_response(session: Any) -> dict[str, str]:
    """Validate DemoSessionResponse DTO strictly and return sanitized summary."""
    if not isinstance(session, dict):
        raise AssertionError(
            f"DemoSessionResponse contract error: expected JSON object, got {type(session).__name__}"
        )

    present_keys = sorted(str(k) for k in session.keys())

    if not _is_valid_uuid(session.get("sessionId")):
        raise AssertionError(
            f"DemoSessionResponse contract error: 'sessionId' must be a valid UUID (keys={present_keys})"
        )

    if not _is_jwt_shape(session.get("accessToken")):
        raise AssertionError(
            f"DemoSessionResponse contract error: 'accessToken' must be a non-empty JWT (keys={present_keys})"
        )

    expires_at = session.get("expiresAt")
    if not isinstance(expires_at, str) or not expires_at.strip():
        raise AssertionError(
            f"DemoSessionResponse contract error: 'expiresAt' must be a non-empty ISO-8601 string (keys={present_keys})"
        )

    accounts = session.get("accounts")
    if not isinstance(accounts, list) or len(accounts) < 2:
        raise AssertionError(
            f"DemoSessionResponse contract error: 'accounts' must be a list with at least 2 provisioned accounts (keys={present_keys})"
        )

    by_name: dict[str, str] = {}
    seen_ids: set[str] = set()
    for idx, acct in enumerate(accounts):
        if not isinstance(acct, dict):
            raise AssertionError(
                f"DemoSessionResponse contract error: accounts[{idx}] must be an object"
            )
        acct_id = acct.get("accountId")
        name = acct.get("name")
        balance = acct.get("balance")
        if not _is_valid_uuid(acct_id):
            raise AssertionError(
                f"DemoSessionResponse contract error: accounts[{idx}].accountId must be a valid UUID"
            )
        if not isinstance(name, str) or not name.strip():
            raise AssertionError(
                f"DemoSessionResponse contract error: accounts[{idx}].name must be a non-empty string"
            )
        if isinstance(balance, bool) or not isinstance(balance, (int, float)):
            raise AssertionError(
                f"DemoSessionResponse contract error: accounts[{idx}].balance must be numeric"
            )
        if acct_id in seen_ids:
            raise AssertionError(
                "DemoSessionResponse contract error: provisioned accountId values must be distinct"
            )
        seen_ids.add(acct_id)
        by_name[name] = acct_id

    for required_name in ("Demo Checking", "Demo Savings"):
        if required_name not in by_name:
            raise AssertionError(
                f"DemoSessionResponse contract error: missing required account {required_name!r} (found={sorted(by_name.keys())})"
            )

    return {
        "sessionId": session["sessionId"],
        "checkingAccountId": by_name["Demo Checking"],
        "savingsAccountId": by_name["Demo Savings"],
        "accountCount": str(len(accounts)),
    }


def run_smoke_verification(
    base_url: str,
    *,
    max_attempts: int = 12,
    retry_delay_seconds: float = 5.0,
    timeout_seconds: float = 10.0,
) -> dict[str, str]:
    base = base_url.rstrip("/")

    for endpoint in ("/health/live", "/health/ready", "/"):
        ok = False
        last_error = "no response"
        for attempt in range(max_attempts):
            try:
                with urllib.request.urlopen(f"{base}{endpoint}", timeout=timeout_seconds) as resp:
                    if resp.status == 200:
                        validate_security_headers(resp.headers, endpoint)
                        ok = True
                        break
                    last_error = f"HTTP {resp.status}"
            except Exception as exc:
                last_error = f"{type(exc).__name__}: {exc}"
            if attempt + 1 < max_attempts:
                time.sleep(retry_delay_seconds)
        if not ok:
            raise AssertionError(
                f"Smoke check failed for {base}{endpoint} after {max_attempts} attempts ({last_error})"
            )

    req = urllib.request.Request(
        f"{base}/api/v1/demo/sessions",
        data=b"{}",
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    try:
        with urllib.request.urlopen(req, timeout=max(timeout_seconds, 15.0)) as resp:
            if resp.status != 201:
                raise AssertionError(
                    f"POST /api/v1/demo/sessions returned HTTP {resp.status}, expected 201"
                )
            validate_security_headers(resp.headers, "/api/v1/demo/sessions")
            cache_control = resp.headers.get("Cache-Control", "")
            if "no-store" not in cache_control.lower():
                raise AssertionError(
                    f"POST /api/v1/demo/sessions missing Cache-Control: no-store (got {cache_control!r})"
                )
            payload = json.loads(resp.read().decode("utf-8"))
    except urllib.error.HTTPError as exc:
        raise AssertionError(
            f"POST /api/v1/demo/sessions failed with HTTP {exc.code}"
        ) from None

    return validate_demo_session_response(payload)


def main(argv: list[str]) -> int:
    if len(argv) != 2 or not argv[1].strip():
        print("Usage: smoke-verify.py <base_url>", file=sys.stderr)
        return 2
    base_url = argv[1].strip()
    try:
        summary = run_smoke_verification(base_url)
    except AssertionError as exc:
        print(f"FAIL: {exc}", file=sys.stderr)
        return 1
    print(
        f"PASS: Post-deployment smoke verification succeeded against {base_url.rstrip('/')} "
        f"(accounts={summary['accountCount']})"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
