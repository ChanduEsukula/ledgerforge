"""LedgerForge PaySim Fraud Detection ML Foundation."""

from __future__ import annotations

from typing import Any

from ledgerforge_ml.data import (
    EXPECTED_PAYSIM_COLUMNS,
    EXPECTED_PAYSIM_HEADER,
    VALID_PAYSIM_TYPES,
    DatasetLoadResult,
    PaySimDataValidationError,
    PaySimRowError,
    PaySimSchemaError,
    compute_file_sha256,
    load_paysim_csv,
    validate_paysim_dataframe,
)
from ledgerforge_ml.evaluate import (
    EvaluationMetrics,
    ThresholdPolicy,
    evaluate_model_predictions,
    select_threshold_on_validation,
)
from ledgerforge_ml.features import (
    FEATURE_SCHEMA_VERSION,
    FORBIDDEN_PREAUTH_COLUMNS,
    MODEL_ARTIFACT_FORMAT_VERSION,
    PERMITTED_PREAUTH_COLUMNS,
    DeterministicRuleBaselineClassifier,
    FeatureLeakageError,
    FeatureSchemaValidationError,
    PaySimPreAuthFeatureExtractor,
    build_feature_pipeline,
    validate_scoring_inputs,
)
from ledgerforge_ml.predict import (
    AdvisoryRiskDecision,
    FraudPredictor,
    ModelLoadError,
    PredictionResult,
    PredictionStatus,
)
from ledgerforge_ml.splits import (
    ChronologicalSplitResult,
    SplitClassCounts,
    SplitError,
    SplitManifest,
    chronological_train_val_test_split,
)

__version__ = "0.1.0"

__all__ = [
    "EXPECTED_PAYSIM_COLUMNS",
    "EXPECTED_PAYSIM_HEADER",
    "VALID_PAYSIM_TYPES",
    "DatasetLoadResult",
    "PaySimDataValidationError",
    "PaySimRowError",
    "PaySimSchemaError",
    "compute_file_sha256",
    "load_paysim_csv",
    "validate_paysim_dataframe",
    "EvaluationMetrics",
    "ThresholdPolicy",
    "evaluate_model_predictions",
    "select_threshold_on_validation",
    "FEATURE_SCHEMA_VERSION",
    "FORBIDDEN_PREAUTH_COLUMNS",
    "PERMITTED_PREAUTH_COLUMNS",
    "FeatureLeakageError",
    "FeatureSchemaValidationError",
    "PaySimPreAuthFeatureExtractor",
    "build_feature_pipeline",
    "validate_scoring_inputs",
    "AdvisoryRiskDecision",
    "FraudPredictor",
    "ModelLoadError",
    "PredictionResult",
    "PredictionStatus",
    "ChronologicalSplitResult",
    "SplitClassCounts",
    "SplitError",
    "SplitManifest",
    "chronological_train_val_test_split",
    "MODEL_ARTIFACT_FORMAT_VERSION",
    "DeterministicRuleBaselineClassifier",
    "TrainingConfig",
    "TrainingRunResult",
    "run_training_pipeline",
]


def __getattr__(name: str) -> Any:
    if name in ("TrainingConfig", "TrainingRunResult", "run_training_pipeline"):
        from ledgerforge_ml import train

        return getattr(train, name)
    raise AttributeError(f"module {__name__!r} has no attribute {name!r}")
