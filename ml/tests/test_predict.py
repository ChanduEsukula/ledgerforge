"""Automated tests for the FraudPredictor contract, unsupported transactions,
failed model loading, and threshold decision behavior."""

from __future__ import annotations

from pathlib import Path

import pytest

from ledgerforge_ml.predict import (
    AdvisoryRiskDecision,
    FraudPredictor,
    ModelLoadError,
    PredictionResult,
    PredictionStatus,
)


def test_prediction_contract_fields_and_advisory_invariants(
    trained_artifact_dir: Path,
) -> None:
    predictor = FraudPredictor.from_artifact_dir(trained_artifact_dir, trusted=True)

    tx = {
        "step": 18,
        "type": "TRANSFER",
        "amount": 125000.00,
        "nameOrig": "C123456789",
        "oldbalanceOrg": 125000.00,
        "nameDest": "C987654321",
        "oldbalanceDest": 0.00,
    }
    res = predictor.predict_transaction(tx)

    assert res.status == PredictionStatus.SCORED
    assert res.is_advisory_only is True
    assert res.authoritative_accounting_impact == "NONE"
    assert res.model_version.startswith("lf-paysim-fraud-v1.0.0+")
    assert res.feature_schema_version == "paysim-preauth-v1"
    assert res.threshold_version == "val-f1-v1"
    assert res.probability_score is not None
    assert 0.0 <= res.probability_score <= 1.0
    assert res.risk_decision in (
        AdvisoryRiskDecision.ADVISORY_HIGH_RISK,
        AdvisoryRiskDecision.ADVISORY_REVIEW,
        AdvisoryRiskDecision.ADVISORY_ALLOW,
    )
    assert res.errors == ()

    as_dict = res.to_dict()
    assert as_dict["is_advisory_only"] is True
    assert as_dict["authoritative_accounting_impact"] == "NONE"

    # Attempting to instantiate a non-advisory PredictionResult must raise ValueError
    with pytest.raises(ValueError, match="advisory-only"):
        PredictionResult(
            model_version="v1",
            feature_schema_version="v1",
            threshold_version="v1",
            status=PredictionStatus.SCORED,
            probability_score=0.5,
            selected_threshold=0.5,
            review_threshold=0.25,
            risk_decision=AdvisoryRiskDecision.ADVISORY_HIGH_RISK,
            is_advisory_only=False,
            authoritative_accounting_impact="BLOCK_TRANSFER",
            reason="invalid",
        )


def test_unsupported_transaction_handling(trained_artifact_dir: Path) -> None:
    predictor = FraudPredictor.from_artifact_dir(trained_artifact_dir, trusted=True)

    # 1. Unknown transaction type outside PaySim vocabulary
    wire_tx = {
        "step": 10,
        "type": "WIRE_INTERNATIONAL",
        "amount": 500.00,
        "nameOrig": "C100",
        "oldbalanceOrg": 1000.00,
        "nameDest": "C200",
        "oldbalanceDest": 500.00,
    }
    res_wire = predictor.predict_transaction(wire_tx)
    assert res_wire.status == PredictionStatus.UNSUPPORTED_INPUT
    assert res_wire.risk_decision == AdvisoryRiskDecision.NOT_APPLICABLE
    assert res_wire.probability_score is None
    assert "not a valid PaySim transaction type" in res_wire.reason

    # 2. Predictor restricted to TRANSFER-only online policy (matching LedgerForge Milestone 1)
    transfer_only_predictor = FraudPredictor.from_artifact_dir(trained_artifact_dir, trusted=True,
        allowed_online_types={"TRANSFER"},
    )
    payment_tx = {
        "step": 10,
        "type": "PAYMENT",
        "amount": 50.00,
        "nameOrig": "C100",
        "oldbalanceOrg": 500.00,
        "nameDest": "M200",
        "oldbalanceDest": 0.00,
    }
    res_payment = transfer_only_predictor.predict_transaction(payment_tx)
    assert res_payment.status == PredictionStatus.UNSUPPORTED_INPUT
    assert res_payment.risk_decision == AdvisoryRiskDecision.NOT_APPLICABLE
    assert res_payment.probability_score is None
    assert "excluded by online predictor policy" in res_payment.reason


