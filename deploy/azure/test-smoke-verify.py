#!/usr/bin/env python3
"""Unit tests for deploy/azure/smoke-verify.py."""

from __future__ import annotations

import importlib.util
import pathlib
import unittest
import uuid

SCRIPT_PATH = pathlib.Path(__file__).resolve().with_name("smoke-verify.py")
SPEC = importlib.util.spec_from_file_location("smoke_verify", SCRIPT_PATH)
assert SPEC and SPEC.loader
smoke_verify = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(smoke_verify)


def valid_session_payload() -> dict:
    return {
        "sessionId": str(uuid.uuid4()),
        "accessToken": "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJkZW1vIn0.signaturepart",
        "expiresAt": "2026-12-03T22:15:00Z",
        "accounts": [
            {"accountId": str(uuid.uuid4()), "name": "Demo Checking", "balance": 1000.0},
            {"accountId": str(uuid.uuid4()), "name": "Demo Savings", "balance": 0.0},
        ],
    }


class SmokeVerifyTests(unittest.TestCase):
    def test_valid_demo_session_response_passes(self) -> None:
        payload = valid_session_payload()
        summary = smoke_verify.validate_demo_session_response(payload)
        self.assertEqual(summary["sessionId"], payload["sessionId"])
        self.assertEqual(summary["checkingAccountId"], payload["accounts"][0]["accountId"])
        self.assertEqual(summary["savingsAccountId"], payload["accounts"][1]["accountId"])
        self.assertEqual(summary["accountCount"], "2")

    def test_legacy_flat_checking_account_id_without_accounts_fails(self) -> None:
        payload = {
            "sessionId": str(uuid.uuid4()),
            "accessToken": "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJkZW1vIn0.signaturepart",
            "expiresAt": "2026-12-03T22:15:00Z",
            "checkingAccountId": str(uuid.uuid4()),
        }
        with self.assertRaises(AssertionError) as ctx:
            smoke_verify.validate_demo_session_response(payload)
        self.assertIn("'accounts'", str(ctx.exception))

    def test_invalid_access_token_is_rejected_without_leaking_secret_value(self) -> None:
        secret_like = "super-secret-not-a-jwt-token-value-12345"
        payload = valid_session_payload()
        payload["accessToken"] = secret_like
        with self.assertRaises(AssertionError) as ctx:
            smoke_verify.validate_demo_session_response(payload)
        message = str(ctx.exception)
        self.assertIn("'accessToken'", message)
        self.assertNotIn(secret_like, message)

    def test_missing_savings_account_is_rejected(self) -> None:
        payload = valid_session_payload()
        payload["accounts"] = [
            {"accountId": str(uuid.uuid4()), "name": "Demo Checking", "balance": 1000.0},
            {"accountId": str(uuid.uuid4()), "name": "Other Account", "balance": 0.0},
        ]
        with self.assertRaises(AssertionError) as ctx:
            smoke_verify.validate_demo_session_response(payload)
        self.assertIn("Demo Savings", str(ctx.exception))

    def test_duplicate_account_ids_are_rejected(self) -> None:
        dup_id = str(uuid.uuid4())
        payload = valid_session_payload()
        payload["accounts"][0]["accountId"] = dup_id
        payload["accounts"][1]["accountId"] = dup_id
        with self.assertRaises(AssertionError) as ctx:
            smoke_verify.validate_demo_session_response(payload)
        self.assertIn("distinct", str(ctx.exception))

    def test_invalid_account_uuid_is_rejected(self) -> None:
        payload = valid_session_payload()
        payload["accounts"][0]["accountId"] = "not-a-uuid"
        with self.assertRaises(AssertionError) as ctx:
            smoke_verify.validate_demo_session_response(payload)
        self.assertIn("accountId", str(ctx.exception))

    def test_security_headers_validation(self) -> None:
        smoke_verify.validate_security_headers(
            {"X-Content-Type-Options": "nosniff", "X-Frame-Options": "DENY"},
            "/health/live",
        )
        with self.assertRaises(AssertionError):
            smoke_verify.validate_security_headers(
                {"X-Content-Type-Options": "nosniff"},
                "/health/live",
            )


if __name__ == "__main__":
    unittest.main()
