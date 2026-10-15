#!/usr/bin/env python3
"""Create isolated local benchmark data and reconcile it after each k6 run."""

import argparse
import json
import os
from pathlib import Path
import secrets
import shlex
import sys
from decimal import Decimal
import urllib.error
import urllib.parse
import urllib.request
import uuid


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class LocalApi:
    def __init__(self, base):
        parsed = urllib.parse.urlsplit(base)
        if (parsed.scheme != "http" or parsed.hostname not in {"localhost", "127.0.0.1", "::1"}
                or parsed.username or parsed.password or parsed.path not in {"", "/"}
                or parsed.query or parsed.fragment):
            raise ValueError("Only local HTTP loopback API URLs are allowed")
        self.base = base.rstrip("/")
        # Ignore proxy environment variables; never follow redirects with bearer tokens.
        self.opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())

    def request(self, method, path, expected=200, data=None, token=None, mutate=False):
        headers = {"Content-Type": "application/json", "X-Correlation-ID": f"benchmark-{uuid.uuid4()}"}
        if token:
            headers["Authorization"] = f"Bearer {token}"
        if mutate:
            headers["Idempotency-Key"] = f"benchmark-{uuid.uuid4()}"
        request = urllib.request.Request(
            self.base + path, method=method, headers=headers,
            data=json.dumps(data).encode() if data is not None else None)
        try:
            with self.opener.open(request, timeout=15) as response:
                if response.status != expected:
                    raise RuntimeError(f"Unexpected HTTP {response.status}: {method} {path}")
                body = response.read().decode()
                return json.loads(body, parse_float=Decimal) if "json" in response.headers.get("Content-Type", "") else body
        except urllib.error.HTTPError as error:
            # Do not print request headers, tokens, passwords, or response bodies.
            raise RuntimeError(f"HTTP {error.code}: {method} {path}") from None
        except urllib.error.URLError:
            raise RuntimeError("Local API unavailable; start it with ./scripts/start-local.sh") from None


def prepare(api, env_file):
    if env_file.exists():
        raise ValueError("Environment file already exists; reuse it or choose a new --env-file")
    api.request("GET", "/health/ready")
    run_id = uuid.uuid4().hex
    accounts, tokens = [], []
    for label in ("source", "destination"):
        user = api.request("POST", "/api/v1/auth/register", expected=201, data={
            "email": f"ledgerforge-benchmark-{label}-{run_id}@example.com",
            "password": secrets.token_urlsafe(32) + "!aA1"})
        token = user["accessToken"]
        account = api.request("POST", "/api/v1/accounts", expected=201, token=token)
        tokens.append(token)
        accounts.append(account["accountId"])
    api.request("POST", "/api/v1/deposits", expected=201, token=tokens[0], mutate=True, data={
        "accountId": accounts[0], "amount": 1000,
        "description": f"LedgerForge benchmark funding {run_id}"})
    values = {
        "BASE_URL": api.base, "TOKEN": tokens[0], "STATEMENT_TOKEN": tokens[1],
        "SOURCE_ACCOUNT_ID": accounts[0], "DESTINATION_ACCOUNT_ID": accounts[1],
        "ACCOUNT_ID": accounts[1], "BENCHMARK_RUN_ID": run_id,
    }
    # Exclusive creation and owner-only permissions; never emit tokens to stdout.
    with os.fdopen(os.open(env_file, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600), "w") as output:
        for name, value in values.items():
            output.write(f"export {name}={shlex.quote(value)}\n")
    verify(api, values, 0, 605)
    print(f"Created benchmark run {run_id}: two users, two accounts, 1,000 test units.")
    print(f"Environment saved with mode 0600: {env_file}. Tokens expire; prepare fresh data for later runs.")


def load_env(path):
    values = {}
    for line in path.read_text().splitlines():
        parts = shlex.split(line)
        if len(parts) != 2 or parts[0] != "export":
            raise ValueError("Invalid benchmark environment file")
        name, value = parts[1].split("=", 1)
        values[name] = value
    return values


def statement_entries(api, account, token):
    entries = []
    for page in range(1, 102):
        result = api.request("GET", f"/api/v1/accounts/{account}/statement?page={page}&pageSize=100", token=token)
        batch = result["entries"]
        entries.extend(batch)
        if len(batch) < 100:
            return entries
    raise RuntimeError("Unexpected dataset size; stopped verification")


def require(condition, message):
    if not condition:
        raise RuntimeError(f"Financial invariant failed: {message}. STOP; do not run further benchmarks.")


def verify(api, values, successful_transfers, reserve=0):
    api.request("GET", "/health/ready")
    source, destination = values["SOURCE_ACCOUNT_ID"], values["DESTINATION_ACCOUNT_ID"]
    source_token, destination_token = values["TOKEN"], values["STATEMENT_TOKEN"]
    balances = [Decimal(str(api.request("GET", f"/api/v1/accounts/{account}", token=token)["balance"]))
                for account, token in ((source, source_token), (destination, destination_token))]
    require(balances == [Decimal(1000) - successful_transfers, Decimal(successful_transfers)],
            "balances must reconcile with observed successful one-unit transfers")
    require(min(balances) >= 0 and sum(balances) == 1000, "nonnegative balances and total funds of 1,000")
    require(balances[0] >= reserve, f"source needs at least {reserve} units for the next workload")
    debit = statement_entries(api, source, source_token)
    credit = statement_entries(api, destination, destination_token)
    require(len(debit) == successful_transfers + 1 and len(credit) == successful_transfers,
            "statement counts must equal one funding deposit plus observed transfers")
    funding = [entry for entry in debit if entry["operationType"] == "Deposit"]
    require(len(funding) == 1 and funding[0]["amount"] == 1000 and funding[0]["direction"] == "Credit",
            "exactly one funding deposit")
    debits = [entry for entry in debit if entry["operationType"] == "Transfer"]
    require(len(debits) == successful_transfers, "source entries must all be expected operations")
    for entries, direction in ((debits, "Debit"), (credit, "Credit")):
        require(all(entry["operationType"] == "Transfer" and entry["amount"] == 1
                    and entry["direction"] == direction for entry in entries), "transfer amounts and directions")
        require(len({entry["operationId"] for entry in entries}) == successful_transfers, "unique transfer operation IDs")
    require({entry["operationId"] for entry in debits} == {entry["operationId"] for entry in credit},
            "source and destination transfer IDs must match")
    print(f"PASS: {successful_transfers} transfers; balances {balances[0]}/{balances[1]}; "
          f"statement records {len(debit)}/{len(credit)}; total funds 1,000.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["prepare", "verify"])
    parser.add_argument("--env-file", type=Path, default=Path(".env.benchmark"))
    parser.add_argument("--base-url", default="http://localhost:5001")
    parser.add_argument("--summary", type=Path, action="append", default=[], help="Cumulative transfer k6 summary files")
    parser.add_argument("--reserve", type=int, default=0, help="Required remaining source funds")
    args = parser.parse_args()
    if args.reserve < 0:
        parser.error("--reserve must be nonnegative")
    if args.action == "prepare":
        prepare(LocalApi(args.base_url), args.env_file)
    else:
        values = load_env(args.env_file)
        count = sum(int(json.loads(path.read_text())["metrics"]["transfers_succeeded"]["count"])
                    for path in args.summary)
        verify(LocalApi(values["BASE_URL"]), values, count, args.reserve)


if __name__ == "__main__":
    try:
        main()
    except (RuntimeError, ValueError, KeyError, OSError) as error:
        print(f"Benchmark stopped: {error}", file=sys.stderr)
        sys.exit(1)
