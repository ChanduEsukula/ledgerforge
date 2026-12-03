#!/usr/bin/env python3
"""Unit tests for deploy/azure/validate-deploy-secrets.py.

Verifies fail-closed validation of Azure OIDC identifiers, PostgreSQL migration/runtime
URIs, JWT signing key, and ML API key, and guarantees zero credential leakage in output.
"""
from __future__ import annotations

import base64
from pathlib import Path
import subprocess
import sys
import unittest

SCRIPT = Path(__file__).resolve().parent / "validate-deploy-secrets.py"

FAKE_MIGRATION_PW = "Sup3rS3cretMigPass99"
FAKE_RUNTIME_PW = "Sup3rS3cretRunPass88"
FAKE_JWT_KEY = base64.b64encode(b"0123456789abcdef0123456789abcdef").decode("ascii")
FAKE_ML_KEY = "fake-ml-api-key-1234567890abcdef"
FAKE_DIRECT_HOST = "ep-example-direct-1234.us-east-1.aws.neon.tech"
FAKE_POOLED_HOST = "ep-example-direct-1234-pooler.us-east-1.aws.neon.tech"


def _valid_env() -> dict[str, str]:
    return {
        "AZURE_CLIENT_ID": "11111111-2222-3333-4444-555555555555",
        "AZURE_TENANT_ID": "66666666-7777-8888-9999-aaaaaaaaaaaa",
        "AZURE_SUBSCRIPTION_ID": "bbbbbbbb-cccc-dddd-eeee-ffffffffffff",
        "POSTGRES_MIGRATION_CONNECTION": (
            f"postgresql://neondb_owner:{FAKE_MIGRATION_PW}@{FAKE_DIRECT_HOST}/neondb"
            "?sslmode=verify-full&channel_binding=require"
        ),
        "POSTGRES_RUNTIME_CONNECTION": (
            f"postgresql://ledgerforge_runtime:{FAKE_RUNTIME_PW}@{FAKE_POOLED_HOST}/neondb"
            "?sslmode=verify-full&channel_binding=require"
        ),
        "JWT_SIGNING_KEY": FAKE_JWT_KEY,
        "ML_API_KEY": FAKE_ML_KEY,
        "DEPLOY_ML_SERVICE": "true",
    }


