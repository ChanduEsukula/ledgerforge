"""Probability calibration, threshold tuning, and cost-sensitive evaluation for CardSim."""

from __future__ import annotations

from dataclasses import asdict, dataclass
from typing import Any

import numpy as np
import pandas as pd
from sklearn.base import BaseEstimator, ClassifierMixin
from sklearn.calibration import CalibratedClassifierCV
from sklearn.metrics import brier_score_loss


@dataclass(frozen=True)
class CalibrationAnalysis:
    """Detailed reliability metrics comparing predicted vs empirical probabilities."""

    method: str
    brier_score: float
    expected_calibration_error: float
    max_calibration_error: float
    bin_centers: list[float]
    empirical_probs: list[float]
    bin_counts: list[int]

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


@dataclass(frozen=True)
class CostSensitiveResult:
    """Evaluates expected financial losses across operating thresholds."""

    optimal_threshold: float
    min_expected_loss: float
    false_positive_cost: float
    review_cost: float
    alert_rate_at_optimal: float
    recall_at_optimal: float
    cost_curve: list[dict[str, float]]

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


def compute_expected_calibration_error(
    y_true: np.ndarray,
    y_proba: np.ndarray,
    n_bins: int = 10,
) -> tuple[float, float, list[float], list[float], list[int]]:
    """Computes Expected Calibration Error (ECE) and binning diagnostics.

    Parameters
    ----------
    y_true : np.ndarray
        Ground-truth binary labels in {0, 1}.
    y_proba : np.ndarray
        Predicted probabilities for the positive class.
    n_bins : int
        Number of equal-width bins in [0, 1].

    Returns
    -------
    tuple of (ece, mce, bin_centers, empirical_probs, bin_counts)
    """
    bins = np.linspace(0.0, 1.0, n_bins + 1)
    bin_indices = np.digitize(y_proba, bins) - 1
    bin_indices = np.clip(bin_indices, 0, n_bins - 1)

    n_samples = len(y_true)
    ece = 0.0
    mce = 0.0

    bin_centers = []
    empirical_probs = []
    bin_counts = []

    for b in range(n_bins):
        mask = bin_indices == b
        count = int(np.sum(mask))
        bin_counts.append(count)
        center = float((bins[b] + bins[b + 1]) / 2.0)
        bin_centers.append(center)

        if count > 0:
            avg_pred = float(np.mean(y_proba[mask]))
            emp_prob = float(np.mean(y_true[mask]))
            empirical_probs.append(emp_prob)
            abs_err = abs(avg_pred - emp_prob)
            ece += (count / n_samples) * abs_err
            mce = max(mce, abs_err)
        else:
            empirical_probs.append(0.0)

    return float(ece), float(mce), bin_centers, empirical_probs, bin_counts


class CalibratedCardSimPredictor(ClassifierMixin, BaseEstimator):
    """Wraps a trained classifier with post-hoc probability calibration on held-out data."""

    def __init__(
        self,
        base_estimator: BaseEstimator,
        method: str = "sigmoid",  # 'sigmoid' (Platt) | 'isotonic' | 'uncalibrated'
    ) -> None:
        if method not in {"sigmoid", "isotonic", "uncalibrated"}:
            raise ValueError(f"method must be 'sigmoid', 'isotonic', or 'uncalibrated', got '{method}'.")
        self.base_estimator = base_estimator
        self.method = method
        self.classes_ = np.array([0, 1], dtype="int64")

    def fit_calibration(self, X_cal: pd.DataFrame, y_cal: np.ndarray) -> CalibratedCardSimPredictor:
        """Fits calibration parameters strictly on the dedicated Calibration Fold."""
        if self.method == "uncalibrated":
            self.calibrator_ = None
            return self

        import sklearn.calibration
        if hasattr(sklearn.calibration, "FrozenEstimator"):
            from sklearn.model_selection import PredefinedSplit

            frozen = getattr(sklearn.calibration, "FrozenEstimator")(self.base_estimator)
            # Use PredefinedSplit so the entire held-out calibration fold is evaluated
            # in a single pass without arbitrary 5-fold CV stratification warnings on small classes.
            calibrator = CalibratedClassifierCV(
                estimator=frozen,
                method=self.method,
                cv=PredefinedSplit(test_fold=[0] * len(y_cal)),
            )
        else:
            calibrator = CalibratedClassifierCV(
                estimator=self.base_estimator,
                method=self.method,
                cv="prefit",
            )
        calibrator.fit(X_cal, y_cal)
        self.calibrator_ = calibrator
        return self

    def predict_proba(self, X: pd.DataFrame) -> np.ndarray:
        if self.method == "uncalibrated" or not hasattr(self, "calibrator_") or self.calibrator_ is None:
            return self.base_estimator.predict_proba(X)
        return self.calibrator_.predict_proba(X)

    def predict(self, X: pd.DataFrame, threshold: float = 0.50) -> np.ndarray:
        p1 = self.predict_proba(X)[:, 1]
        return (p1 >= threshold).astype("int64")


