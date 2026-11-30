"""Data validation, chronological sorting, and schema hygiene for CardSim datasets."""

from __future__ import annotations

from dataclasses import asdict, dataclass
import hashlib
from typing import Any

import numpy as np
import pandas as pd

# The exact 13-column output schema verified in cardsim.py (lines 1480-1484)
CARDSIM_COLUMNS: tuple[str, ...] = (
    "run_id",
    "day_index",
    "date",
    "time_seconds",
    "hour",
    "date_time",
    "payer_id",
    "payee_id",
    "credit_card",
    "remote",
    "distance",
    "amount",
    "fraud",
)


@dataclass(frozen=True)
class CardSimDataSummary:
    """Statistical summary of a CardSim dataset."""

    total_rows: int
    n_unique_payers: int
    n_unique_payees: int
    min_date_time: str
    max_date_time: str
    total_fraud_count: int
    fraud_prevalence: float
    credit_card_ratio: float
    remote_ratio: float
    median_amount: float
    mean_amount: float
    max_amount: float
    data_sha256: str
    generator_type: str = "cardsim_upstream"

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


def validate_cardsim_schema(df: pd.DataFrame) -> None:
    """Validates that a DataFrame conforms strictly to the CardSim schema.

    Parameters
    ----------
    df : pd.DataFrame
        Candidate CardSim dataset.

    Raises
    ------
    ValueError
        If columns, types, nulls, or value constraints are violated.
    """
    if df is None or len(df) == 0:
        raise ValueError("CardSim DataFrame is empty or None.")

    missing_cols = set(CARDSIM_COLUMNS) - set(df.columns)
    if missing_cols:
        raise ValueError(f"CardSim DataFrame missing required columns: {sorted(missing_cols)}")

    # Null / NaN / Inf validation
    if df[list(CARDSIM_COLUMNS)].isna().any().any():
        null_counts = df[list(CARDSIM_COLUMNS)].isna().sum()
        bad_cols = null_counts[null_counts > 0].to_dict()
        raise ValueError(f"CardSim DataFrame contains null values: {bad_cols}")

    # Numeric finite checks
    for col in ("distance", "amount"):
        if not np.isfinite(df[col]).all():
            raise ValueError(f"Column '{col}' contains non-finite (inf / nan) values.")
        if (df[col] < 0).any():
            raise ValueError(f"Column '{col}' contains negative values.")

    if (df["amount"] <= 0).any():
        raise ValueError("Column 'amount' must contain strictly positive non-zero values.")

    # Binary flags validation
    for col in ("credit_card", "remote", "fraud"):
        unique_vals = set(df[col].unique())
        if not unique_vals.issubset({0, 1}):
            raise ValueError(f"Column '{col}' must contain binary values in {{0, 1}}, got {unique_vals}")

    # Hour range
    if not df["hour"].between(0, 23).all():
        raise ValueError("Column 'hour' must contain integer hours in [0, 23].")


def sort_cardsim_chronologically(df: pd.DataFrame) -> pd.DataFrame:
    """Stably sorts CardSim transactions in true chronological stream order.

    In upstream CardSim, transactions are grouped by day and payer, so `date_time`
    is not monotonic out-of-the-box. This function stably sorts by:
    `('date_time', 'payer_id', 'payee_id')` and quantizes `amount` to 2 decimal places.

    Parameters
    ----------
    df : pd.DataFrame
        Raw CardSim output.

    Returns
    -------
    pd.DataFrame
        Chronologically sorted and re-indexed DataFrame.
    """
    validate_cardsim_schema(df)
    sorted_df = df.copy()
    sorted_df["date_time"] = pd.to_datetime(sorted_df["date_time"])
    sorted_df = sorted_df.sort_values(
        by=["date_time", "payer_id", "payee_id"],
        ascending=[True, True, True],
        kind="mergesort",  # stable sort
    ).reset_index(drop=True)

    # Quantize amounts to standard 2-decimal currency precision
    sorted_df["amount"] = sorted_df["amount"].round(2)
    return sorted_df


def compute_cardsim_summary(df: pd.DataFrame) -> CardSimDataSummary:
    """Computes a statistical summary and SHA-256 fingerprint for a CardSim dataset."""
    validate_cardsim_schema(df)

    content_bytes = df[["date_time", "payer_id", "payee_id", "amount", "fraud"]].to_csv(index=False).encode("utf-8")
    sha256 = hashlib.sha256(content_bytes).hexdigest()

    total_rows = len(df)
    fraud_count = int(df["fraud"].sum())
    prevalence = float(fraud_count / total_rows) if total_rows > 0 else 0.0
    generator_type = getattr(df, "attrs", {}).get("generator_type", "cardsim_upstream")

    return CardSimDataSummary(
        total_rows=total_rows,
        n_unique_payers=int(df["payer_id"].nunique()),
        n_unique_payees=int(df["payee_id"].nunique()),
        min_date_time=str(df["date_time"].min()),
        max_date_time=str(df["date_time"].max()),
        total_fraud_count=fraud_count,
        fraud_prevalence=prevalence,
        credit_card_ratio=float(df["credit_card"].mean()),
        remote_ratio=float(df["remote"].mean()),
        median_amount=float(df["amount"].median()),
        mean_amount=float(df["amount"].mean()),
        max_amount=float(df["amount"].max()),
        data_sha256=sha256,
        generator_type=generator_type,
    )
