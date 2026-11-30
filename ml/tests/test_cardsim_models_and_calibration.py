"""Automated tests for CardSim models, probability calibration, and experiment repeatability."""

import numpy as np
import pytest

from ledgerforge_ml.cardsim import (
    CalibratedCardSimPredictor,
    CardSimConfig,
    CardSimFeatureExtractor,
    DeterministicCardSimRuleBaseline,
    analyze_calibration,
    build_cardsim_model,
    chronological_cardsim_split,
    evaluate_cost_sensitive_threshold,
    generate_cardsim_dataset,
    run_cardsim_experiment,
    sort_cardsim_chronologically,
)


@pytest.fixture(scope="module")
def prepared_splits():
    config = CardSimConfig(seed=42, n_payers=100, n_days=15)
    df = generate_cardsim_dataset(config)
    sorted_df = sort_cardsim_chronologically(df)
    train_df, cal_df, val_df, test_df, manifest = chronological_cardsim_split(sorted_df)

    extractor = CardSimFeatureExtractor(mode="engineered")
    X_train = extractor.transform(train_df.drop(columns=["fraud"]))
    X_cal = extractor.transform(cal_df.drop(columns=["fraud"]))
    X_val = extractor.transform(val_df.drop(columns=["fraud"]))
    X_test = extractor.transform(test_df.drop(columns=["fraud"]))

    return (
        X_train, train_df["fraud"].to_numpy(),
        X_cal, cal_df["fraud"].to_numpy(),
        X_val, val_df["fraud"].to_numpy(),
        X_test, test_df["fraud"].to_numpy(),
        test_df["amount"].to_numpy(),
    )


def test_rule_baseline_classifier(prepared_splits) -> None:
    X_train, y_train, _, _, _, _, X_test, y_test, _ = prepared_splits
    clf = DeterministicCardSimRuleBaseline()
    clf.fit(X_train, y_train)

    proba = clf.predict_proba(X_test)
    assert proba.shape == (len(X_test), 2)
    assert np.allclose(proba.sum(axis=1), 1.0)
    assert (proba[:, 1] >= 0.0).all() and (proba[:, 1] <= 1.0).all()

    preds = clf.predict(X_test)
    assert set(preds).issubset({0, 1})


def test_model_factory_and_training(prepared_splits) -> None:
    X_train, y_train, _, _, _, _, X_test, y_test, _ = prepared_splits

    for m_name in ("logistic_regression", "hist_gradient_boosting"):
        model = build_cardsim_model(m_name, seed=42)
        model.fit(X_train, y_train)
        proba = model.predict_proba(X_test)
        assert proba.shape == (len(X_test), 2)
        assert np.allclose(proba.sum(axis=1), 1.0)


def test_probability_calibration_reduces_ece(prepared_splits) -> None:
    X_train, y_train, X_cal, y_cal, _, _, X_test, y_test, _ = prepared_splits

    # Train base model with class_weight='balanced', which systematically inflates probabilities
    base_model = build_cardsim_model("logistic_regression", seed=42)
    base_model.fit(X_train, y_train)

    uncal_proba = base_model.predict_proba(X_test)[:, 1]
    uncal_analysis = analyze_calibration(y_test, uncal_proba, method_name="uncalibrated")

    # Fit Platt (Sigmoid) calibration strictly on calibration fold
    cal_predictor = CalibratedCardSimPredictor(base_model, method="sigmoid")
    cal_predictor.fit_calibration(X_cal, y_cal)

    cal_proba = cal_predictor.predict_proba(X_test)[:, 1]
    cal_analysis = analyze_calibration(y_test, cal_proba, method_name="sigmoid")

    # Sigmoid calibration must strictly reduce Expected Calibration Error (ECE)
    assert cal_analysis.expected_calibration_error < uncal_analysis.expected_calibration_error
    assert cal_analysis.brier_score < uncal_analysis.brier_score


def test_cost_sensitive_threshold_evaluation(prepared_splits) -> None:
    _, _, _, _, _, _, X_test, y_test, amounts = prepared_splits
    y_proba = np.linspace(0.01, 0.99, len(y_test))

    result = evaluate_cost_sensitive_threshold(
        y_test,
        y_proba,
        amounts,
        false_positive_cost=15.0,
        review_cost=5.0,
    )

    assert 0.0 < result.optimal_threshold < 1.0
    assert result.min_expected_loss > 0.0
    assert 0.0 <= result.recall_at_optimal <= 1.0
    assert len(result.cost_curve) > 0


def test_cardsim_experiment_bit_exact_reproducibility() -> None:
    config = CardSimConfig(seed=212, n_payers=50, n_days=10)
    res1 = run_cardsim_experiment(config, save_models=False)
    res2 = run_cardsim_experiment(config, save_models=False)

    assert res1["data_summary"].total_rows == res2["data_summary"].total_rows
    assert res1["data_summary"].total_fraud_count == res2["data_summary"].total_fraud_count
    assert res1["data_summary"].data_sha256 == res2["data_summary"].data_sha256

    # Verify identical metric numbers for models
    for m1, m2 in zip(res1["results"], res2["results"], strict=True):
        assert m1.model_name == m2.model_name
        assert m1.feature_set == m2.feature_set
        assert np.isclose(m1.pr_auc, m2.pr_auc, atol=1e-6)
        assert np.isclose(m1.brier_score, m2.brier_score, atol=1e-6)
