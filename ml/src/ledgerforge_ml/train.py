"""Reproducible model training pipeline and CLI for LedgerForge PaySim fraud detection.

CLI usage:
    python -m ledgerforge_ml.train --data <path> --output <directory> [--seed 42]
"""

from __future__ import annotations

import argparse
from dataclasses import asdict, dataclass
import hashlib
import json
from pathlib import Path
import platform
import random
import sys
from typing import Any

import joblib
import numpy as np
import pandas as pd
import pydantic
import scipy
import sklearn
from sklearn.base import BaseEstimator
from sklearn.ensemble import HistGradientBoostingClassifier, RandomForestClassifier
from sklearn.linear_model import LogisticRegression
from sklearn.pipeline import Pipeline

from ledgerforge_ml.data import VALID_PAYSIM_TYPES, load_paysim_csv
from ledgerforge_ml.evaluate import (
    DEFAULT_THRESHOLD_VERSION,
    EvaluationMetrics,
    ThresholdPolicy,
    evaluate_model_predictions,
    select_threshold_on_validation,
)
from ledgerforge_ml.features import (
    FEATURE_SCHEMA_VERSION,
    MODEL_ARTIFACT_FORMAT_VERSION,
    PERMITTED_PREAUTH_COLUMNS,
    DeterministicRuleBaselineClassifier,
    build_feature_pipeline,
    select_preauth_columns,
)
from ledgerforge_ml.splits import SplitManifest, chronological_train_val_test_split

DEFAULT_MODEL_NAMES: tuple[str, ...] = (
    "rule_baseline",
    "logistic_regression",
    "random_forest",
)

SUPPORTED_MODEL_FAMILIES: tuple[str, ...] = (
    "rule_baseline",
    "logistic_regression",
    "random_forest",
    "hist_gradient_boosting",
)

SYNTHETIC_DATASET_DISCLAIMER: str = (
    "Evaluated on PaySim synthetic mobile-money simulation data. "
    "Reported metrics demonstrate leakage-safe pipeline mechanics and chronological "
    "evaluation only and must not be claimed as real-world production fraud-detection performance."
)


@dataclass(frozen=True)
class TrainingConfig:
    """Configuration for a reproducible PaySim training run."""

    data_path: str
    output_dir: str
    seed: int = 42
    train_ratio: float = 0.70
    val_ratio: float = 0.15
    test_ratio: float = 0.15
    models: tuple[str, ...] = DEFAULT_MODEL_NAMES
    primary_model: str = "random_forest"
    threshold_strategy: str = "validation_max_f1"
    max_fpr: float = 0.05
    strict_csv_validation: bool = True
    max_rows: int | None = None
    include_dest_balance: bool = True

    def to_dict(self) -> dict[str, Any]:
        d = asdict(self)
        d["models"] = list(self.models)
        return d


@dataclass(frozen=True)
class ModelRunBundle:
    """Trained estimator, validation threshold policy, and split metrics for a single model family."""

    model_name: str
    threshold_policy: ThresholdPolicy
    train_metrics: EvaluationMetrics
    validation_metrics: EvaluationMetrics
    test_metrics: EvaluationMetrics

    def to_dict(self) -> dict[str, Any]:
        return {
            "model_name": self.model_name,
            "threshold_policy": self.threshold_policy.to_dict(),
            "splits": {
                "train": self.train_metrics.to_dict(),
                "validation": self.validation_metrics.to_dict(),
                "test": self.test_metrics.to_dict(),
            },
        }


@dataclass(frozen=True)
class TrainingRunResult:
    """Complete output of a reproducible training run."""

    model_version: str
    feature_schema_version: str
    threshold_version: str
    primary_model_name: str
    selected_threshold: float
    review_threshold: float
    input_dataset_sha256: str
    artifact_sha256: str
    artifact_path: str
    manifest_path: str
    metrics_path: str
    split_manifest: SplitManifest
    model_results: dict[str, ModelRunBundle]


