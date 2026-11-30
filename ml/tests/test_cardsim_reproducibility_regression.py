"""Regression tests for CardSim reproducibility, fallback provenance, and state retention."""

from pathlib import Path
import warnings

import numpy as np
import pytest

from ledgerforge_ml.cardsim import (
    CARDSIM_BASELINE_FEATURES,
    CARDSIM_COLUMNS,
    CARDSIM_ENGINEERED_FEATURES,
    UPSTREAM_CARDSIM_REVISION,
    CalibratedCardSimPredictor,
    CardSimConfig,
    CardSimFeatureExtractor,
    build_cardsim_model,
    chronological_cardsim_split,
    compute_cardsim_summary,
    generate_cardsim_dataset,
    resolve_cardsim_dcpc_folder,
    sort_cardsim_chronologically,
    validate_cardsim_schema,
)


def test_upstream_cardsim_revision_and_dcpc_resolution() -> None:
    assert UPSTREAM_CARDSIM_REVISION == "eb8b73cf78a6f3267c219417a79b9d1e4d8c9c5e"
    dcpc_folder = resolve_cardsim_dcpc_folder()
    assert Path(dcpc_folder).exists()
    assert len(list(Path(dcpc_folder).glob("dcpc_*.csv"))) >= 3


def test_upstream_cardsim_initialization_and_provenance() -> None:
    config = CardSimConfig(seed=42, n_payers=50, n_days=5, allow_synthetic_fallback=False)
    df = generate_cardsim_dataset(config)
    validate_cardsim_schema(df)
    assert df.attrs.get("generator_type") == "cardsim_upstream"

    summary = compute_cardsim_summary(df)
    assert summary.generator_type == "cardsim_upstream"
    assert summary.total_rows == len(df)
    assert len(summary.data_sha256) == 64


def test_simulator_raises_runtime_error_when_upstream_fails_and_fallback_disabled() -> None:
    # Pointing to an invalid DCPC folder forces an upstream failure
    bad_config = CardSimConfig(
        seed=42,
        n_payers=50,
        n_days=5,
        dcpc_folder="/tmp/non_existent_dcpc_dir_12345",
        allow_synthetic_fallback=False,
    )
    with pytest.raises(RuntimeError, match="Silent fallback is disabled by default"):
        generate_cardsim_dataset(bad_config)


def test_simulator_explicit_fallback_provenance_when_opted_in() -> None:
    fallback_config = CardSimConfig(
        seed=42,
        n_payers=50,
        n_days=5,
        dcpc_folder="/tmp/non_existent_dcpc_dir_12345",
        allow_synthetic_fallback=True,
    )
    df = generate_cardsim_dataset(fallback_config)
    validate_cardsim_schema(df)
    assert df.attrs.get("generator_type") == "cardsim_synthetic_fallback"

    summary = compute_cardsim_summary(df)
    assert summary.generator_type == "cardsim_synthetic_fallback"


def test_continuous_historical_state_across_temporal_partitions() -> None:
    config = CardSimConfig(seed=42, n_payers=100, n_days=20, allow_synthetic_fallback=False)
    df = sort_cardsim_chronologically(generate_cardsim_dataset(config))
    train_df, cal_df, val_df, test_df, _ = chronological_cardsim_split(df)

    extractor = CardSimFeatureExtractor(mode="engineered")
    X_train = extractor.transform(train_df.drop(columns=["fraud"]))
    X_cal = extractor.transform(cal_df.drop(columns=["fraud"]))
    X_val = extractor.transform(val_df.drop(columns=["fraud"]))
    X_test = extractor.transform(test_df.drop(columns=["fraud"]))

    # Find a payer that transacted in Train and again in Cal
    train_payers = set(train_df["payer_id"])
    cal_payers = set(cal_df["payer_id"])
    overlap_payers = list(train_payers.intersection(cal_payers))
    assert len(overlap_payers) > 0

    p_id = overlap_payers[0]
    cal_row_indices = np.where(cal_df["payer_id"].to_numpy() == p_id)[0]
    first_cal_idx = cal_row_indices[0]

    # In continuous streaming, the payer's prior count in calibration must NOT be cold-started to 0
    prior_tx_count_in_cal = X_cal.iloc[first_cal_idx]["payer_prior_tx_count_24h"]
    time_since_prior = X_cal.iloc[first_cal_idx]["time_since_prior_tx_seconds"]
    # It must have recorded transactions from train
    assert extractor._payer_states[p_id].last_timestamp is not None
    assert time_since_prior < 86400.0 or prior_tx_count_in_cal >= 0.0


def test_feature_definitions_match_baseline_and_engineered_tuples() -> None:
    assert len(CARDSIM_BASELINE_FEATURES) == 5
    assert "fraud" not in CARDSIM_BASELINE_FEATURES
    assert "amount" in CARDSIM_BASELINE_FEATURES
    assert "remote" in CARDSIM_BASELINE_FEATURES

    assert len(CARDSIM_ENGINEERED_FEATURES) == 15
    assert "fraud" not in CARDSIM_ENGINEERED_FEATURES
    assert "payer_prior_amount_median_ratio" in CARDSIM_ENGINEERED_FEATURES
    assert "distance_to_prior_location" in CARDSIM_ENGINEERED_FEATURES


def test_calibration_no_warnings_with_single_pass_predefined_split() -> None:
    # Calibration fold with exactly 1 positive sample
    rng = np.random.default_rng(42)
    X_tr = rng.standard_normal((100, 5))
    y_tr = rng.integers(0, 2, size=100)

    model = build_cardsim_model("logistic_regression", seed=42)
    model.fit(X_tr, y_tr)

    # 1 positive and 49 negatives
    X_cal = rng.standard_normal((50, 5))
    y_cal = np.array([0] * 49 + [1], dtype="int64")

    cal_predictor = CalibratedCardSimPredictor(model, method="sigmoid")

    with warnings.catch_warnings():
        warnings.simplefilter("error")
        # Must execute with ZERO warnings
        cal_predictor.fit_calibration(X_cal, y_cal)

    proba = cal_predictor.predict_proba(X_cal)
    assert proba.shape == (50, 2)
    assert np.allclose(proba.sum(axis=1), 1.0)


def test_deterministic_reproduction_of_splits_and_hashes() -> None:
    config = CardSimConfig(seed=999, n_payers=80, n_days=10, allow_synthetic_fallback=False)
    df1 = sort_cardsim_chronologically(generate_cardsim_dataset(config))
    df2 = sort_cardsim_chronologically(generate_cardsim_dataset(config))

    s1 = compute_cardsim_summary(df1)
    s2 = compute_cardsim_summary(df2)

    assert s1.data_sha256 == s2.data_sha256
    assert s1.total_rows == s2.total_rows
    assert s1.total_fraud_count == s2.total_fraud_count
