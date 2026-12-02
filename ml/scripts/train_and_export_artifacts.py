"""Offline training, evaluation, and artifact serialization for LedgerForge ML Intelligence.

Generates reproducible CardSim synthetic datasets, trains supervised fraud classifiers
and unsupervised anomaly detection models, evaluates held-out test performance,
and exports frozen model artifacts with SHA-256 provenance hashes.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import logging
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
    precision_recall_fscore_support,
    roc_auc_score,
)

from ledgerforge_ml.anomaly.evaluation import evaluate_anomaly_detector
from ledgerforge_ml.anomaly.models import (
    AutoencoderAnomalyDetector,
    IsolationForestAnomalyDetector,
    StatisticalAnomalyBaseline,
)
from ledgerforge_ml.cardsim.calibration import CalibratedCardSimPredictor, analyze_calibration
from ledgerforge_ml.cardsim.data import compute_cardsim_summary, sort_cardsim_chronologically
from ledgerforge_ml.cardsim.features import CARDSIM_BASELINE_FEATURES
from ledgerforge_ml.cardsim.models import (
    DeterministicCardSimRuleBaseline,
    build_cardsim_model,
)
from ledgerforge_ml.cardsim.simulator import CardSimConfig, generate_cardsim_dataset
from ledgerforge_ml.cardsim.splits import chronological_cardsim_split

logging.basicConfig(level=logging.INFO, format="%(asctime)s [%(levelname)s] %(message)s")
logger = logging.getLogger("train_and_export")


def compute_sha256(file_path: Path) -> str:
    """Computes SHA-256 digest of a binary file."""
    hasher = hashlib.sha256()
    with open(file_path, "rb") as f:
        while chunk := f.read(65536):
            hasher.update(chunk)
    return hasher.hexdigest()


def main() -> None:
    parser = argparse.ArgumentParser(description="Train and export LedgerForge ML models.")
    parser.add_argument("--output-dir", type=str, default="ml/artifacts", help="Artifacts directory.")
    parser.add_argument(
        "--frontend-data-dir",
        type=str,
        default="frontend/src/data",
        help="Frontend data directory to receive evaluationArtifacts.json.",
    )
    parser.add_argument("--n-payers", type=int, default=1000, help="Number of synthetic CardSim payers.")
    parser.add_argument("--n-days", type=int, default=60, help="Number of synthetic CardSim days.")
    parser.add_argument("--bootstrap-samples", type=int, default=200, help="Bootstrap resamples for 95% CIs.")
    args = parser.parse_args()

    out_dir = Path(args.output_dir)
    models_dir = out_dir / "models"
    models_dir.mkdir(parents=True, exist_ok=True)

    frontend_dir = Path(args.frontend_data_dir)
    frontend_dir.mkdir(parents=True, exist_ok=True)

    logger.info(
        "Generating synthetic CardSim dataset (seed=42, n_payers=%d, n_days=%d)...",
        args.n_payers,
        args.n_days,
    )
    config = CardSimConfig(seed=42, n_payers=args.n_payers, n_days=args.n_days)
    raw_df = generate_cardsim_dataset(config)
    sorted_df = sort_cardsim_chronologically(raw_df)
    data_summary = compute_cardsim_summary(sorted_df)

    logger.info("Chronological split: 55% train, 15% cal, 15% val, 15% test...")
    train_df, cal_df, val_df, test_df, split_manifest = chronological_cardsim_split(
        sorted_df,
        train_ratio=0.55,
        calibration_ratio=0.15,
        val_ratio=0.15,
        test_ratio=0.15,
    )

    feature_cols = list(CARDSIM_BASELINE_FEATURES)
    X_train = train_df[feature_cols].copy()
    y_train = train_df["fraud"].to_numpy(dtype="int64")

    X_cal = cal_df[feature_cols].copy()
    y_cal = cal_df["fraud"].to_numpy(dtype="int64")

    X_val = val_df[feature_cols].copy()
    y_val = val_df["fraud"].to_numpy(dtype="int64")

    X_test = test_df[feature_cols].copy()
    y_test = test_df["fraud"].to_numpy(dtype="int64")

    logger.info(
        "Splits prepared - Train: %d (pos: %d), Cal: %d, Val: %d, Test: %d (pos: %d)",
        len(X_train),
        int(np.sum(y_train == 1)),
        len(X_cal),
        len(X_val),
        len(X_test),
        int(np.sum(y_test == 1)),
    )

    # 1. Train and evaluate Supervised Fraud Classifiers
    supervised_candidates = [
        ("hist_gradient_boosting", "HistGradientBoosting (Primary)", "Gradient Boosted Trees (sklearn)"),
        ("random_forest", "Random Forest Ensemble", "Cost-Sensitive Balanced Random Forest (100 Trees)"),
        ("logistic_regression", "Logistic Regression Baseline", "L2-Penalized Logistic Regression with StandardScaler"),
        ("rule_baseline", "Deterministic Rule Baseline", "Quantile Domain Heuristics"),
    ]

    supervised_reports: list[dict[str, Any]] = []
    saved_artifacts: dict[str, str] = {}

    for model_key, display_name, algo_desc in supervised_candidates:
        logger.info("Training %s...", display_name)
        if model_key == "rule_baseline":
            base_model = DeterministicCardSimRuleBaseline()
            base_model.fit(X_train, y_train)
            calibrated_predictor = CalibratedCardSimPredictor(base_model, method="uncalibrated")
            calibrated_predictor.fit_calibration(X_cal, y_cal)
        else:
            base_model = build_cardsim_model(model_key, seed=42)
            base_model.fit(X_train, y_train)
            calibrated_predictor = CalibratedCardSimPredictor(base_model, method="sigmoid")
            calibrated_predictor.fit_calibration(X_cal, y_cal)

        # Threshold tuning on validation set
        val_proba = calibrated_predictor.predict_proba(X_val)[:, 1]
        best_thresh = 0.50
        best_val_f1 = -1.0
        for t in np.linspace(0.05, 0.95, 91):
            preds = (val_proba >= t).astype("int64")
            prec, rec, f1, _ = precision_recall_fscore_support(
                y_val, preds, average="binary", zero_division=0
            )
            if f1 > best_val_f1:
                best_val_f1 = float(f1)
                best_thresh = float(t)

        # Held-out Test evaluation
        t0 = time.perf_counter()
        test_proba = calibrated_predictor.predict_proba(X_test)[:, 1]
        t1 = time.perf_counter()
        latency_ms_per_1k = float(((t1 - t0) * 1000.0 / len(X_test)) * 1000.0)

        test_preds = (test_proba >= best_thresh).astype("int64")
        cm = confusion_matrix(y_test, test_preds, labels=[0, 1])
        tn, fp, fn, tp = cm.ravel()
        prec = float(tp / (tp + fp)) if (tp + fp) > 0 else 0.0
        rec = float(tp / (tp + fn)) if (tp + fn) > 0 else 0.0
        f1 = float(2 * prec * rec / (prec + rec)) if (prec + rec) > 0 else 0.0
        spec = float(tn / (tn + fp)) if (tn + fp) > 0 else 0.0
        fpr = float(fp / (fp + tn)) if (fp + tn) > 0 else 0.0

        pr_auc = float(average_precision_score(y_test, test_proba))
        try:
            roc_auc = float(roc_auc_score(y_test, test_proba))
        except Exception:
            roc_auc = None

        cal_analysis = analyze_calibration(y_test, test_proba, method_name="sigmoid")

        # Deterministic bootstrap 95% confidence intervals on held-out test split (no test-set tuning)
        rng = np.random.default_rng(42)
        n_test = len(y_test)
        boot_pr: list[float] = []
        boot_roc: list[float] = []
        boot_prec: list[float] = []
        boot_rec: list[float] = []
        for _ in range(args.bootstrap_samples):
            idx = rng.integers(0, n_test, size=n_test)
            yb = y_test[idx]
            if np.sum(yb == 1) == 0 or np.sum(yb == 0) == 0:
                continue
            pb = test_proba[idx]
            pred_b = (pb >= best_thresh).astype("int64")
            boot_pr.append(float(average_precision_score(yb, pb)))
            boot_roc.append(float(roc_auc_score(yb, pb)))
            tp_b = int(np.sum((yb == 1) & (pred_b == 1)))
            fp_b = int(np.sum((yb == 0) & (pred_b == 1)))
            fn_b = int(np.sum((yb == 1) & (pred_b == 0)))
            boot_prec.append(float(tp_b / (tp_b + fp_b)) if (tp_b + fp_b) > 0 else 0.0)
            boot_rec.append(float(tp_b / (tp_b + fn_b)) if (tp_b + fn_b) > 0 else 0.0)

        def ci95(values: list[float]) -> list[float] | None:
            if not values:
                return None
            lo, hi = np.percentile(values, [2.5, 97.5])
            return [round(float(lo), 3), round(float(hi), 3)]

        uncertainty_intervals = {
            "method": f"percentile_bootstrap_n{args.bootstrap_samples}_seed42",
            "prAuc": ci95(boot_pr),
            "rocAuc": ci95(boot_roc),
            "precision": ci95(boot_prec),
            "recall": ci95(boot_rec),
        }

        # Feature importances (model-specific; never substitute rule weights for learned models)
        from sklearn.inspection import permutation_importance

        feature_importance_list: list[dict[str, Any]] = []
        importance_method = "unknown"
        if hasattr(base_model, "feature_importances_"):
            fi = getattr(base_model, "feature_importances_")
            total = float(np.sum(fi)) or 1.0
            importance_method = "gini_importance"
            for feat_name, imp in zip(feature_cols, fi):
                feature_importance_list.append({"feature": feat_name, "importance": round(float(imp / total), 4)})
        elif hasattr(base_model, "named_steps") and "clf" in base_model.named_steps and hasattr(base_model.named_steps["clf"], "coef_"):
            clf = base_model.named_steps["clf"]
            abs_coef = np.abs(clf.coef_[0])
            total = float(np.sum(abs_coef)) or 1.0
            importance_method = "standardized_abs_coef"
            for feat_name, imp in zip(feature_cols, abs_coef):
                feature_importance_list.append({"feature": feat_name, "importance": round(float(imp / total), 4)})
        elif model_key == "rule_baseline":
            # Deterministic rule baseline uses explicit domain-weighted heuristic rules (not learned)
            importance_method = "deterministic_rule_weights"
            rule_weights = {"remote": 0.35, "amount": 0.28, "distance": 0.20, "hour": 0.12, "credit_card": 0.05}
            for feat_name in feature_cols:
                feature_importance_list.append({"feature": feat_name, "importance": rule_weights.get(feat_name, 0.1)})
        else:
            # HistGradientBoostingClassifier and other non-Gini estimators:
            # compute genuine validation-fold permutation importance (average precision)
            perm = permutation_importance(
                base_model,
                X_val,
                y_val,
                scoring="average_precision",
                n_repeats=10,
                random_state=42,
            )
            clipped = np.maximum(0.0, perm.importances_mean)
            total = float(np.sum(clipped)) or 1.0
            importance_method = "permutation_importance_val"
            for feat_name, imp in zip(feature_cols, clipped):
                feature_importance_list.append({"feature": feat_name, "importance": round(float(imp / total), 4)})

        report = {
            "key": model_key,
            "name": display_name,
            "algorithm": algo_desc,
            "version": "1.0.0",
            "isPrimary": model_key == "hist_gradient_boosting",
            "modelType": "deterministic_rule" if model_key == "rule_baseline" else "calibrated_ml",
            "featureImportanceMethod": importance_method,
            "threshold": round(best_thresh, 3),
            "sampleCount": len(X_test),
            "positiveCount": int(np.sum(y_test == 1)),
            "negativeCount": int(np.sum(y_test == 0)),
            "prAuc": round(pr_auc, 3),
            "rocAuc": round(roc_auc, 3) if roc_auc is not None else None,
            "precision": round(prec, 3),
            "recall": round(rec, 3),
            "f1Score": round(f1, 3),
            "specificity": round(spec, 3),
            "falsePositiveRate": round(fpr, 4),
            "brierScore": round(cal_analysis.brier_score, 4),
            "ece": round(cal_analysis.expected_calibration_error, 4),
            "latencyMs": round(latency_ms_per_1k, 2),
            "confusionMatrix": {"tn": int(tn), "fp": int(fp), "fn": int(fn), "tp": int(tp)},
            "uncertaintyIntervals95": uncertainty_intervals,
            "featureImportance": feature_importance_list,
        }
        supervised_reports.append(report)

        # Save model artifact
        art_path = models_dir / f"{model_key}.joblib"
        joblib.dump(calibrated_predictor, art_path)
        saved_artifacts[f"{model_key}.joblib"] = compute_sha256(art_path)
        logger.info("Saved %s (SHA-256: %s)", art_path.name, saved_artifacts[f"{model_key}.joblib"][:12])

    # 2. Train and evaluate Unsupervised Anomaly Detectors
    logger.info("Training Unsupervised Anomaly Detectors...")

    # Autoencoder trained on normal samples
    X_train_normal = X_train[y_train == 0].copy()
    ae_detector = AutoencoderAnomalyDetector(
        latent_dim=4,
        hidden_dim=16,
        learning_rate=1e-3,
        epochs=15,
        batch_size=64,
        contamination=0.03,
        random_state=42,
    )
    ae_detector.fit(X_train_normal)

    # Move network to CPU before saving to ensure seamless cross-environment loading
    if ae_detector.network is not None:
        ae_detector.network = ae_detector.network.to("cpu")

    ae_art_path = models_dir / "autoencoder.joblib"
    joblib.dump(ae_detector, ae_art_path)
    saved_artifacts["autoencoder.joblib"] = compute_sha256(ae_art_path)

    # Isolation Forest
    iso_detector = IsolationForestAnomalyDetector(n_estimators=100, contamination=0.03, random_state=42)
    iso_detector.fit(X_train)
    iso_art_path = models_dir / "isolation_forest.joblib"
    joblib.dump(iso_detector, iso_art_path)
    saved_artifacts["isolation_forest.joblib"] = compute_sha256(iso_art_path)

    # Statistical Baseline
    stat_detector = StatisticalAnomalyBaseline(top_k_features=3, threshold_quantile=0.95)
    stat_detector.fit(X_train)
    stat_art_path = models_dir / "statistical.joblib"
    joblib.dump(stat_detector, stat_art_path)
    saved_artifacts["statistical.joblib"] = compute_sha256(stat_art_path)

    # Evaluate anomaly detectors on held-out test split
    ae_rep = evaluate_anomaly_detector("autoencoder", ae_detector, X_test, y_test)
    iso_rep = evaluate_anomaly_detector("isolation_forest", iso_detector, X_test, y_test)
    stat_rep = evaluate_anomaly_detector("statistical", stat_detector, X_test, y_test)

    unsupervised_reports = [
        {
            "key": "autoencoder",
            "name": "Deep Tabular Autoencoder",
            "algorithm": "PyTorch 7-layer feedforward Autoencoder (Bottleneck latent_dim=4, GELU, BatchNorm1d)",
            "version": "1.0.0",
            "threshold": round(ae_rep.threshold, 4),
            "sampleCount": ae_rep.sample_count,
            "anomalyCount": ae_rep.anomaly_count,
            "normalCount": ae_rep.normal_count,
            "precision": round(ae_rep.precision, 3),
            "recall": round(ae_rep.recall, 3),
            "f1Score": round(ae_rep.f1_score, 3),
            "falsePositiveRate": round(ae_rep.false_positive_rate, 4),
            "prAuc": round(ae_rep.pr_auc, 3) if ae_rep.pr_auc is not None else None,
            "rocAuc": round(ae_rep.roc_auc, 3) if ae_rep.roc_auc is not None else None,
            "latencyMs": round(ae_rep.latency_ms_per_1k, 2),
            "confusionMatrix": ae_rep.confusion_matrix,
            "modelComplexity": ae_rep.model_complexity,
        },
        {
            "key": "isolation_forest",
            "name": "Isolation Forest",
            "algorithm": "Tree Partitioning Ensemble (100 estimators, 3% contamination)",
            "version": "1.0.0",
            "threshold": round(iso_rep.threshold, 4),
            "sampleCount": iso_rep.sample_count,
            "anomalyCount": iso_rep.anomaly_count,
            "normalCount": iso_rep.normal_count,
            "precision": round(iso_rep.precision, 3),
            "recall": round(iso_rep.recall, 3),
            "f1Score": round(iso_rep.f1_score, 3),
            "falsePositiveRate": round(iso_rep.false_positive_rate, 4),
            "prAuc": round(iso_rep.pr_auc, 3) if iso_rep.pr_auc is not None else None,
            "rocAuc": round(iso_rep.roc_auc, 3) if iso_rep.roc_auc is not None else None,
            "latencyMs": round(iso_rep.latency_ms_per_1k, 2),
            "confusionMatrix": iso_rep.confusion_matrix,
            "modelComplexity": iso_rep.model_complexity,
        },
        {
            "key": "statistical",
            "name": "Statistical Quantile / MAD Baseline",
            "algorithm": "Robust Median Absolute Deviation (MAD) & Top-k Z-score Bounding",
            "version": "1.0.0",
            "threshold": round(stat_rep.threshold, 4),
            "sampleCount": stat_rep.sample_count,
            "anomalyCount": stat_rep.anomaly_count,
            "normalCount": stat_rep.normal_count,
            "precision": round(stat_rep.precision, 3),
            "recall": round(stat_rep.recall, 3),
            "f1Score": round(stat_rep.f1_score, 3),
            "falsePositiveRate": round(stat_rep.false_positive_rate, 4),
            "prAuc": round(stat_rep.pr_auc, 3) if stat_rep.pr_auc is not None else None,
            "rocAuc": round(stat_rep.roc_auc, 3) if stat_rep.roc_auc is not None else None,
            "latencyMs": round(stat_rep.latency_ms_per_1k, 2),
            "confusionMatrix": stat_rep.confusion_matrix,
            "modelComplexity": stat_rep.model_complexity,
        },
    ]

    # Package unified evaluation artifact payload
    evaluation_artifacts = {
        "metadata": {
            "title": "LedgerForge Intelligence Model Evaluation Artifacts",
            "createdAtUtc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
            "environment": {
                "pythonVersion": platform.python_version(),
                "platform": platform.platform(),
                "processor": platform.processor(),
            },
            "dataset": {
                "name": "CardSim Synthetic Financial Transaction Stream",
                "generatorVersion": "cardsim-1.0.0",
                "commit": "eb8b73cf78a6f3267c219417a79b9d1e4d8c9c5e",
                "seed": config.seed,
                "nPayers": config.n_payers,
                "nDays": config.n_days,
                "totalTransactions": len(sorted_df),
                "fraudPrevalence": round(float(np.mean(sorted_df["fraud"])), 4),
            },
            "splits": {
                "trainSamples": len(X_train),
                "calibrationSamples": len(X_cal),
                "validationSamples": len(X_val),
                "testSamples": len(X_test),
                "testPrevalence": round(float(np.mean(y_test)), 4),
            },
            "artifactsSha256": saved_artifacts,
        },
        "supervisedModels": supervised_reports,
        "unsupervisedAnomalyModels": unsupervised_reports,
    }

    # Write evaluation_artifacts.json & manifest.json
    eval_json_path = out_dir / "evaluation_artifacts.json"
    eval_json_path.write_text(json.dumps(evaluation_artifacts, indent=2), encoding="utf-8")
    logger.info("Wrote %s", eval_json_path)

    manifest_json_path = out_dir / "manifest.json"
    manifest_payload = {
        "manifest_version": "ledgerforge-intelligence-artifacts-v1",
        "created_at_utc": evaluation_artifacts["metadata"]["createdAtUtc"],
        "artifacts_sha256": saved_artifacts,
    }
    manifest_json_path.write_text(json.dumps(manifest_payload, indent=2), encoding="utf-8")
    logger.info("Wrote %s", manifest_json_path)

    # Write to frontend data folder for zero-dependency static loading
    frontend_json_path = frontend_dir / "evaluationArtifacts.json"
    frontend_json_path.write_text(json.dumps(evaluation_artifacts, indent=2), encoding="utf-8")
    logger.info("Synchronized frontend bundle: %s", frontend_json_path)

    logger.info("Training and evaluation artifact export completed successfully.")


if __name__ == "__main__":
    main()
