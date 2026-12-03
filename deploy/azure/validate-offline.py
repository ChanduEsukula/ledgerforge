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
BICEP_DIRS = [ROOT / 'infra/azure']
FILES = [path for directory in BICEP_DIRS if directory.is_dir() for path in sorted(directory.glob('*.bicep'))]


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
    for directory in BICEP_DIRS:
        if not directory.is_dir():
            continue
        main = (directory / 'main.bicep').read_text()
        platform = (directory / 'platform.bicep').read_text()
        apps = (directory / 'applications.bicep').read_text()
        job = (directory / 'migration.bicep').read_text()
        for expected in ["phase string = 'migration'", "if (phase == 'application')", "apiImage: apiImage", "param deployWorker bool = false"]:
            assert expected in main, (directory, expected)
        for expected in [
            "publicNetworkAccess: 'Disabled'",
            "Microsoft.DBforPostgreSQL/flexibleServers",
            "privateDnsZoneArmResourceId",
            "Microsoft.App/managedEnvironments@2026-07-01",
            "environmentMode: 'WorkloadProfiles'",
            "workloadProfileType: 'Consumption'",
        ]:
            assert expected in platform, (directory, expected)
        assert "environmentMode: 'Express'" not in platform, (directory, 'Express environment mode breaks Microsoft.App/jobs')
        assert not re.search(r"workloadProfileType:\s*'(?:D|E|NC)[0-9]+'", platform), (directory, 'Paid dedicated compute profiles are forbidden')
        for expected in [
            "allowInsecure: false",
            "'/health/live'",
            "'/health/ready'",
            "minReplicas: 0",
            "maxReplicas: 2",
            "if (deployWorker)",
            "minReplicas: 1",
            "'5671'",
            "'RabbitMq__UseSsl'",
            "'ForwardedHeaders__TrustPrivateNetworkProxies'",
            "'Demo__AllowAdminLogin'",
            "'Demo__PruneExpiredPendingOutboxHours'",
        ]:
            assert expected in apps, (directory, expected)
        for text in [apps, job]:
            assert "name: 'MoneyAssistant__Enabled'" in text and "name: 'Investigations__Enabled'" in text
            assert "value: 'false'" in text
            assert 'passwordSecretRef' in text
        for expected in ["triggerType: 'Manual'", 'replicaTimeout: 300', 'replicaRetryLimit: 1', "'--migrate-only'", 'image: apiImage']:
            assert expected in job, (directory, expected)

    workflow_path = ROOT / '.github/workflows/azure-deploy.yml'
    if workflow_path.is_file():
        wf = workflow_path.read_text()
        assert 'ghcr.io/${{ github.repository_owner }}' not in wf, 'GHCR tags must use lowercased owner_lc'
        assert 'train_and_export_artifacts.py' in wf, 'azure-deploy.yml must export frozen ML artifacts before docker build'
        assert 'deploy_worker:' in wf and 'default: false' in wf, 'deploy_worker must default to false'
        assert 'az group create' not in wf, 'azure-deploy.yml must not call az group create (breaks RG-scoped RBAC & existing RG region)'
        assert 'az group show --name "$RESOURCE_GROUP"' in wf, 'azure-deploy.yml must verify existing resource group read-only'
        assert 'managedEnvironments/ledgerforge-environment?api-version=2026-07-01' in wf, 'azure-deploy.yml must verify live environmentMode before provisioning migration Jobs'
        assert 'if [ "$MODE" != "WorkloadProfiles" ]; then' in wf, 'azure-deploy.yml must fail closed if existing environmentMode is not WorkloadProfiles'
        assert '--resource-group "${{ inputs.' not in wf, 'Workflow inputs must be passed via env vars, not direct shell interpolation'
        assert wf.count('if [ "${GITHUB_REF}" != "refs/heads/main" ]; then') >= 2, 'Both build-scan-publish and deploy-azure must enforce refs/heads/main'
        build_job_start = wf.index('  build-scan-publish:')
        deploy_job_start = wf.index('  deploy-azure:')
        top_section = wf[:build_job_start]
        build_section = wf[build_job_start:deploy_job_start]
        deploy_section = wf[deploy_job_start:]
        assert 'packages: write' not in top_section and 'id-token: write' not in top_section, 'Top-level permissions must be read-only (contents: read)'
        assert 'packages: write' in build_section and 'id-token: write' not in build_section, 'build-scan-publish must scope only packages: write (no id-token: write)'
        assert 'id-token: write' in deploy_section and 'packages: write' not in deploy_section, 'deploy-azure must scope only id-token: write (no packages: write)'
        assert build_section.index('refs/heads/main') < build_section.index('push: true'), 'refs/heads/main check must run before GHCR push'
        assert deploy_section.index('refs/heads/main') < deploy_section.index('azure/login@v2'), 'refs/heads/main check must run before Azure OIDC login'
        assert 'python3 deploy/azure/validate-deploy-secrets.py' in deploy_section, 'deploy-azure must run fail-closed secret preflight validation'
        assert deploy_section.index('validate-deploy-secrets.py') < deploy_section.index('azure/login@v2'), 'Secret preflight must run before Azure OIDC login and provisioning'
        assert (ROOT / 'deploy' / 'azure' / 'validate-deploy-secrets.py').is_file(), 'deploy/azure/validate-deploy-secrets.py must exist'
        assert 'aquasecurity/trivy-action@0.28.0' not in wf, 'Deprecated/removed trivy-action@0.28.0 tag must not be used (GHSA-69fq-xp46-6x23)'
        assert re.search(r'aquasecurity/trivy-action@[0-9a-f]{40}\b', wf), 'aquasecurity/trivy-action must be pinned to a full 40-char immutable commit SHA'
        assert 'bash ml/scripts/install_ml_env.sh' in wf, 'azure-deploy.yml must install reproducible CardSim + pinned ML deps via install_ml_env.sh'
        assert wf.index('bash ml/scripts/install_ml_env.sh') < wf.index('train_and_export_artifacts.py'), 'ML training deps must be installed before artifact generation'
        assert 'allow_synthetic_fallback' not in wf, 'azure-deploy.yml must never enable synthetic fallback'
        assert (ROOT / 'ml' / 'scripts' / 'install_ml_env.sh').is_file(), 'Shared ml/scripts/install_ml_env.sh must exist'
        scan_pos = wf.index('aquasecurity/trivy-action')
        push_pos = wf.index('push: true')
        assert scan_pos < push_pos, 'Trivy security scan must run before pushing images to GHCR'

    print(f'PASS: {len(FILES)} Bicep files and azure-deploy.yml satisfy bounded text/structure policy checks (not compilation).')
    compiler = shutil.which('bicep')
    if compiler:
        with tempfile.TemporaryDirectory(prefix='ledgerforge-bicep-') as td:
            for idx, directory in enumerate(BICEP_DIRS):
                if directory.is_dir():
                    subprocess.run([compiler, 'build', '--no-restore', str(directory / 'main.bicep'),
                                    '--outfile', str(Path(td) / f'main-{idx}.json')], check=True)
        print('PASS: installed standalone Bicep compiler build --no-restore; still no live Azure validation.')
    else:
        print('UNAVAILABLE: standalone Bicep CLI; compiler syntax/type/lint validation NOT performed. Nothing installed.')
    print('NOT RUN: Azure validation/what-if/deployment, subscription/quota checks, image publishing.')


if __name__ == '__main__':
    check()
