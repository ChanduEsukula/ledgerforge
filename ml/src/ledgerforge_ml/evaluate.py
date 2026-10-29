"""Model evaluation, calibration analysis, and validation-only threshold selection.

Enforces strict separation between validation threshold selection and test evaluation:
decision thresholds are selected exclusively on the chronological validation split
and applied without modification to the held-out test split.
"""

from __future__ import annotations

from dataclasses import asdict, dataclass
from typing import Any

import numpy as np
from sklearn.metrics import (
    average_precision_score,
    brier_score_loss,
    confusion_matrix,
    log_loss,
    roc_auc_score,
)

DEFAULT_THRESHOLD_VERSION: str = "val-f1-v1"


@dataclass(frozen=True)
class ThresholdPolicy:
    """Decision threshold policy tuned exclusively on validation data."""

    threshold_version: str
    selection_strategy: str
    tuned_on_split: str
    selected_threshold: float
    review_threshold: float
    validation_precision: float
    validation_recall: float
    validation_f1: float
    validation_fpr: float
    validation_alert_count: int
    validation_alert_rate: float

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


@dataclass(frozen=True)
class EvaluationMetrics:
    """Comprehensive fraud detection evaluation metrics for a single split."""

    model_name: str
    split_name: str
    threshold_applied: float
    sample_count: int
    positive_count: int
    negative_count: int
    prevalence: float
    average_precision: float
    roc_auc: float | None
    precision: float
    recall: float
    f1_score: float
    specificity: float
    false_positive_rate: float
    false_negative_rate: float
    confusion_matrix: dict[str, int]
    alert_volume: dict[str, float | int]
    calibration: dict[str, Any]

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


def _validate_eval_arrays(
    y_true: np.ndarray | list[int],
    y_proba: np.ndarray | list[float],
) -> tuple[np.ndarray, np.ndarray]:
    raw_labels = np.asarray(y_true)
    if not np.isin(raw_labels, [0, 1]).all():
        raise ValueError("y_true must contain binary labels in {0, 1}.")
    y_t = raw_labels.astype("int64")
    y_p = np.asarray(y_proba, dtype="float64")
    if y_t.ndim != 1 or y_p.ndim != 1:
        raise ValueError("y_true and y_proba must be 1-dimensional arrays.")
    if len(y_t) == 0 or len(y_t) != len(y_p):
        raise ValueError("y_true and y_proba must be non-empty and have equal length.")
    if not np.isfinite(y_p).all() or (y_p < 0.0).any() or (y_p > 1.0).any():
        raise ValueError("y_proba must contain finite probabilities in [0.0, 1.0].")
    if not set(np.unique(y_t)).issubset({0, 1}):
        raise ValueError("y_true must contain binary labels in {0, 1}.")
    return y_t, y_p


def _metrics_at_threshold(
    y_true: np.ndarray,
    y_proba: np.ndarray,
    threshold: float,
) -> dict[str, float | int]:
    preds = (y_proba >= threshold).astype("int64")
    tn, fp, fn, tp = confusion_matrix(y_true, preds, labels=[0, 1]).ravel()
    tn_i, fp_i, fn_i, tp_i = int(tn), int(fp), int(fn), int(tp)

    precision = float(tp_i / (tp_i + fp_i)) if (tp_i + fp_i) > 0 else 0.0
    recall = float(tp_i / (tp_i + fn_i)) if (tp_i + fn_i) > 0 else 0.0
    f1 = (
        float(2.0 * precision * recall / (precision + recall))
        if (precision + recall) > 0.0
        else 0.0
    )
    fpr = float(fp_i / (fp_i + tn_i)) if (fp_i + tn_i) > 0 else 0.0
    fnr = float(fn_i / (fn_i + tp_i)) if (fn_i + tp_i) > 0 else 0.0
    specificity = float(tn_i / (tn_i + fp_i)) if (tn_i + fp_i) > 0 else 0.0
    alert_count = tp_i + fp_i
    alert_rate = float(alert_count / len(y_true))

    return {
        "tn": tn_i,
        "fp": fp_i,
        "fn": fn_i,
        "tp": tp_i,
        "precision": precision,
        "recall": recall,
        "f1": f1,
        "fpr": fpr,
        "fnr": fnr,
        "specificity": specificity,
        "alert_count": alert_count,
        "alert_rate": alert_rate,
    }


