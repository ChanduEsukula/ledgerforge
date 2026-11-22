"""FastAPI inference microservice for LedgerForge Intelligence."""

from __future__ import annotations

import logging
import os
from contextlib import asynccontextmanager
from typing import Any, AsyncGenerator

from fastapi import FastAPI, Header, HTTPException, status
from fastapi.middleware.cors import CORSMiddleware
import torch

from ledgerforge_ml.service.registry import registry
from ledgerforge_ml.service.schemas import (
    AnomalyPredictionRequest,
    AnomalyPredictionResponse,
    FraudPredictionRequest,
    FraudPredictionResponse,
    HealthResponse,
    ModelRegistryResponse,
)

logging.basicConfig(level=logging.INFO)
logger = logging.getLogger("ledgerforge_ml.service")


def verify_api_key(x_api_key: str | None = Header(default=None)) -> None:
    """Validates X-API-Key header if LEDGERFORGE_ML_API_KEY environment variable is configured."""
    required_key = os.environ.get("LEDGERFORGE_ML_API_KEY")
    if required_key:
        if not x_api_key or x_api_key != required_key:
            raise HTTPException(
                status_code=status.HTTP_401_UNAUTHORIZED,
                detail="Unauthorized: Missing or invalid X-API-Key header",
            )


@asynccontextmanager
async def lifespan(app: FastAPI) -> AsyncGenerator[None, None]:
    """Pre-initializes model registry on application startup."""
    logger.info("Starting LedgerForge ML Service...")
    registry.initialize()
    logger.info("LedgerForge ML Service ready for inference. Loaded from disk: %s", registry.loaded_from_disk)
    yield
    logger.info("Shutting down LedgerForge ML Service...")


app = FastAPI(
    title="LedgerForge ML Intelligence Service",
    description="Advisory Machine Learning and Deep Learning microservice for transaction fraud and anomaly inference.",
    version="1.0.0",
    lifespan=lifespan,
)

app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_credentials=True,
    allow_methods=["*"],
    allow_headers=["*"],
)


@app.get("/health", response_model=HealthResponse, tags=["Health"])
def get_health() -> HealthResponse:
    """Returns the operational health and loaded models of the ML service."""
    device = "Apple Silicon MPS" if torch.backends.mps.is_available() else "CPU"
    loaded = list(registry.fraud_models.keys()) + list(registry.anomaly_models.keys())
    return HealthResponse(
        status="healthy",
        service="ledgerforge-ml",
        version="1.0.0",
        device=device,
        loaded_models=loaded,
    )


@app.get("/api/v1/ml/models", response_model=ModelRegistryResponse, tags=["Models"])
def list_models(x_api_key: str | None = Header(default=None)) -> ModelRegistryResponse:
    """Returns the registered machine learning and deep learning models with benchmark metrics."""
    verify_api_key(x_api_key)
    return ModelRegistryResponse(
        service_name="ledgerforge-ml",
        service_version="1.0.0",
        registered_models=registry.model_summaries,
    )


@app.get("/api/v1/ml/evaluation-artifacts", tags=["Models"])
def get_evaluation_artifacts(x_api_key: str | None = Header(default=None)) -> dict[str, Any]:
    """Returns the verified offline evaluation metrics, confusion matrices, and provenance hashes."""
    verify_api_key(x_api_key)
    artifacts = registry.get_evaluation_artifacts()
    return artifacts


@app.post("/api/v1/ml/fraud/predict", response_model=FraudPredictionResponse, tags=["Inference"])
def predict_fraud(
    request: FraudPredictionRequest,
    x_api_key: str | None = Header(default=None),
) -> FraudPredictionResponse:
    """Predicts fraud risk probability and returns SHAP feature attributions.

    Advisory Invariant: This endpoint is strictly read-only and advisory.
    It never mutates double-entry ledger state, account balances, or transaction outcomes.
    """
    verify_api_key(x_api_key)
    try:
        features = {
            "amount": request.amount,
            "credit_card": float(request.credit_card),
            "remote": float(request.remote),
            "hour": float(request.hour),
            "distance": float(request.distance),
        }
        if request.payer_prior_tx_count_24h is not None:
            features["payer_prior_tx_count_24h"] = float(request.payer_prior_tx_count_24h)

        return registry.predict_fraud(
            transaction_id=request.transaction_id,
            features=features,
            model_name=request.model_preference,
        )
    except Exception as exc:
        logger.error("Fraud prediction failed: %s", exc, exc_info=True)
        raise HTTPException(status_code=500, detail=f"Inference error: {exc}") from exc


@app.post("/api/v1/ml/anomaly/predict", response_model=AnomalyPredictionResponse, tags=["Inference"])
def predict_anomaly(
    request: AnomalyPredictionRequest,
    x_api_key: str | None = Header(default=None),
) -> AnomalyPredictionResponse:
    """Detects transaction anomalies using unsupervised methods (Autoencoder or Isolation Forest).

    Advisory Invariant: This endpoint is strictly read-only and advisory.
    It never mutates double-entry ledger state, account balances, or transaction outcomes.
    """
    verify_api_key(x_api_key)
    try:
        features = {
            "amount": request.amount,
            "credit_card": float(request.credit_card),
            "remote": float(request.remote),
            "hour": float(request.hour),
            "distance": float(request.distance),
        }

        return registry.predict_anomaly(
            transaction_id=request.transaction_id,
            features=features,
            method=request.method,
        )
    except Exception as exc:
        logger.error("Anomaly prediction failed: %s", exc, exc_info=True)
        raise HTTPException(status_code=500, detail=f"Inference error: {exc}") from exc
