#!/usr/bin/env bash
# Shared reproducible ML dependency installer for CI and Azure deployment workflows.
# Installs CPU-only PyTorch 2.15.0 + pinned ml/requirements.txt (including upstream CardSim)
# matching ml/Dockerfile serialization versions, and fails closed if cardsim or key pins drift.
set -Eeuo pipefail

PYTHON_BIN="${1:-python3}"

"$PYTHON_BIN" -m pip install --upgrade pip "setuptools>=68.0" wheel
"$PYTHON_BIN" -m pip install --no-cache-dir --extra-index-url https://download.pytorch.org/whl/cpu \
  torch==2.15.0
"$PYTHON_BIN" -m pip install --no-cache-dir --extra-index-url https://download.pytorch.org/whl/cpu \
  -r ml/requirements.txt

"$PYTHON_BIN" - <<'PY'
import importlib
import importlib.metadata as im

importlib.import_module("cardsim")
expected = {
    "joblib": "1.5.2",
    "numpy": "2.3.1",
    "pandas": "2.3.2",
    "scikit-learn": "1.8.0",
}
for pkg, ver in expected.items():
    actual = im.version(pkg)
    assert actual == ver, f"Serialization version mismatch for {pkg}: expected {ver}, got {actual}"
torch_ver = im.version("torch")
assert torch_ver.startswith("2.15.0"), f"Unexpected torch version: {torch_ver}"
print(f"PASS: Verified upstream cardsim + pinned ML deps (torch={torch_ver}, sklearn={im.version('scikit-learn')}, joblib={im.version('joblib')}).")
PY
