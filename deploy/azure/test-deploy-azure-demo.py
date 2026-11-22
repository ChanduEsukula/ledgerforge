#!/usr/bin/env python3
"""Offline control-flow checks. The only Azure executable is a local stub.
No cloud, Docker, network, real credentials, or application database access.
"""
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

SCRIPT = Path(__file__).with_name('deploy-azure-demo.sh').resolve()
STUB = r'''#!/usr/bin/env python3
import json, os, sys
from pathlib import Path
a = sys.argv[1:]
with open(os.environ['STUB_CALLS'], 'a') as f: f.write(json.dumps(a)+'\n')
def value(flag): return a[a.index(flag)+1]
scenario = os.environ['STUB_SCENARIO']
if a[:2] == ['account','show']: pass
elif a[:2] == ['provider','show']: print('Registered')
elif a[:3] == ['containerapp','job','start']:
    if scenario != 'missing-execution': print('migration-this-run')
elif a[:4] == ['containerapp','job','execution','show']:
    assert value('--job-execution-name') == 'migration-this-run'
    if scenario == 'query-error':
        print(os.environ['JWT_SIGNING_KEY'], file=sys.stderr); sys.exit(1)
    counter = Path(os.environ['STUB_COUNTER'])
    n = int(counter.read_text()) if counter.exists() else 0
    counter.write_text(str(n+1))
    print({'failed':'Failed', 'timeout':'Running', 'unknown':'Surprise'}.get(scenario, 'Running' if n == 0 else 'Succeeded'))
elif a[:4] == ['containerapp','job','execution','list']:
    # An unrelated execution already succeeded. The helper must never use this.
    print('Succeeded'); sys.exit(99)
elif a[:2] == ['containerapp','show']: print('ledgerforge-ml.internal.stub')
elif a[:3] == ['containerapp','revision','show']: print(value('--revision'))
elif a[:3] == ['containerapp','revision','list']:
    app = value('--name')
    if scenario == 'stop': print(app+'--intended\n'+app+'--also-active')
    elif scenario == 'unexpected-active': print(app+'--unintended')
elif a[:3] == ['postgres','flexible-server','show']: print('Ready')
else:
    # Simulate Azure returning secret-bearing resource configuration on both streams.
    print(' '.join(a)); print(os.environ['JWT_SIGNING_KEY'], file=sys.stderr)
'''

