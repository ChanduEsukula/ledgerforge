"""Model definitions, baseline heuristics, and model factory for CardSim."""

from __future__ import annotations

from typing import Any

import numpy as np
import pandas as pd
from sklearn.base import BaseEstimator, ClassifierMixin
from sklearn.ensemble import HistGradientBoostingClassifier, RandomForestClassifier
from sklearn.linear_model import LogisticRegression
from sklearn.pipeline import Pipeline
from sklearn.preprocessing import StandardScaler

try:
    import xgboost as xgb
    _HAS_XGBOOST = True
except ImportError:
    _HAS_XGBOOST = False

try:
    import lightgbm as lgb
    _HAS_LIGHTGBM = True
except ImportError:
    _HAS_LIGHTGBM = False


class DeterministicCardSimRuleBaseline(ClassifierMixin, BaseEstimator):
    """Deterministic pre-authorization payment card fraud heuristic baseline.

    Evaluates known payment-card fraud signals:
    1. Remote (card-not-present) transaction.
    2. High amount relative to the training distribution (learned quantile).
    3. High Euclidean distance to merchant (learned quantile).
    4. Off-peak nighttime transaction hours (01:00 - 05:00).
    5. High payer velocity (when engineered features are available).
    """

    def __init__(
        self,
        amount_quantile: float = 0.90,
        distance_quantile: float = 0.85,
    ) -> None:
        self.amount_quantile = amount_quantile
        self.distance_quantile = distance_quantile

    def fit(self, X: pd.DataFrame, y: Any = None) -> DeterministicCardSimRuleBaseline:
        self.classes_ = np.array([0, 1], dtype="int64")
        amounts = X["amount"].to_numpy(dtype="float64")
        distances = X["distance"].to_numpy(dtype="float64")

        self.high_amount_threshold_ = float(np.quantile(amounts, self.amount_quantile))
        self.high_distance_threshold_ = float(np.quantile(distances, self.distance_quantile))
        return self

    def predict_proba(self, X: pd.DataFrame) -> np.ndarray:
        n_samples = len(X)
        if n_samples == 0:
            return np.empty((0, 2), dtype="float64")

        remote = X["remote"].to_numpy(dtype="float64")
        amount = X["amount"].to_numpy(dtype="float64")
        distance = X["distance"].to_numpy(dtype="float64")
        hour = X["hour"].to_numpy(dtype="float64")

        # Flag 1: Remote channel
        flag_remote = (remote == 1.0).astype("float64")
        # Flag 2: High amount
        flag_amount = (amount >= getattr(self, "high_amount_threshold_", 100.0)).astype("float64")
        # Flag 3: High distance
        flag_distance = (distance >= getattr(self, "high_distance_threshold_", 50.0)).astype("float64")
        # Flag 4: Off-peak nocturnal hours (01:00 - 05:00)
        flag_night = ((hour >= 1.0) & (hour <= 5.0)).astype("float64")

        # Optional Flag 5: High 24h velocity if engineered feature is present
        if "payer_prior_tx_count_24h" in X.columns:
            velocity = X["payer_prior_tx_count_24h"].to_numpy(dtype="float64")
            flag_velocity = (velocity >= 3.0).astype("float64")
        else:
            flag_velocity = np.zeros(n_samples, dtype="float64")

        # Weighted heuristic risk score
        score = (
            0.30 * flag_remote
            + 0.25 * flag_amount
            + 0.20 * flag_distance
            + 0.15 * flag_night
            + 0.10 * flag_velocity
        )
        # Scale into realistic probability range [0.001, 0.95]
        p1 = np.clip(score * 0.90 + 0.005, 0.001, 0.95)
        p0 = 1.0 - p1
        return np.column_stack([p0, p1])

    def predict(self, X: pd.DataFrame) -> np.ndarray:
        proba = self.predict_proba(X)[:, 1]
        return (proba >= 0.50).astype("int64")


def build_cardsim_model(model_name: str, seed: int = 42) -> BaseEstimator:
    """Factory for CardSim candidate model pipelines.

    Supported model names:
    - 'rule_baseline'
    - 'logistic_regression'
    - 'random_forest'
    - 'hist_gradient_boosting'
    - 'xgboost'
    - 'lightgbm'
    """
    if model_name == "rule_baseline":
        return DeterministicCardSimRuleBaseline()

    if model_name == "logistic_regression":
        return Pipeline([
            ("scaler", StandardScaler()),
            (
                "clf",
                LogisticRegression(
                    C=1.0,
                    max_iter=1000,
                    random_state=seed,
                    class_weight="balanced",
                ),
            ),
        ])

    if model_name == "random_forest":
        return RandomForestClassifier(
            n_estimators=100,
            max_depth=6,
            class_weight="balanced",
            random_state=seed,
            n_jobs=-1,
        )

    if model_name == "hist_gradient_boosting":
        return HistGradientBoostingClassifier(
            random_state=seed,
            max_iter=100,
            class_weight="balanced",
            min_samples_leaf=20,
        )

    if model_name == "xgboost":
        if not _HAS_XGBOOST:
            raise RuntimeError("XGBoost is not installed.")
        return xgb.XGBClassifier(
            n_estimators=100,
            max_depth=4,
            learning_rate=0.1,
            eval_metric="logloss",
            random_state=seed,
            n_jobs=-1,
        )

    if model_name == "lightgbm":
        if not _HAS_LIGHTGBM:
            raise RuntimeError("LightGBM is not installed.")
        return lgb.LGBMClassifier(
            n_estimators=100,
            max_depth=4,
            learning_rate=0.1,
            class_weight="balanced",
            random_state=seed,
            verbose=-1,
            n_jobs=-1,
        )

    raise ValueError(f"Unknown CardSim model name: '{model_name}'.")
