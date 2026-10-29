"""Automated tests for chronological train/validation/test splitting."""

from __future__ import annotations

from pathlib import Path

import pytest

from ledgerforge_ml.data import load_paysim_csv
from ledgerforge_ml.splits import SplitError, chronological_train_val_test_split


def test_chronological_split_enforces_strict_step_ordering_and_no_overlap(
    paysim_fixture_csv_path: Path,
) -> None:
    dataset = load_paysim_csv(paysim_fixture_csv_path)
    split = chronological_train_val_test_split(
        dataset.dataframe,
        train_ratio=0.70,
        val_ratio=0.15,
        test_ratio=0.15,
    )

    train_df = split.train_df
    val_df = split.val_df
    test_df = split.test_df

    # 1. Exact partition completeness
    assert len(train_df) + len(val_df) + len(test_df) == len(dataset.dataframe)

    # 2. Zero row index overlap
    assert set(train_df.index).isdisjoint(set(val_df.index))
    assert set(train_df.index).isdisjoint(set(test_df.index))
    assert set(val_df.index).isdisjoint(set(test_df.index))

    # 3. Strict chronological step separation (no future-data leakage)
    assert int(train_df["step"].max()) < int(val_df["step"].min())
    assert int(val_df["step"].max()) < int(test_df["step"].min())

    # 4. Both classes present in every split
    for part_df in (train_df, val_df, test_df):
        assert set(part_df["isFraud"].unique()) == {0, 1}

    # 5. Manifest consistency
    m = split.manifest
    assert m.total_rows == 240
    assert m.train.total_rows == 168
    assert m.validation.total_rows == 36
    assert m.test.total_rows == 36
    assert m.train.max_step == 14
    assert m.validation.min_step == 15
    assert m.validation.max_step == 17
    assert m.test.min_step == 18
    assert m.test.max_step == 20


def test_chronological_split_rejects_unsorted_or_insufficient_steps(
    paysim_fixture_csv_path: Path,
) -> None:
    dataset = load_paysim_csv(paysim_fixture_csv_path)
    df = dataset.dataframe

    # Reverse order violates monotonic step requirement
    reversed_df = df.iloc[::-1].reset_index(drop=True)
    with pytest.raises(SplitError, match="monotonically non-decreasing"):
        chronological_train_val_test_split(reversed_df)

    # Fewer than 3 unique steps cannot form disjoint step boundaries
    two_step_df = df[df["step"] <= 2].copy()
    with pytest.raises(SplitError, match="at least 3 distinct 'step' values"):
        chronological_train_val_test_split(two_step_df)

    # Invalid ratios
    with pytest.raises(SplitError, match="sum to 1.0"):
        chronological_train_val_test_split(df, train_ratio=0.5, val_ratio=0.5, test_ratio=0.5)
