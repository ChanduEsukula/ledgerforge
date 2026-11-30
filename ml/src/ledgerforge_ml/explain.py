"""Model explainability and feature contribution attribution using SHAP."""

from __future__ import annotations

from dataclasses import asdict, dataclass
from typing import Any

import numpy as np
import pandas as pd
import shap


@dataclass(frozen=True)
class FeatureContribution:
    """Individual feature contribution to a model prediction."""

    feature_name: str
    feature_value: float
    contribution: float
    direction: str  # "increases_risk", "decreases_risk", "neutral"
    narrative: str

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


@dataclass(frozen=True)
class PredictionExplanation:
    """Full explainability breakdown for a transaction prediction."""

    predicted_probability: float
    base_value: float
    risk_band: str
    top_contributions: list[FeatureContribution]
    model_name: str
    method: str

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


class TransactionExplainer:
    """SHAP-based explainer for fraud classification models."""

    def __init__(
        self,
        model: Any,
        feature_names: list[str],
        background_data: pd.DataFrame | np.ndarray | None = None,
    ) -> None:
        self.model = model
        self.feature_names = feature_names
        self.explainer: Any = None
        self._init_explainer(background_data)

    def _init_explainer(self, background_data: pd.DataFrame | np.ndarray | None) -> None:
        clf = self.model
        if hasattr(self.model, "named_steps") and "clf" in self.model.named_steps:
            clf = self.model.named_steps["clf"]

        bg = background_data
        if bg is not None and len(bg) > 100:
            if isinstance(bg, pd.DataFrame):
                bg = bg.sample(n=100, random_state=42).to_numpy(dtype="float64")
            else:
                idx = np.random.RandomState(42).choice(len(bg), size=100, replace=False)
                bg = bg[idx]

        try:
            # Check if tree-based
            if hasattr(clf, "feature_importances_") or hasattr(clf, "estimators_"):
                self.explainer = shap.TreeExplainer(clf, data=bg)
            else:
                self.explainer = shap.Explainer(
                    clf.predict_proba if hasattr(clf, "predict_proba") else clf.predict,
                    masker=bg,
                )
        except Exception:
            # Fallback to kernel or sampling explainer
            if bg is not None:
                predict_fn = (
                    (lambda x: clf.predict_proba(x)[:, 1])
                    if hasattr(clf, "predict_proba")
                    else clf.predict
                )
                self.explainer = shap.SamplingExplainer(predict_fn, bg)
            else:
                self.explainer = None

    def explain_transaction(
        self,
        features_dict: dict[str, float],
        top_k: int = 5,
    ) -> PredictionExplanation:
        """Explains a single transaction features dictionary."""
        row_vals = [float(features_dict.get(col, 0.0)) for col in self.feature_names]
        X_df = pd.DataFrame([row_vals], columns=self.feature_names)
        X_row = X_df.to_numpy(dtype="float64")

        # Probability score
        clf = self.model
        if hasattr(self.model, "predict_proba"):
            p1 = float(self.model.predict_proba(X_df)[0, 1])
        else:
            p1 = float(self.model.predict(X_df)[0])

        if p1 >= 0.70:
            band = "High"
        elif p1 >= 0.30:
            band = "Medium"
        else:
            band = "Low"

        # Compute SHAP values if explainer is ready
        shap_values: np.ndarray | None = None
        base_value: float = 0.5
        method = "SHAP"

        if self.explainer is not None:
            try:
                sv = self.explainer(X_df)
                if hasattr(sv, "values"):
                    vals = sv.values
                    if vals.ndim == 3:  # (n_samples, n_features, n_classes)
                        shap_values = vals[0, :, 1]
                    else:
                        shap_values = vals[0]
                    if hasattr(sv, "base_values"):
                        bv = sv.base_values
                        base_value = float(bv[0, 1] if bv.ndim == 2 else bv[0])
            except Exception:
                shap_values = None

        # Fallback to permutation or heuristic attribution if SHAP failed
        if shap_values is None or len(shap_values) != len(self.feature_names):
            method = "Normalized Feature Weight"
            # Fallback heuristic based on feature magnitudes
            shap_values = self._heuristic_attribution(features_dict)

        contributions: list[FeatureContribution] = []
        for name, val, contrib in zip(self.feature_names, row_vals, shap_values):
            direction = (
                "increases_risk"
                if contrib > 0.01
                else ("decreases_risk" if contrib < -0.01 else "neutral")
            )
            narrative = self._generate_narrative(name, val, contrib, direction)
            contributions.append(
                FeatureContribution(
                    feature_name=name,
                    feature_value=val,
                    contribution=float(contrib),
                    direction=direction,
                    narrative=narrative,
                )
            )

        # Sort contributions by absolute impact descending
        contributions.sort(key=lambda c: abs(c.contribution), reverse=True)
        top_contributions = contributions[:top_k]

        return PredictionExplanation(
            predicted_probability=p1,
            base_value=base_value,
            risk_band=band,
            top_contributions=top_contributions,
            model_name=self.model.__class__.__name__,
            method=method,
        )

    def _heuristic_attribution(self, features_dict: dict[str, float]) -> np.ndarray:
        contribs = []
        for name in self.feature_names:
            val = float(features_dict.get(name, 0.0))
            if name == "amount":
                # High amount increases risk
                c = 0.25 * (val - 50.0) / 100.0
            elif name == "remote":
                c = 0.20 if val == 1.0 else -0.15
            elif name == "distance":
                c = 0.15 * (val - 20.0) / 50.0
            elif name == "hour":
                c = 0.10 if (1 <= val <= 5) else -0.05
            elif name == "payer_prior_tx_count_24h":
                c = 0.15 * (val - 2.0)
            else:
                c = 0.0
            contribs.append(c)
        return np.array(contribs, dtype="float64")

    def _generate_narrative(
        self,
        feature_name: str,
        value: float,
        contribution: float,
        direction: str,
    ) -> str:
        effect = "increases" if direction == "increases_risk" else "decreases"
        if feature_name == "amount":
            return f"Transaction amount (${value:.2f}) {effect} estimated risk."
        if feature_name == "remote":
            channel = "Card-Not-Present (e-commerce)" if value == 1.0 else "Point-of-Sale (in-person)"
            return f"Payment channel '{channel}' {effect} estimated risk."
        if feature_name == "distance":
            return f"Terminal distance ({value:.1f} km) {effect} estimated risk."
        if feature_name == "hour":
            return f"Time of transaction ({int(value):02d}:00) {effect} estimated risk."
        if feature_name == "credit_card":
            card = "Credit card" if value == 1.0 else "Debit card"
            return f"Card type '{card}' {effect} estimated risk."
        if feature_name == "payer_prior_tx_count_24h":
            return f"Payer 24h velocity ({int(value)} prior transactions) {effect} estimated risk."
        return f"Feature '{feature_name}' (value: {value:.2f}) {effect} estimated risk."