class DeploySecretsPreflightTests(unittest.TestCase):
    def _run(self, env: dict[str, str]) -> subprocess.CompletedProcess[str]:
        res = subprocess.run(
            [sys.executable, str(SCRIPT)],
            env=env,
            capture_output=True,
            text=True,
            timeout=10,
        )
        combined = res.stdout + res.stderr
        for sensitive in (
            FAKE_MIGRATION_PW,
            FAKE_RUNTIME_PW,
            FAKE_JWT_KEY,
            FAKE_ML_KEY,
            FAKE_DIRECT_HOST,
            FAKE_POOLED_HOST,
        ):
            self.assertNotIn(sensitive, combined, f"Sensitive fragment leaked in output: {combined}")
        return res

    def test_valid_configuration_with_ml_enabled(self):
        res = self._run(_valid_env())
        self.assertEqual(res.returncode, 0, res.stderr)
        self.assertIn("PASS: Validated 7 production deployment secrets", res.stdout)
        self.assertIn("ML_API_KEY", res.stdout)

    def test_valid_configuration_with_ml_disabled_skips_ml_key(self):
        env = _valid_env()
        env["DEPLOY_ML_SERVICE"] = "false"
        env.pop("ML_API_KEY")
        res = self._run(env)
        self.assertEqual(res.returncode, 0, res.stderr)
        self.assertIn("PASS: Validated 6 production deployment secrets", res.stdout)
        self.assertNotIn("ML_API_KEY", res.stdout)

    def test_missing_required_secrets_fail_closed(self):
        for key in (
            "AZURE_CLIENT_ID",
            "AZURE_TENANT_ID",
            "AZURE_SUBSCRIPTION_ID",
            "POSTGRES_MIGRATION_CONNECTION",
            "POSTGRES_RUNTIME_CONNECTION",
            "JWT_SIGNING_KEY",
            "ML_API_KEY",
        ):
            with self.subTest(missing=key):
                env = _valid_env()
                env.pop(key)
                res = self._run(env)
                self.assertNotEqual(res.returncode, 0)
                self.assertIn(f"{key}: missing or empty", res.stderr)

    def test_empty_and_whitespace_values_rejected(self):
        env = _valid_env()
        env["POSTGRES_MIGRATION_CONNECTION"] = "   "
        env["JWT_SIGNING_KEY"] = ""
        res = self._run(env)
        self.assertNotEqual(res.returncode, 0)
        self.assertIn("POSTGRES_MIGRATION_CONNECTION: missing or empty", res.stderr)
        self.assertIn("JWT_SIGNING_KEY: missing or empty", res.stderr)

    def test_shell_command_wrapper_rejected(self):
        env = _valid_env()
        env["POSTGRES_MIGRATION_CONNECTION"] = (
            f"psql 'postgresql://neondb_owner:{FAKE_MIGRATION_PW}@{FAKE_DIRECT_HOST}/neondb?sslmode=verify-full'"
        )
        res = self._run(env)
        self.assertNotEqual(res.returncode, 0)
        self.assertIn("rejects shell wrappers", res.stderr)

    def test_malformed_uri_missing_components_rejected(self):
        cases = [
            ("http://neondb_owner:pass@host/neondb?sslmode=verify-full", "scheme must be"),
            (f"postgresql://neondb_owner@{FAKE_DIRECT_HOST}/neondb?sslmode=verify-full", "password is required"),
            (f"postgresql://neondb_owner:{FAKE_MIGRATION_PW}@{FAKE_DIRECT_HOST}/?sslmode=verify-full", "database name is required"),
            (f"postgresql://neondb_owner:{FAKE_MIGRATION_PW}@/neondb?sslmode=verify-full", "hostname is required"),
        ]
        for bad_uri, expected_msg in cases:
            with self.subTest(bad_uri=expected_msg):
                env = _valid_env()
                env["POSTGRES_MIGRATION_CONNECTION"] = bad_uri
                res = self._run(env)
                self.assertNotEqual(res.returncode, 0)
                self.assertIn(expected_msg, res.stderr)

    def test_incorrect_roles_rejected(self):
        env = _valid_env()
        env["POSTGRES_MIGRATION_CONNECTION"] = (
            f"postgresql://ledgerforge_runtime:{FAKE_MIGRATION_PW}@{FAKE_DIRECT_HOST}/neondb?sslmode=verify-full"
        )
        env["POSTGRES_RUNTIME_CONNECTION"] = (
            f"postgresql://neondb_owner:{FAKE_RUNTIME_PW}@{FAKE_POOLED_HOST}/neondb?sslmode=verify-full"
        )
        res = self._run(env)
        self.assertNotEqual(res.returncode, 0)
        self.assertIn("POSTGRES_MIGRATION_CONNECTION: username must be 'neondb_owner'", res.stderr)
        self.assertIn("POSTGRES_RUNTIME_CONNECTION: username must be 'ledgerforge_runtime'", res.stderr)

    def test_incorrect_pooling_configuration_rejected(self):
        env = _valid_env()
        env["POSTGRES_MIGRATION_CONNECTION"] = (
            f"postgresql://neondb_owner:{FAKE_MIGRATION_PW}@{FAKE_POOLED_HOST}/neondb?sslmode=verify-full"
        )
        env["POSTGRES_RUNTIME_CONNECTION"] = (
            f"postgresql://ledgerforge_runtime:{FAKE_RUNTIME_PW}@{FAKE_DIRECT_HOST}/neondb?sslmode=verify-full"
        )
        res = self._run(env)
        self.assertNotEqual(res.returncode, 0)
        self.assertIn("must target a direct (non-pooled) endpoint", res.stderr)
        self.assertIn("must target a pooled Neon endpoint", res.stderr)

    def test_insecure_tls_settings_rejected(self):
        for suffix in ("", "?sslmode=require", "?sslmode=disable", "?sslmode=prefer"):
            with self.subTest(suffix=suffix):
                env = _valid_env()
                env["POSTGRES_RUNTIME_CONNECTION"] = (
                    f"postgresql://ledgerforge_runtime:{FAKE_RUNTIME_PW}@{FAKE_POOLED_HOST}/neondb{suffix}"
                )
                res = self._run(env)
                self.assertNotEqual(res.returncode, 0)
                self.assertIn("must specify 'sslmode=verify-full'", res.stderr)

    def test_short_jwt_and_invalid_oidc_uuid_rejected(self):
        env = _valid_env()
        env["JWT_SIGNING_KEY"] = base64.b64encode(b"too-short").decode("ascii")
        env["AZURE_CLIENT_ID"] = "not-a-uuid"
        res = self._run(env)
        self.assertNotEqual(res.returncode, 0)
        self.assertIn("JWT_SIGNING_KEY: decoded key length must be at least 32 bytes", res.stderr)
        self.assertIn("AZURE_CLIENT_ID: must be a valid UUID", res.stderr)


if __name__ == "__main__":
    unittest.main()
