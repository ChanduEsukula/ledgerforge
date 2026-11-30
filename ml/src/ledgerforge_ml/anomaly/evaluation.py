"""Comparative evaluation runner for unsupervised anomaly detection methods."""

from __future__ import annotations

from dataclasses import asdict, dataclass
import time
from typing import Any

import numpy as np
import pandas as pd
from sklearn.metrics import (
    average_precision_score,
    confusion_matrix,
    precision_recall_fscore_support,
    roc_auc_score,
)

from ledgerforge_ml.anomaly.models import (
    AutoencoderAnomalyDetector,
    IsolationForestAnomalyDetector,
    StatisticalAnomalyBaseline,
)


@dataclass(frozen=True)
class AnomalyModelReport:
    """Standardized evaluation report for an anomaly detection model."""

    method_name: str
    sample_count: int
    anomaly_count: int
    normal_count: int
    threshold: float
    precision: float
    recall: float
    f1_score: float
    false_positive_rate: float
    pr_auc: float | None
    roc_auc: float | None
    latency_ms_per_1k: float
    score_mean_normal: float
    score_mean_anomaly: float
    confusion_matrix: dict[str, int]
    model_complexity: dict[str, Any]

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


def evaluate_anomaly_detector(
    name: str,
    detector: Any,
    X_test: pd.DataFrame | np.ndarray,
    y_test: np.ndarray | None = None,
) -> AnomalyModelReport:
    """Evaluates an anomaly detector on held-out test data."""
    if isinstance(X_test, pd.DataFrame):
        arr = X_test.to_numpy(dtype="float64")
    else:
        arr = np.asarray(X_test, dtype="float64")

    n_samples = len(arr)

    # Benchmark latency
    t0 = time.perf_counter()
    scores = detector.score_samples(arr)
    t1 = time.perf_counter()
    elapsed_ms = (t1 - t0) * 1000.0
    latency_per_1k = float((elapsed_ms / max(1, n_samples)) * 1000.0)

    preds = detector.predict(arr)
    threshold = float(getattr(detector, "threshold_", 0.5))

    # Calculate complexity
    complexity: dict[str, Any] = {}
    if isinstance(detector, AutoencoderAnomalyDetector):
        assert detector.network is not None
        param_count = sum(p.numel() for p in detector.network.parameters())
        complexity = {
            "type": "Deep Learning (PyTorch Autoencoder)",
            "parameter_count": param_count,
            "latent_dim": detector.latent_dim,
            "hidden_dim": detector.hidden_dim,
            "epochs": detector.epochs,
        }
    elif isinstance(detector, IsolationForestAnomalyDetector):
        complexity = {
            "type": "Tree Ensemble (Isolation Forest)",
            "n_estimators": detector.n_estimators,
            "contamination": detector.contamination,
        }
    else:
        complexity = {
            "type": "Statistical (Median / MAD Bounding)",
            "top_k_features": getattr(detector, "top_k_features", 3),
        }

    # If y_test is provided, compute supervised detection metrics
    if y_test is not None:
        y_true = np.asarray(y_test, dtype="int64")
        prec, rec, f1, _ = precision_recall_fscore_support(
            y_true, preds, average="binary", zero_division=0
        )
        cm = confusion_matrix(y_true, preds, labels=[0, 1])
        tn, fp, fn, tp = cm.ravel()
        fpr = float(fp / (fp + tn)) if (fp + tn) > 0 else 0.0

        try:
            pr_auc = float(average_precision_score(y_true, scores))
        except Exception:
            pr_auc = None

        try:
            roc_auc = float(roc_auc_score(y_true, scores))
        except Exception:
            roc_auc = None

        score_norm = float(np.mean(scores[y_true == 0])) if np.any(y_true == 0) else 0.0
        score_anom = float(np.mean(scores[y_true == 1])) if np.any(y_true == 1) else 0.0

        return AnomalyModelReport(
            method_name=name,
            sample_count=n_samples,
            anomaly_count=int(np.sum(y_true == 1)),
            normal_count=int(np.sum(y_true == 0)),
            threshold=threshold,
            precision=float(prec),
            recall=float(rec),
            f1_score=float(f1),
            false_positive_rate=fpr,
            pr_auc=pr_auc,
            roc_auc=roc_auc,
            latency_ms_per_1k=latency_per_1k,
            score_mean_normal=score_norm,
            score_mean_anomaly=score_anom,
            confusion_matrix={"tn": int(tn), "fp": int(fp), "fn": int(fn), "tp": int(tp)},
            model_complexity=complexity,
        )

    # Unlabeled evaluation
    anom_count = int(np.sum(preds == 1))
    return AnomalyModelReport(
        method_name=name,
        sample_count=n_samples,
        anomaly_count=anom_count,
        normal_count=n_samples - anom_count,
        threshold=threshold,
        precision=0.0,
        recall=0.0,
        f1_score=0.0,
        false_positive_rate=0.0,
        pr_auc=None,
        roc_auc=None,
        latency_ms_per_1k=latency_per_1k,
        score_mean_normal=float(np.mean(scores[preds == 0])) if np.any(preds == 0) else 0.0,
        score_mean_anomaly=float(np.mean(scores[preds == 1])) if np.any(preds == 1) else 0.0,
        confusion_matrix={"tn": n_samples - anom_count, "fp": anom_count, "fn": 0, "tp": 0},
        model_complexity=complexity,
    )
