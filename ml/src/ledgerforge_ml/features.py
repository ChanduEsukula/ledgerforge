"""Leakage-safe pre-authorization feature engineering and scikit-learn pipeline.

Enforces LedgerForge's Scoring-Time Feature Availability Policy:
- Target variable: `isFraud`
- Excluded from pre-authorization scoring:
  * `isFraud` (supervised target label)
  * `newbalanceOrig` (post-transaction source balance; leaks settlement state)
  * `newbalanceDest` (post-transaction destination balance; leaks settlement state)
  * `isFlaggedFraud` (PaySim rule indicator excluded in baseline)
  * Raw `nameOrig` / `nameDest` participant identifiers (never memorized as categories)
  * Any feature derived from future transactions or global dataset statistics

Online Inference Balance Availability Assumption:
- `oldbalanceOrg`: Maps to the source account's current `AccountReadModel.Balance`
  in LedgerForge immediately prior to `ITransferService.TransferAsync`.
- `oldbalanceDest`: Maps to the destination account's current `AccountReadModel.Balance`
  for internal LedgerForge account-to-account transfers (`TRANSFER`). In external rails
  (e.g., outbound Pix/ACH where counterparty balance is unknown), `oldbalanceDest`
  is unavailable (`0.0`); the `include_dest_balance` flag on `PaySimPreAuthFeatureExtractor`
  allows zeroing/disabling destination balance features if deploying to external rails.
"""

from __future__ import annotations

from typing import Any

import numpy as np
import pandas as pd
from sklearn.base import BaseEstimator, ClassifierMixin, TransformerMixin
from sklearn.compose import ColumnTransformer
from sklearn.impute import SimpleImputer
from sklearn.pipeline import Pipeline
from sklearn.preprocessing import OneHotEncoder, StandardScaler

from ledgerforge_ml.data import MAX_IDENTIFIER_LENGTH, MAX_MONETARY_AMOUNT, VALID_PAYSIM_TYPES

FEATURE_SCHEMA_VERSION: str = "paysim-preauth-v1"
MODEL_ARTIFACT_FORMAT_VERSION: str = "ledgerforge-ml-artifact-v1"

PERMITTED_PREAUTH_COLUMNS: tuple[str, ...] = (
    "step",
    "type",
    "amount",
    "nameOrig",
    "oldbalanceOrg",
    "nameDest",
    "oldbalanceDest",
)

FORBIDDEN_PREAUTH_COLUMNS: tuple[str, ...] = (
    "isFraud",
    "isFlaggedFraud",
    "newbalanceOrig",
    "newbalanceDest",
)

DERIVED_NUMERIC_FEATURES: tuple[str, ...] = (
    "step",
    "hour_of_day",
    "day_of_week",
    "amount",
    "log1p_amount",
    "oldbalanceOrg",
    "log1p_oldbalance_org",
    "oldbalanceDest",
    "log1p_oldbalance_dest",
    "amount_to_oldbalance_org_ratio",
    "amount_to_oldbalance_dest_ratio",
    "orig_balance_zero_flag",
    "dest_balance_zero_flag",
    "is_full_balance_drain",
    "amount_exceeds_oldbalance_org",
    "is_transfer_or_cash_out",
    "dest_is_merchant",
)

DERIVED_CATEGORICAL_FEATURES: tuple[str, ...] = ("type",)


class FeatureLeakageError(ValueError):
    """Raised when forbidden post-transaction or target columns are passed into feature extraction."""


class FeatureSchemaValidationError(ValueError):
    """Raised when scoring or training feature inputs violate the feature schema contract."""


def select_preauth_columns(df: pd.DataFrame) -> pd.DataFrame:
    """Return a copy of `df` containing strictly the permitted pre-authorization columns."""
    missing = [c for c in PERMITTED_PREAUTH_COLUMNS if c not in df.columns]
    if missing:
        raise FeatureSchemaValidationError(
            f"Missing required pre-authorization columns: {missing}"
        )
    return df.loc[:, list(PERMITTED_PREAUTH_COLUMNS)].copy()


