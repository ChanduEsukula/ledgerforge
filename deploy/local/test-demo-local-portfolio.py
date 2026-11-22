#!/usr/bin/env python3
"""Offline checks for the local scenario driver, using synthetic responses only."""
import copy
from decimal import Decimal
import importlib.util
from pathlib import Path
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('local_demo', ROOT / 'scripts/demo-local-portfolio.py')
demo = importlib.util.module_from_spec(spec)
spec.loader.exec_module(demo)


class Response:
    status = 200
    def __enter__(self): return self
    def __exit__(self, *args): return False
    def read(self): return b'{"secret":"not-to-be-returned"}'


class DemoDriverTests(unittest.TestCase):
    def test_driver_refuses_container_creation_or_deletion(self):
        for operation in ['up', 'down', 'rm', 'build']:
            with self.subTest(operation=operation), self.assertRaises(RuntimeError):
                demo.compose(operation)

    def test_discarded_response_returns_no_operation_or_body(self):
        with patch.object(demo.HTTP, 'open', return_value=Response()):
            self.assertIsNone(demo.request('/fictional', discard=True))

    def scenario(self, bad_balance=False):
        journal = {'balanced': True, 'amountMatchesTransfer': True,
                   'debitMinorUnits': 2850, 'creditMinorUnits': 2850, 'entryIds': ['journal-b']}
        account_rows = [{'accountId': 'checking', 'balance': Decimal('942' if bad_balance else '943')},
                        {'accountId': 'savings', 'balance': Decimal('0')}]
        commands, payments, observations = [], [], []
        worker_stopped = False
        def compose(*args):
            nonlocal worker_stopped
            commands.append(args)
            if args[0] == 'port': return '127.0.0.1:5089' if args[1] == 'operator' else '127.0.0.1:5088'
            if args[0] == 'stop': worker_stopped = True
            if args[0] == 'start': worker_stopped = False
            return ''
        def request(path, token=None, method='GET', body=None, key=None, expected=200, discard=False):
            if '/auth/login' in path: return {'accessToken': 'synthetic-admin'}
            if '/demo/sessions' in path:
                return {'accessToken': 'synthetic-demo', 'accounts': [{'accountId': 'checking'}, {'accountId': 'savings'}]}
            if '/accounts' in path: return copy.deepcopy(account_rows)
            if '/ledger/reconciliation' in path: return {'isFullyReconciled': True, 'totalJournalEntries': 3, 'totalJournalPostings': 6, 'unbalancedJournalEntries': 0, 'totalDebitsMinorUnits': 105700, 'totalCreditsMinorUnits': 105700}
            if '/evidence' in path:
                if expected in [401,403]: return {}
                receipt = None if worker_stopped else {'transferId': 'b' if '/b/' in path else 'a'}
                observations.append(receipt)
                return {'isReadOnly': True, 'deterministicSummary': 'Synthetic evidence, not runtime proof.', 'observations': [
                    {'tool': 'inspect_journal', 'observedAt': '2026-11-10T00:00:00Z', 'facts': copy.deepcopy(journal)},
                    {'tool': 'inspect_delivery', 'observedAt': '2026-11-10T00:00:00Z', 'facts': {'receipt': receipt, 'outbox': [{'status': 'Pending'}]}},
                    *[{'tool': tool, 'observedAt': '2026-11-10T00:00:00Z', 'facts': {}} for tool in ['inspect_payment','inspect_idempotency','inspect_risk_assessment']]]}
            if expected in [404,409]: return {}
            if '/reconcile' in path: return {'transfer': {'transferId': 'b', 'status': 'Completed'}}
            if discard:
                payments.append(key)
                return None
            return {'transfer': {'transferId': 'a' if not payments else 'b'}}
        return compose, request, commands, observations

    def test_synthetic_scenario_preserves_pause_recovery_order(self):
        compose, request, commands, observations = self.scenario()
        with patch.object(demo, 'compose', side_effect=compose), patch.object(demo, 'request', side_effect=request), \
             patch.object(demo.HTTP, 'open', return_value=Response()), patch('builtins.print'):
            demo.run()
        self.assertEqual([x[0] for x in commands], ['port','port','stop','start'])
        self.assertIn(None, observations)
        self.assertEqual(observations[-1], {'transferId':'b'})

    def test_failed_assertion_restores_worker_and_does_not_pass(self):
        compose, request, commands, _ = self.scenario(bad_balance=True)
        with patch.object(demo, 'compose', side_effect=compose), patch.object(demo, 'request', side_effect=request), \
             patch.object(demo.HTTP, 'open', return_value=Response()), patch('builtins.print'):
            with self.assertRaises(RuntimeError): demo.run()
        self.assertEqual(commands[-1], ('start','worker'))


if __name__ == '__main__':
    unittest.main(verbosity=2)
