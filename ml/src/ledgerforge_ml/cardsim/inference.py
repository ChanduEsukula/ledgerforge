"""Export, reload, and CPU inference for the CardSim advisory fraud-risk model."""

from __future__ import annotations

from dataclasses import asdict, dataclass
import hashlib
import json
import math
from pathlib import Path
import time
from typing import Any

import joblib
import numpy as np
import pandas as pd
from sklearn.metrics import average_precision_score, confusion_matrix, roc_auc_score

from ledgerforge_ml.cardsim.calibration import (
    CalibratedCardSimPredictor,
    analyze_calibration,
    evaluate_cost_sensitive_threshold,
)
from ledgerforge_ml.cardsim.data import sort_cardsim_chronologically
from ledgerforge_ml.cardsim.experiment import compute_recall_at_fixed_fpr
from ledgerforge_ml.cardsim.features import (
    CARDSIM_BASELINE_FEATURES,
    CardSimFeatureExtractor,
)
from ledgerforge_ml.cardsim.models import build_cardsim_model
from ledgerforge_ml.cardsim.simulator import CardSimConfig, generate_cardsim_dataset
from ledgerforge_ml.cardsim.splits import chronological_cardsim_split

MODEL_VERSION = "cardsim-hgb-baseline-sigmoid-v1"
FEATURE_SCHEMA_VERSION = "cardsim-baseline-5f-v1"
MEDIUM_RISK_THRESHOLD = 0.15
HIGH_RISK_THRESHOLD = 0.46

FORBIDDEN_INFERENCE_COLUMNS: frozenset[str] = frozenset({
    "fraud",
    "is_fraud",
    "label",
    "target",
    "future_fraud",
})


@dataclass(frozen=True)
class FeatureContribution:
    """Single-feature counterfactual contribution to the calibrated risk score."""

    feature: str
    value: float
    reference_value: float
    score_delta: float
    direction: str


@dataclass(frozen=True)
class AdvisoryRiskPrediction:
    """Structured advisory risk assessment output from CPU inference."""

    model_name: str
    model_version: str
    feature_schema_version: str
    risk_score: float
    raw_log_odds: float
    risk_category: str
    advisory_decision: str
    review_threshold: float
    elevated_threshold: float
    features: dict[str, float]
    feature_contributions: list[dict[str, Any]]
    latency_ms: float

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


def validate_inference_features(features: dict[str, Any] | pd.DataFrame) -> pd.DataFrame:
    """Validates that inference input contains exact required pre-auth features and no labels."""
    if isinstance(features, dict):
        cols = set(features.keys())
        forbidden = cols.intersection(FORBIDDEN_INFERENCE_COLUMNS)
        if forbidden:
            raise ValueError(
                f"Inference input must not contain ground-truth or future label columns: {sorted(forbidden)}."
            )
        missing = [f for f in CARDSIM_BASELINE_FEATURES if f not in features]
        if missing:
            raise ValueError(f"Missing required CardSim inference features: {missing}.")
        row = {f: float(features[f]) for f in CARDSIM_BASELINE_FEATURES}
        df = pd.DataFrame([row], columns=list(CARDSIM_BASELINE_FEATURES))
    elif isinstance(features, pd.DataFrame):
        cols = set(features.columns)
        forbidden = cols.intersection(FORBIDDEN_INFERENCE_COLUMNS)
        if forbidden:
            raise ValueError(
                f"Inference input must not contain ground-truth or future label columns: {sorted(forbidden)}."
            )
        missing = [f for f in CARDSIM_BASELINE_FEATURES if f not in features.columns]
        if missing:
            raise ValueError(f"Missing required CardSim inference features: {missing}.")
        df = features[list(CARDSIM_BASELINE_FEATURES)].copy().astype("float64")
    else:
        raise TypeError("features must be a dict or pandas DataFrame.")

    if (df["amount"] <= 0.0).any() or not np.isfinite(df.to_numpy()).all():
        raise ValueError("Inference features must be finite and amount must be positive.")
    if not df["credit_card"].isin([0.0, 1.0]).all():
        raise ValueError("Feature 'credit_card' must be binary (0 or 1).")
    if not df["remote"].isin([0.0, 1.0]).all():
        raise ValueError("Feature 'remote' must be binary (0 or 1).")
    if ((df["hour"] < 0.0) | (df["hour"] > 23.0)).any():
        raise ValueError("Feature 'hour' must be in range [0, 23].")
    if (df["distance"] < 0.0).any():
        raise ValueError("Feature 'distance' must be non-negative.")

    return df


