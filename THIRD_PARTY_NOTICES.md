# Third-Party Licenses, Data Provenance & Attribution Notices

LedgerForge's original source code is licensed under the MIT License (see [`LICENSE`](LICENSE)). **The repository's MIT License applies solely to LedgerForge's original code and does not override, replace, or modify the license terms of any third-party dependency, generator, dataset, or asset.**

---

## 1. Non-Commercial Test Dependency Notice

### FluentAssertions (`8.10.0`)
- **Scope:** Referenced **only** in automated test projects (`tests/Banking.UnitTests`, `tests/Banking.IntegrationTests`, `tests/Banking.ArchitectureTests`). It is **not** linked into or shipped inside the `Banking.Api`, `Banking.Worker`, or `ledgerforge-ml` production container images.
- **License:** **Xceed Software Inc. Community License Agreement (for Non-Commercial Use)**.
- **Verified Terms:** Free for non-commercial use, including open-source software, personal projects, experimental projects, and graduate student educational portfolios where the work is not sold, leased, or used by a revenue-generating organization.
- **Commercial Use Restriction:** Any commercial organization or commercial use of `FluentAssertions 8.x` requires a paid Commercial License from Xceed Software Inc. (or migrating tests to `FluentAssertions 7.x` [Apache-2.0] or another permissive assertion library).

---

## 2. Synthetic Data Generator & Dataset Provenance

### CardSim (`jeffallen13/cardsim`)
- **Pinned Revision:** `eb8b73cf78a6f3267c219417a79b9d1e4d8c9c5e` (`https://github.com/jeffallen13/cardsim`)
- **Provenance:** Synthetic payment card transaction generator using a Bayesian network parameterized by Federal Reserve Diary of Consumer Payment Choice (DCPC) survey statistics.
- **Verified License:** **U.S. Government Public Domain** (`LICENSE`: *"This code was written and prepared by a U.S. Government employee on official time, and therefore it is in the public domain and not subject to copyright. There are no limitations whatsoever on its use."*)
- **Derived Artifacts:** Both `src/Banking.Infrastructure/Risk/Models/cardsim_hgb_baseline_sigmoid_v1.json` and `ml/artifacts/models/*.joblib` are trained exclusively on synthetic transactions generated deterministically by CardSim (`seed=42`, `n_payers=1000`, `n_days=60`).

### Synthetic Dataset Limitations
- **Zero Real Financial or Customer Data:** No real bank accounts, real cardholder transactions, proprietary datasets, or personally identifiable information (PII) are included in this repository.
- **PaySim Test Fixture:** `ml/tests/fixtures/paysim_synthetic_fixture.csv` is a 240-row synthetic unit-test fixture created for schema and leakage-guardrail testing; it is **not** the external Kaggle PaySim dataset.
- **Evaluation Scope:** All fraud and anomaly detection metrics (including PR-AUC, ROC-AUC, precision, recall, Brier score, ECE, and bootstrap confidence intervals) reflect synthetic benchmark distributions and **do not** represent real-world card-network or production banking fraud detection performance.

---

## 3. Third-Party Runtime & Build Dependencies

All third-party runtime dependencies in LedgerForge use permissive open-source licenses (and build-time `lightningcss` uses file-level weak copyleft `MPL-2.0`). License notices and copyright attributions from upstream packages remain governed by their respective licenses:

### .NET / NuGet (Runtime & Test)
- **Microsoft.AspNetCore.*, Microsoft.EntityFrameworkCore.*, Microsoft.Extensions.*, System.IdentityModel.Tokens.Jwt, Microsoft.NET.Test.Sdk:** MIT
- **Dapper (`2.1.35`), FluentValidation.AspNetCore (`11.3.1`), MassTransit (`8.2.5`) & MassTransit.RabbitMQ (`8.2.5`), OpenTelemetry.* (`1.19.x`), Serilog.AspNetCore (`8.0.3`), xUnit (`2.5.3`):** Apache-2.0
- **Npgsql.EntityFrameworkCore.PostgreSQL (`10.0.3`):** PostgreSQL License
- **Swashbuckle.AspNetCore (`6.9.0`), Testcontainers.* (`4.16.0`), coverlet.collector (`6.0.0`):** MIT
- **FluentAssertions (`8.10.0`, test-only):** Xceed Community License (Non-Commercial Use — see Section 1)

### Python ML Service (`ml/`)
- **PyTorch (`2.15.0+cpu`):** BSD-3-Clause / Apache-2.0 / MIT / Zlib (multi-component permissive)
- **FastAPI (`0.136.1`), Pydantic (`2.13.3`), SHAP (`0.54.1`), LightGBM, pytest:** MIT
- **Starlette (`1.3.1`), Uvicorn (`0.46.0`), NumPy (`2.3.1`), Pandas (`2.3.2`), scikit-learn (`1.8.0`), Joblib (`1.5.2`), SciPy, HTTPX:** BSD-3-Clause
- **XGBoost:** Apache-2.0

### Frontend (`frontend/`)
- **React (`19`), React DOM, Three.js, `@react-three/fiber`, `@react-three/drei`, Motion, Vite, Tailwind CSS, TypeScript:** MIT
- **Apache ECharts (`6.1.0`), Playwright (`1.58.0`):** Apache-2.0
- **lightningcss** *(transitive build-time CSS optimizer via Vite / Tailwind; not bundled into runtime JavaScript)*: **MPL-2.0** (file-level weak copyleft; compatible with MIT-licensed application code)

---

## 4. Frontend Assets & Fonts

- **`frontend/public/favicon.svg`:** Original SVG asset created for LedgerForge.
- **Typography:** Uses native system font stacks (`-apple-system`, `BlinkMacSystemFont`, `Segoe UI`, `Roboto`, `ui-monospace`, etc.). No third-party proprietary or redistributable font binaries are bundled in the repository.
