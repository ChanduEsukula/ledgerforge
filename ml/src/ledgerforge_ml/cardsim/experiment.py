"""Full experimental runner, model evaluation, and artifact provenance for CardSim."""

from __future__ import annotations

from dataclasses import asdict, dataclass
import hashlib
import json
from pathlib import Path
import platform
import time
from typing import Any

import joblib
import numpy as np
import pandas as pd
from sklearn.metrics import (
    average_precision_score,
    confusion_matrix,
    roc_auc_score,
)

from ledgerforge_ml.cardsim.calibration import (
    CalibratedCardSimPredictor,
    CalibrationAnalysis,
    CostSensitiveResult,
    analyze_calibration,
    evaluate_cost_sensitive_threshold,
)
from ledgerforge_ml.cardsim.data import (
    CardSimDataSummary,
    compute_cardsim_summary,
    sort_cardsim_chronologically,
    validate_cardsim_schema,
)
from ledgerforge_ml.cardsim.features import (
    CARDSIM_BASELINE_FEATURES,
    CARDSIM_ENGINEERED_FEATURES,
    CardSimFeatureExtractor,
)
from ledgerforge_ml.cardsim.models import build_cardsim_model
from ledgerforge_ml.cardsim.simulator import CardSimConfig, generate_cardsim_dataset
from ledgerforge_ml.cardsim.splits import (
    CardSimSplitManifest,
    chronological_cardsim_split,
)


@dataclass(frozen=True)
class ModelEvaluationReport:
    """Evaluation metrics for a trained CardSim model on a single partition."""

    model_name: str
    feature_set: str
    calibration_method: str
    split_name: str
    threshold: float
    sample_count: int
    positive_count: int
    negative_count: int
    prevalence: float
    pr_auc: float
    roc_auc: float | None
    precision: float
    recall: float
    f1_score: float
    specificity: float
    false_positive_rate: float
    recall_at_1pct_fpr: float
    brier_score: float
    expected_calibration_error: float
    confusion_matrix: dict[str, int]
    cost_evaluation: dict[str, Any] | None
    latency_ms_per_1k: float

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


def compute_recall_at_fixed_fpr(
    y_true: np.ndarray,
    y_proba: np.ndarray,
    target_fpr: float = 0.01,
) -> float:
    """Computes Recall at a fixed False Positive Rate (e.g. 1% FPR)."""
    y_t = np.asarray(y_true, dtype="int64")
    y_p = np.asarray(y_proba, dtype="float64")
    neg_mask = y_t == 0
    if not np.any(neg_mask):
        return 0.0

    neg_scores = y_p[neg_mask]
    threshold = float(np.quantile(neg_scores, 1.0 - target_fpr))

    preds = (y_p >= threshold).astype("int64")
    pos_mask = y_t == 1
    if not np.any(pos_mask):
        return 0.0
    recall = float(np.sum(preds[pos_mask]) / np.sum(pos_mask))
    return recall


