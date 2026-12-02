"""Tests for the FastAPI ML inference microservice."""

from __future__ import annotations

import os
import pytest
from fastapi.testclient import TestClient

from ledgerforge_ml.service.main import app
from ledgerforge_ml.service.registry import registry


@pytest.fixture(scope="module")
def client() -> TestClient:
    with TestClient(app) as test_client:
        yield test_client


def test_get_health(client: TestClient) -> None:
    response = client.get("/health")
    assert response.status_code == 200
    data = response.json()
    assert data["status"] == "healthy"
    assert data["service"] == "ledgerforge-ml"
    assert "device" in data
    assert len(data["loaded_models"]) > 0


def test_get_models_registry(client: TestClient) -> None:
    response = client.get("/api/v1/ml/models")
    assert response.status_code == 200
    data = response.json()
    assert data["service_name"] == "ledgerforge-ml"
    models = data["registered_models"]
    assert len(models) >= 4

    names = [m["name"] for m in models]
    assert any("hist-gradient-boosting" in name for name in names)
    assert any("autoencoder" in name for name in names)
    assert any("isolation-forest" in name for name in names)


def test_get_evaluation_artifacts(client: TestClient) -> None:
    response = client.get("/api/v1/ml/evaluation-artifacts")
    assert response.status_code == 200
    data = response.json()
    assert "metadata" in data
    assert "supervisedModels" in data
    assert "unsupervisedAnomalyModels" in data
    assert len(data["supervisedModels"]) >= 3
    assert len(data["unsupervisedAnomalyModels"]) >= 2
    assert "artifactsSha256" in data["metadata"]


def test_predict_fraud_success(client: TestClient) -> None:
    payload = {
        "transaction_id": "TX-TEST-001",
        "amount": 250.75,
        "credit_card": 1,
        "remote": 1,
        "hour": 3,
        "distance": 45.0,
        "model_preference": "hist_gradient_boosting",
    }
    response = client.post("/api/v1/ml/fraud/predict", json=payload)
    assert response.status_code == 200
    data = response.json()
    assert data["transaction_id"] == "TX-TEST-001"
    assert 0.0 <= data["fraud_probability"] <= 1.0
    assert data["risk_band"] in ["Low", "Medium", "High"]
    assert data["is_advisory_only"] is True
    assert data["authoritative_accounting_impact"] == "NONE"
    assert len(data["top_contributing_features"]) > 0


def test_predict_fraud_invalid_amount(client: TestClient) -> None:
    payload = {
        "transaction_id": "TX-TEST-002",
        "amount": -50.0,  # Invalid: negative
        "credit_card": 1,
        "remote": 0,
        "hour": 14,
        "distance": 5.0,
    }
    response = client.post("/api/v1/ml/fraud/predict", json=payload)
    assert response.status_code == 422  # Unprocessable Entity from Pydantic


def test_predict_anomaly_autoencoder(client: TestClient) -> None:
    payload = {
        "transaction_id": "TX-TEST-003",
        "amount": 1500.0,
        "credit_card": 1,
        "remote": 1,
        "hour": 4,
        "distance": 120.0,
        "method": "autoencoder",
    }
    response = client.post("/api/v1/ml/anomaly/predict", json=payload)
    assert response.status_code == 200
    data = response.json()
    assert data["transaction_id"] == "TX-TEST-003"
    assert data["method"] == "autoencoder"
    assert 0.0 <= data["anomaly_score"] <= 1.0
    assert isinstance(data["is_anomaly"], bool)
    assert data["reconstruction_error"] is not None
    assert data["is_advisory_only"] is True


def test_predict_anomaly_isolation_forest(client: TestClient) -> None:
    payload = {
        "transaction_id": "TX-TEST-004",
        "amount": 25.0,
        "credit_card": 0,
        "remote": 0,
        "hour": 12,
        "distance": 2.0,
        "method": "isolation_forest",
    }
    response = client.post("/api/v1/ml/anomaly/predict", json=payload)
    assert response.status_code == 200
    data = response.json()
    assert data["transaction_id"] == "TX-TEST-004"
    assert data["method"] == "isolation_forest"
    assert 0.0 <= data["anomaly_score"] <= 1.0
    assert data["is_advisory_only"] is True