def select_threshold_on_validation(
    y_val: np.ndarray | list[int],
    y_val_proba: np.ndarray | list[float],
    *,
    strategy: str = "validation_max_f1",
    max_fpr: float = 0.05,
    threshold_version: str = DEFAULT_THRESHOLD_VERSION,
) -> ThresholdPolicy:
    """Select the operating decision threshold strictly using validation predictions.

    Never pass test data to this function.
    """
    y_t, y_p = _validate_eval_arrays(y_val, y_val_proba)
    if len(np.unique(y_t)) != 2:
        raise ValueError("Validation split must contain both classes to tune a threshold.")
    if not np.isfinite(max_fpr) or not 0 <= max_fpr <= 1:
        raise ValueError("max_fpr must be finite and in [0, 1].")
    if strategy not in {"validation_max_f1", "validation_fpr_constrained_recall"}:
        raise ValueError(f"Unsupported threshold selection strategy: '{strategy}'.")

    # Sort once and use prefix counts: O(n log n), rather than a full confusion
    # matrix scan per unique score (quadratic for continuous predictions).
    candidates = np.unique(np.concatenate([
        y_p[(y_p > 0) & (y_p < 1)], np.linspace(0.05, 0.95, 91),
        [np.nextafter(0.0, 1.0), np.nextafter(1.0, 0.0)],
    ]))
    order = np.argsort(y_p)
    sorted_scores = y_p[order]
    prefix_pos = np.concatenate(([0], np.cumsum(y_t[order])))
    first = np.searchsorted(sorted_scores, candidates, side="left")
    tp = y_t.sum() - prefix_pos[first]
    fp = len(y_t) - first - tp
    precision = np.divide(tp, tp + fp, out=np.zeros(len(tp)), where=(tp + fp) > 0)
    recall = tp / y_t.sum()
    f1 = np.divide(2 * precision * recall, precision + recall,
                   out=np.zeros(len(tp)), where=(precision + recall) > 0)
    fpr = fp / (len(y_t) - y_t.sum())
    eligible = np.arange(len(candidates))
    if strategy == "validation_fpr_constrained_recall":
        eligible = eligible[fpr <= max_fpr]
        if not len(eligible):
            raise ValueError("No threshold in (0, 1) satisfies max_fpr; constraint cannot be relaxed silently.")
        ranking = np.lexsort((candidates[eligible], precision[eligible], recall[eligible]))
    else:
        ranking = np.lexsort((candidates, -fpr, f1))
    best_thresh = float(candidates[eligible[ranking[-1]]])
    best_stats = _metrics_at_threshold(y_t, y_p, best_thresh)
    review_thresh = best_thresh * 0.5

    return ThresholdPolicy(
        threshold_version=threshold_version,
        selection_strategy=strategy,
        tuned_on_split="validation",
        selected_threshold=best_thresh,
        review_threshold=review_thresh,
        validation_precision=float(best_stats["precision"]),
        validation_recall=float(best_stats["recall"]),
        validation_f1=float(best_stats["f1"]),
        validation_fpr=float(best_stats["fpr"]),
        validation_alert_count=int(best_stats["alert_count"]),
        validation_alert_rate=float(best_stats["alert_rate"]),
    )


