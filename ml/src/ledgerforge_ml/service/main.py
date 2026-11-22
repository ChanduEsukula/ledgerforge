"""FastAPI inference microservice for LedgerForge Intelligence.

Hardened for public educational portfolio deployments:
- Explicit production API-key enforcement (fail-closed when LEDGERFORGE_ML_ENV=production).
- Restrictive CORS allow-list (never wildcard '*').
- Sliding-window per-IP rate limiting on inference endpoints.
- Kubernetes/ACA-compatible /health/live and /health/ready probes.
- Strictly read-only, advisory-only inference with sanitized error responses.
"""

from __future__ import annotations

from collections import defaultdict, deque
from contextlib import asynccontextmanager
import hmac
import logging
import os
import threading
import time
from typing import Any, AsyncGenerator

from fastapi import FastAPI, Header, HTTPException, Request, status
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

DEFAULT_LOCAL_CORS_ORIGINS = [
    "http://127.0.0.1:5173",
    "http://localhost:5173",
    "http://127.0.0.1:4173",
    "http://localhost:4173",
    "http://127.0.0.1:15173",
]


def _resolve_cors_origins() -> list[str]:
    raw = os.environ.get("LEDGERFORGE_ML_CORS_ORIGINS", "").strip()
    if not raw:
        return list(DEFAULT_LOCAL_CORS_ORIGINS)
    origins = [o.strip() for o in raw.split(",") if o.strip() and o.strip() != "*"]
    return origins or list(DEFAULT_LOCAL_CORS_ORIGINS)


class InMemoryRateLimiter:
    """Thread-safe sliding-window per-client-IP rate limiter for inference endpoints."""

    def __init__(self, window_seconds: float = 60.0) -> None:
        self.window_seconds = window_seconds
        self._hits: dict[str, deque[float]] = defaultdict(deque)
        self._lock = threading.Lock()

    def reset(self) -> None:
        with self._lock:
            self._hits.clear()

    def check(self, client_key: str) -> None:
        raw_limit = os.environ.get("LEDGERFORGE_ML_RATE_LIMIT_PER_MIN", "60").strip()
        try:
            limit = max(1, int(raw_limit))
        except ValueError:
            limit = 60

        now = time.monotonic()
        cutoff = now - self.window_seconds
        with self._lock:
            bucket = self._hits[client_key]
            while bucket and bucket[0] <= cutoff:
                bucket.popleft()
            if len(bucket) >= limit:
                retry_after = max(1, int(self.window_seconds - (now - bucket[0])))
                raise HTTPException(
                    status_code=status.HTTP_429_TOO_MANY_REQUESTS,
                    detail="Rate limit exceeded for ML inference. Please retry shortly.",
                    headers={"Retry-After": str(retry_after)},
                )
            bucket.append(now)


rate_limiter = InMemoryRateLimiter(window_seconds=60.0)


def _client_ip(request: Request) -> str:
    forwarded = request.headers.get("x-forwarded-for", "").split(",")[0].strip()
    if forwarded:
        return forwarded
    return request.client.host if request.client else "unknown"


def verify_api_key(x_api_key: str | None = Header(default=None)) -> None:
    """Enforces X-API-Key authentication.

    - In production (LEDGERFORGE_ML_ENV=production): fail-closed if LEDGERFORGE_ML_API_KEY is unset.
    - In development: enforces X-API-Key whenever LEDGERFORGE_ML_API_KEY is set; allows local dev otherwise.
    """
    env = os.environ.get("LEDGERFORGE_ML_ENV", "development").strip().lower()
    required_key = os.environ.get("LEDGERFORGE_ML_API_KEY", "").strip()

    if env == "production" and not required_key:
        logger.error("LEDGERFORGE_ML_ENV=production requires LEDGERFORGE_ML_API_KEY to be set.")
        raise HTTPException(
            status_code=status.HTTP_503_SERVICE_UNAVAILABLE,
            detail="ML service authentication is not configured.",
        )

    if required_key:
        if not x_api_key or not hmac.compare_digest(x_api_key, required_key):
            raise HTTPException(
                status_code=status.HTTP_401_UNAUTHORIZED,
                detail="Unauthorized: Missing or invalid X-API-Key header.",
            )


