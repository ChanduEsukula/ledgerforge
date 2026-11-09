"""Automated tests for CardSim causal feature extraction and cold-start handling."""

import numpy as np
import pandas as pd
import pytest

from ledgerforge_ml.cardsim import (
    CARDSIM_BASELINE_FEATURES,
    CARDSIM_ENGINEERED_FEATURES,
    CardSimConfig,
    CardSimFeatureExtractor,
    generate_cardsim_dataset,
    sort_cardsim_chronologically,
)


@pytest.fixture(scope="module")
def sample_sorted_cardsim_data():
    config = CardSimConfig(seed=42, n_payers=100, n_days=15)
    df = generate_cardsim_dataset(config)
    return sort_cardsim_chronologically(df)


def test_feature_extractor_rejects_target_column(sample_sorted_cardsim_data) -> None:
    df = sample_sorted_cardsim_data
    extractor = CardSimFeatureExtractor(mode="engineered")
    with pytest.raises(ValueError, match="Target variable 'fraud' must not be passed"):
        extractor.transform(df)


def test_baseline_features_extraction(sample_sorted_cardsim_data) -> None:
    df = sample_sorted_cardsim_data.drop(columns=["fraud"])
    extractor = CardSimFeatureExtractor(mode="baseline")
    X = extractor.transform(df)

    assert list(X.columns) == list(CARDSIM_BASELINE_FEATURES)
    assert len(X) == len(df)
    assert np.isfinite(X.to_numpy()).all()


def test_engineered_features_causality_and_cold_start(sample_sorted_cardsim_data) -> None:
    df = sample_sorted_cardsim_data.drop(columns=["fraud"])
    extractor = CardSimFeatureExtractor(mode="engineered")
    X = extractor.transform(df)

    assert set(X.columns) == set(CARDSIM_ENGINEERED_FEATURES)
    assert len(X) == len(df)
    assert np.isfinite(X.to_numpy()).all()

    # Cyclical hour identity: sin^2 + cos^2 = 1.0
    sin_sq_plus_cos_sq = X["hour_sin"] ** 2 + X["hour_cos"] ** 2
    assert np.allclose(sin_sq_plus_cos_sq, 1.0, atol=1e-5)

    # First transaction in the dataset must have cold-start values
    first_row = X.iloc[0]
    assert first_row["payer_prior_tx_count_24h"] == 0.0
    assert first_row["payer_prior_amount_median_ratio"] == 1.0
    assert first_row["time_since_prior_tx_seconds"] == 86400.0
    assert first_row["payer_prior_amount_std"] == 0.0

    # Remote interaction equals remote * amount
    assert np.allclose(X["remote_x_amount"], X["remote"] * X["amount"])


def test_payer_velocity_increases_strictly_after_transactions() -> None:
    """Verifies that payer state updates occur strictly after computing features for row i."""
    dt_base = pd.Timestamp("2024-01-01 10:00:00")
    # Payer 99 makes 3 transactions spaced 1 hour apart
    df = pd.DataFrame({
        "run_id": ["S1"] * 3,
        "day_index": [0, 0, 0],
        "date": [dt_base.date()] * 3,
        "time_seconds": [36000, 39600, 43200],
        "hour": [10, 11, 12],
        "date_time": [dt_base, dt_base + pd.Timedelta(hours=1), dt_base + pd.Timedelta(hours=2)],
        "payer_id": [99, 99, 99],
        "payee_id": [1, 2, 3],
        "credit_card": [1, 1, 1],
        "remote": [0, 1, 0],
        "distance": [10.0, 15.0, 20.0],
        "amount": [20.0, 50.0, 100.0],
    })

    extractor = CardSimFeatureExtractor(mode="engineered")
    X = extractor.transform(df)

    # Row 0: cold start
    assert X.iloc[0]["payer_prior_tx_count_24h"] == 0.0
    assert X.iloc[0]["payer_prior_amount_median_ratio"] == 1.0
    assert X.iloc[0]["time_since_prior_tx_seconds"] == 86400.0

    # Row 1: sees 1 prior tx of $20.0 (3600s ago)
    assert X.iloc[1]["payer_prior_tx_count_24h"] == 1.0
    assert X.iloc[1]["time_since_prior_tx_seconds"] == 3600.0
    assert X.iloc[1]["payer_prior_amount_median_ratio"] == 50.0 / 20.0  # 2.5

    # Row 2: sees 2 prior txs ($20, $50 -> median $35, 3600s ago)
    assert X.iloc[2]["payer_prior_tx_count_24h"] == 2.0
    assert X.iloc[2]["time_since_prior_tx_seconds"] == 3600.0
    assert X.iloc[2]["payer_prior_amount_median_ratio"] == 100.0 / 35.0
