"""Pydantic schemas and API contracts for the LedgerForge Python ML service."""

from __future__ import annotations

from typing import Any, Literal
from pydantic import BaseModel, Field


class FraudPredictionRequest(BaseModel):
    """Input payload for payment fraud probability inference."""

    transaction_id: str = Field(..., description="Unique simulated transaction ID", min_length=1, max_length=128)
    amount: float = Field(..., description="Transaction amount in USD", gt=0.0, le=1_000_000.0)
    credit_card: int = Field(default=0, description="1 if credit card, 0 if debit card", ge=0, le=1)
    remote: int = Field(default=0, description="1 if remote/e-commerce, 0 if in-person POS", ge=0, le=1)
    hour: int = Field(default=12, description="Hour of day (0..23)", ge=0, le=23)
    distance: float = Field(default=0.0, description="Distance in km to terminal", ge=0.0, le=50_000.0)
    payer_prior_tx_count_24h: int | None = Field(default=None, description="Rolling 24h prior transaction count", ge=0)
    model_preference: Literal["hist_gradient_boosting", "logistic_regression", "random_forest", "rule_baseline"] = "hist_gradient_boosting"


class FeatureContributionDto(BaseModel):
    """Attribution item representing a single feature's impact on prediction."""

    feature_name: str
    feature_value: float
    contribution: float
    direction: Literal["increases_risk", "decreases_risk", "neutral"]
    narrative: str


class FraudPredictionResponse(BaseModel):
    """Output contract for payment fraud probability inference."""

    transaction_id: str
    model_name: str
    model_version: str
    model_type: Literal["calibrated_ml", "deterministic_rule"] = "calibrated_ml"
    explanation_method: str = "shap"
    features_used: list[str] = Field(
        default_factory=lambda: ["amount", "credit_card", "remote", "hour", "distance"]
    )
    ignored_optional_features: list[str] = Field(default_factory=list)
    fraud_probability: float = Field(..., ge=0.0, le=1.0)
    risk_band: Literal["Low", "Medium", "High"]
    threshold: float
    top_contributing_features: list[FeatureContributionDto]
    inference_latency_ms: float
    is_advisory_only: bool = True
    authoritative_accounting_impact: str = "NONE"


class AnomalyPredictionRequest(BaseModel):
    """Input payload for unsupervised transaction anomaly detection."""

    transaction_id: str = Field(..., description="Unique simulated transaction ID", min_length=1, max_length=128)
    amount: float = Field(..., description="Transaction amount in USD", gt=0.0, le=1_000_000.0)
    credit_card: int = Field(default=0, description="1 if credit card, 0 if debit card", ge=0, le=1)
    remote: int = Field(default=0, description="1 if remote/e-commerce, 0 if in-person POS", ge=0, le=1)
    hour: int = Field(default=12, description="Hour of day (0..23)", ge=0, le=23)
    distance: float = Field(default=0.0, description="Distance in km to terminal", ge=0.0, le=50_000.0)
    method: Literal["autoencoder", "isolation_forest", "statistical"] = "autoencoder"


class AnomalyPredictionResponse(BaseModel):
    """Output contract for unsupervised transaction anomaly detection."""

    transaction_id: str
    method: str
    model_version: str
    anomaly_score: float = Field(..., ge=0.0, le=1.0)
    is_anomaly: bool
    threshold: float
    reconstruction_error: float | None = None
    inference_latency_ms: float
    is_advisory_only: bool = True
    authoritative_accounting_impact: str = "NONE"


class ModelSummaryDto(BaseModel):
    """Metadata describing a trained model in the registry."""

    name: str
    category: Literal["Supervised Fraud Classifier", "Unsupervised Anomaly Detector"]
    algorithm: str
    version: str
    pr_auc: float | None = None
    roc_auc: float | None = None
    latency_ms_per_1k: float
    status: Literal["active", "ready", "evaluating"]


class ModelRegistryResponse(BaseModel):
    """Registry listing all registered models and their benchmarks."""

    service_name: str = "ledgerforge-ml"
    service_version: str = "1.0.0"
    registered_models: list[ModelSummaryDto]


class HealthResponse(BaseModel):
    """Health check status response."""

    status: Literal["healthy", "degraded", "unhealthy"]
    service: str = "ledgerforge-ml"
    version: str = "1.0.0"
    device: str
    loaded_models: list[str]