@asynccontextmanager
async def lifespan(app: FastAPI) -> AsyncGenerator[None, None]:
    """Pre-initializes model registry on application startup."""
    logger.info("Starting LedgerForge ML Service (env=%s)...", os.environ.get("LEDGERFORGE_ML_ENV", "development"))
    registry.initialize()
    logger.info(
        "LedgerForge ML Service ready. Loaded from disk: %s, models: %d",
        registry.loaded_from_disk,
        len(registry.fraud_models) + len(registry.anomaly_models),
    )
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
    allow_origins=_resolve_cors_origins(),
    allow_credentials=False,
    allow_methods=["GET", "POST", "OPTIONS"],
    allow_headers=["Content-Type", "X-API-Key"],
)


def _build_health() -> HealthResponse:
    device = "Apple Silicon MPS" if torch.backends.mps.is_available() else "CPU"
    loaded = list(registry.fraud_models.keys()) + list(registry.anomaly_models.keys())
    return HealthResponse(
        status="healthy" if registry.is_initialized and loaded else "degraded",
        service="ledgerforge-ml",
        version="1.0.0",
        device=device,
        loaded_models=loaded,
    )


@app.get("/health", response_model=HealthResponse, tags=["Health"])
def get_health() -> HealthResponse:
    """Returns operational health and loaded models (safe, no secrets exposed)."""
    return _build_health()


@app.get("/health/live", tags=["Health"])
def get_liveness() -> dict[str, str]:
    """Lightweight liveness probe for Azure Container Apps / Docker HEALTHCHECK."""
    return {"status": "alive", "service": "ledgerforge-ml", "version": "1.0.0"}


@app.get("/health/ready", response_model=HealthResponse, tags=["Health"])
def get_readiness() -> HealthResponse:
    """Readiness probe verifying trained models are loaded in memory."""
    health = _build_health()
    if not registry.is_initialized or "hist_gradient_boosting" not in registry.fraud_models:
        raise HTTPException(
            status_code=status.HTTP_503_SERVICE_UNAVAILABLE,
            detail="ML model registry is not ready.",
        )
    return health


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
    return registry.get_evaluation_artifacts()


@app.post("/api/v1/ml/fraud/predict", response_model=FraudPredictionResponse, tags=["Inference"])
def predict_fraud(
    request: FraudPredictionRequest,
    http_request: Request,
    x_api_key: str | None = Header(default=None),
) -> FraudPredictionResponse:
    """Predicts fraud risk probability and returns feature attributions.

    Advisory Invariant: Strictly read-only and advisory; never mutates ledger state.
    """
    verify_api_key(x_api_key)
    rate_limiter.check(_client_ip(http_request))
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
    except HTTPException:
        raise
    except Exception:
        logger.error("Fraud prediction failed for %s", request.transaction_id, exc_info=True)
        raise HTTPException(status_code=500, detail="Advisory fraud inference failed.")


@app.post("/api/v1/ml/anomaly/predict", response_model=AnomalyPredictionResponse, tags=["Inference"])
def predict_anomaly(
    request: AnomalyPredictionRequest,
    http_request: Request,
    x_api_key: str | None = Header(default=None),
) -> AnomalyPredictionResponse:
    """Detects transaction anomalies using unsupervised methods (Autoencoder or Isolation Forest).

    Advisory Invariant: Strictly read-only and advisory; never mutates ledger state.
    """
    verify_api_key(x_api_key)
    rate_limiter.check(_client_ip(http_request))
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
    except HTTPException:
        raise
    except Exception:
        logger.error("Anomaly prediction failed for %s", request.transaction_id, exc_info=True)
        raise HTTPException(status_code=500, detail="Advisory anomaly inference failed.")
