#!/usr/bin/env python3
"""Offline repository policy/consistency checks, NOT a Bicep parser or Azure validator.
Only an already-installed standalone Bicep CLI is invoked, with --no-restore.
Never invokes az, downloads, login, what-if, deployment, or registry tools.
"""
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[2]
FILES = sorted((ROOT / 'deploy/azure/bicep').glob('*.bicep'))


def code_only(text):
    return re.sub(r"//[^\n]*|'(?:''|[^'])*'", lambda m: ' ' * len(m.group()), text)


def check():
    for path in FILES:
        text = path.read_text()
        code = code_only(text)
        stack = []
        for c in code:
            if c in '{[(':
                stack.append(c)
            elif c in '}])':
                assert stack and stack.pop() == {'}': '{', ']': '[', ')': '('}[c], path
        assert not stack, path
        # Credentials must be secure parameters wherever a module accepts them.
        for name in ['postgresAdminPassword', 'migrationConnection', 'runtimeConnection', 'jwtSigningKey',
                     'rabbitUsername', 'rabbitPassword', 'registryUsername', 'registryPassword', 'mlApiKey']:
            if re.search(rf'^param {name} ', text, re.M):
                assert re.search(rf'@secure\(\)\s*(?:@description\([^\n]*\)\s*)?param {name} ', text), (path, name)
        for output in re.findall(r'^output .+$', text, re.M):
            assert not re.search(r'password|connection|key|secret', output, re.I), (path, output)
        for module in re.findall(r"^module \w+ '([^']+)'", text, re.M):
            assert (path.parent / module).is_file(), (path, module)
    main = (FILES[0].parent / 'main.bicep').read_text()
    platform = (FILES[0].parent / 'platform.bicep').read_text()
    apps = (FILES[0].parent / 'applications.bicep').read_text()
    job = (FILES[0].parent / 'migration.bicep').read_text()
    for expected in ["phase string = 'migration'", "if (phase == 'application')", "apiImage: apiImage"]:
        assert expected in main, expected
    for expected in ["publicNetworkAccess: 'Disabled'", "Microsoft.DBforPostgreSQL/flexibleServers", "privateDnsZoneArmResourceId", "workloadProfileType: 'Consumption'"]:
        assert expected in platform, expected
    for expected in ["allowInsecure: false", "'/health/live'", "'/health/ready'", "minReplicas: 0", "maxReplicas: 2", "minReplicas: 1", "'5671'", "'RabbitMq__UseSsl'"]:
        assert expected in apps, expected
    for text in [apps, job]:
        assert "name: 'MoneyAssistant__Enabled'" in text and "name: 'Investigations__Enabled'" in text
        assert "value: 'false'" in text
        assert 'passwordSecretRef' in text
    for expected in ["triggerType: 'Manual'", 'replicaTimeout: 300', 'replicaRetryLimit: 1', "'--migrate-only'", 'image: apiImage']:
        assert expected in job, expected
    print(f'PASS: {len(FILES)} Bicep files satisfy bounded text/structure policy checks (not compilation).')
    compiler = shutil.which('bicep')
    if compiler:
        with tempfile.TemporaryDirectory(prefix='ledgerforge-bicep-') as td:
            subprocess.run([compiler, 'build', '--no-restore', str(FILES[0].parent / 'main.bicep'),
                            '--outfile', str(Path(td) / 'main.json')], check=True)
        print('PASS: installed standalone Bicep compiler build --no-restore; still no live Azure validation.')
    else:
        print('UNAVAILABLE: standalone Bicep CLI; compiler syntax/type/lint validation NOT performed. Nothing installed.')
    print('NOT RUN: Azure validation/what-if/deployment, subscription/quota checks, image publishing.')


if __name__ == '__main__':
    check()
