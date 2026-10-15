#!/usr/bin/env python3

import json
import subprocess
import time
import sys
import uuid
import urllib.request
import urllib.error
from decimal import Decimal

BASE = "http://localhost:5001"
RUN_ID = uuid.uuid4().hex[:12]
PASSWORD = "DemoPassword123!"

def request(method, path, data=None, token=None, key=None):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    if key:
        headers["Idempotency-Key"] = key

    body = json.dumps(data).encode() if data is not None else None
    req = urllib.request.Request(
        BASE + path,
        data=body,
        headers=headers,
        method=method,
    )

    try:
        with urllib.request.urlopen(req, timeout=15) as response:
            content = response.read().decode()
            if not content:
                return {}
            content_type = response.headers.get("Content-Type", "")
            if "json" in content_type.lower():
                return json.loads(content)
            return {"text": content}
    except urllib.error.HTTPError as error:
        details = error.read().decode()
        print(f"HTTP {error.code}: {method} {path}")
        print(details)
        sys.exit(1)
    except urllib.error.URLError as error:
        print(f"Cannot connect to LedgerForge: {error}")
        print("Start the application with ./scripts/start-local.sh")
        sys.exit(1)

def register(label):
    email = f"ledgerforge-{label}-{RUN_ID}@example.com"
    result = request(
        "POST",
        "/api/v1/auth/register",
        {"email": email, "password": PASSWORD},
    )
    print(f"Registered {label}: {email}")
    return result["accessToken"]

def open_account(token):
    result = request("POST", "/api/v1/accounts", token=token)
    return result["accountId"]

def balance(account_id, token):
    result = request(
        "GET",
        f"/api/v1/accounts/{account_id}",
        token=token,
    )
    return Decimal(str(result["balance"]))


def database_query(sql):
    result = subprocess.run(
        [
            "docker", "exec", "ledgerforge-postgres-1",
            "psql", "-U", "banking", "-d", "banking_api",
            "-t", "-A", "-c", sql,
        ],
        capture_output=True,
        text=True,
        check=True,
    )
    return result.stdout.strip()


def verify_events(account_a, account_b):
    sql = (
        "SELECT COUNT(*) FROM event_store "
        f"WHERE aggregate_id IN ('{account_a}', '{account_b}');"
    )

    count = int(database_query(sql))
    print(f"Event-store records for demo accounts: {count}")

    assert count == 6, f"Expected 6 account events, found {count}"
    print("PASS: Six domain events persisted")


def verify_outbox(account_id, transfer_id):
    sql = (
        "SELECT "
        "CASE "
        "WHEN type LIKE '%MoneyDepositedIntegrationEvent%' "
        f"AND payload->>'accountId' = '{account_id}' "
        "THEN 'deposit' "
        "WHEN type LIKE '%TransferCompletedIntegrationEvent%' "
        f"AND payload->>'transferId' = '{transfer_id}' "
        "THEN 'transfer' "
        "END, status, processed_on IS NOT NULL "
        "FROM outbox_messages "
        "WHERE ("
        "type LIKE '%MoneyDepositedIntegrationEvent%' "
        f"AND payload->>'accountId' = '{account_id}'"
        ") OR ("
        "type LIKE '%TransferCompletedIntegrationEvent%' "
        f"AND payload->>'transferId' = '{transfer_id}'"
        ");"
    )

    for attempt in range(15):
        rows = database_query(sql).splitlines()
        results = {}

        for row in rows:
            parts = row.split("|")
            if len(parts) == 3:
                results[parts[0]] = (parts[1], parts[2])

        deposit = results.get("deposit")
        transfer = results.get("transfer")

        if (
            deposit == ("Processed", "t")
            and transfer == ("Processed", "t")
        ):
            print("PASS: Current deposit outbox message processed")
            print("PASS: Current transfer outbox message processed")
            return

        time.sleep(2)

    raise AssertionError(
        f"Outbox verification timed out. Last results: {results}"
    )


def main():
    print("=== LedgerForge Banking Demo ===")
    print(f"Run ID: {RUN_ID}")

    request("GET", "/health/ready")
    print("API health check passed")

    token_a = register("alice")
    token_b = register("bob")

    account_a = open_account(token_a)
    account_b = open_account(token_b)

    print(f"Account A: {account_a}")
    print(f"Account B: {account_b}")

    request(
        "POST",
        "/api/v1/deposits",
        {
            "accountId": account_a,
            "amount": 100,
            "description": "Demo deposit",
        },
        token=token_a,
        key=f"deposit-{RUN_ID}",
    )
    print("Deposited $100 into Account A")

    transfer = request(
        "POST",
        "/api/v1/transfers",
        {
            "sourceAccountId": account_a,
            "destinationAccountId": account_b,
            "amount": 30,
            "description": "Demo transfer",
        },
        token=token_a,
        key=f"transfer-{RUN_ID}",
    )

    print(f"Transfer ID: {transfer['transferId']}")

    balance_a = balance(account_a, token_a)
    balance_b = balance(account_b, token_b)

    print(f"Account A balance: ${balance_a:.2f}")
    print(f"Account B balance: ${balance_b:.2f}")

    assert balance_a == Decimal("70"), "Incorrect Account A balance"
    assert balance_b == Decimal("30"), "Incorrect Account B balance"

    print("PASS: Financial balances are correct")
    print("PASS: Total funds conserved after transfer")

    verify_events(account_a, account_b)
    verify_outbox(account_a, transfer['transferId'])

    print("=== DEMO SUCCESS ===")

if __name__ == "__main__":
    main()