def validate_scoring_inputs(
    df: pd.DataFrame,
    *,
    reject_forbidden_columns: bool = True,
    allow_unknown_type: bool = False,
) -> None:
    """Validate a DataFrame against the pre-authorization scoring feature schema."""
    if not isinstance(df, pd.DataFrame):
        raise FeatureSchemaValidationError("Input must be a pandas DataFrame.")
    if df.empty:
        raise FeatureSchemaValidationError("Input DataFrame cannot be empty.")

    if reject_forbidden_columns:
        present_forbidden = [c for c in FORBIDDEN_PREAUTH_COLUMNS if c in df.columns]
        if present_forbidden:
            raise FeatureLeakageError(
                f"Forbidden post-transaction or label columns present in feature matrix: {present_forbidden}. "
                f"Strip {list(FORBIDDEN_PREAUTH_COLUMNS)} before scoring or training."
            )

    missing = [c for c in PERMITTED_PREAUTH_COLUMNS if c not in df.columns]
    if missing:
        raise FeatureSchemaValidationError(
            f"Missing required pre-authorization columns: {missing}"
        )

    if df[list(PERMITTED_PREAUTH_COLUMNS)].isna().any().any():
        na_cols = [c for c in PERMITTED_PREAUTH_COLUMNS if df[c].isna().any()]
        raise FeatureSchemaValidationError(f"Missing/NaN values in required columns: {na_cols}")

    # Validate step
    try:
        steps = df["step"].to_numpy(dtype="float64")
    except (ValueError, TypeError) as exc:
        raise FeatureSchemaValidationError("Column 'step' must be numeric integer >= 1.") from exc
    if (not pd.api.types.is_integer_dtype(df["step"]) or not np.isfinite(steps).all()
            or (steps < 1).any() or (steps > 2_147_483_647).any()):
        raise FeatureSchemaValidationError("Column 'step' must contain positive integers >= 1.")

    # Validate type
    tx_types = df["type"].astype(str)
    if (tx_types.str.strip() == "").any():
        raise FeatureSchemaValidationError("Column 'type' cannot contain empty strings.")
    if not allow_unknown_type:
        invalid_types = set(tx_types.unique()) - set(VALID_PAYSIM_TYPES)
        if invalid_types:
            raise FeatureSchemaValidationError(
                f"Unsupported transaction types: {sorted(invalid_types)}. "
                f"Expected one of {list(VALID_PAYSIM_TYPES)}."
            )

    # Validate numeric monetary fields
    max_val = float(MAX_MONETARY_AMOUNT)
    for col, allow_zero in (("amount", False), ("oldbalanceOrg", True), ("oldbalanceDest", True)):
        try:
            vals = df[col].to_numpy(dtype="float64")
        except (ValueError, TypeError) as exc:
            raise FeatureSchemaValidationError(f"Column '{col}' must be numeric.") from exc
        if pd.api.types.is_bool_dtype(df[col]) or not np.equal(vals, np.round(vals, 2)).all():
            raise FeatureSchemaValidationError(f"Column '{col}' must contain monetary numbers with at most two decimal places.")
        if not np.isfinite(vals).all():
            raise FeatureSchemaValidationError(f"Column '{col}' contains non-finite values (NaN/Inf).")
        if allow_zero:
            if (vals < 0.0).any() or (vals > max_val).any():
                raise FeatureSchemaValidationError(
                    f"Column '{col}' must be between 0.0 and {max_val:.2f}."
                )
        else:
            if (vals <= 0.0).any() or (vals > max_val).any():
                raise FeatureSchemaValidationError(
                    f"Column '{col}' must be > 0.0 and <= {max_val:.2f}."
                )

    # Validate participant identifiers (used only for prefix role check, never memorized)
    for id_col in ("nameOrig", "nameDest"):
        str_col = df[id_col].astype(str).str.strip()
        if (str_col == "").any() or (str_col.str.len() > MAX_IDENTIFIER_LENGTH).any():
            raise FeatureSchemaValidationError(
                f"Column '{id_col}' must be non-empty and at most {MAX_IDENTIFIER_LENGTH} characters."
            )
        first_chars = set(str_col.str[0].unique())
        if not first_chars.issubset({"C", "M"}):
            raise FeatureSchemaValidationError(
                f"Column '{id_col}' must start with participant role prefix 'C' or 'M'."
            )

    # Validate TRANSFER participant prefix rule
    transfer_mask = tx_types == "TRANSFER"
    if transfer_mask.any():
        orig_c = df.loc[transfer_mask, "nameOrig"].astype(str).str.startswith("C").all()
        dest_c = df.loc[transfer_mask, "nameDest"].astype(str).str.startswith("C").all()
        if not (orig_c and dest_c):
            raise FeatureSchemaValidationError(
                "TRANSFER transaction participants must both have customer identifiers starting with 'C'."
            )


