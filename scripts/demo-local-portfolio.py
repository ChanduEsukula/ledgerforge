#!/usr/bin/env python3
"""Bounded loopback-only demonstration. Does not build, publish or contact Azure.
Requires the dedicated deploy/local/compose.portfolio.yml stack already running.
Response loss is deliberately simulated after an HTTP response is received and discarded.
"""
import argparse
from datetime import datetime, timezone
from decimal import Decimal
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import urllib.error
import urllib.request
import uuid

ROOT = Path(__file__).resolve().parents[1]
BASE = 'http://127.0.0.1:5088'
OPERATOR_BASE = 'http://127.0.0.1:5089'
COMPOSE = ['docker', 'compose', '--env-file', '/dev/null', '-p', 'ledgerforge-portfolio',
           '-f', str(ROOT / 'deploy/local/compose.portfolio.yml')]
# Disable proxy discovery: even local requests must stay local.
HTTP = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def compose(*args):
    require(args and args[0] in {'port', 'stop', 'start'}, 'Driver permits only existing-container port/stop/start operations.')
    # These operations never create/update container environments. No signing key needs to be read.
    env = {**os.environ, 'JWT_SIGNING_KEY': 'COMPOSE_METADATA_ONLY'}
    result = subprocess.run(COMPOSE + list(args), env=env, capture_output=True, text=True, timeout=60)
    if result.returncode:
        raise RuntimeError('Local Compose operation failed; inspect the dedicated stack privately.')
    return result.stdout.strip()


def request(path, token=None, method='GET', body=None, key=None, expected=200, discard=False):
    headers = {'Content-Type': 'application/json'}
    if token:
        headers['Authorization'] = 'Bearer ' + token
    if key:
        headers['Idempotency-Key'] = key
    # Login is intentionally unavailable on the public Demo-mode API.
    origin = OPERATOR_BASE if path == '/api/v1/auth/login' else BASE
    req = urllib.request.Request(origin + path, headers=headers, method=method,
                                 data=json.dumps(body).encode() if body is not None else None)
    try:
        with HTTP.open(req, timeout=15) as response:
            status, raw = response.status, response.read()
    except urllib.error.HTTPError as response:
        status, raw = response.code, response.read()
    if status != expected:
        raise RuntimeError(f'Unexpected HTTP status {status}; expected {expected} for {path.split("?")[0]}.')
    if discard:
        # Explicit test seam: no response body/transfer ID reaches the calling scenario.
        return None
    return json.loads(raw, parse_float=Decimal) if raw else None


def evidence(transfer_id, admin):
    return request(f'/api/v1/investigations/transfers/{transfer_id}/evidence', admin)


def facts(bundle, tool):
    return next(x['facts'] for x in bundle['observations'] if x['tool'] == tool)