def get_dependency_versions() -> dict[str, str]:
    """Capture runtime Python and ML library versions for reproducibility manifests."""
    return {
        "python": platform.python_version(),
        "platform": platform.platform(),
        "numpy": np.__version__,
        "pandas": pd.__version__,
        "scikit-learn": sklearn.__version__,
        "scipy": scipy.__version__,
        "joblib": joblib.__version__,
        "pydantic": pydantic.__version__,
    }


def _build_model_estimator(
    model_name: str,
    *,
    seed: int,
    include_dest_balance: bool,
) -> BaseEstimator:
    if model_name == "rule_baseline":
        return Pipeline(
            steps=[
                ("classifier", DeterministicRuleBaselineClassifier(high_amount_quantile=0.90, include_dest_balance=include_dest_balance)),
            ]
        )
    if model_name == "logistic_regression":
        return Pipeline(
            steps=[
                (
                    "features",
                    build_feature_pipeline(
                        reject_forbidden_columns=True,
                        include_dest_balance=include_dest_balance,
                        scale_numeric=True,
                    ),
                ),
                (
                    "classifier",
                    LogisticRegression(
                        class_weight="balanced",
                        C=1.0,
                        max_iter=1000,
                        solver="lbfgs",
                        random_state=seed,
                    ),
                ),
            ]
        )
    if model_name == "random_forest":
        return Pipeline(
            steps=[
                (
                    "features",
                    build_feature_pipeline(
                        reject_forbidden_columns=True,
                        include_dest_balance=include_dest_balance,
                        scale_numeric=False,
                    ),
                ),
                (
                    "classifier",
                    RandomForestClassifier(
                        n_estimators=100,
                        max_depth=8,
                        min_samples_leaf=2,
                        class_weight="balanced_subsample",
                        random_state=seed,
                        n_jobs=1,
                    ),
                ),
            ]
        )
    if model_name == "hist_gradient_boosting":
        return Pipeline(
            steps=[
                (
                    "features",
                    build_feature_pipeline(
                        reject_forbidden_columns=True,
                        include_dest_balance=include_dest_balance,
                        scale_numeric=False,
                    ),
                ),
                (
                    "classifier",
                    HistGradientBoostingClassifier(
                        max_iter=100,
                        early_stopping=False,
                        max_depth=6,
                        min_samples_leaf=5,
                        class_weight="balanced",
                        random_state=seed,
                    ),
                ),
            ]
        )
    raise ValueError(
        f"Unsupported model '{model_name}'. Expected one of {list(SUPPORTED_MODEL_FAMILIES)}."
    )


def _compute_deterministic_model_version(
    *,
    dataset_sha256: str,
    config: TrainingConfig,
    primary_model_name: str,
) -> str:
    payload = json.dumps(
        {
            "dataset_sha256": dataset_sha256,
            "seed": config.seed,
            "train_ratio": config.train_ratio,
            "val_ratio": config.val_ratio,
            "test_ratio": config.test_ratio,
            "primary_model": primary_model_name,
            "threshold_strategy": config.threshold_strategy,
            "feature_schema_version": FEATURE_SCHEMA_VERSION,
            "include_dest_balance": config.include_dest_balance,
            "max_rows": config.max_rows,
            "max_fpr": config.max_fpr,
            "strict_csv_validation": config.strict_csv_validation,
            "dependencies": get_dependency_versions(),
            "implementation_sha256": hashlib.sha256(b"".join(
                p.read_bytes() for p in sorted(Path(__file__).parent.glob("*.py"))
            )).hexdigest(),
        },
        sort_keys=True,
    )
    digest8 = hashlib.sha256(payload.encode("utf-8")).hexdigest()[:8].lower()
    return f"lf-paysim-fraud-v1.0.0+{digest8}"


def _compute_file_sha256(path: Path) -> str:
    hasher = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(64 * 1024), b""):
            hasher.update(chunk)
    return hasher.hexdigest().lower()