def run_cardsim_experiment(
    config: CardSimConfig,
    output_dir: str | Path | None = None,
    save_models: bool = True,
) -> dict[str, Any]:
    """Executes the full reproducible CardSim research experiment.

    Steps:
    1. Generate raw simulation dataset with deterministic config.
    2. Sort chronologically and validate schema.
    3. Partition chronologically into Train (55%), Cal (15%), Val (15%), Test (15%).
    4. Extract baseline and engineered feature sets with strict causality.
    5. Train models (rule baseline, logistic regression, hist gradient boosting).
    6. Calibrate models on Calibration Fold (uncalibrated, sigmoid, isotonic).
    7. Select decision thresholds on Validation Fold.
    8. Measure metrics on held-out Test Fold.
    9. Export reproducibility artifacts (manifest.json, metrics.json).
    """
    start_time = time.time()
    if output_dir is not None:
        out_path = Path(output_dir)
        out_path.mkdir(parents=True, exist_ok=True)
    else:
        out_path = None

    # Step 1 & 2: Generate & Sort
    raw_df = generate_cardsim_dataset(config)
    sorted_df = sort_cardsim_chronologically(raw_df)
    data_summary = compute_cardsim_summary(sorted_df)

    # Step 3: Chronological Split
    train_df, cal_df, val_df, test_df, split_manifest = chronological_cardsim_split(
        sorted_df,
        train_ratio=0.55,
        calibration_ratio=0.15,
        val_ratio=0.15,
        test_ratio=0.15,
    )

    y_train = train_df["fraud"].to_numpy(dtype="int64")
    y_cal = cal_df["fraud"].to_numpy(dtype="int64")
    y_val = val_df["fraud"].to_numpy(dtype="int64")
    y_test = test_df["fraud"].to_numpy(dtype="int64")

    # Step 4: Extract Features (drop target to comply with leakage guard)
    X_train_raw = train_df.drop(columns=["fraud"])
    X_cal_raw = cal_df.drop(columns=["fraud"])
    X_val_raw = val_df.drop(columns=["fraud"])
    X_test_raw = test_df.drop(columns=["fraud"])

    extractor_base = CardSimFeatureExtractor(mode="baseline")
    X_train_base = extractor_base.transform(X_train_raw)
    X_cal_base = extractor_base.transform(X_cal_raw)
    X_val_base = extractor_base.transform(X_val_raw)
    X_test_base = extractor_base.transform(X_test_raw)

    extractor_eng = CardSimFeatureExtractor(mode="engineered")
    X_train_eng = extractor_eng.transform(X_train_raw)
    X_cal_eng = extractor_eng.transform(X_cal_raw)
    X_val_eng = extractor_eng.transform(X_val_raw)
    X_test_eng = extractor_eng.transform(X_test_raw)

    # Feature sets to evaluate
    feature_sets = [
        ("baseline", X_train_base, X_cal_base, X_val_base, X_test_base),
        ("engineered", X_train_eng, X_cal_eng, X_val_eng, X_test_eng),
    ]

    model_names = ["rule_baseline", "logistic_regression", "hist_gradient_boosting"]
    calibration_methods = ["uncalibrated", "sigmoid", "isotonic"]

    results: list[ModelEvaluationReport] = []
    saved_artifacts: dict[str, str] = {}

    for feat_name, X_tr, X_c, X_v, X_te in feature_sets:
        for m_name in model_names:
            base_model = build_cardsim_model(m_name, seed=config.seed)
            base_model.fit(X_tr, y_train)

            for cal_method in calibration_methods:
                if m_name == "rule_baseline" and cal_method != "uncalibrated":
                    continue  # Only evaluate uncalibrated heuristic rule

                predictor = CalibratedCardSimPredictor(base_model, method=cal_method)
                predictor.fit_calibration(X_c, y_cal)

                # Validation predictions for threshold selection
                val_proba = predictor.predict_proba(X_v)[:, 1]

                # Select threshold on validation (maximizing F1)
                best_thresh = 0.50
                best_val_f1 = -1.0
                thresh_candidates = np.linspace(0.01, 0.99, 99)
                for t in thresh_candidates:
                    preds = (val_proba >= t).astype("int64")
                    tp = np.sum((preds == 1) & (y_val == 1))
                    fp = np.sum((preds == 1) & (y_val == 0))
                    fn = np.sum((preds == 0) & (y_val == 1))
                    prec = tp / (tp + fp) if (tp + fp) > 0 else 0.0
                    rec = tp / (tp + fn) if (tp + fn) > 0 else 0.0
                    f1 = 2 * prec * rec / (prec + rec) if (prec + rec) > 0 else 0.0
                    if f1 > best_val_f1:
                        best_val_f1 = f1
                        best_thresh = float(t)

                # Measure Test performance
                lat_start = time.perf_counter()
                test_proba = predictor.predict_proba(X_te)[:, 1]
                lat_end = time.perf_counter()
                latency_per_1k = float((lat_end - lat_start) * 1000.0 / len(X_te) * 1000.0)

                test_preds = (test_proba >= best_thresh).astype("int64")
                tn, fp, fn, tp = confusion_matrix(y_test, test_preds, labels=[0, 1]).ravel()
                tn_i, fp_i, fn_i, tp_i = int(tn), int(fp), int(fn), int(tp)

                prec = float(tp_i / (tp_i + fp_i)) if (tp_i + fp_i) > 0 else 0.0
                rec = float(tp_i / (tp_i + fn_i)) if (tp_i + fn_i) > 0 else 0.0
                f1 = float(2 * prec * rec / (prec + rec)) if (prec + rec) > 0 else 0.0
                spec = float(tn_i / (tn_i + fp_i)) if (tn_i + fp_i) > 0 else 0.0
                fpr = float(fp_i / (fp_i + tn_i)) if (fp_i + tn_i) > 0 else 0.0

                pr_auc = float(average_precision_score(y_test, test_proba))
                try:
                    roc_auc = float(roc_auc_score(y_test, test_proba))
                except Exception:
                    roc_auc = None

                rec_at_1pct = compute_recall_at_fixed_fpr(y_test, test_proba, target_fpr=0.01)
                cal_analysis = analyze_calibration(y_test, test_proba, method_name=cal_method)

                # Cost sensitivity analysis
                cost_res = evaluate_cost_sensitive_threshold(
                    y_test,
                    test_proba,
                    test_df["amount"].to_numpy(),
                    false_positive_cost=15.0,
                    review_cost=5.0,
                )

                rep = ModelEvaluationReport(
                    model_name=m_name,
                    feature_set=feat_name,
                    calibration_method=cal_method,
                    split_name="test",
                    threshold=best_thresh,
                    sample_count=len(y_test),
                    positive_count=int(np.sum(y_test == 1)),
                    negative_count=int(np.sum(y_test == 0)),
                    prevalence=float(np.mean(y_test)),
                    pr_auc=pr_auc,
                    roc_auc=roc_auc,
                    precision=prec,
                    recall=rec,
                    f1_score=f1,
                    specificity=spec,
                    false_positive_rate=fpr,
                    recall_at_1pct_fpr=rec_at_1pct,
                    brier_score=cal_analysis.brier_score,
                    expected_calibration_error=cal_analysis.expected_calibration_error,
                    confusion_matrix={"tn": tn_i, "fp": fp_i, "fn": fn_i, "tp": tp_i},
                    cost_evaluation={
                        "optimal_cost_threshold": cost_res.optimal_threshold,
                        "min_expected_loss": cost_res.min_expected_loss,
                        "recall_at_optimal_cost": cost_res.recall_at_optimal,
                    },
                    latency_ms_per_1k=latency_per_1k,
                )
                results.append(rep)

                if save_models and out_path is not None:
                    art_name = f"{m_name}_{feat_name}_{cal_method}.joblib"
                    art_path = out_path / "models" / art_name
                    art_path.parent.mkdir(parents=True, exist_ok=True)
                    joblib.dump(predictor, art_path)
                    sha = hashlib.sha256(art_path.read_bytes()).hexdigest()
                    saved_artifacts[art_name] = sha

    duration = time.time() - start_time

    # Generate Manifest
    manifest = {
        "manifest_version": "cardsim-research-manifest-v1",
        "created_at_utc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "duration_seconds": round(duration, 2),
        "environment": {
            "python_version": platform.python_version(),
            "platform": platform.platform(),
            "processor": platform.processor(),
        },
        "config": config.to_dict(),
        "data_summary": data_summary.to_dict(),
        "splits": split_manifest.to_dict(),
        "artifacts_sha256": saved_artifacts,
    }

    metrics_json = {
        "data_summary": data_summary.to_dict(),
        "splits": split_manifest.to_dict(),
        "models": [r.to_dict() for r in results],
    }

    if out_path is not None:
        (out_path / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
        (out_path / "metrics.json").write_text(json.dumps(metrics_json, indent=2), encoding="utf-8")

    return {
        "manifest": manifest,
        "metrics": metrics_json,
        "data_summary": data_summary,
        "results": results,
    }
