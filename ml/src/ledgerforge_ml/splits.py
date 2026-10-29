"""Deterministic, chronological dataset splitting along PaySim's `step` dimension.

Prevents future-data leakage by ensuring all training rows strictly precede
validation rows in simulation time (`step`), and all validation rows strictly
precede test rows.
"""

from __future__ import annotations

from dataclasses import asdict, dataclass
import hashlib
from typing import Any

import numpy as np
import pandas as pd


class SplitError(ValueError):
    """Raised when chronological splitting cannot satisfy temporal or class invariants."""


@dataclass(frozen=True)
class SplitClassCounts:
    """Row, class, and temporal statistics for a single dataset split."""

    split_name: str
    total_rows: int
    fraud_count: int
    non_fraud_count: int
    fraud_rate: float
    min_step: int
    max_step: int
    split_sha256: str

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


@dataclass(frozen=True)
class SplitManifest:
    """Reproducible manifest describing a chronological train/validation/test split."""

    split_strategy: str
    train_ratio_target: float
    val_ratio_target: float
    test_ratio_target: float
    train_max_step_cutoff: int
    val_max_step_cutoff: int
    total_rows: int
    total_fraud_count: int
    total_non_fraud_count: int
    overall_fraud_rate: float
    train: SplitClassCounts
    validation: SplitClassCounts
    test: SplitClassCounts

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


@dataclass(frozen=True)
class ChronologicalSplitResult:
    """Container holding chronological train/validation/test DataFrames and their manifest."""

    train_df: pd.DataFrame
    val_df: pd.DataFrame
    test_df: pd.DataFrame
    manifest: SplitManifest


def _compute_split_sha256(df: pd.DataFrame) -> str:
    hasher = hashlib.sha256()
    if "raw_row_sha256" in df.columns:
        for h in df["raw_row_sha256"].astype(str):
            hasher.update(h.encode("utf-8"))
            hasher.update(b"\n")
    else:
        for idx, row in df[["step", "type", "amount", "isFraud"]].iterrows():
            line = f"{idx}:{row['step']}:{row['type']}:{row['amount']:.2f}:{row['isFraud']}\n"
            hasher.update(line.encode("utf-8"))
    return hasher.hexdigest().lower()


def _summarize_split(name: str, df: pd.DataFrame) -> SplitClassCounts:
    total = len(df)
    fraud = int(df["isFraud"].sum())
    non_fraud = total - fraud
    rate = float(fraud / total) if total > 0 else 0.0
    min_step = int(df["step"].min())
    max_step = int(df["step"].max())
    return SplitClassCounts(
        split_name=name,
        total_rows=total,
        fraud_count=fraud,
        non_fraud_count=non_fraud,
        fraud_rate=rate,
        min_step=min_step,
        max_step=max_step,
        split_sha256=_compute_split_sha256(df),
    )