def wait_receipt(transfer_id, admin, timeout=45):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        bundle = evidence(transfer_id, admin)
        if facts(bundle, 'inspect_delivery')['receipt'] is not None:
            return bundle
        time.sleep(1)
    raise RuntimeError('Audit receipt deadline exceeded; demonstration incomplete.')


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def run():
    require(compose('port', 'api', '8080') == '127.0.0.1:5088', 'Dedicated loopback stack is not running.')
    require(compose('port', 'operator', '8080') == '127.0.0.1:5089', 'Dedicated loopback operator profile is not running.')
    for endpoint in ['/health/live', '/health/ready']:
        with HTTP.open(BASE + endpoint, timeout=10) as response:
            require(response.status == 200, 'Health check failed.')
    # Existing Development-only fixture on this isolated stack, never a public credential.
    admin = request('/api/v1/auth/login', method='POST',
                    body={'email': 'admin@test.com', 'password': 'Password123!'})['accessToken']
    session = request('/api/v1/demo/sessions', method='POST', expected=201)
    token = session['accessToken']
    payload = {'amount': 28.50, 'creditCard': 0, 'remote': 0, 'hour': 14,
               'distance': 3.2, 'merchantDescriptor': 'Fictional recording payment'}
    path = '/api/v1/risk/simulated-card-transactions'
    key_a, key_b = str(uuid.uuid4()), str(uuid.uuid4())
    payment_a = request(path, token, 'POST', payload, key_a, 201)
    id_a = payment_a['transfer']['transferId']
    wait_receipt(id_a, admin)  # Establish/observe transport topology before interruption.
    request(path + '/reconcile', token, key=key_b, expected=404)
    print('PASS A delivered; unrelated exact B key is absent (404).')
    stopped = False
    try:
        compose('stop', '-t', '15', 'worker')
        stopped = True
        request(path, token, 'POST', payload, key_b, 201, discard=True)
        recovered = request(path + '/reconcile', token, key=key_b)
        id_b = recovered['transfer']['transferId']
        require(id_b != id_a and recovered['transfer']['status'] == 'Completed', 'Incorrect recovery identity/status.')
        replay = request(path, token, 'POST', payload, key_b, 201)
        require(replay['transfer']['transferId'] == id_b, 'Replay created a different operation.')
        request(path, token, 'POST', {**payload, 'amount': 29.50}, key_b, 409)
        accounts = request('/api/v1/accounts', token)
        balances = {x['accountId']: x['balance'] for x in accounts}
        require(balances[session['accounts'][0]['accountId']] == Decimal('943')
                and balances[session['accounts'][1]['accountId']] == Decimal('0'), 'Unexpected A+B checking/savings balances.')
        before = evidence(id_b, admin)
        required_tools = {'inspect_payment', 'inspect_delivery', 'inspect_journal', 'inspect_idempotency', 'inspect_risk_assessment'}
        require(before['isReadOnly'] is True and before['deterministicSummary']
                and {x['tool'] for x in before['observations']} == required_tools
                and all(x['observedAt'] for x in before['observations']), 'Incomplete deterministic investigation bundle.')
        journal = facts(before, 'inspect_journal')
        require(journal['balanced'] is True and journal['amountMatchesTransfer'] is True
                and journal['debitMinorUnits'] == journal['creditMinorUnits'] == 2850
                and len(journal['entryIds']) == 1, 'Operation journal check failed.')
        delivery = facts(before, 'inspect_delivery')
        require(delivery['receipt'] is None and len(delivery['outbox']) == 1
                and delivery['outbox'][0]['status'] == 'Pending', 'Expected pending delivery with worker stopped.')
        request(f'/api/v1/investigations/transfers/{id_b}/evidence', expected=401)
        request(f'/api/v1/investigations/transfers/{id_b}/evidence', token, expected=403)
        print('PASS B response body suppressed; exact-key recovery/replay, 409 conflict, $943 checking, balanced 2850-cent journal.')
        print('PASS worker stopped: finance Completed, audit absent, one pending outbox; evidence access is Admin-only.')
        recovery_started = time.monotonic()
        compose('start', 'worker')
        stopped = False
        after = wait_receipt(id_b, admin)
        recovery_seconds = round(time.monotonic() - recovery_started, 3)
        require(facts(after, 'inspect_delivery')['receipt']['transferId'] == id_b, 'Wrong audit receipt.')
        require(facts(after, 'inspect_journal') == journal, 'Journal changed during worker recovery.')
        require(request('/api/v1/accounts', token) == accounts, 'Balances changed during worker recovery.')
        reconciliation = request('/api/v1/ledger/reconciliation', admin)
        require(reconciliation['isFullyReconciled'] is True, 'Global reconciliation failed.')
        print('PASS worker resumed: receipt observed, unchanged journal/balances, global reconciliation passed.')
        print(json.dumps({'environment': 'local-docker-only', 'observedAt': datetime.now(timezone.utc).isoformat(),
                          'transferA': id_a, 'transferB': id_b,
                          'responseLoss': 'controlled suppression after receiving HTTP response; not a physical network fault',
                          'checks': ['exact-key-recovery', 'replay', 'conflict', 'local-journal', 'pending-before-resume',
                                     'receipt-after-resume', 'authorization', 'global-reconciliation'],
                          'checkingBalance': str(balances[session['accounts'][0]['accountId']]),
                          'savingsBalance': str(balances[session['accounts'][1]['accountId']]),
                          'journal': {'entryCount': len(journal['entryIds']), 'debitMinorUnits': int(journal['debitMinorUnits']),
                                      'creditMinorUnits': int(journal['creditMinorUnits']), 'balanced': journal['balanced']},
                          'outboxBefore': delivery['outbox'][0]['status'], 'receiptBefore': None,
                          'receiptAfter': facts(after, 'inspect_delivery')['receipt'],
                          'recoverySecondsIncludingComposeStart': recovery_seconds,
                          'evidenceSummaryBefore': before['deterministicSummary'],
                          'evidenceSummaryAfter': after['deterministicSummary'],
                          'evidenceObservations': [{'tool': x['tool'], 'observedAt': x['observedAt']} for x in after['observations']],
                          'authorization': {'anonymous': 401, 'demo': 403, 'admin': 200},
                          'globalReconciliation': {key: reconciliation[key] for key in ['isFullyReconciled',
                              'totalJournalEntries', 'totalJournalPostings', 'unbalancedJournalEntries',
                              'totalDebitsMinorUnits', 'totalCreditsMinorUnits']},
                          'azureValidated': False}, indent=2))
    finally:
        if stopped:
            compose('start', 'worker')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--run', action='store_true', help='Mutate only the dedicated local fictional stack and pause/resume its worker.')
    args = parser.parse_args()
    if not args.run:
        parser.print_help()
        sys.exit(0)
    try:
        run()
    except (RuntimeError, OSError, ValueError, KeyError, StopIteration, subprocess.TimeoutExpired) as error:
        # Only our fixed assertion/status messages are safe; never dump HTTP bodies or configuration.
        detail = str(error) if type(error) is RuntimeError else type(error).__name__
        print('INCOMPLETE: ' + detail + '; no success or Azure validation is claimed.', file=sys.stderr)
        sys.exit(1)
