# Undeployed Azure design

**Strict zero-spend policy: do not deploy.** These source files are a portfolio engineering artifact, not an activated Azure environment. No filled parameter file, deployment pipeline, account setup or image publication is supplied. See the [active plan](../../../docs/engineering/azure-demo-plan.md) for controls, limitations and evidence.

- `main.bicep`: resource-group scope, parameter contract and module wiring. Default migration phase declares no API/worker writers. Application phase is a design boundary, not a job-success attestation.
- `platform.bicep`: private database networking/DNS, PostgreSQL/database, Consumption environment and logging.
- `migration.bicep`: manual job definition, not an execution; same API image and dedicated migration connection.
- `applications.bicep`: combined API/SPA and separate worker, explicit HTTP probes on the API, limits, no worker ingress and disabled external models.

Required non-secret inputs are image references, external broker hostname/vhost and candidate region/name. Image references must be immutable digests with linux/amd64 content; no artifact existence or pull access is verified. Secret inputs are secure parameters: PostgreSQL bootstrap password, migration/runtime connections, JWT key, broker credentials and optional registry credentials. They have no populated example values or secret outputs. Connection strings must target the intended proposed database, validate its hostname/certificate (`VerifyFull`) and use separately bootstrapped roles; the template does not create SQL roles or verify their grants. Do not supply an existing valuable database connection.

Optional registry settings apply to API, worker and job. An empty server means public images, not an inference about package visibility. System-assigned app identities have no permissions granted by these templates; registry password authentication is distinct from managed-identity pulls. An ACR identity/RBAC variant, Key Vault, OIDC and passwordless PostgreSQL are not implemented claims.

Maintain API/job image parity and normal-host startup migrations disabled. Before any hypothetical app phase, an external orchestrator would have to serialize deployment, start one migration execution, capture its returned name and require that exact execution to succeed. A Bicep `dependsOn` cannot implement that runtime gate. Rollback compatibility is also an application/schema decision, not a template guarantee.

Run only offline checks:

```bash
python3 deploy/azure/validate-offline.py
python3 deploy/azure/test-deploy-azure-demo.py
```

The first performs bounded source consistency checks; if standalone Bicep is already installed, it also runs `build --no-restore` into a temporary directory. It never invokes Azure CLI or downloads a compiler. In the current session Bicep is absent: no compiler syntax/type/lint result exists. The second tests the preserved shell helper against a local stub. Neither test creates resources or establishes live Azure validity. Do not use a cloud validate/what-if/deploy command as part of this zero-spend recording.