def chronological_train_val_test_split(
    df: pd.DataFrame,
    *,
    train_ratio: float = 0.70,
    val_ratio: float = 0.15,
    test_ratio: float = 0.15,
    require_both_classes_per_split: bool = True,
) -> ChronologicalSplitResult:
    """Split a PaySim DataFrame chronologically by `step` into train, validation, and test sets.

    Enforces strict step-boundary separation:
        `max(train.step) < min(val.step)` and `max(val.step) < min(test.step)`
    so no transactions from the same or future `step` ever leak backward into earlier splits.
    """
    if not isinstance(df, pd.DataFrame) or df.empty:
        raise SplitError("Cannot split an empty DataFrame.")

    for col in ("step", "isFraud"):
        if col not in df.columns:
            raise SplitError(f"DataFrame is missing required column '{col}' for splitting.")

    if train_ratio <= 0 or val_ratio <= 0 or test_ratio <= 0:
        raise SplitError("train_ratio, val_ratio, and test_ratio must all be > 0.")

    ratio_sum = train_ratio + val_ratio + test_ratio
    if not np.isclose(ratio_sum, 1.0, atol=1e-6):
        raise SplitError(
            f"Split ratios must sum to 1.0; got {train_ratio} + {val_ratio} + {test_ratio} = {ratio_sum:.6f}."
        )

    if not df["step"].is_monotonic_increasing:
        raise SplitError(
            "Input DataFrame must be ordered chronologically (monotonically non-decreasing 'step')."
        )

    if (not pd.api.types.is_integer_dtype(df["step"])
            or (df["step"] < 1).any() or df["step"].isna().any()
            or df["isFraud"].isna().any()
            or not set(df["isFraud"].unique()).issubset({0, 1})):
        raise SplitError("step must be positive integers and isFraud must be binary without nulls.")

    unique_steps = np.sort(df["step"].unique())
    if len(unique_steps) < 3:
        raise SplitError(
            f"Chronological step-boundary splitting requires at least 3 distinct 'step' values; "
            f"found {len(unique_steps)} ({unique_steps.tolist()})."
        )

    total_rows = len(df)
    target_train_cum = train_ratio
    target_val_cum = train_ratio + val_ratio

    # Compute cumulative row counts and fraud counts per unique step
    step_groups = df.groupby("step", sort=True)["isFraud"].agg(["count", "sum"])
    steps = step_groups.index.to_numpy(dtype="int64")
    cum_counts = step_groups["count"].cumsum().to_numpy(dtype="int64")
    total_frauds = int(df["isFraud"].sum())
    best_pair: tuple[int, int] | None = None
    best_distance = float("inf")

    # Freeze boundaries using time and row counts only. Held-out labels must
    # never influence which observations are assigned to training.
    n_steps = len(steps)
    for i in range(n_steps - 2):
        for j in range(i + 1, n_steps - 1):
            dist = (abs(cum_counts[i] / total_rows - target_train_cum)
                    + abs(cum_counts[j] / total_rows - target_val_cum))
            if dist < best_distance:
                best_distance = dist
                best_pair = (int(steps[i]), int(steps[j]))

    if best_pair is None:
        raise SplitError(
            "Unable to find chronological step boundaries where train, validation, and test "
            "each contain both positive (isFraud=1) and negative (isFraud=0) examples."
        )

    train_max_step, val_max_step = best_pair

    train_df = df.loc[df["step"] <= train_max_step].copy()
    val_df = df.loc[(df["step"] > train_max_step) & (df["step"] <= val_max_step)].copy()
    test_df = df.loc[df["step"] > val_max_step].copy()

    if require_both_classes_per_split:
        for name, part in (("train", train_df), ("validation", val_df), ("test", test_df)):
            if set(part["isFraud"].unique()) != {0, 1}:
                raise SplitError(
                    f"Fixed {name} split must contain both classes; do not move boundaries using labels."
                )

    # Verify non-overlap and strict chronological ordering invariants
    _verify_split_invariants(train_df, val_df, test_df, total_rows)

    train_summary = _summarize_split("train", train_df)
    val_summary = _summarize_split("validation", val_df)
    test_summary = _summarize_split("test", test_df)

    manifest = SplitManifest(
        split_strategy="chronological_step_boundary",
        train_ratio_target=train_ratio,
        val_ratio_target=val_ratio,
        test_ratio_target=test_ratio,
        train_max_step_cutoff=train_max_step,
        val_max_step_cutoff=val_max_step,
        total_rows=total_rows,
        total_fraud_count=total_frauds,
        total_non_fraud_count=total_rows - total_frauds,
        overall_fraud_rate=float(total_frauds / total_rows),
        train=train_summary,
        validation=val_summary,
        test=test_summary,
    )

    return ChronologicalSplitResult(
        train_df=train_df,
        val_df=val_df,
        test_df=test_df,
        manifest=manifest,
    )


def _verify_split_invariants(
    train_df: pd.DataFrame,
    val_df: pd.DataFrame,
    test_df: pd.DataFrame,
    expected_total: int,
) -> None:
    if train_df.empty or val_df.empty or test_df.empty:
        raise SplitError("All three splits (train, validation, test) must be non-empty.")

    if len(train_df) + len(val_df) + len(test_df) != expected_total:
        raise SplitError("Split row counts do not sum to total dataset row count.")

    train_idx = set(train_df.index)
    val_idx = set(val_df.index)
    test_idx = set(test_df.index)

    if not train_idx.isdisjoint(val_idx):
        raise SplitError("Overlap detected between train and validation indices.")
    if not train_idx.isdisjoint(test_idx):
        raise SplitError("Overlap detected between train and test indices.")
    if not val_idx.isdisjoint(test_idx):
        raise SplitError("Overlap detected between validation and test indices.")

    train_max_step = int(train_df["step"].max())
    val_min_step = int(val_df["step"].min())
    val_max_step = int(val_df["step"].max())
    test_min_step = int(test_df["step"].min())

    if not (train_max_step < val_min_step and val_max_step < test_min_step):
        raise SplitError(
            f"Chronological invariant violated: train_max_step={train_max_step}, "
            f"val_steps=[{val_min_step}, {val_max_step}], test_min_step={test_min_step}."
        )