class PaySimPreAuthFeatureExtractor(BaseEstimator, TransformerMixin):
    """Deterministic pre-authorization feature extractor.

    Transforms raw pre-authorization PaySim columns into derived numeric and
    categorical features without memorizing `nameOrig` or `nameDest` identifiers
    and while rejecting any post-transaction or label leakage columns.
    """

    def __init__(
        self,
        *,
        reject_forbidden_columns: bool = True,
        include_dest_balance: bool = True,
    ) -> None:
        self.reject_forbidden_columns = reject_forbidden_columns
        self.include_dest_balance = include_dest_balance

    def fit(self, X: pd.DataFrame, y: Any = None) -> PaySimPreAuthFeatureExtractor:
        validate_scoring_inputs(
            X,
            reject_forbidden_columns=self.reject_forbidden_columns,
        )
        self.feature_schema_version_ = FEATURE_SCHEMA_VERSION
        self.input_columns_ = PERMITTED_PREAUTH_COLUMNS
        self.output_columns_ = (*DERIVED_NUMERIC_FEATURES, *DERIVED_CATEGORICAL_FEATURES)
        return self

    def transform(self, X: pd.DataFrame) -> pd.DataFrame:
        validate_scoring_inputs(
            X,
            reject_forbidden_columns=self.reject_forbidden_columns,
        )

        step = X["step"].to_numpy(dtype="float64")
        tx_type = X["type"].astype(str).to_numpy()
        amount = X["amount"].to_numpy(dtype="float64")
        old_bal_orig = X["oldbalanceOrg"].to_numpy(dtype="float64")
        old_bal_dest = (
            X["oldbalanceDest"].to_numpy(dtype="float64")
            if self.include_dest_balance
            else np.zeros(len(X), dtype="float64")
        )
        name_dest = X["nameDest"].astype(str)

        hour_of_day = np.mod(step, 24.0)
        day_of_week = np.mod(np.floor_divide(step, 24.0), 7.0)

        log1p_amount = np.log1p(amount)
        log1p_oldbalance_org = np.log1p(old_bal_orig)
        log1p_oldbalance_dest = np.log1p(old_bal_dest)

        # Bounded ratios to avoid extreme outliers when balance is 0
        amount_to_oldbalance_org_ratio = np.clip(amount / (old_bal_orig + 1.0), 0.0, 1e6)
        amount_to_oldbalance_dest_ratio = np.clip(amount / (old_bal_dest + 1.0), 0.0, 1e6)

        orig_balance_zero_flag = (old_bal_orig == 0.0).astype("float64")
        dest_balance_zero_flag = (old_bal_dest == 0.0).astype("float64")

        # Pre-authorization full balance drain signal:
        # In PaySim fraud scenarios, an attacker often attempts to transfer or cash out
        # the exact entire pre-transaction balance (`amount == oldbalanceOrg`).
        # This uses strictly pre-authorization fields (`amount` and `oldbalanceOrg`).
        is_full_balance_drain = (
            (old_bal_orig > 0.0) & (np.abs(amount - old_bal_orig) <= 0.01)
        ).astype("float64")

        amount_exceeds_oldbalance_org = (amount > (old_bal_orig + 0.01)).astype("float64")
        is_transfer_or_cash_out = np.isin(tx_type, ["TRANSFER", "CASH_OUT"]).astype("float64")
        dest_is_merchant = name_dest.str.startswith("M").to_numpy(dtype="float64")

        return pd.DataFrame(
            {
                "step": step,
                "hour_of_day": hour_of_day,
                "day_of_week": day_of_week,
                "amount": amount,
                "log1p_amount": log1p_amount,
                "oldbalanceOrg": old_bal_orig,
                "log1p_oldbalance_org": log1p_oldbalance_org,
                "oldbalanceDest": old_bal_dest,
                "log1p_oldbalance_dest": log1p_oldbalance_dest,
                "amount_to_oldbalance_org_ratio": amount_to_oldbalance_org_ratio,
                "amount_to_oldbalance_dest_ratio": amount_to_oldbalance_dest_ratio,
                "orig_balance_zero_flag": orig_balance_zero_flag,
                "dest_balance_zero_flag": dest_balance_zero_flag,
                "is_full_balance_drain": is_full_balance_drain,
                "amount_exceeds_oldbalance_org": amount_exceeds_oldbalance_org,
                "is_transfer_or_cash_out": is_transfer_or_cash_out,
                "dest_is_merchant": dest_is_merchant,
                "type": tx_type,
            },
            index=X.index,
        )


