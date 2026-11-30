"""Chronological and unseen-payer split partitioning with leakage audits for CardSim."""

from __future__ import annotations

from dataclasses import asdict, dataclass
from typing import Any

import numpy as np
import pandas as pd

from ledgerforge_ml.cardsim.data import validate_cardsim_schema


@dataclass(frozen=True)
class SplitPartitionMeta:
    """Metadata for a single dataset partition."""

    split_name: str
    sample_count: int
    positive_count: int
    negative_count: int
    prevalence: float
    min_date_time: str
    max_date_time: str
    n_unique_payers: int
    n_unique_payees: int

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


@dataclass(frozen=True)
class CardSimSplitManifest:
    """Manifest describing a multi-way partition of a CardSim dataset."""

    total_rows: int
    split_strategy: str
    train: SplitPartitionMeta
    calibration: SplitPartitionMeta
    validation: SplitPartitionMeta
    test: SplitPartitionMeta

    def to_dict(self) -> dict[str, Any]:
        return {
            "total_rows": self.total_rows,
            "split_strategy": self.split_strategy,
            "train": self.train.to_dict(),
            "calibration": self.calibration.to_dict(),
            "validation": self.validation.to_dict(),
            "test": self.test.to_dict(),
        }


def _make_partition_meta(name: str, split_df: pd.DataFrame) -> SplitPartitionMeta:
    pos = int(split_df["fraud"].sum())
    total = len(split_df)
    prev = float(pos / total) if total > 0 else 0.0
    return SplitPartitionMeta(
        split_name=name,
        sample_count=total,
        positive_count=pos,
        negative_count=total - pos,
        prevalence=prev,
        min_date_time=str(split_df["date_time"].min()) if total > 0 else "N/A",
        max_date_time=str(split_df["date_time"].max()) if total > 0 else "N/A",
        n_unique_payers=int(split_df["payer_id"].nunique()) if total > 0 else 0,
        n_unique_payees=int(split_df["payee_id"].nunique()) if total > 0 else 0,
    )


def chronological_cardsim_split(
    df: pd.DataFrame,
    *,
    train_ratio: float = 0.55,
    calibration_ratio: float = 0.15,
    val_ratio: float = 0.15,
    test_ratio: float = 0.15,
) -> tuple[pd.DataFrame, pd.DataFrame, pd.DataFrame, pd.DataFrame, CardSimSplitManifest]:
    """Partitions CardSim data chronologically into Train, Calibration, Validation, and Test.

    Parameters
    ----------
    df : pd.DataFrame
        Chronologically sorted CardSim DataFrame.
    train_ratio, calibration_ratio, val_ratio, test_ratio : float
        Ratios that must sum to 1.0.

    Returns
    -------
    tuple of (train_df, cal_df, val_df, test_df, manifest)
    """
    validate_cardsim_schema(df)
    ratios_sum = train_ratio + calibration_ratio + val_ratio + test_ratio
    if not np.isclose(ratios_sum, 1.0, atol=1e-5):
        raise ValueError(f"Split ratios must sum to 1.0, got {ratios_sum:.6f}")

    total_len = len(df)
    if total_len < 100:
        raise ValueError("Dataset has fewer than 100 rows; cannot partition safely.")

    # Calculate index cutoffs
    n_train = int(total_len * train_ratio)
    n_cal = int(total_len * calibration_ratio)
    n_val = int(total_len * val_ratio)

    idx_train_end = n_train
    idx_cal_end = idx_train_end + n_cal
    idx_val_end = idx_cal_end + n_val

    train_df = df.iloc[:idx_train_end].copy().reset_index(drop=True)
    cal_df = df.iloc[idx_train_end:idx_cal_end].copy().reset_index(drop=True)
    val_df = df.iloc[idx_cal_end:idx_val_end].copy().reset_index(drop=True)
    test_df = df.iloc[idx_val_end:].copy().reset_index(drop=True)

    # Verify temporal non-overlap
    if len(train_df) > 0 and len(cal_df) > 0:
        if train_df["date_time"].max() > cal_df["date_time"].min():
            raise ValueError("Temporal overlap detected between Train and Calibration partitions.")
    if len(cal_df) > 0 and len(val_df) > 0:
        if cal_df["date_time"].max() > val_df["date_time"].min():
            raise ValueError("Temporal overlap detected between Calibration and Validation partitions.")
    if len(val_df) > 0 and len(test_df) > 0:
        if val_df["date_time"].max() > test_df["date_time"].min():
            raise ValueError("Temporal overlap detected between Validation and Test partitions.")

    manifest = CardSimSplitManifest(
        total_rows=total_len,
        split_strategy="chronological_4way",
        train=_make_partition_meta("train", train_df),
        calibration=_make_partition_meta("calibration", cal_df),
        validation=_make_partition_meta("validation", val_df),
        test=_make_partition_meta("test", test_df),
    )

    return train_df, cal_df, val_df, test_df, manifest


def unseen_payer_split(
    df: pd.DataFrame,
    *,
    test_payer_ratio: float = 0.20,
    seed: int = 42,
) -> tuple[pd.DataFrame, pd.DataFrame]:
    """Partitions CardSim data by payer ID to test unseen-payer generalization.

    Ensures that payers in the test set never appeared in the training set.
    """
    validate_cardsim_schema(df)
    unique_payers = df["payer_id"].unique()
    rng = np.random.default_rng(seed)
    shuffled_payers = rng.permutation(unique_payers)

    n_test_payers = int(len(unique_payers) * test_payer_ratio)
    test_payer_set = set(shuffled_payers[:n_test_payers])

    train_df = df[~df["payer_id"].isin(test_payer_set)].copy().reset_index(drop=True)
    test_df = df[df["payer_id"].isin(test_payer_set)].copy().reset_index(drop=True)

    assert set(train_df["payer_id"]).isdisjoint(set(test_df["payer_id"])), "Payer overlap in unseen payer split!"
    return train_df, test_df
