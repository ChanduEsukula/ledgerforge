"""Automated tests for deterministic training, validation-only threshold selection,
model family comparisons, and artifact save/load consistency."""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np

from ledgerforge_ml.evaluate import select_threshold_on_validation
from ledgerforge_ml.features import select_preauth_columns
from ledgerforge_ml.predict import FraudPredictor, PredictionStatus
from ledgerforge_ml.train import (
    TrainingConfig,
    main as train_cli_main,
    run_training_pipeline,
)


def test_deterministic_training_produces_identical_artifacts_and_metrics(
    paysim_fixture_csv_path: Path,
    tmp_path: Path,
) -> None:
    out_dir_1 = tmp_path / "run1"
    out_dir_2 = tmp_path / "run2"

    cfg_1 = TrainingConfig(
        data_path=str(paysim_fixture_csv_path),
        output_dir=str(out_dir_1),
        seed=42,
        models=("rule_baseline", "logistic_regression", "random_forest", "hist_gradient_boosting"),
        primary_model="random_forest",
    )
    cfg_2 = TrainingConfig(
        data_path=str(paysim_fixture_csv_path),
        output_dir=str(out_dir_2),
        seed=42,
        models=("rule_baseline", "logistic_regression", "random_forest", "hist_gradient_boosting"),
        primary_model="random_forest",
    )

    res_1 = run_training_pipeline(cfg_1)
    res_2 = run_training_pipeline(cfg_2)

    assert res_1.model_version == res_2.model_version
    assert res_1.input_dataset_sha256 == res_2.input_dataset_sha256
    assert res_1.artifact_sha256 == res_2.artifact_sha256
    assert res_1.selected_threshold == res_2.selected_threshold

    metrics_1 = json.loads(Path(res_1.metrics_path).read_text(encoding="utf-8"))
    metrics_2 = json.loads(Path(res_2.metrics_path).read_text(encoding="utf-8"))
    assert metrics_1 == metrics_2

    # Check all 4 model families produced complete metrics
    for model_name in ("rule_baseline", "logistic_regression", "random_forest", "hist_gradient_boosting"):
        assert model_name in res_1.model_results
        bundle = res_1.model_results[model_name]
        assert bundle.threshold_policy.tuned_on_split == "validation"
        assert 0.0 <= bundle.test_metrics.average_precision <= 1.0
        assert 0.0 <= bundle.test_metrics.precision <= 1.0
        assert 0.0 <= bundle.test_metrics.recall <= 1.0
        assert 0.0 <= bundle.test_metrics.false_positive_rate <= 1.0
        assert "brier_score" in bundle.test_metrics.calibration
        assert "expected_calibration_error" in bundle.test_metrics.calibration
        assert "alert_count" in bundle.test_metrics.alert_volume
        cm = bundle.test_metrics.confusion_matrix
        assert cm["tn"] + cm["fp"] + cm["fn"] + cm["tp"] == bundle.test_metrics.sample_count


def test_threshold_selection_depends_strictly_on_validation_data() -> None:
    y_val = np.array([0, 0, 0, 0, 1, 1, 0, 0, 1, 0])
    y_val_proba = np.array([0.05, 0.10, 0.15, 0.22, 0.78, 0.85, 0.30, 0.12, 0.65, 0.08])

    policy_a = select_threshold_on_validation(y_val, y_val_proba, strategy="validation_max_f1")
    policy_b = select_threshold_on_validation(
        y_val,
        y_val_proba,
        strategy="validation_fpr_constrained_recall",
        max_fpr=0.15,
    )

    assert policy_a.tuned_on_split == "validation"
    assert policy_b.tuned_on_split == "validation"
    assert policy_a.selected_threshold == 0.65
    assert policy_a.validation_f1 == 1.0
    assert policy_a.validation_fpr == 0.0


def test_model_save_and_load_consistency_and_cli_execution(
    paysim_fixture_csv_path: Path,
    tmp_path: Path,
) -> None:
    out_dir = tmp_path / "cli_output"
    exit_code = train_cli_main(
        [
            "--data",
            str(paysim_fixture_csv_path),
            "--output",
            str(out_dir),
            "--seed",
            "99",
            "--primary-model",
            "logistic_regression",
        ]
    )
    assert exit_code == 0
    assert (out_dir / "model.joblib").is_file()
    assert (out_dir / "manifest.json").is_file()
    assert (out_dir / "metrics.json").is_file()

    predictor = FraudPredictor.from_artifact_dir(out_dir, trusted=True)
    assert predictor.is_ready

    # Compare direct pipeline probabilities vs FraudPredictor probabilities on test split
    import joblib
    from ledgerforge_ml.data import load_paysim_csv
    from ledgerforge_ml.splits import chronological_train_val_test_split

    raw_payload = joblib.load(out_dir / "model.joblib")
    pipeline = raw_payload["pipeline"]

    df = load_paysim_csv(paysim_fixture_csv_path).dataframe
    test_df = chronological_train_val_test_split(df).test_df
    X_test = select_preauth_columns(test_df)

    expected_probas = pipeline.predict_proba(X_test)[:, 1]
    batch_results = predictor.predict_batch(X_test)

    assert len(batch_results) == len(expected_probas)
    for res, expected_p in zip(batch_results, expected_probas, strict=True):
        assert res.status == PredictionStatus.SCORED
        assert res.probability_score is not None
        assert abs(res.probability_score - round(float(expected_p), 6)) <= 1e-6