def test_api_key_auth_flow(monkeypatch: pytest.MonkeyPatch, client: TestClient) -> None:
    monkeypatch.setenv("LEDGERFORGE_ML_API_KEY", "super-secret-production-key-99")
    payload = {
        "transaction_id": "TX-AUTH-001",
        "amount": 100.0,
        "credit_card": 1,
        "remote": 0,
        "hour": 12,
        "distance": 5.0,
    }

    # Request without key -> 401 Unauthorized
    resp_no_key = client.post("/api/v1/ml/fraud/predict", json=payload)
    assert resp_no_key.status_code == 401
    assert "Unauthorized" in resp_no_key.json()["detail"]

    # Request with wrong key -> 401 Unauthorized
    resp_bad_key = client.post(
        "/api/v1/ml/fraud/predict",
        json=payload,
        headers={"X-API-Key": "wrong-key"},
    )
    assert resp_bad_key.status_code == 401

    # Request with valid key -> 200 OK
    resp_valid = client.post(
        "/api/v1/ml/fraud/predict",
        json=payload,
        headers={"X-API-Key": "super-secret-production-key-99"},
    )
    assert resp_valid.status_code == 200
    assert resp_valid.json()["transaction_id"] == "TX-AUTH-001"


def test_registry_loaded_disk_artifacts() -> None:
    assert registry.is_initialized is True
    assert len(registry.fraud_models) >= 4
    assert len(registry.anomaly_models) >= 2
    assert "hist_gradient_boosting" in registry.fraud_models
    assert "autoencoder" in registry.anomaly_models


def test_health_live_and_ready(client: TestClient) -> None:
    live = client.get("/health/live")
    assert live.status_code == 200
    assert live.json()["status"] == "alive"

    ready = client.get("/health/ready")
    assert ready.status_code == 200
    assert ready.json()["status"] == "healthy"


def test_production_mode_fails_closed_without_api_key(monkeypatch: pytest.MonkeyPatch, client: TestClient) -> None:
    monkeypatch.setenv("LEDGERFORGE_ML_ENV", "production")
    monkeypatch.delenv("LEDGERFORGE_ML_API_KEY", raising=False)
    resp = client.get("/api/v1/ml/models")
    assert resp.status_code == 503
    assert "authentication is not configured" in resp.json()["detail"]


def test_rate_limit_enforced(monkeypatch: pytest.MonkeyPatch, client: TestClient) -> None:
    from ledgerforge_ml.service.main import rate_limiter

    rate_limiter.reset()
    monkeypatch.setenv("LEDGERFORGE_ML_RATE_LIMIT_PER_MIN", "2")
    monkeypatch.delenv("LEDGERFORGE_ML_API_KEY", raising=False)
    monkeypatch.setenv("LEDGERFORGE_ML_ENV", "development")

    payload = {
        "transaction_id": "TX-RL-001",
        "amount": 50.0,
        "credit_card": 1,
        "remote": 0,
        "hour": 12,
        "distance": 3.0,
    }
    assert client.post("/api/v1/ml/fraud/predict", json=payload).status_code == 200
    assert client.post("/api/v1/ml/fraud/predict", json=payload).status_code == 200
    third = client.post("/api/v1/ml/fraud/predict", json=payload)
    assert third.status_code == 429
    assert "Retry-After" in third.headers
    rate_limiter.reset()


def test_registry_fails_closed_in_production_when_artifacts_missing(
    monkeypatch: pytest.MonkeyPatch, tmp_path
) -> None:
    from ledgerforge_ml.service.registry import ModelRegistry

    monkeypatch.setenv("LEDGERFORGE_ML_ENV", "production")
    monkeypatch.setenv("LEDGERFORGE_ML_ARTIFACTS_DIR", str(tmp_path / "missing"))
    reg = ModelRegistry()
    with pytest.raises(RuntimeError, match="frozen model artifacts are missing"):
        reg.initialize()
    assert reg.is_initialized is False


