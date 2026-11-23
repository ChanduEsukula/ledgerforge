"""Tests for Phase G2 CardSim MVP artifact export, schema validation, and CPU inference."""

from __future__ import annotations

import hashlib
import json
from pathlib import Path
import numpy as np
import pandas as pd
import pytest

from ledgerforge_ml.cardsim import (
    CARDSIM_BASELINE_FEATURES,
    FEATURE_SCHEMA_VERSION,
    MODEL_VERSION,
    CardSimArtifactPredictor,
    export_cardsim_mvp_artifact,
    validate_inference_features,
)

REPO_ROOT = Path(__file__).resolve().parents[2]
DOTNET_SPEC_PATH = (
    REPO_ROOT
    / "src"
    / "Banking.Infrastructure"
    / "Risk"
    / "Models"
    / "cardsim_hgb_baseline_sigmoid_v1.json"
)


@pytest.fixture(scope="module")
def exported_artifact_dir(tmp_path_factory: pytest.TempPathFactory) -> Path:
    out_dir = tmp_path_factory.mktemp("cardsim_mvp_artifact")
    export_cardsim_mvp_artifact(output_dir=out_dir)
    return out_dir


def test_exported_artifact_files_and_sha256_integrity(exported_artifact_dir: Path) -> None:
    manifest_path = exported_artifact_dir / "manifest.json"
    joblib_path = exported_artifact_dir / "hist_gradient_boosting_baseline_sigmoid.joblib"
    spec_path = exported_artifact_dir / "cardsim_hgb_baseline_sigmoid_v1.json"

    assert manifest_path.exists()
    assert joblib_path.exists()
    assert spec_path.exists()
    assert DOTNET_SPEC_PATH.exists()

    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    assert manifest["model_version"] == MODEL_VERSION
    assert manifest["feature_schema_version"] == FEATURE_SCHEMA_VERSION
    assert tuple(manifest["feature_names"]) == CARDSIM_BASELINE_FEATURES

    joblib_sha = hashlib.sha256(joblib_path.read_bytes()).hexdigest()
    spec_sha = hashlib.sha256(spec_path.read_bytes()).hexdigest()

    assert manifest["artifacts"][joblib_path.name]["sha256"] == joblib_sha
    assert manifest["artifacts"][spec_path.name]["sha256"] == spec_sha

    # Verify structural, calibration, metric, and prediction parity with the committed .NET JSON spec.
    # Raw byte SHA-256 of freshly trained OpenMP/L-BFGS floats can differ by ~1e-16 ULP across
    # CPU architectures (e.g. macOS arm64 vs Linux x86_64), so verify schema + numerical equivalence.
    exported_spec = json.loads(spec_path.read_text(encoding="utf-8"))
    dotnet_spec = json.loads(DOTNET_SPEC_PATH.read_text(encoding="utf-8"))
    assert dotnet_spec["schema_type"] == exported_spec["schema_type"]
    assert dotnet_spec["model_name"] == exported_spec["model_name"]
    assert dotnet_spec["model_version"] == exported_spec["model_version"]
    assert dotnet_spec["feature_schema_version"] == exported_spec["feature_schema_version"]
    assert dotnet_spec["feature_names"] == exported_spec["feature_names"]
    assert dotnet_spec["elevated_threshold"] == exported_spec["elevated_threshold"]
    assert dotnet_spec["review_threshold"] == exported_spec["review_threshold"]
    assert dotnet_spec["reference_baseline"] == exported_spec["reference_baseline"]
    assert len(dotnet_spec["trees"]) == len(exported_spec["trees"])
    assert dotnet_spec["baseline_prediction"] == pytest.approx(exported_spec["baseline_prediction"], rel=1e-6, abs=1e-9)
    assert dotnet_spec["platt_scaling"]["a"] == pytest.approx(exported_spec["platt_scaling"]["a"], rel=1e-6, abs=1e-9)
    assert dotnet_spec["platt_scaling"]["b"] == pytest.approx(exported_spec["platt_scaling"]["b"], rel=1e-6, abs=1e-9)
    assert dotnet_spec["verified_test_metrics"]["confusion_matrix"] == exported_spec["verified_test_metrics"]["confusion_matrix"]

    parity_samples = pd.DataFrame([
        {"amount": 28.50, "credit_card": 0.0, "remote": 0.0, "hour": 14.0, "distance": 3.2},
        {"amount": 31.95, "credit_card": 0.0, "remote": 1.0, "hour": 3.0, "distance": 80.0},
        {"amount": 420.00, "credit_card": 1.0, "remote": 1.0, "hour": 3.0, "distance": 75.0},
    ])
    np.testing.assert_allclose(
        CardSimArtifactPredictor(dotnet_spec).predict_proba_portable(parity_samples),
        CardSimArtifactPredictor(exported_spec).predict_proba_portable(parity_samples),
        atol=1e-6,
        rtol=1e-6,
    )


def test_inference_rejects_fraud_labels_and_invalid_feature_ranges() -> None:
    with pytest.raises(ValueError, match="must not contain ground-truth or future label columns"):
        validate_inference_features({
            "amount": 50.0,
            "credit_card": 1,
            "remote": 0,
            "hour": 12,
            "distance": 5.0,
            "fraud": 1,
        })

    with pytest.raises(ValueError, match="Missing required CardSim inference features"):
        validate_inference_features({"amount": 50.0, "credit_card": 1})

    with pytest.raises(ValueError, match="amount must be positive"):
        validate_inference_features({
            "amount": 0.0,
            "credit_card": 1,
            "remote": 0,
            "hour": 12,
            "distance": 5.0,
        })


def test_portable_json_and_sklearn_joblib_produce_identical_cpu_predictions(
    exported_artifact_dir: Path,
) -> None:
    predictor = CardSimArtifactPredictor.from_directory(exported_artifact_dir)

    samples = pd.DataFrame([
        {"amount": 28.50, "credit_card": 0.0, "remote": 0.0, "hour": 14.0, "distance": 3.2},
        {"amount": 31.95, "credit_card": 0.0, "remote": 1.0, "hour": 3.0, "distance": 80.0},
        {"amount": 420.00, "credit_card": 1.0, "remote": 1.0, "hour": 3.0, "distance": 75.0},
    ])

    proba_portable = predictor.predict_proba_portable(samples)
    proba_sklearn = predictor.predict_proba_sklearn(samples)
    np.testing.assert_allclose(proba_portable, proba_sklearn, atol=1e-14, rtol=1e-14)

    low_eval = predictor.evaluate_transaction(samples.iloc[0].to_dict())
    med_eval = predictor.evaluate_transaction(samples.iloc[1].to_dict())
    high_eval = predictor.evaluate_transaction(samples.iloc[2].to_dict())

    assert low_eval.risk_score == pytest.approx(0.000254, abs=1e-6)
    assert low_eval.risk_category == "Low"
    assert low_eval.advisory_decision == "StandardMonitoring"

    assert med_eval.risk_score == pytest.approx(0.297004, abs=1e-6)
    assert med_eval.risk_category == "Medium"
    assert med_eval.advisory_decision == "ElevatedMonitoring"

    assert high_eval.risk_score == pytest.approx(0.593291, abs=1e-6)
    assert high_eval.risk_category == "High"
    assert high_eval.advisory_decision == "ReviewRecommended"
    assert len(high_eval.feature_contributions) == 5
