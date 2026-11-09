"""Automated tests for CardSim chronological and unseen payer split partitioning."""

import numpy as np
import pytest

from ledgerforge_ml.cardsim import (
    CardSimConfig,
    chronological_cardsim_split,
    generate_cardsim_dataset,
    sort_cardsim_chronologically,
    unseen_payer_split,
)


@pytest.fixture(scope="module")
def sample_sorted_cardsim_data():
    config = CardSimConfig(seed=42, n_payers=150, n_days=20)
    df = generate_cardsim_dataset(config)
    return sort_cardsim_chronologically(df)


def test_chronological_cardsim_split_ratios_and_manifest(sample_sorted_cardsim_data) -> None:
    df = sample_sorted_cardsim_data
    train_df, cal_df, val_df, test_df, manifest = chronological_cardsim_split(
        df,
        train_ratio=0.55,
        calibration_ratio=0.15,
        val_ratio=0.15,
        test_ratio=0.15,
    )

    total_rows = len(df)
    assert len(train_df) + len(cal_df) + len(val_df) + len(test_df) == total_rows
    assert manifest.total_rows == total_rows

    # Verify temporal isolation (strictly non-overlapping chronological intervals)
    assert train_df["date_time"].max() <= cal_df["date_time"].min()
    assert cal_df["date_time"].max() <= val_df["date_time"].min()
    assert val_df["date_time"].max() <= test_df["date_time"].min()

    # Verify manifest fields
    assert manifest.train.sample_count == len(train_df)
    assert manifest.calibration.sample_count == len(cal_df)
    assert manifest.validation.sample_count == len(val_df)
    assert manifest.test.sample_count == len(test_df)


def test_chronological_cardsim_split_rejects_invalid_ratios(sample_sorted_cardsim_data) -> None:
    df = sample_sorted_cardsim_data
    with pytest.raises(ValueError, match="must sum to 1.0"):
        chronological_cardsim_split(
            df,
            train_ratio=0.50,
            calibration_ratio=0.20,
            val_ratio=0.20,
            test_ratio=0.20,  # sums to 1.10
        )


def test_unseen_payer_split_guarantees_zero_payer_overlap(sample_sorted_cardsim_data) -> None:
    df = sample_sorted_cardsim_data
    train_df, test_df = unseen_payer_split(df, test_payer_ratio=0.25, seed=42)

    assert len(train_df) + len(test_df) == len(df)
    train_payers = set(train_df["payer_id"])
    test_payers = set(test_df["payer_id"])

    assert train_payers.isdisjoint(test_payers), "Payer IDs must not overlap between train and test splits!"