def classify_advisory_risk(
    risk_score: float,
    elevated_threshold: float = MEDIUM_RISK_THRESHOLD,
    review_threshold: float = HIGH_RISK_THRESHOLD,
) -> tuple[str, str]:
    """Maps a calibrated risk probability into an advisory category and decision."""
    if risk_score >= review_threshold:
        return "High", "ReviewRecommended"
    if risk_score >= elevated_threshold:
        return "Medium", "ElevatedMonitoring"
    return "Low", "StandardMonitoring"


def export_cardsim_mvp_artifact(
    output_dir: str | Path,
    config: CardSimConfig | None = None,
    dotnet_spec_copy_path: str | Path | None = None,
) -> dict[str, Any]:
    """Trains, calibrates, evaluates, and exports the CardSim MVP model artifact.

    Exports:
    1. `hist_gradient_boosting_baseline_sigmoid.joblib` (scikit-learn estimator)
    2. `cardsim_hgb_baseline_sigmoid_v1.json` (portable tree + Platt calibration spec)
    3. `manifest.json` (SHA-256 hashes, feature schema, and held-out test metrics)
    """
    cfg = config or CardSimConfig(
        seed=42,
        n_payers=1000,
        n_days=60,
        allow_synthetic_fallback=False,
    )
    out_path = Path(output_dir)
    out_path.mkdir(parents=True, exist_ok=True)

    raw_df = generate_cardsim_dataset(cfg)
    sorted_df = sort_cardsim_chronologically(raw_df)
    train_df, cal_df, val_df, test_df, split_manifest = chronological_cardsim_split(sorted_df)

    y_train = train_df["fraud"].to_numpy(dtype="int64")
    y_cal = cal_df["fraud"].to_numpy(dtype="int64")
    y_val = val_df["fraud"].to_numpy(dtype="int64")
    y_test = test_df["fraud"].to_numpy(dtype="int64")

    extractor = CardSimFeatureExtractor(mode="baseline")
    X_train = extractor.transform(train_df.drop(columns=["fraud"]))
    X_cal = extractor.transform(cal_df.drop(columns=["fraud"]))
    X_val = extractor.transform(val_df.drop(columns=["fraud"]))
    X_test = extractor.transform(test_df.drop(columns=["fraud"]))

    base_model = build_cardsim_model("hist_gradient_boosting", seed=cfg.seed)
    base_model.fit(X_train, y_train)

    predictor = CalibratedCardSimPredictor(base_model, method="sigmoid")
    predictor.fit_calibration(X_cal, y_cal)

    # Select F1-maximizing threshold on validation fold
    val_proba = predictor.predict_proba(X_val)[:, 1]
    best_thresh = 0.50
    best_val_f1 = -1.0
    for t in np.linspace(0.01, 0.99, 99):
        preds = (val_proba >= t).astype("int64")
        tp = int(np.sum((preds == 1) & (y_val == 1)))
        fp = int(np.sum((preds == 1) & (y_val == 0)))
        fn = int(np.sum((preds == 0) & (y_val == 1)))
        prec = tp / (tp + fp) if (tp + fp) > 0 else 0.0
        rec = tp / (tp + fn) if (tp + fn) > 0 else 0.0
        f1 = 2.0 * prec * rec / (prec + rec) if (prec + rec) > 0 else 0.0
        if f1 > best_val_f1:
            best_val_f1 = f1
            best_thresh = round(float(t), 2)

    # Evaluate on held-out Test partition
    t0 = time.perf_counter()
    test_proba = predictor.predict_proba(X_test)[:, 1]
    latency_ms_per_1k = float((time.perf_counter() - t0) * 1000.0 / len(X_test) * 1000.0)

    test_preds = (test_proba >= best_thresh).astype("int64")
    tn, fp, fn, tp = confusion_matrix(y_test, test_preds, labels=[0, 1]).ravel()
    tn_i, fp_i, fn_i, tp_i = int(tn), int(fp), int(fn), int(tp)
    prec = float(tp_i / (tp_i + fp_i)) if (tp_i + fp_i) > 0 else 0.0
    rec = float(tp_i / (tp_i + fn_i)) if (tp_i + fn_i) > 0 else 0.0
    f1 = float(2.0 * prec * rec / (prec + rec)) if (prec + rec) > 0 else 0.0
    fpr = float(fp_i / (fp_i + tn_i)) if (fp_i + tn_i) > 0 else 0.0

    pr_auc = float(average_precision_score(y_test, test_proba))
    roc_auc = float(roc_auc_score(y_test, test_proba))
    rec_1pct = compute_recall_at_fixed_fpr(y_test, test_proba, target_fpr=0.01)
    cal_analysis = analyze_calibration(y_test, test_proba, method_name="sigmoid")
    cost_res = evaluate_cost_sensitive_threshold(
        y_test,
        test_proba,
        test_df["amount"].to_numpy(),
        false_positive_cost=15.0,
        review_cost=5.0,
    )

    non_fraud_train = X_train[y_train == 0]
    reference_baseline = {
        feat: round(float(non_fraud_train[feat].median()), 4)
        for feat in CARDSIM_BASELINE_FEATURES
    }

    # Extract portable tree nodes + Platt calibration parameters
    cal_clf = predictor.calibrator_.calibrated_classifiers_[0]
    sig_cal = cal_clf.calibrators[0]
    platt_a = float(sig_cal.a_)
    platt_b = float(sig_cal.b_)
    baseline_log_odds = float(base_model._baseline_prediction[0, 0])

    portable_trees: list[list[dict[str, Any]]] = []
    for predictor_step in base_model._predictors:
        tree_nodes = predictor_step[0].nodes
        serialized_nodes: list[dict[str, Any]] = []
        for node in tree_nodes:
            is_leaf = bool(int(node["is_leaf"]) == 1)
            serialized_nodes.append({
                "is_leaf": is_leaf,
                "value": float(node["value"]),
                "feature_idx": int(node["feature_idx"]) if not is_leaf else -1,
                "num_threshold": float(node["num_threshold"]) if not is_leaf else 0.0,
                "left": int(node["left"]) if not is_leaf else -1,
                "right": int(node["right"]) if not is_leaf else -1,
                "missing_go_to_left": bool(int(node["missing_go_to_left"]) == 1),
            })
        portable_trees.append(serialized_nodes)

    metrics_summary = {
        "split": "test",
        "sample_count": int(len(y_test)),
        "positive_count": int(np.sum(y_test == 1)),
        "negative_count": int(np.sum(y_test == 0)),
        "prevalence": float(np.mean(y_test)),
        "pr_auc": pr_auc,
        "roc_auc": roc_auc,
        "precision": prec,
        "recall": rec,
        "f1_score": f1,
        "false_positive_rate": fpr,
        "recall_at_1pct_fpr": rec_1pct,
        "brier_score": cal_analysis.brier_score,
        "expected_calibration_error": cal_analysis.expected_calibration_error,
        "validation_f1_threshold": best_thresh,
        "cost_optimal_threshold": float(cost_res.optimal_threshold),
        "confusion_matrix": {"tn": tn_i, "fp": fp_i, "fn": fn_i, "tp": tp_i},
    }

    spec = {
        "schema_type": "ledgerforge-cardsim-portable-hgb-sigmoid-v1",
        "model_name": "hist_gradient_boosting",
        "model_version": MODEL_VERSION,
        "calibration_method": "sigmoid",
        "feature_schema_version": FEATURE_SCHEMA_VERSION,
        "feature_names": list(CARDSIM_BASELINE_FEATURES),
        "elevated_threshold": MEDIUM_RISK_THRESHOLD,
        "review_threshold": best_thresh,
        "reference_baseline": reference_baseline,
        "baseline_prediction": baseline_log_odds,
        "platt_scaling": {
            "a": platt_a,
            "b": platt_b,
            "formula": "1.0 / (1.0 + exp(a * raw_log_odds + b))",
        },
        "trees": portable_trees,
        "verified_test_metrics": metrics_summary,
        "limitations": [
            "Trained on simulated CardSim payment card data (Bayesian network parameterized by Federal Reserve DCPC survey statistics), not live production cardholder traffic.",
            "Evaluates 5 pre-authorization transaction features (amount, credit_card, remote, hour, distance); cardholder velocity and device/IP signals are not included in the baseline feature schema.",
            "Risk scores are advisory probabilities for educational investigation and review only; a high risk score does not prove fraud and never automatically blocks or reverses ledger postings.",
        ],
    }

    joblib_path = out_path / "hist_gradient_boosting_baseline_sigmoid.joblib"
    spec_path = out_path / "cardsim_hgb_baseline_sigmoid_v1.json"
    manifest_path = out_path / "manifest.json"

    joblib.dump(predictor, joblib_path)
    spec_json_text = json.dumps(spec, indent=2)
    spec_path.write_text(spec_json_text, encoding="utf-8")

    if dotnet_spec_copy_path is not None:
        copy_target = Path(dotnet_spec_copy_path)
        copy_target.parent.mkdir(parents=True, exist_ok=True)
        copy_target.write_text(spec_json_text, encoding="utf-8")

    joblib_sha = hashlib.sha256(joblib_path.read_bytes()).hexdigest()
    spec_sha = hashlib.sha256(spec_path.read_bytes()).hexdigest()

    manifest = {
        "manifest_version": "cardsim-mvp-artifact-manifest-v1",
        "model_version": MODEL_VERSION,
        "feature_schema_version": FEATURE_SCHEMA_VERSION,
        "feature_names": list(CARDSIM_BASELINE_FEATURES),
        "config": cfg.to_dict(),
        "splits": split_manifest.to_dict(),
        "verified_test_metrics": metrics_summary,
        "runtime_benchmark": {"latency_ms_per_1k": latency_ms_per_1k},
        "artifacts": {
            joblib_path.name: {"sha256": joblib_sha},
            spec_path.name: {"sha256": spec_sha},
        },
    }
    manifest_path.write_text(json.dumps(manifest, indent=2), encoding="utf-8")

    return {
        "joblib_path": str(joblib_path),
        "spec_path": str(spec_path),
        "manifest_path": str(manifest_path),
        "manifest": manifest,
    }