def run_training_pipeline(config: TrainingConfig) -> TrainingRunResult:
    """Execute the end-to-end leakage-safe PaySim fraud detection training pipeline."""
    if not config.models:
        raise ValueError("At least one model must be specified in config.models.")
    for m in config.models:
        if m not in SUPPORTED_MODEL_FAMILIES:
            raise ValueError(
                f"Unknown model family '{m}'. Supported: {list(SUPPORTED_MODEL_FAMILIES)}"
            )
    if config.primary_model not in config.models:
        raise ValueError(
            f"primary_model '{config.primary_model}' must be included in config.models {list(config.models)}."
        )

    # 1. Seed RNGs deterministically
    random.seed(config.seed)
    np.random.seed(config.seed)

    # 2. Load and validate PaySim CSV
    load_result = load_paysim_csv(
        config.data_path,
        strict=config.strict_csv_validation,
        max_rows=config.max_rows,
    )

    # 3. Chronological split along `step`
    split_result = chronological_train_val_test_split(
        load_result.dataframe,
        train_ratio=config.train_ratio,
        val_ratio=config.val_ratio,
        test_ratio=config.test_ratio,
        require_both_classes_per_split=True,
    )

    # 4. Construct strictly pre-authorization feature matrices X and target vectors y
    X_train = select_preauth_columns(split_result.train_df)
    y_train = split_result.train_df["isFraud"].to_numpy(dtype="int64")

    X_val = select_preauth_columns(split_result.val_df)
    y_val = split_result.val_df["isFraud"].to_numpy(dtype="int64")

    X_test = select_preauth_columns(split_result.test_df)
    y_test = split_result.test_df["isFraud"].to_numpy(dtype="int64")

    output_dir = Path(config.output_dir)
    output_dir.mkdir(parents=True, exist_ok=True)
    models_subdir = output_dir / "models"
    models_subdir.mkdir(parents=True, exist_ok=True)

    trained_estimators: dict[str, BaseEstimator] = {}
    model_results: dict[str, ModelRunBundle] = {}

    for model_name in config.models:
        random.seed(config.seed)
        np.random.seed(config.seed)

        estimator = _build_model_estimator(
            model_name,
            seed=config.seed,
            include_dest_balance=config.include_dest_balance,
        )
        # Fit exclusively on training split
        estimator.fit(X_train, y_train)

        train_proba = estimator.predict_proba(X_train)[:, 1]
        val_proba = estimator.predict_proba(X_val)[:, 1]
        test_proba = estimator.predict_proba(X_test)[:, 1]

        # Select decision threshold strictly on validation split
        threshold_policy = select_threshold_on_validation(
            y_val,
            val_proba,
            strategy=config.threshold_strategy,
            max_fpr=config.max_fpr,
            threshold_version=DEFAULT_THRESHOLD_VERSION,
        )

        # Evaluate train, validation, and test using validation-selected threshold
        train_metrics = evaluate_model_predictions(
            y_train,
            train_proba,
            threshold=threshold_policy.selected_threshold,
            split_name="train",
            model_name=model_name,
        )
        val_metrics = evaluate_model_predictions(
            y_val,
            val_proba,
            threshold=threshold_policy.selected_threshold,
            split_name="validation",
            model_name=model_name,
        )
        test_metrics = evaluate_model_predictions(
            y_test,
            test_proba,
            threshold=threshold_policy.selected_threshold,
            split_name="test",
            model_name=model_name,
        )

        trained_estimators[model_name] = estimator
        model_results[model_name] = ModelRunBundle(
            model_name=model_name,
            threshold_policy=threshold_policy,
            train_metrics=train_metrics,
            validation_metrics=val_metrics,
            test_metrics=test_metrics,
        )

    primary_bundle = model_results[config.primary_model]
    primary_estimator = trained_estimators[config.primary_model]

    model_version = _compute_deterministic_model_version(
        dataset_sha256=load_result.dataset_sha256,
        config=config,
        primary_model_name=config.primary_model,
    )

    # Save each candidate model and the primary model bundle
    for name, est in trained_estimators.items():
        bundle = model_results[name]
        candidate_payload = {
            "artifact_format_version": MODEL_ARTIFACT_FORMAT_VERSION,
            "model_version": f"{model_version}-{name}",
            "model_family": name,
            "feature_schema_version": FEATURE_SCHEMA_VERSION,
            "permitted_preauth_columns": list(PERMITTED_PREAUTH_COLUMNS),
            "supported_transaction_types": list(VALID_PAYSIM_TYPES),
            "threshold_policy": bundle.threshold_policy.to_dict(),
            "seed": config.seed,
            "input_dataset_sha256": load_result.dataset_sha256,
            "pipeline": est,
        }
        joblib.dump(candidate_payload, models_subdir / f"{name}.joblib", compress=3)

    primary_artifact_payload = {
        "artifact_format_version": MODEL_ARTIFACT_FORMAT_VERSION,
        "model_version": model_version,
        "model_family": config.primary_model,
        "feature_schema_version": FEATURE_SCHEMA_VERSION,
        "permitted_preauth_columns": list(PERMITTED_PREAUTH_COLUMNS),
        "supported_transaction_types": list(VALID_PAYSIM_TYPES),
        "threshold_policy": primary_bundle.threshold_policy.to_dict(),
        "seed": config.seed,
        "input_dataset_sha256": load_result.dataset_sha256,
        "pipeline": primary_estimator,
    }

    primary_artifact_path = output_dir / "model.joblib"
    joblib.dump(primary_artifact_payload, primary_artifact_path, compress=3)
    artifact_sha256 = _compute_file_sha256(primary_artifact_path)

    # Build comparison summary across models on validation and test
    comparison_summary = {
        name: {
            "selected_threshold": bundle.threshold_policy.selected_threshold,
            "validation_average_precision": round(bundle.validation_metrics.average_precision, 6),
            "validation_f1": round(bundle.validation_metrics.f1_score, 6),
            "validation_precision": round(bundle.validation_metrics.precision, 6),
            "validation_recall": round(bundle.validation_metrics.recall, 6),
            "validation_fpr": round(bundle.validation_metrics.false_positive_rate, 6),
            "test_average_precision": round(bundle.test_metrics.average_precision, 6),
            "test_f1": round(bundle.test_metrics.f1_score, 6),
            "test_precision": round(bundle.test_metrics.precision, 6),
            "test_recall": round(bundle.test_metrics.recall, 6),
            "test_fpr": round(bundle.test_metrics.false_positive_rate, 6),
            "test_brier_score": bundle.test_metrics.calibration["brier_score"],
            "test_ece": bundle.test_metrics.calibration["expected_calibration_error"],
            "test_alert_count": bundle.test_metrics.alert_volume["alert_count"],
            "test_alert_rate": round(float(bundle.test_metrics.alert_volume["alert_rate"]), 6),
        }
        for name, bundle in model_results.items()
    }

    metrics_payload = {
        "model_version": model_version,
        "primary_model_name": config.primary_model,
        "feature_schema_version": FEATURE_SCHEMA_VERSION,
        "threshold_version": primary_bundle.threshold_policy.threshold_version,
        "disclaimer": SYNTHETIC_DATASET_DISCLAIMER,
        "dataset_summary": load_result.summary_dict(),
        "split_manifest": split_result.manifest.to_dict(),
        "model_comparison_summary": comparison_summary,
        "models": {name: bundle.to_dict() for name, bundle in model_results.items()},
    }

    metrics_path = output_dir / "metrics.json"
    metrics_path.write_text(json.dumps(metrics_payload, indent=2, sort_keys=True) + "\n", encoding="utf-8")

    manifest_payload = {
        "artifact_format_version": MODEL_ARTIFACT_FORMAT_VERSION,
        "model_version": model_version,
        "primary_model_name": config.primary_model,
        "feature_schema_version": FEATURE_SCHEMA_VERSION,
        "permitted_preauth_columns": list(PERMITTED_PREAUTH_COLUMNS),
        "supported_transaction_types": list(VALID_PAYSIM_TYPES),
        "threshold_version": primary_bundle.threshold_policy.threshold_version,
        "selected_threshold": primary_bundle.threshold_policy.selected_threshold,
        "review_threshold": primary_bundle.threshold_policy.review_threshold,
        "threshold_policy": primary_bundle.threshold_policy.to_dict(),
        "seed": config.seed,
        "input_dataset_sha256": load_result.dataset_sha256,
        "artifact_file": "model.joblib",
        "artifact_sha256": artifact_sha256,
        "metrics_file": "metrics.json",
        "training_config": {
            "seed": config.seed,
            "train_ratio": config.train_ratio,
            "val_ratio": config.val_ratio,
            "test_ratio": config.test_ratio,
            "models": list(config.models),
            "primary_model": config.primary_model,
            "threshold_strategy": config.threshold_strategy,
            "max_fpr": config.max_fpr,
            "strict_csv_validation": config.strict_csv_validation,
            "max_rows": config.max_rows,
            "include_dest_balance": config.include_dest_balance,
        },
        "dependencies": get_dependency_versions(),
        "split_manifest": split_result.manifest.to_dict(),
        "disclaimer": SYNTHETIC_DATASET_DISCLAIMER,
    }

    manifest_path = output_dir / "manifest.json"
    manifest_path.write_text(json.dumps(manifest_payload, indent=2, sort_keys=True) + "\n", encoding="utf-8")

    return TrainingRunResult(
        model_version=model_version,
        feature_schema_version=FEATURE_SCHEMA_VERSION,
        threshold_version=primary_bundle.threshold_policy.threshold_version,
        primary_model_name=config.primary_model,
        selected_threshold=primary_bundle.threshold_policy.selected_threshold,
        review_threshold=primary_bundle.threshold_policy.review_threshold,
        input_dataset_sha256=load_result.dataset_sha256,
        artifact_sha256=artifact_sha256,
        artifact_path=str(primary_artifact_path.resolve()),
        manifest_path=str(manifest_path.resolve()),
        metrics_path=str(metrics_path.resolve()),
        split_manifest=split_result.manifest,
        model_results=model_results,
    )


