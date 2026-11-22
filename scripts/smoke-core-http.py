"""Verify the core HTTP workflow against a fresh local Development stack. No paid services."""
import json
import os
import time
import uuid
from urllib.request import Request, urlopen


def main():
    base = os.environ.get("CORE_SMOKE_URL", "http://127.0.0.1:15901")
    run_id = uuid.uuid4().hex
    if not base.startswith("http://127.0.0.1:"):
        raise ValueError("Smoke verification is restricted to a local IPv4 loopback stack")

    def request(path, token=None, body=None, key=None):
        headers = {"Content-Type": "application/json"}
        if token:
            headers["Authorization"] = "Bearer " + token
        if key:
            headers["Idempotency-Key"] = key
        req = Request(base + path, headers=headers,
                      data=None if body is None else json.dumps(body).encode())
        with urlopen(req, timeout=30) as response:
            return json.load(response)

    def require(condition, message):
        if not condition:
            raise AssertionError(message)

    for path in ("/health/live", "/health/ready"):
        with urlopen(base + path, timeout=10) as response:
            require(response.status == 200, "Health probe failed")
    request("/swagger/v1/swagger.json")
    users = [request("/api/v1/auth/register", body={
        "email": f"core-smoke-{uuid.uuid4().hex}@example.test", "password": "LocalSmoke123!"}) for _ in range(2)]
    tokens = [user["accessToken"] for user in users]
    admin = request("/api/v1/auth/login", body={"email": "admin@test.com", "password": "Password123!"})["accessToken"]
    accounts = [request("/api/v1/accounts", token, {})["accountId"] for token in tokens]
    request("/api/v1/deposits", tokens[0], {"accountId": accounts[0], "amount": 100}, "core-smoke-funding-" + run_id)
    payload = {"sourceAccountId": accounts[0], "destinationAccountId": accounts[1], "amount": 20}
    transfer = request("/api/v1/transfers", tokens[0], payload, "core-smoke-transfer-" + run_id)
    require(transfer == request("/api/v1/transfers", tokens[0], payload, "core-smoke-transfer-" + run_id), "Replay changed the original result")
    entries = request(f"/api/v1/ledger/accounts/{accounts[0]}/entries", tokens[0])
    require(entries["netBalanceMinorUnits"] == 8000, "Incorrect posted balance")
    journal_id = next(x["journalEntryId"] for x in entries["entries"] if x["operationId"] == transfer["transferId"])
    journal = request(f"/api/v1/ledger/journal-entries/{journal_id}", admin)
    require(journal["isBalanced"] and journal["totalDebitsMinorUnits"] == 2000, "Unbalanced journal")
    reversal = request(f"/api/v1/transfers/{transfer['transferId']}/reversal", admin,
                       {"reason": "Local smoke compensation"}, "core-smoke-reversal-" + run_id)
    require(reversal["originalJournalEntryId"] == journal_id, "Missing reversal linkage")
    for account, token, expected in zip(accounts, tokens, [10000, 0]):
        require(request(f"/api/v1/ledger/accounts/{account}/entries", token)["netBalanceMinorUnits"] == expected,
                "Compensation did not restore balances")
    run = request("/api/v1/ledger/reconciliation-runs", admin, {})
    require(run["report"]["isFullyReconciled"], "Reconciliation failed")
    require(request(f"/api/v1/ledger/reconciliation-runs/{run['id']}", admin)["id"] == run["id"], "History was not persisted")
    require(request(f"/api/v1/accounts/{accounts[0]}/audit", tokens[0])["total"] > 0, "Audit history missing")
    require(request("/api/v1/outbox", admin)["total"] > 0, "Outbox status missing")
    if os.environ.get("CORE_SMOKE_WAIT_FOR_AUDIT") == "true":
        transfers = request("/api/v1/transfers?pageSize=100", admin)["items"]
        # This verifier is for its fresh isolated stack, bounded to fewer than 100 transfers.
        require(len(transfers) < 100, "Use a fresh verification database")
        for item in transfers:
            operation_id = item["transfer"]["transferId"]
            deadline = time.monotonic() + 45
            while True:
                evidence = request(f"/api/v1/investigations/transfers/{operation_id}/evidence", admin)
                delivery = next(x["facts"] for x in evidence["observations"] if x["tool"] == "inspect_delivery")
                if delivery["receipt"] is not None:
                    break
                require(time.monotonic() < deadline, "Worker did not recover a committed transfer's audit receipt")
                time.sleep(7)  # Respect the existing ten-per-minute investigation limit.
        print("PASS Docker worker recovery: audit receipts observed for every transfer, including outage backlog")
    print("PASS Docker HTTP: health, OpenAPI, accounts, deposit, transfer replay, balanced journal, compensation, balances, reconciliation history, audit, delivery status")


if __name__ == "__main__":
    main()