@pytest.mark.parametrize(
    ("bad_payload", "expected_error_substring"),
    [
        ({"step": 1, "type": "TRANSFER"}, "Missing required pre-authorization fields"),
        (
            {
                "step": 1,
                "type": "TRANSFER",
                "amount": 100.00,
                "nameOrig": "C1",
                "oldbalanceOrg": 200.00,
                "nameDest": "C2",
                "oldbalanceDest": 0.00,
                "newbalanceOrig": 100.00,
            },
            "Forbidden leakage columns present",
        ),
        (
            {
                "step": 1,
                "type": "TRANSFER",
                "amount": -50.00,
                "nameOrig": "C1",
                "oldbalanceOrg": 200.00,
                "nameDest": "C2",
                "oldbalanceDest": 0.00,
            },
            "Field 'amount' must be > 0.00",
        ),
        (
            {
                "step": 1,
                "type": "TRANSFER",
                "amount": 12.345,
                "nameOrig": "C1",
                "oldbalanceOrg": 200.00,
                "nameDest": "C2",
                "oldbalanceDest": 0.00,
            },
            "at most two decimal places",
        ),
        (
            {
                "step": 1,
                "type": "TRANSFER",
                "amount": 50.00,
                "nameOrig": "C1",
                "oldbalanceOrg": 200.00,
                "nameDest": "M2",
                "oldbalanceDest": 0.00,
            },
            "customer identifiers starting with 'C'",
        ),
    ],
)
def test_invalid_input_handling(
    trained_artifact_dir: Path,
    bad_payload: dict[str, object],
    expected_error_substring: str,
) -> None:
    predictor = FraudPredictor.from_artifact_dir(trained_artifact_dir, trusted=True)
    res = predictor.predict_transaction(bad_payload)
    assert res.status == PredictionStatus.INVALID_INPUT
    assert res.risk_decision == AdvisoryRiskDecision.NOT_APPLICABLE
    assert res.probability_score is None
    assert expected_error_substring in res.reason


def test_failed_model_loading_and_tamper_detection(
    trained_artifact_dir: Path,
    tmp_path: Path,
) -> None:
    # 1. Non-existent directory
    missing_dir = tmp_path / "does_not_exist"
    with pytest.raises(ModelLoadError, match="does not exist"):
        FraudPredictor.from_artifact_dir(missing_dir, trusted=True)

    # 2. Safe degraded loader returns MODEL_ERROR instead of crashing
    degraded = FraudPredictor.try_load(missing_dir, trusted=True)
    assert not degraded.is_ready
    res = degraded.predict_transaction(
        {
            "step": 1,
            "type": "TRANSFER",
            "amount": 50.00,
            "nameOrig": "C1",
            "oldbalanceOrg": 100.00,
            "nameDest": "C2",
            "oldbalanceDest": 0.00,
        }
    )
    assert res.status == PredictionStatus.MODEL_ERROR
    assert res.risk_decision == AdvisoryRiskDecision.NOT_APPLICABLE
    assert res.probability_score is None

    # 3. Tampered model binary detected via SHA-256 verification
    tampered_dir = tmp_path / "tampered"
    tampered_dir.mkdir()
    (tampered_dir / "manifest.json").write_text(
        (trained_artifact_dir / "manifest.json").read_text(encoding="utf-8"),
        encoding="utf-8",
    )
    (tampered_dir / "model.joblib").write_bytes(b"corrupted-binary-content")

    with pytest.raises(ModelLoadError, match="SHA-256 mismatch"):
        FraudPredictor.from_artifact_dir(tampered_dir, trusted=True)


def test_threshold_decision_behavior(trained_artifact_dir: Path) -> None:
    predictor = FraudPredictor.from_artifact_dir(trained_artifact_dir, trusted=True)

    high_risk_tx = {
        "step": 19,
        "type": "TRANSFER",
        "amount": 95000.00,
        "nameOrig": "C11111111",
        "oldbalanceOrg": 95000.00,
        "nameDest": "C22222222",
        "oldbalanceDest": 0.00,
    }
    low_risk_tx = {
        "step": 19,
        "type": "PAYMENT",
        "amount": 25.00,
        "nameOrig": "C11111111",
        "oldbalanceOrg": 15000.00,
        "nameDest": "M33333333",
        "oldbalanceDest": 0.00,
    }

    res_high = predictor.predict_transaction(high_risk_tx)
    res_low = predictor.predict_transaction(low_risk_tx)

    assert res_high.status == PredictionStatus.SCORED
    assert res_low.status == PredictionStatus.SCORED
    assert res_high.probability_score is not None
    assert res_low.probability_score is not None
    assert res_high.probability_score > res_low.probability_score
    assert res_high.risk_decision == AdvisoryRiskDecision.ADVISORY_HIGH_RISK
    assert res_low.risk_decision == AdvisoryRiskDecision.ADVISORY_ALLOW

    # Override threshold above high_risk_tx probability -> shifts decision from HIGH_RISK
    score = res_high.probability_score
    if score < 0.999:
        higher_thresh = min(0.9999, score + 0.001)
        res_override = predictor.predict_transaction(
            high_risk_tx,
            override_threshold=higher_thresh,
        )
        assert res_override.risk_decision in (
            AdvisoryRiskDecision.ADVISORY_REVIEW,
            AdvisoryRiskDecision.ADVISORY_ALLOW,
        )
        assert "override" in res_override.threshold_version