class DeploymentFlowTests(unittest.TestCase):
    def run_mode(self, mode, scenario='success', **overrides):
        with tempfile.TemporaryDirectory(prefix='ledgerforge-azure-stub-') as td:
            root = Path(td)
            az = root/'az'
            az.write_text(STUB)
            az.chmod(0o700)
            sleep = root/'sleep'
            sleep.write_text('#!/bin/sh\nexit 0\n')
            sleep.chmod(0o700)
            env = {**os.environ, 'PATH':str(root)+os.pathsep+os.environ['PATH'],
                   'STUB_CALLS':str(root/'calls'), 'STUB_COUNTER':str(root/'counter'),
                   'STUB_SCENARIO':scenario, 'MIGRATION_TIMEOUT_SECONDS':'2',
                   'DATABASE_MODE':'azure-postgres',
                   'API_IMAGE':'example/api@sha256:abc', 'WORKER_IMAGE':'example/worker@sha256:def',
                   'POSTGRES_ADMIN_PASSWORD':'PG sentinel spaces " quote;tail',
                   'POSTGRES_RUNTIME_CONNECTION':'Host=fake;Password=runtime sentinel space;SslMode=VerifyFull',
                   'POSTGRES_MIGRATION_CONNECTION':'Host=fake;Password=migration sentinel space;SslMode=VerifyFull',
                   'POSTGRES_ALLOWED_IPS':'192.0.2.1', 'JWT_SIGNING_KEY':'JWT sentinel spaces "\nsecond-line-sentinel',
                   'RABBITMQ_USERNAME':'fictional', 'RABBITMQ_PASSWORD':'RMQ sentinel spaces " tail',
                   'MONEY_ASSISTANT_API_KEY':'AI sentinel secret', 'MONEY_ASSISTANT_ENABLED':'true',
                   'USE_INTERNAL_RABBITMQ':'false','RABBITMQ_USE_SSL':'true','RABBITMQ_PORT':'5671',
                   'API_REVISION':'api--approved','WORKER_REVISION':'worker--approved', **overrides}
            p = subprocess.run(['bash',str(SCRIPT),mode], env=env, text=True, capture_output=True, timeout=12)
            calls = [json.loads(x) for x in (root/'calls').read_text().splitlines()] if (root/'calls').exists() else []
            output = p.stdout+p.stderr
            for sentinel in ['PG sentinel','runtime sentinel','migration sentinel','JWT sentinel','second-line-sentinel','RMQ sentinel','AI sentinel']:
                self.assertNotIn(sentinel, output)
            return p, calls

    def test_dry_run_never_invokes_azure(self):
        p, calls = self.run_mode('--dry-run')
        self.assertEqual(p.returncode, 0, p.stderr)
        self.assertEqual(calls, [])

    def test_prereqs_only_read(self):
        p, calls = self.run_mode('--check-prereqs')
        self.assertEqual(p.returncode, 0)
        self.assertTrue(all(c[:2] in [['account','show'],['provider','show']] for c in calls))

    def test_failed_timeout_missing_unknown_and_query_error_block_rollout(self):
        for scenario in ['failed','timeout','missing-execution','unknown','query-error']:
            with self.subTest(scenario=scenario):
                p, calls = self.run_mode('--execute', scenario)
                self.assertNotEqual(p.returncode, 0)
                self.assertFalse(any(c[:2] == ['containerapp','create'] for c in calls))

    def test_success_polls_only_started_execution_and_keeps_ai_off(self):
        p, calls = self.run_mode('--execute')
        self.assertEqual(p.returncode, 0, p.stderr)
        polls = [i for i,c in enumerate(calls) if c[:4] == ['containerapp','job','execution','show']]
        rollout = [i for i,c in enumerate(calls) if c[:2] == ['containerapp','create']]
        self.assertGreaterEqual(len(polls), 2)
        self.assertTrue(rollout and min(rollout) > max(polls))
        self.assertFalse(any('register' in c for c in calls))
        api = calls[rollout[0]]
        self.assertIn('MoneyAssistant__Enabled=false', api)
        self.assertIn('Investigations__Enabled=false', api)

    def test_stop_deactivates_every_api_and_worker_revision_before_database(self):
        p, calls = self.run_mode('--stop','stop')
        self.assertEqual(p.returncode, 0)
        stops = [c for c in calls if c[:3] == ['containerapp','revision','deactivate']]
        self.assertEqual([c[c.index('--revision')+1] for c in stops], [app+rev for app in ['ledgerforge-api','ledgerforge-worker'] for rev in ['--intended','--also-active']])
        self.assertEqual(calls[-1][:3], ['postgres','flexible-server','stop'])

    def test_start_uses_explicit_revisions_in_dependency_order(self):
        p, calls = self.run_mode('--start')
        self.assertEqual(p.returncode, 0, p.stderr)
        starts = [c for c in calls if c[:3] == ['containerapp','revision','activate']]
        self.assertEqual([c[c.index('--revision')+1] for c in starts], ['worker--approved','api--approved'])
        p, calls = self.run_mode('--start','unexpected-active')
        self.assertNotEqual(p.returncode, 0)
        self.assertFalse(any(c[:3] == ['postgres','flexible-server','start'] for c in calls))

    def test_missing_revision_prevents_start(self):
        p, calls = self.run_mode('--start', API_REVISION='')
        self.assertNotEqual(p.returncode, 0)
        self.assertFalse(any('activate' in c or 'start' in c for c in calls))

    def test_teardown_waits_and_unknown_mode_refuses(self):
        p, calls = self.run_mode('--teardown')
        self.assertEqual(p.returncode, 0)
        self.assertEqual(calls[-1][:2], ['group','delete'])
        self.assertNotIn('--no-wait', calls[-1])
        p, calls = self.run_mode('--invalid')
        self.assertNotEqual(p.returncode, 0)
        self.assertEqual(calls, [])

    def test_external_neon_hybrid_skips_azure_postgres_and_deploys_internal_ml(self):
        p, calls = self.run_mode(
            '--execute',
            DATABASE_MODE='external-neon',
            POSTGRES_ADMIN_PASSWORD='',
            POSTGRES_ALLOWED_IPS='',
            ML_IMAGE='example/ml@sha256:ml123',
            ML_API_KEY='ML sentinel secret',
        )
        self.assertEqual(p.returncode, 0, p.stderr)
        self.assertNotIn('ML sentinel', p.stdout + p.stderr)
        self.assertFalse(any(c[:2] == ['postgres', 'flexible-server'] for c in calls))
        ml_create = [c for c in calls if c[:2] == ['containerapp', 'create'] and 'ledgerforge-ml' in c]
        api_create = [c for c in calls if c[:2] == ['containerapp', 'create'] and 'ledgerforge-api' in c]
        self.assertEqual(len(ml_create), 1)
        self.assertIn('internal', ml_create[0])
        self.assertEqual(len(api_create), 1)
        self.assertIn('MlService__BaseUrl=https://ledgerforge-ml.internal.stub', api_create[0])
        self.assertIn('MlService__ApiKey=secretref:ml-api-key', api_create[0])

    def test_external_neon_stop_and_start_manage_ml_without_azure_postgres(self):
        p, calls = self.run_mode('--stop', 'stop', DATABASE_MODE='external-neon', ML_REVISION='ml--approved')
        self.assertEqual(p.returncode, 0, p.stderr)
        self.assertFalse(any(c[:2] == ['postgres', 'flexible-server'] for c in calls))
        stops = [c for c in calls if c[:3] == ['containerapp', 'revision', 'deactivate']]
        self.assertIn('ledgerforge-ml--intended', [c[c.index('--revision') + 1] for c in stops])
        p, calls = self.run_mode('--start', DATABASE_MODE='external-neon', ML_REVISION='ml--approved')
        self.assertEqual(p.returncode, 0, p.stderr)
        starts = [c for c in calls if c[:3] == ['containerapp', 'revision', 'activate']]
        self.assertEqual([c[c.index('--revision') + 1] for c in starts], ['ml--approved', 'worker--approved', 'api--approved'])

if __name__ == '__main__':
    unittest.main(verbosity=2)