def test_registry_fails_closed_in_production_on_manifest_sha256_tampering(
    monkeypatch: pytest.MonkeyPatch, tmp_path
) -> None:
    import shutil
    from pathlib import Path
    from ledgerforge_ml.service.registry import ModelRegistry

    source_artifacts = Path(__file__).resolve().parents[1] / "artifacts"
    staged = tmp_path / "artifacts"
    shutil.copytree(source_artifacts, staged)

    # Tamper with a single byte of hist_gradient_boosting.joblib without updating manifest.json
    target_model = staged / "models" / "hist_gradient_boosting.joblib"
    target_model.write_bytes(target_model.read_bytes() + b"\x00")

    monkeypatch.setenv("LEDGERFORGE_ML_ENV", "production")
    monkeypatch.setenv("LEDGERFORGE_ML_ARTIFACTS_DIR", str(staged))
    reg = ModelRegistry()
    with pytest.raises(RuntimeError, match="SHA-256 integrity check failed"):
        reg.initialize()
    assert reg.is_initialized is False


def test_registry_loads_verified_frozen_artifacts_in_production_without_training(
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    from ledgerforge_ml.service.registry import ModelRegistry

    monkeypatch.setenv("LEDGERFORGE_ML_ENV", "production")
    monkeypatch.delenv("LEDGERFORGE_ML_ARTIFACTS_DIR", raising=False)
    reg = ModelRegistry()

    def _forbid_training() -> None:
        raise AssertionError("Production startup must never invoke online synthesis/training")

    monkeypatch.setattr(reg, "_initialize_from_synthesis", _forbid_training)
    reg.initialize()
    assert reg.is_initialized is True
    assert reg.loaded_from_disk is True


def test_models_use_calibrated_thresholds_own_explainers_and_report_ignored_features(client: TestClient) -> None:
    artifacts = client.get("/api/v1/ml/evaluation-artifacts").json()
    hgb_art = next(m for m in artifacts["supervisedModels"] if m["key"] == "hist_gradient_boosting")
    lr_art = next(m for m in artifacts["supervisedModels"] if m["key"] == "logistic_regression")
    rule_art = next(m for m in artifacts["supervisedModels"] if m["key"] == "rule_baseline")

    # HGB must use genuine validation permutation importance, not rule_baseline heuristic weights
    assert hgb_art["featureImportanceMethod"] == "permutation_importance_val"
    assert rule_art["featureImportanceMethod"] == "deterministic_rule_weights"

    # Held-out test split must have sufficient fraud positives and 95% bootstrap CIs
    assert hgb_art["positiveCount"] >= 50
    ci = hgb_art["uncertaintyIntervals95"]
    assert ci["prAuc"] is not None and len(ci["prAuc"]) == 2
    assert ci["prAuc"][0] <= hgb_art["prAuc"] <= ci["prAuc"][1]

    # Per-model explainers exist for every loaded fraud model
    for model_key in registry.fraud_models:
        assert model_key in registry.explainers

    # HGB vs LR vs Rule Baseline return model-specific thresholds and model_type
    base_payload = {
        "transaction_id": "TX-P2-1",
        "amount": 250.0,
        "credit_card": 1,
        "remote": 1,
        "hour": 2,
        "distance": 80.0,
        "payer_prior_tx_count_24h": 5,
    }
    hgb_resp = client.post("/api/v1/ml/fraud/predict", json={**base_payload, "model_preference": "hist_gradient_boosting"}).json()
    lr_resp = client.post("/api/v1/ml/fraud/predict", json={**base_payload, "model_preference": "logistic_regression"}).json()
    rule_resp = client.post("/api/v1/ml/fraud/predict", json={**base_payload, "model_preference": "rule_baseline"}).json()

    assert hgb_resp["threshold"] == pytest.approx(hgb_art["threshold"], abs=1e-3)
    assert lr_resp["threshold"] == pytest.approx(lr_art["threshold"], abs=1e-3)
    assert rule_resp["threshold"] == pytest.approx(rule_art["threshold"], abs=1e-3)
    assert hgb_resp["model_type"] == "calibrated_ml"
    assert rule_resp["model_type"] == "deterministic_rule"
    assert rule_resp["explanation_method"] == "deterministic_rule_weights"
    assert hgb_resp["features_used"] == ["amount", "credit_card", "remote", "hour", "distance"]
    assert hgb_resp["ignored_optional_features"] == ["payer_prior_tx_count_24h"]