def build_arg_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="python -m ledgerforge_ml.train",
        description="Train and evaluate reproducible PaySim fraud detection baselines for LedgerForge.",
    )
    parser.add_argument(
        "--data",
        required=True,
        help="Path to the input PaySim CSV dataset.",
    )
    parser.add_argument(
        "--output",
        required=True,
        help="Output directory for model artifact, manifest.json, and metrics.json.",
    )
    parser.add_argument(
        "--seed",
        type=int,
        default=42,
        help="Deterministic random seed (default: 42).",
    )
    parser.add_argument(
        "--primary-model",
        default="random_forest",
        choices=list(SUPPORTED_MODEL_FAMILIES),
        help="Model family to export as primary model.joblib (default: random_forest).",
    )
    parser.add_argument(
        "--models",
        nargs="+",
        default=list(DEFAULT_MODEL_NAMES),
        choices=list(SUPPORTED_MODEL_FAMILIES),
        help="Model families to train and compare.",
    )
    parser.add_argument(
        "--threshold-strategy",
        default="validation_max_f1",
        choices=["validation_max_f1", "validation_fpr_constrained_recall"],
        help="Validation threshold selection strategy (default: validation_max_f1).",
    )
    parser.add_argument(
        "--max-rows",
        type=int,
        default=None,
        help="Optional maximum number of CSV rows to ingest.",
    )
    parser.add_argument(
        "--no-dest-balance",
        action="store_true",
        help="Zero out destination pre-transaction balance features (for external rail simulation).",
    )
    return parser


def main(argv: list[str] | None = None) -> int:
    parser = build_arg_parser()
    args = parser.parse_args(argv)

    models_list = list(dict.fromkeys(args.models))
    if args.primary_model not in models_list:
        models_list.append(args.primary_model)

    config = TrainingConfig(
        data_path=args.data,
        output_dir=args.output,
        seed=args.seed,
        models=tuple(models_list),
        primary_model=args.primary_model,
        threshold_strategy=args.threshold_strategy,
        max_rows=args.max_rows,
        include_dest_balance=not args.no_dest_balance,
    )

    result = run_training_pipeline(config)

    summary = {
        "status": "completed",
        "model_version": result.model_version,
        "primary_model_name": result.primary_model_name,
        "feature_schema_version": result.feature_schema_version,
        "threshold_version": result.threshold_version,
        "selected_threshold": result.selected_threshold,
        "input_dataset_sha256": result.input_dataset_sha256,
        "artifact_sha256": result.artifact_sha256,
        "artifact_path": result.artifact_path,
        "metrics_path": result.metrics_path,
        "manifest_path": result.manifest_path,
    }
    print(json.dumps(summary, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
