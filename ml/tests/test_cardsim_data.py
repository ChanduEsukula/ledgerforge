"""Automated tests for CardSim data schema validation and chronological sorting."""

import numpy as np
import pandas as pd
import pytest

from ledgerforge_ml.cardsim import (
    CARDSIM_COLUMNS,
    CardSimConfig,
    compute_cardsim_summary,
    generate_cardsim_dataset,
    sort_cardsim_chronologically,
    validate_cardsim_schema,
)


def test_cardsim_generate_and_validate_schema() -> None:
    config = CardSimConfig(seed=42, n_payers=50, n_days=10)
    df = generate_cardsim_dataset(config)

    assert isinstance(df, pd.DataFrame)
    assert len(df) > 0
    assert set(df.columns) == set(CARDSIM_COLUMNS)

    # Schema validator should pass cleanly
    validate_cardsim_schema(df)

    # Check dtypes and valid values
    assert set(df["credit_card"].unique()).issubset({0, 1})
    assert set(df["remote"].unique()).issubset({0, 1})
    assert set(df["fraud"].unique()).issubset({0, 1})
    assert (df["amount"] > 0).all()
    assert (df["distance"] >= 0).all()
    assert df["hour"].between(0, 23).all()


def test_cardsim_schema_validation_rejects_missing_columns() -> None:
    bad_df = pd.DataFrame({"amount": [10.0], "fraud": [0]})
    with pytest.raises(ValueError, match="missing required columns"):
        validate_cardsim_schema(bad_df)


def test_cardsim_schema_validation_rejects_nulls_and_negatives() -> None:
    config = CardSimConfig(seed=42, n_payers=50, n_days=5)
    df = generate_cardsim_dataset(config)

    # Negative amount
    bad_amt_df = df.copy()
    bad_amt_df.loc[0, "amount"] = -5.0
    with pytest.raises(ValueError, match="contains negative values"):
        validate_cardsim_schema(bad_amt_df)

    # Null value
    null_df = df.copy()
    null_df.loc[0, "distance"] = np.nan
    with pytest.raises(ValueError, match="null values"):
        validate_cardsim_schema(null_df)


def test_sort_cardsim_chronologically_enforces_monotonicity() -> None:
    config = CardSimConfig(seed=42, n_payers=100, n_days=10)
    df = generate_cardsim_dataset(config)

    sorted_df = sort_cardsim_chronologically(df)
    assert len(sorted_df) == len(df)
    assert sorted_df["date_time"].is_monotonic_increasing

    # Amounts are quantized to 2 decimal places
    raw_amts = sorted_df["amount"].to_numpy()
    quantized_amts = np.round(raw_amts, 2)
    assert np.allclose(raw_amts, quantized_amts)


def test_compute_cardsim_summary_properties() -> None:
    config = CardSimConfig(seed=42, n_payers=100, n_days=10)
    df = generate_cardsim_dataset(config)
    sorted_df = sort_cardsim_chronologically(df)

    summary = compute_cardsim_summary(sorted_df)
    assert summary.total_rows == len(sorted_df)
    assert summary.total_fraud_count == int(sorted_df["fraud"].sum())
    assert 0.0 < summary.fraud_prevalence < 0.10
    assert len(summary.data_sha256) == 64
