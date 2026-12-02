# syntax=docker/dockerfile:1.7
# Production CPU-only Dockerfile for LedgerForge ML Intelligence Service (FastAPI).
# Loads frozen serialized model artifacts from /app/artifacts/models/.
FROM python:3.13-slim

ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    PIP_NO_CACHE_DIR=1 \
    PYTHONPATH=/app/src \
    LEDGERFORGE_ML_ENV=production \
    LEDGERFORGE_ML_RATE_LIMIT_PER_MIN=60 \
    OMP_NUM_THREADS=1 \
    OPENBLAS_NUM_THREADS=1 \
    MKL_NUM_THREADS=1

WORKDIR /app

# Minimal system runtime libraries (libgomp1 required by scikit-learn / OpenMP)
# Apply Debian security upgrades (e.g., libzstd1) before installing runtime libs.
RUN apt-get update \
    && apt-get upgrade -y --no-install-recommends \
    && apt-get install -y --no-install-recommends libgomp1 \
    && rm -rf /var/lib/apt/lists/*

# Install CPU-only PyTorch (pinned to match artifact serialization environment)
RUN pip install --no-cache-dir --extra-index-url https://download.pytorch.org/whl/cpu \
    torch==2.15.0

# Install pinned inference runtime dependencies matching artifact serialization versions
RUN pip install --no-cache-dir \
    fastapi==0.136.1 \
    starlette==1.3.1 \
    uvicorn==0.46.0 \
    pydantic==2.13.3 \
    numpy==2.3.1 \
    pandas==2.3.2 \
    scikit-learn==1.8.0 \
    joblib==1.5.2 \
    shap==0.54.1 \
    && pip uninstall -y pip \
    && rm -rf /usr/local/lib/python3.13/ensurepip/_bundled

# Copy package source and pre-trained frozen model artifacts
COPY src/ /app/src/
COPY artifacts/ /app/artifacts/

# Non-root execution for container security
RUN groupadd --gid 1001 appgroup \
    && useradd --uid 1001 --gid appgroup --shell /usr/sbin/nologin --no-create-home appuser \
    && chown -R appuser:appgroup /app

USER appuser

EXPOSE 8001

HEALTHCHECK --interval=30s --timeout=4s --start-period=15s --retries=3 \
    CMD python -c "import urllib.request; r=urllib.request.urlopen('http://127.0.0.1:8001/health/live', timeout=3); assert r.status==200" || exit 1

CMD ["python", "-m", "uvicorn", "ledgerforge_ml.service.main:app", "--host", "0.0.0.0", "--port", "8001", "--workers", "1", "--timeout-keep-alive", "5"]