def compute_calibration_metrics(
    y_true: np.ndarray,
    y_proba: np.ndarray,
    *,
    n_bins: int = 10,
) -> dict[str, Any]:
    """Compute Brier score, log loss, and Expected Calibration Error (ECE)."""
    brier = float(brier_score_loss(y_true, y_proba))
    clipped_proba = np.clip(y_proba, 1e-7, 1.0 - 1e-7)
    logloss = float(log_loss(y_true, clipped_proba, labels=[0, 1]))

    bin_edges = np.linspace(0.0, 1.0, n_bins + 1)
    total = len(y_true)
    ece = 0.0
    mce = 0.0
    bins_report: list[dict[str, float | int]] = []

    for b in range(n_bins):
        low = float(bin_edges[b])
        high = float(bin_edges[b + 1])
        if b == n_bins - 1:
            mask = (y_proba >= low) & (y_proba <= high)
        else:
            mask = (y_proba >= low) & (y_proba < high)

        count = int(mask.sum())
        if count == 0:
            bins_report.append(
                {
                    "bin_lower": round(low, 2),
                    "bin_upper": round(high, 2),
                    "count": 0,
                    "mean_predicted_prob": 0.0,
                    "empirical_fraud_rate": 0.0,
                    "abs_calibration_gap": 0.0,
                }
            )
            continue

        mean_pred = float(y_proba[mask].mean())
        emp_rate = float(y_true[mask].mean())
        gap = abs(mean_pred - emp_rate)
        ece += (count / total) * gap
        mce = max(mce, gap)

        bins_report.append(
            {
                "bin_lower": round(low, 2),
                "bin_upper": round(high, 2),
                "count": count,
                "mean_predicted_prob": round(mean_pred, 6),
                "empirical_fraud_rate": round(emp_rate, 6),
                "abs_calibration_gap": round(gap, 6),
            }
        )

    return {
        "brier_score": round(brier, 6),
        "log_loss": round(logloss, 6),
        "expected_calibration_error": round(float(ece), 6),
        "max_calibration_error": round(float(mce), 6),
        "n_bins": n_bins,
        "bins": bins_report,
    }


def evaluate_model_predictions(
    y_true: np.ndarray | list[int],
    y_proba: np.ndarray | list[float],
    *,
    threshold: float,
    split_name: str,
    model_name: str,
) -> EvaluationMetrics:
    """Evaluate predicted probabilities at a fixed threshold on a given split."""
    if not (0.0 < threshold < 1.0):
        raise ValueError(f"Threshold must be in (0.0, 1.0); got {threshold}.")

    y_t, y_p = _validate_eval_arrays(y_true, y_proba)
    sample_count = len(y_t)
    pos_count = int(y_t.sum())
    neg_count = sample_count - pos_count
    prevalence = float(pos_count / sample_count)

    avg_precision = float(average_precision_score(y_t, y_p)) if pos_count > 0 else 0.0
    roc_auc: float | None = (
        float(roc_auc_score(y_t, y_p)) if (pos_count > 0 and neg_count > 0) else None
    )

    stats = _metrics_at_threshold(y_t, y_p, threshold)
    calibration = compute_calibration_metrics(y_t, y_p)

    return EvaluationMetrics(
        model_name=model_name,
        split_name=split_name,
        threshold_applied=float(threshold),
        sample_count=sample_count,
        positive_count=pos_count,
        negative_count=neg_count,
        prevalence=prevalence,
        average_precision=avg_precision,
        roc_auc=roc_auc,
        precision=float(stats["precision"]),
        recall=float(stats["recall"]),
        f1_score=float(stats["f1"]),
        specificity=float(stats["specificity"]),
        false_positive_rate=float(stats["fpr"]),
        false_negative_rate=float(stats["fnr"]),
        confusion_matrix={
            "tn": int(stats["tn"]),
            "fp": int(stats["fp"]),
            "fn": int(stats["fn"]),
            "tp": int(stats["tp"]),
        },
        alert_volume={
            "selected_threshold": float(threshold),
            "alert_count": int(stats["alert_count"]),
            "alert_rate": float(stats["alert_rate"]),
            "alerts_per_1000_transactions": round(float(stats["alert_rate"]) * 1000.0, 4),
            "true_alerts": int(stats["tp"]),
            "false_alerts": int(stats["fp"]),
        },
        calibration=calibration,
    )