class CardSimArtifactPredictor:
    """Loads the exported CardSim model artifact and executes deterministic CPU inference."""

    def __init__(
        self,
        spec: dict[str, Any],
        sklearn_predictor: CalibratedCardSimPredictor | None = None,
    ) -> None:
        self.spec = spec
        self.sklearn_predictor = sklearn_predictor
        self.feature_names: tuple[str, ...] = tuple(spec["feature_names"])
        self.model_name: str = str(spec["model_name"])
        self.model_version: str = str(spec["model_version"])
        self.feature_schema_version: str = str(spec["feature_schema_version"])
        self.elevated_threshold: float = float(spec["elevated_threshold"])
        self.review_threshold: float = float(spec["review_threshold"])
        self.baseline_prediction: float = float(spec["baseline_prediction"])
        self.platt_a: float = float(spec["platt_scaling"]["a"])
        self.platt_b: float = float(spec["platt_scaling"]["b"])
        self.reference_baseline: dict[str, float] = {
            k: float(v) for k, v in spec["reference_baseline"].items()
        }
        self.trees: list[list[dict[str, Any]]] = spec["trees"]

    @classmethod
    def from_directory(cls, artifact_dir: str | Path) -> CardSimArtifactPredictor:
        base = Path(artifact_dir)
        spec_path = base / "cardsim_hgb_baseline_sigmoid_v1.json"
        joblib_path = base / "hist_gradient_boosting_baseline_sigmoid.joblib"
        if not spec_path.exists():
            raise FileNotFoundError(f"CardSim model spec not found at {spec_path}.")
        spec = json.loads(spec_path.read_text(encoding="utf-8"))
        sklearn_pred = joblib.load(joblib_path) if joblib_path.exists() else None
        return cls(spec=spec, sklearn_predictor=sklearn_pred)

    @classmethod
    def from_json_spec(cls, spec_path: str | Path) -> CardSimArtifactPredictor:
        path = Path(spec_path)
        spec = json.loads(path.read_text(encoding="utf-8"))
        return cls(spec=spec, sklearn_predictor=None)

    def _eval_single_raw_and_prob(self, x: list[float] | np.ndarray) -> tuple[float, float]:
        raw = self.baseline_prediction
        for tree in self.trees:
            idx = 0
            while not tree[idx]["is_leaf"]:
                feat_idx = tree[idx]["feature_idx"]
                thresh = tree[idx]["num_threshold"]
                if x[feat_idx] <= thresh:
                    idx = tree[idx]["left"]
                else:
                    idx = tree[idx]["right"]
            raw += tree[idx]["value"]

        exponent = self.platt_a * raw + self.platt_b
        if exponent >= 0:
            z = math.exp(-exponent)
            prob = z / (1.0 + z)
        else:
            prob = 1.0 / (1.0 + math.exp(exponent))
        return float(raw), float(prob)

    def predict_proba_portable(self, features: dict[str, Any] | pd.DataFrame) -> np.ndarray:
        """Computes calibrated [P(legit), P(fraud)] using the portable JSON tree spec."""
        df = validate_inference_features(features)
        arr = df.to_numpy(dtype="float64")
        out = np.empty((len(arr), 2), dtype="float64")
        for i, row in enumerate(arr):
            _, p1 = self._eval_single_raw_and_prob(row)
            out[i, 0] = 1.0 - p1
            out[i, 1] = p1
        return out

    def predict_proba_sklearn(self, features: dict[str, Any] | pd.DataFrame) -> np.ndarray:
        """Computes calibrated [P(legit), P(fraud)] using the loaded scikit-learn joblib model."""
        if self.sklearn_predictor is None:
            raise RuntimeError("scikit-learn joblib artifact was not loaded.")
        df = validate_inference_features(features)
        return self.sklearn_predictor.predict_proba(df)

    def evaluate_transaction(self, features: dict[str, Any]) -> AdvisoryRiskPrediction:
        """Evaluates a single transaction on CPU and computes single-feature attributions."""
        t0 = time.perf_counter()
        df = validate_inference_features(features)
        row = df.iloc[0].to_numpy(dtype="float64")
        raw_log_odds, prob = self._eval_single_raw_and_prob(row)
        category, decision = classify_advisory_risk(
            prob,
            elevated_threshold=self.elevated_threshold,
            review_threshold=self.review_threshold,
        )

        contributions: list[dict[str, Any]] = []
        for idx, feat_name in enumerate(self.feature_names):
            ref_val = float(self.reference_baseline[feat_name])
            counterfactual = list(row)
            counterfactual[idx] = ref_val
            _, cf_prob = self._eval_single_raw_and_prob(counterfactual)
            delta = float(prob - cf_prob)
            if abs(delta) < 1e-6:
                direction = "neutral"
            elif delta > 0:
                direction = "increases_risk"
            else:
                direction = "decreases_risk"
            contributions.append(
                asdict(
                    FeatureContribution(
                        feature=feat_name,
                        value=float(row[idx]),
                        reference_value=ref_val,
                        score_delta=round(delta, 6),
                        direction=direction,
                    )
                )
            )

        contributions.sort(key=lambda item: abs(float(item["score_delta"])), reverse=True)
        latency_ms = float((time.perf_counter() - t0) * 1000.0)

        return AdvisoryRiskPrediction(
            model_name=self.model_name,
            model_version=self.model_version,
            feature_schema_version=self.feature_schema_version,
            risk_score=round(prob, 6),
            raw_log_odds=round(raw_log_odds, 6),
            risk_category=category,
            advisory_decision=decision,
            review_threshold=self.review_threshold,
            elevated_threshold=self.elevated_threshold,
            features={feat: float(row[i]) for i, feat in enumerate(self.feature_names)},
            feature_contributions=contributions,
            latency_ms=round(latency_ms, 4),
        )
