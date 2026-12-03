#!/usr/bin/env python3
"""Fail-closed preflight validator for LedgerForge Azure production deployment secrets.

Validates required OIDC identifiers, PostgreSQL migration/runtime URIs, JWT signing key,
and ML API key (when DEPLOY_ML_SERVICE=true) before any Azure authentication or
resource provisioning occurs.

SECURITY INVARIANT: Never prints secret values, connection strings, passwords,
hostnames, tokens, or credential fragments. Reports only secret names and sanitized
validation results.
"""
from __future__ import annotations

import base64
import binascii
import os
import re
import sys
from urllib.parse import parse_qs, urlsplit

UUID_RE = re.compile(r"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")
SHELL_WRAPPER_RE = re.compile(r"(?:^|\s)(?:psql|export|set|env|PGPASSWORD=)|['\"`$]|\r|\n")


def _validate_uuid(name: str, value: str | None) -> list[str]:
    if value is None or not value.strip():
        return [f"{name}: missing or empty"]
    if value != value.strip() or not UUID_RE.fullmatch(value):
        return [f"{name}: must be a valid UUID without surrounding whitespace"]
    return []


def _validate_jwt_key(name: str, value: str | None) -> list[str]:
    if value is None or not value.strip():
        return [f"{name}: missing or empty"]
    if value != value.strip() or any(ch.isspace() for ch in value):
        return [f"{name}: must not contain whitespace or newlines"]
    try:
        decoded = base64.b64decode(value, validate=True)
    except (binascii.Error, ValueError):
        return [f"{name}: must be valid Base64"]
    if len(decoded) < 32:
        return [f"{name}: decoded key length must be at least 32 bytes (256 bits)"]
    return []


def _validate_api_key(name: str, value: str | None) -> list[str]:
    if value is None or not value.strip():
        return [f"{name}: missing or empty"]
    if value != value.strip() or any(ch.isspace() for ch in value):
        return [f"{name}: must not contain whitespace or newlines"]
    if len(value) < 16:
        return [f"{name}: must be at least 16 characters"]
    return []


def _validate_postgres_uri(
    name: str,
    value: str | None,
    *,
    expected_role: str,
    require_pooled: bool,
) -> list[str]:
    if value is None or not value.strip():
        return [f"{name}: missing or empty"]
    if value != value.strip():
        return [f"{name}: must not have leading or trailing whitespace"]
    if SHELL_WRAPPER_RE.search(value):
        return [f"{name}: must be a raw PostgreSQL URI (rejects shell wrappers, quotes, or newlines)"]
    if any(ch.isspace() for ch in value):
        return [f"{name}: must not contain whitespace"]

    try:
        parsed = urlsplit(value)
    except ValueError:
        return [f"{name}: malformed URI syntax"]

    errors: list[str] = []
    if parsed.scheme not in ("postgresql", "postgres"):
        errors.append(f"{name}: scheme must be 'postgresql' or 'postgres'")

    if not parsed.username:
        errors.append(f"{name}: username is required")
    elif parsed.username != expected_role:
        errors.append(f"{name}: username must be '{expected_role}'")

    if not parsed.password:
        errors.append(f"{name}: password is required")

    hostname = (parsed.hostname or "").lower()
    if not hostname:
        errors.append(f"{name}: hostname is required")
    else:
        is_pooled = "-pooler." in hostname or hostname.endswith("-pooler")
        if require_pooled and not is_pooled:
            errors.append(f"{name}: must target a pooled Neon endpoint ('-pooler.')")
        if not require_pooled and is_pooled:
            errors.append(f"{name}: must target a direct (non-pooled) endpoint")

    db_name = parsed.path.lstrip("/")
    if not db_name or "/" in db_name:
        errors.append(f"{name}: database name is required in URI path")

    query = parse_qs(parsed.query, keep_blank_values=True)
    sslmodes = [v.lower() for v in query.get("sslmode", [])]
    if sslmodes != ["verify-full"]:
        errors.append(f"{name}: must specify 'sslmode=verify-full'")

    return errors


def validate_environment(env: dict[str, str]) -> tuple[bool, list[str], list[str]]:
    errors: list[str] = []
    checked: list[str] = []

    for oidc_var in ("AZURE_CLIENT_ID", "AZURE_TENANT_ID", "AZURE_SUBSCRIPTION_ID"):
        checked.append(oidc_var)
        errors.extend(_validate_uuid(oidc_var, env.get(oidc_var)))

    checked.append("POSTGRES_MIGRATION_CONNECTION")
    errors.extend(
        _validate_postgres_uri(
            "POSTGRES_MIGRATION_CONNECTION",
            env.get("POSTGRES_MIGRATION_CONNECTION"),
            expected_role="neondb_owner",
            require_pooled=False,
        )
    )

    checked.append("POSTGRES_RUNTIME_CONNECTION")
    errors.extend(
        _validate_postgres_uri(
            "POSTGRES_RUNTIME_CONNECTION",
            env.get("POSTGRES_RUNTIME_CONNECTION"),
            expected_role="ledgerforge_runtime",
            require_pooled=True,
        )
    )

    checked.append("JWT_SIGNING_KEY")
    errors.extend(_validate_jwt_key("JWT_SIGNING_KEY", env.get("JWT_SIGNING_KEY")))

    deploy_ml = env.get("DEPLOY_ML_SERVICE", "true").strip().lower() == "true"
    if deploy_ml:
        checked.append("ML_API_KEY")
        errors.extend(_validate_api_key("ML_API_KEY", env.get("ML_API_KEY")))

    return (len(errors) == 0, checked, errors)


def main() -> int:
    ok, checked, errors = validate_environment(dict(os.environ))
    if not ok:
        print("FAIL: Production deployment secret preflight validation failed:", file=sys.stderr)
        for err in errors:
            print(f"  - {err}", file=sys.stderr)
        return 1

    print(f"PASS: Validated {len(checked)} production deployment secrets: {', '.join(checked)}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
