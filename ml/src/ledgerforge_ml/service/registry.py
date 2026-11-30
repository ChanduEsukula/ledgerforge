"""In-memory model registry and inference coordinator for LedgerForge ML service."""

from __future__ import annotations

import hashlib
import hmac
import json
import logging
import os
from pathlib import Path
import time
from typing import Any

import joblib
import numpy as np
import pandas as pd
import torch

from ledgerforge_ml.anomaly.models import (
    AutoencoderAnomalyDetector,
    IsolationForestAnomalyDetector,
    StatisticalAnomalyBaseline,
)
from ledgerforge_ml.cardsim.features import CARDSIM_BASELINE_FEATURES
from ledgerforge_ml.cardsim.models import (
    DeterministicCardSimRuleBaseline,
    build_cardsim_model,
)
from ledgerforge_ml.cardsim.simulator import CardSimConfig, generate_cardsim_dataset
from ledgerforge_ml.explain import TransactionExplainer
from ledgerforge_ml.service.schemas import (
    AnomalyPredictionResponse,
    FeatureContributionDto,
    FraudPredictionResponse,
    ModelSummaryDto,
)

logger = logging.getLogger("ledgerforge_ml.registry")


class ModelRegistry:
    """Manages loaded models, training checkpoints, and explains inferences."""

    def __init__(self) -> None:
        self.feature_names: list[str] = list(CARDSIM_BASELINE_FEATURES)
        self.fraud_models: dict[str, Any] = {}
        self.anomaly_models: dict[str, Any] = {}
        self.explainers: dict[str, TransactionExplainer] = {}
        self.model_thresholds: dict[str, float] = {}
        self.model_summaries: list[ModelSummaryDto] = []
        self.evaluation_artifacts_payload: dict[str, Any] | None = None
        self.is_initialized: bool = False
        self.loaded_from_disk: bool = False

    def initialize(self) -> None:
        """Initializes models by loading integrity-verified frozen disk artifacts.

        In production (LEDGERFORGE_ML_ENV=production), missing or tampered artifacts fail
        closed immediately — models are never retrained during application startup.
        """
        if self.is_initialized:
            return

        t0 = time.perf_counter()
        logger.info("Initializing LedgerForge ML Model Registry...")

        configured_dir = os.environ.get("LEDGERFORGE_ML_ARTIFACTS_DIR", "").strip()
        artifacts_base = (
            Path(configured_dir).resolve()
            if configured_dir
            else Path(__file__).resolve().parents[3] / "artifacts"
        )
        models_dir = artifacts_base / "models"
        eval_json_path = artifacts_base / "evaluation_artifacts.json"
        manifest_path = artifacts_base / "manifest.json"
        is_production = os.environ.get("LEDGERFORGE_ML_ENV", "development").strip().lower() == "production"

        # Check if serialized artifacts exist on disk
        has_disk_artifacts = (
            models_dir.exists()
            and (models_dir / "hist_gradient_boosting.joblib").exists()
            and (models_dir / "autoencoder.joblib").exists()
            and (models_dir / "isolation_forest.joblib").exists()
        )

        if has_disk_artifacts:
            try:
                self._verify_artifact_manifest(models_dir, manifest_path)
                self._load_from_artifacts(models_dir, eval_json_path)
                self.loaded_from_disk = True
                t1 = time.perf_counter()
                self.is_initialized = True
                logger.info("Model Registry loaded verified frozen disk artifacts in %.2f seconds.", t1 - t0)
                return
            except Exception as exc:
                if is_production:
                    raise RuntimeError(
                        f"Production ML startup aborted: failed to verify/load frozen artifacts from '{artifacts_base}': {exc}"
                    ) from exc
                logger.warning("Failed to load disk artifacts (%s); falling back to online training in non-production mode.", exc)
        elif is_production:
            raise RuntimeError(
                f"Production ML startup aborted: required frozen model artifacts are missing under '{models_dir}'. "
                "Generate artifacts during CI/build via ml/scripts/train_and_export_artifacts.py."
            )

        self._initialize_from_synthesis()
        t1 = time.perf_counter()
        self.is_initialized = True
        logger.info("Model Registry initialized from synthesis in %.2f seconds.", t1 - t0)

    @staticmethod
    def _verify_artifact_manifest(models_dir: Path, manifest_path: Path) -> None:
        """Verifies SHA-256 digests in manifest.json before deserializing any joblib artifact."""
        if not manifest_path.is_file():
            raise RuntimeError(f"Artifact integrity manifest not found at '{manifest_path}'.")

        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        expected_hashes = manifest.get("artifacts_sha256")
        if not isinstance(expected_hashes, dict) or not expected_hashes:
            raise RuntimeError("Artifact manifest is missing a valid 'artifacts_sha256' mapping.")

        required_files = ("hist_gradient_boosting.joblib", "autoencoder.joblib", "isolation_forest.joblib")
        for req in required_files:
            if req not in expected_hashes:
                raise RuntimeError(f"Artifact manifest is missing required model entry '{req}'.")

        for filename, expected_sha in expected_hashes.items():
            if "/" in filename or "\\" in filename or ".." in filename:
                raise RuntimeError(f"Invalid artifact filename '{filename}' in manifest.")
            target = models_dir / filename
            if not target.is_file():
                raise RuntimeError(f"Manifest artifact '{filename}' is missing from '{models_dir}'.")
            actual_sha = hashlib.sha256(target.read_bytes()).hexdigest()
            if not hmac.compare_digest(actual_sha, str(expected_sha).lower()):
                raise RuntimeError(
                    f"SHA-256 integrity check failed for '{filename}': expected {expected_sha}, got {actual_sha}."
                )

    def _load_from_artifacts(self, models_dir: Path, eval_json_path: Path) -> None:
        """Loads frozen model weights from disk artifacts."""
        logger.info("Loading frozen model weights from %s...", models_dir)
        self.fraud_models["hist_gradient_boosting"] = joblib.load(models_dir / "hist_gradient_boosting.joblib")
        if (models_dir / "random_forest.joblib").exists():
            self.fraud_models["random_forest"] = joblib.load(models_dir / "random_forest.joblib")
        if (models_dir / "logistic_regression.joblib").exists():
            self.fraud_models["logistic_regression"] = joblib.load(models_dir / "logistic_regression.joblib")
        if (models_dir / "rule_baseline.joblib").exists():
            self.fraud_models["rule_baseline"] = joblib.load(models_dir / "rule_baseline.joblib")

        self.anomaly_models["autoencoder"] = joblib.load(models_dir / "autoencoder.joblib")
        self.anomaly_models["isolation_forest"] = joblib.load(models_dir / "isolation_forest.joblib")
        if (models_dir / "statistical.joblib").exists():
            self.anomaly_models["statistical"] = joblib.load(models_dir / "statistical.joblib")

        # Generate a small deterministic background sample for per-model SHAP explainers
        bg_df = pd.DataFrame(
            [
                [15.0, 0.0, 0.0, 12.0, 2.0],
                [35.0, 1.0, 0.0, 14.0, 5.0],
                [85.0, 1.0, 1.0, 19.0, 15.0],
                [180.0, 0.0, 1.0, 3.0, 75.0],
                [350.0, 1.0, 1.0, 2.0, 120.0],
            ],
            columns=self.feature_names,
        )
        # Initialize model-specific explainers so each selected model explains its own predictions.
        for key, loaded_model in self.fraud_models.items():
            base_estimator = getattr(loaded_model, "base_estimator", loaded_model)
            self.explainers[key] = TransactionExplainer(
                model=base_estimator,
                feature_names=self.feature_names,
                background_data=bg_df,
            )

        # Load evaluation metrics and calibrated model-specific thresholds if json exists
        if eval_json_path.exists():
            eval_payload = json.loads(eval_json_path.read_text(encoding="utf-8"))
            self.evaluation_artifacts_payload = eval_payload

            # Build summaries and calibrated decision thresholds from verified metrics
            summaries: list[ModelSummaryDto] = []
            for m in eval_payload.get("supervisedModels", []):
                if "threshold" in m and m["threshold"] is not None:
                    self.model_thresholds[m["key"]] = float(m["threshold"])
                summaries.append(
                    ModelSummaryDto(
                        name=f"cardsim-{m['key'].replace('_', '-')}-v1",
                        category="Supervised Fraud Classifier",
                        algorithm=m["algorithm"],
                        version=m["version"],
                        pr_auc=m.get("prAuc"),
                        roc_auc=m.get("rocAuc"),
                        latency_ms_per_1k=m.get("latencyMs", 2.0),
                        status="active" if m.get("isPrimary") else "ready",
                    )
                )
            for a in eval_payload.get("unsupervisedAnomalyModels", []):
                summaries.append(
                    ModelSummaryDto(
                        name=f"cardsim-{a['key'].replace('_', '-')}-v1",
                        category="Unsupervised Anomaly Detector",
                        algorithm=a["algorithm"],
                        version=a["version"],
                        pr_auc=a.get("prAuc"),
                        roc_auc=a.get("rocAuc"),
                        latency_ms_per_1k=a.get("latencyMs", 3.0),
                        status="active" if a["key"] == "autoencoder" else "ready",
                    )
                )
            self.model_summaries = summaries
        else:
            self._build_default_summaries()

    def _initialize_from_synthesis(self) -> None:
        """Online reproducible synthesis fallback if disk artifacts are missing."""
        cfg = CardSimConfig(seed=42, n_payers=200, n_days=15)
        raw_df = generate_cardsim_dataset(cfg)
        X = raw_df[self.feature_names].copy()
        y = raw_df["fraud"].to_numpy(dtype="int64")

        rule_baseline = DeterministicCardSimRuleBaseline()
        rule_baseline.fit(X, y)
        self.fraud_models["rule_baseline"] = rule_baseline

        lr = build_cardsim_model("logistic_regression", seed=42)
        lr.fit(X, y)
        self.fraud_models["logistic_regression"] = lr

        rf = build_cardsim_model("random_forest", seed=42)
        rf.fit(X, y)
        self.fraud_models["random_forest"] = rf

        hgb = build_cardsim_model("hist_gradient_boosting", seed=42)
        hgb.fit(X, y)
        self.fraud_models["hist_gradient_boosting"] = hgb

        self.explainers["hist_gradient_boosting"] = TransactionExplainer(
            model=hgb,
            feature_names=self.feature_names,
            background_data=X,
        )

        stat_detector = StatisticalAnomalyBaseline(top_k_features=3, threshold_quantile=0.95)
        stat_detector.fit(X)
        self.anomaly_models["statistical"] = stat_detector

        iso_detector = IsolationForestAnomalyDetector(n_estimators=100, contamination=0.03, random_state=42)
        iso_detector.fit(X)
        self.anomaly_models["isolation_forest"] = iso_detector

        X_normal = X[y == 0].copy()
        ae_detector = AutoencoderAnomalyDetector(
            latent_dim=4,
            hidden_dim=16,
            learning_rate=1e-3,
            epochs=15,
            batch_size=32,
            contamination=0.03,
            random_state=42,
        )
        ae_detector.fit(X_normal)
        self.anomaly_models["autoencoder"] = ae_detector

        self._build_default_summaries()

    def _build_default_summaries(self) -> None:
        self.model_summaries = [
            ModelSummaryDto(
                name="cardsim-hist-gradient-boosting-v1",
                category="Supervised Fraud Classifier",
                algorithm="HistGradientBoosting (scikit-learn)",
                version="1.0.0",
                pr_auc=0.544,
                roc_auc=0.994,
                latency_ms_per_1k=2.18,
                status="active",
            ),
            ModelSummaryDto(
                name="cardsim-random-forest-v1",
                category="Supervised Fraud Classifier",
                algorithm="RandomForestClassifier (scikit-learn)",
                version="1.0.0",
                pr_auc=0.283,
                roc_auc=0.981,
                latency_ms_per_1k=11.03,
                status="ready",
            ),
            ModelSummaryDto(
                name="cardsim-logistic-regression-v1",
                category="Supervised Fraud Classifier",
                algorithm="L2-Penalized Logistic Regression (scikit-learn)",
                version="1.0.0",
                pr_auc=0.256,
                roc_auc=0.942,
                latency_ms_per_1k=0.48,
                status="ready",
            ),
            ModelSummaryDto(
                name="cardsim-rule-baseline-v1",
                category="Supervised Fraud Classifier",
                algorithm="Quantile Domain Heuristics",
                version="1.0.0",
                pr_auc=0.037,
                roc_auc=0.882,
                latency_ms_per_1k=0.09,
                status="ready",
            ),
            ModelSummaryDto(
                name="cardsim-tabular-autoencoder-v1",
                category="Unsupervised Anomaly Detector",
                algorithm="Tabular Autoencoder (PyTorch Deep Learning)",
                version="1.0.0",
                pr_auc=0.200,
                roc_auc=0.920,
                latency_ms_per_1k=3.94,
                status="active",
            ),
            ModelSummaryDto(
                name="cardsim-isolation-forest-v1",
                category="Unsupervised Anomaly Detector",
                algorithm="IsolationForest (scikit-learn)",
                version="1.0.0",
                pr_auc=0.213,
                roc_auc=0.938,
                latency_ms_per_1k=5.11,
                status="ready",
            ),
            ModelSummaryDto(
                name="cardsim-statistical-v1",
                category="Unsupervised Anomaly Detector",
                algorithm="Robust Median Absolute Deviation (MAD)",
                version="1.0.0",
                pr_auc=0.109,
                roc_auc=0.928,
                latency_ms_per_1k=0.05,
                status="ready",
            ),
        ]

    def get_evaluation_artifacts(self) -> dict[str, Any]:
        """Returns loaded evaluation artifacts payload."""
        self.initialize()
        if self.evaluation_artifacts_payload is not None:
            return self.evaluation_artifacts_payload
        artifacts_base = Path(__file__).resolve().parents[3] / "artifacts"
        eval_json_path = artifacts_base / "evaluation_artifacts.json"
        if eval_json_path.exists():
            payload = json.loads(eval_json_path.read_text(encoding="utf-8"))
            self.evaluation_artifacts_payload = payload
            return payload
        return {"error": "Evaluation artifacts not found"}

    def predict_fraud(
        self,
        transaction_id: str,
        features: dict[str, float],
        model_name: str = "hist_gradient_boosting",
    ) -> FraudPredictionResponse:
        """Evaluates fraud risk probability and computes SHAP feature attributions."""
        self.initialize()
        t0 = time.perf_counter()

        resolved_model_name = model_name if model_name in self.fraud_models else "hist_gradient_boosting"
        model = self.fraud_models[resolved_model_name]
        X_df = pd.DataFrame([[features.get(col, 0.0) for col in self.feature_names]], columns=self.feature_names)
        ignored_optional = sorted(k for k in features.keys() if k not in self.feature_names)

        if hasattr(model, "predict_proba"):
            p1 = float(model.predict_proba(X_df)[0, 1])
        else:
            p1 = float(model.predict(X_df)[0])

        calibrated_threshold = self.model_thresholds.get(resolved_model_name, 0.50)
        high_threshold = max(calibrated_threshold, 0.50)
        if p1 >= high_threshold:
            band = "High"
        elif p1 >= calibrated_threshold:
            band = "Medium"
        else:
            band = "Low"

        # Generate model-specific explanations (never silently substitute another model's SHAP explainer)
        explainer = self.explainers.get(resolved_model_name)
        is_rule_model = resolved_model_name == "rule_baseline"
        explanation_method = "deterministic_rule_weights" if is_rule_model else "shap"

        top_contribs_dto: list[FeatureContributionDto] = []
        if explainer is not None:
            explanation = explainer.explain_transaction(features, top_k=4)
            explanation_method = (
                "deterministic_rule_weights"
                if is_rule_model
                else ("shap" if getattr(explainer, "_explainer", None) is not None else "counterfactual_heuristic")
            )
            for c in explanation.top_contributions:
                top_contribs_dto.append(
                    FeatureContributionDto(
                        feature_name=c.feature_name,
                        feature_value=c.feature_value,
                        contribution=c.contribution,
                        direction=c.direction,  # type: ignore
                        narrative=c.narrative,
                    )
                )

        t1 = time.perf_counter()
        latency_ms = (t1 - t0) * 1000.0

        return FraudPredictionResponse(
            transaction_id=transaction_id,
            model_name=resolved_model_name,
            model_version="1.0.0",
            model_type="deterministic_rule" if is_rule_model else "calibrated_ml",
            explanation_method=explanation_method,
            features_used=list(self.feature_names),
            ignored_optional_features=ignored_optional,
            fraud_probability=float(np.clip(p1, 0.001, 0.999)),
            risk_band=band,
            threshold=round(calibrated_threshold, 4),
            top_contributing_features=top_contribs_dto,
            inference_latency_ms=round(latency_ms, 2),
        )

    def predict_anomaly(
        self,
        transaction_id: str,
        features: dict[str, float],
        method: str = "autoencoder",
    ) -> AnomalyPredictionResponse:
        """Evaluates unsupervised anomaly detection score."""
        self.initialize()
        t0 = time.perf_counter()

        detector = self.anomaly_models.get(method, self.anomaly_models["autoencoder"])
        X_df = pd.DataFrame([[features.get(col, 0.0) for col in self.feature_names]], columns=self.feature_names)

        score = float(detector.score_samples(X_df)[0])
        is_anom = bool(detector.predict(X_df)[0] == 1)
        threshold = float(getattr(detector, "threshold_", 0.5))

        recon_err = None
        if hasattr(detector, "compute_reconstruction_errors"):
            recon_err = float(detector.compute_reconstruction_errors(X_df)[0])

        t1 = time.perf_counter()
        latency_ms = (t1 - t0) * 1000.0

        return AnomalyPredictionResponse(
            transaction_id=transaction_id,
            method=method,
            model_version="1.0.0",
            anomaly_score=round(float(np.clip(score, 0.0, 1.0)), 4),
            is_anomaly=is_anom,
            threshold=round(threshold, 4),
            reconstruction_error=round(recon_err, 4) if recon_err is not None else None,
            inference_latency_ms=round(latency_ms, 2),
        )


registry = ModelRegistry()