def analyze_calibration(
    y_true: np.ndarray,
    y_proba: np.ndarray,
    method_name: str = "uncalibrated",
    n_bins: int = 10,
) -> CalibrationAnalysis:
    """Computes Brier score, ECE, and reliability binning for a set of predictions."""
    brier = float(brier_score_loss(y_true, y_proba))
    ece, mce, centers, emp_p, counts = compute_expected_calibration_error(y_true, y_proba, n_bins)
    return CalibrationAnalysis(
        method=method_name,
        brier_score=brier,
        expected_calibration_error=ece,
        max_calibration_error=mce,
        bin_centers=centers,
        empirical_probs=emp_p,
        bin_counts=counts,
    )


def evaluate_cost_sensitive_threshold(
    y_true: np.ndarray,
    y_proba: np.ndarray,
    amounts: np.ndarray,
    *,
    false_positive_cost: float = 15.0,  # friction / customer insult cost in USD
    review_cost: float = 5.0,            # investigation cost for true alerts in USD
    threshold_grid: np.ndarray | None = None,
) -> CostSensitiveResult:
    """Selects the financial loss-minimizing decision threshold on validation data.

    Loss Formulation:
    - True Negative: $0 (legitimate transaction clears seamlessly).
    - False Positive: $false_positive_cost (legitimate customer challenged/insulted).
    - True Positive: $review_cost (fraud prevented, analyst/alert review cost).
    - False Negative: amount (unauthorized fraud loss borne by bank/merchant).
    """
    if threshold_grid is None:
        threshold_grid = np.linspace(0.01, 0.99, 99)

    best_thresh = 0.50
    min_loss = float("inf")
    cost_curve: list[dict[str, float]] = []

    y_t = np.asarray(y_true, dtype="int64")
    amounts_arr = np.asarray(amounts, dtype="float64")

    for thresh in threshold_grid:
        preds = (y_proba >= thresh).astype("int64")
        fps = (preds == 1) & (y_t == 0)
        fns = (preds == 0) & (y_t == 1)
        tps = (preds == 1) & (y_t == 1)

        # Loss calculation
        fp_loss = float(np.sum(fps) * false_positive_cost)
        fn_loss = float(np.sum(amounts_arr[fns]))
        tp_loss = float(np.sum(tps) * review_cost)
        total_loss = fp_loss + fn_loss + tp_loss

        cost_curve.append({
            "threshold": float(thresh),
            "total_loss": total_loss,
            "fp_loss": fp_loss,
            "fn_loss": fn_loss,
            "tp_loss": tp_loss,
        })

        if total_loss < min_loss:
            min_loss = total_loss
            best_thresh = float(thresh)

    opt_preds = (y_proba >= best_thresh).astype("int64")
    opt_tps = np.sum((opt_preds == 1) & (y_t == 1))
    total_pos = np.sum(y_t == 1)
    recall_at_opt = float(opt_tps / total_pos) if total_pos > 0 else 0.0
    alert_rate_at_opt = float(np.mean(opt_preds))

    return CostSensitiveResult(
        optimal_threshold=best_thresh,
        min_expected_loss=min_loss,
        false_positive_cost=false_positive_cost,
        review_cost=review_cost,
        alert_rate_at_optimal=alert_rate_at_opt,
        recall_at_optimal=recall_at_opt,
        cost_curve=cost_curve,
    )