def build_feature_pipeline(
    *,
    reject_forbidden_columns: bool = True,
    include_dest_balance: bool = True,
    scale_numeric: bool = True,
) -> Pipeline:
    """Build a scikit-learn preprocessing Pipeline that fits exclusively on training data."""
    numeric_steps: list[tuple[str, Any]] = [
        ("imputer", SimpleImputer(strategy="median")),
    ]
    if scale_numeric:
        numeric_steps.append(("scaler", StandardScaler()))

    column_transformer = ColumnTransformer(
        transformers=[
            ("numeric", Pipeline(numeric_steps), list(DERIVED_NUMERIC_FEATURES)),
            (
                "categorical",
                OneHotEncoder(
                    categories=[list(VALID_PAYSIM_TYPES)],
                    handle_unknown="ignore",
                    sparse_output=False,
                ),
                list(DERIVED_CATEGORICAL_FEATURES),
            ),
        ],
        remainder="drop",
    )

    return Pipeline(
        steps=[
            (
                "preauth_extractor",
                PaySimPreAuthFeatureExtractor(
                    reject_forbidden_columns=reject_forbidden_columns,
                    include_dest_balance=include_dest_balance,
                ),
            ),
            ("preprocessor", column_transformer),
        ]
    )


def get_transformed_feature_names() -> list[str]:
    """Return the ordered list of feature names emitted by `build_feature_pipeline`."""
    numeric_names = [f"num__{col}" for col in DERIVED_NUMERIC_FEATURES]
    categorical_names = [f"cat__type_{t}" for t in VALID_PAYSIM_TYPES]
    return numeric_names + categorical_names


class DeterministicRuleBaselineClassifier(ClassifierMixin, BaseEstimator):
    """Deterministic pre-authorization fraud-rule baseline classifier.

    Uses only pre-transaction attributes (`type`, `amount`, `oldbalanceOrg`, `oldbalanceDest`)
    and learns the high-amount quantile threshold strictly from the training split.
    """

    def __init__(self, high_amount_quantile: float = 0.90, include_dest_balance: bool = True) -> None:
        self.high_amount_quantile = high_amount_quantile
        self.include_dest_balance = include_dest_balance

    def fit(self, X: pd.DataFrame, y: Any = None) -> DeterministicRuleBaselineClassifier:
        validate_scoring_inputs(X, reject_forbidden_columns=True)
        self.classes_ = np.array([0, 1], dtype="int64")

        tx_type = X["type"].astype(str)
        risky_mask = tx_type.isin(["TRANSFER", "CASH_OUT"])
        if risky_mask.any():
            self.high_amount_threshold_ = float(
                np.quantile(
                    X.loc[risky_mask, "amount"].to_numpy(dtype="float64"),
                    self.high_amount_quantile,
                )
            )
        else:
            self.high_amount_threshold_ = float(
                np.quantile(X["amount"].to_numpy(dtype="float64"), self.high_amount_quantile)
            )
        return self

    def predict_proba(self, X: pd.DataFrame) -> np.ndarray:
        validate_scoring_inputs(X, reject_forbidden_columns=True)
        tx_type = X["type"].astype(str).to_numpy()
        amount = X["amount"].to_numpy(dtype="float64")
        old_bal_orig = X["oldbalanceOrg"].to_numpy(dtype="float64")
        old_bal_dest = (X["oldbalanceDest"].to_numpy(dtype="float64")
                        if self.include_dest_balance else np.zeros(len(X)))

        is_transfer_or_cashout = np.isin(tx_type, ["TRANSFER", "CASH_OUT"])
        full_drain = (old_bal_orig > 0.0) & (np.abs(amount - old_bal_orig) <= 0.01)
        high_drain_ratio = (old_bal_orig > 0.0) & ((amount / (old_bal_orig + 1e-9)) >= 0.85)
        large_amount = amount >= getattr(self, "high_amount_threshold_", 100_000.0)
        empty_dest = old_bal_dest == 0.0

        risk_score = np.where(is_transfer_or_cashout, 0.05, 0.005)
        risk_score = np.where(is_transfer_or_cashout & full_drain, risk_score + 0.60, risk_score)
        risk_score = np.where(
            is_transfer_or_cashout & high_drain_ratio, risk_score + 0.15, risk_score
        )
        risk_score = np.where(is_transfer_or_cashout & large_amount, risk_score + 0.12, risk_score)
        risk_score = np.where(is_transfer_or_cashout & empty_dest, risk_score + 0.06, risk_score)

        prob_pos = np.clip(risk_score, 0.001, 0.995)
        prob_neg = 1.0 - prob_pos
        return np.column_stack([prob_neg, prob_pos])

    def predict(self, X: pd.DataFrame) -> np.ndarray:
        proba = self.predict_proba(X)[:, 1]
        return (proba >= 0.50).astype("int64")
