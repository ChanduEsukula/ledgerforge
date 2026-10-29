"""Advisory fraud prediction contract and model artifact loader for LedgerForge.

All risk decisions returned by this module are strictly advisory (`is_advisory_only=True`,
`authoritative_accounting_impact="NONE"`) and cannot move money, modify account balances,
or alter double-entry ledger authorization.
"""

from __future__ import annotations

from collections.abc import Mapping, Sequence
from dataclasses import asdict, dataclass
from decimal import Decimal, InvalidOperation
from enum import StrEnum
import hashlib
import json
import io
import platform
from importlib.metadata import version
from pathlib import Path
from typing import Any

import joblib
import numpy as np
import pandas as pd

from ledgerforge_ml.data import MAX_IDENTIFIER_LENGTH, MAX_MONETARY_AMOUNT, VALID_PAYSIM_TYPES
from ledgerforge_ml.features import (
    FEATURE_SCHEMA_VERSION,
    FORBIDDEN_PREAUTH_COLUMNS,
    MODEL_ARTIFACT_FORMAT_VERSION,
    PERMITTED_PREAUTH_COLUMNS,
    select_preauth_columns,
)


class ModelLoadError(RuntimeError):
    """Raised when a model artifact is missing, corrupted, tampered with, or incompatible."""


class PredictionStatus(StrEnum):
    """Execution status of a fraud scoring request."""

    SCORED = "SCORED"
    UNSUPPORTED_INPUT = "UNSUPPORTED_INPUT"
    INVALID_INPUT = "INVALID_INPUT"
    MODEL_ERROR = "MODEL_ERROR"


class AdvisoryRiskDecision(StrEnum):
    """Advisory-only risk classification for demonstration and telemetry."""

    ADVISORY_ALLOW = "ADVISORY_ALLOW"
    ADVISORY_REVIEW = "ADVISORY_REVIEW"
    ADVISORY_HIGH_RISK = "ADVISORY_HIGH_RISK"
    NOT_APPLICABLE = "NOT_APPLICABLE"


@dataclass(frozen=True)
class PredictionResult:
    """Immutable, structured prediction contract returned by `FraudPredictor`."""

    model_version: str
    feature_schema_version: str
    threshold_version: str
    status: PredictionStatus
    probability_score: float | None
    selected_threshold: float | None
    review_threshold: float | None
    risk_decision: AdvisoryRiskDecision
    is_advisory_only: bool
    authoritative_accounting_impact: str
    reason: str
    errors: tuple[str, ...] = ()

    def __post_init__(self) -> None:
        if not self.is_advisory_only or self.authoritative_accounting_impact != "NONE":
            raise ValueError(
                "PredictionResult must always be advisory-only with zero authoritative accounting impact."
            )

    def to_dict(self) -> dict[str, Any]:
        d = asdict(self)
        d["status"] = str(self.status)
        d["risk_decision"] = str(self.risk_decision)
        d["errors"] = list(self.errors)
        return d

    def to_json(self) -> str:
        return json.dumps(self.to_dict(), sort_keys=True)


def _compute_file_sha256(path: Path) -> str:
    hasher = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(64 * 1024), b""):
            hasher.update(chunk)
    return hasher.hexdigest().lower()


def _has_more_than_two_decimals(value: Any) -> bool:
    try:
        dec = Decimal(str(value).strip())
        return not dec.is_finite() or dec != dec.quantize(Decimal("0.01"))
    except InvalidOperation:
        return True


class FraudPredictor:
    """Loads an approved LedgerForge fraud model artifact and scores transactions."""

    def __init__(
        self,
        *,
        pipeline: Any | None,
        model_version: str,
        feature_schema_version: str,
        threshold_version: str,
        selected_threshold: float | None,
        review_threshold: float | None,
        supported_transaction_types: set[str],
        load_error: str | None = None,
    ) -> None:
        self._pipeline = pipeline
        self.model_version = model_version
        self.feature_schema_version = feature_schema_version
        self.threshold_version = threshold_version
        self.selected_threshold = selected_threshold
        self.review_threshold = review_threshold
        self.supported_transaction_types = frozenset(supported_transaction_types)
        self._load_error = load_error

    @property
    def is_ready(self) -> bool:
        return self._pipeline is not None and self._load_error is None

    @classmethod
    def from_artifact_dir(
        cls,
        artifact_dir: str | Path,
        *,
        allowed_online_types: set[str] | None = None,
        verify_sha256: bool = True,
        trusted: bool = False,
        expected_artifact_sha256: str | None = None,
    ) -> FraudPredictor:
        """Load and verify a model artifact directory produced by `ledgerforge_ml.train`."""
        if not trusted:
            raise ModelLoadError(
                "joblib can execute arbitrary code. Set trusted=True only for artifacts "
                "from a trusted producer in a directory protected from untrusted writes. "
                "A co-located SHA-256 manifest is not proof of provenance."
            )
        dir_path = Path(artifact_dir).resolve()
        if not dir_path.is_dir():
            raise ModelLoadError(f"Model artifact directory does not exist: {dir_path}")

        manifest_path = dir_path / "manifest.json"
        if not manifest_path.is_file():
            raise ModelLoadError(f"Missing manifest.json in artifact directory: {dir_path}")

        try:
            manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        except Exception as exc:
            raise ModelLoadError(f"Failed to parse manifest.json: {exc}") from exc

        if not isinstance(manifest, dict):
            raise ModelLoadError("manifest.json root must be a JSON object.")

        if manifest.get("artifact_format_version") != MODEL_ARTIFACT_FORMAT_VERSION:
            raise ModelLoadError("Unsupported manifest artifact_format_version.")
        if manifest.get("feature_schema_version") != FEATURE_SCHEMA_VERSION:
            raise ModelLoadError("Unsupported manifest feature_schema_version.")
        dependencies = manifest.get("dependencies")
        if not isinstance(dependencies, dict):
            raise ModelLoadError("Missing dependency versions in manifest.")
        runtime = {name: version(name) for name in ("numpy", "pandas", "scikit-learn", "scipy", "joblib")}
        runtime["python"] = platform.python_version()
        for name, current in runtime.items():
            if dependencies.get(name) != current:
                raise ModelLoadError(f"Incompatible {name} version: expected {dependencies.get(name)}, runtime {current}.")
        artifact_rel = manifest.get("artifact_file")
        if not isinstance(artifact_rel, str) or not artifact_rel or Path(artifact_rel).is_absolute():
            raise ModelLoadError("artifact_file must be a relative path within the artifact directory.")
        model_path = (dir_path / artifact_rel).resolve()
        if not model_path.is_relative_to(dir_path):
            raise ModelLoadError("artifact_file escapes the artifact directory.")
        if not model_path.is_file():
            raise ModelLoadError(f"Missing model binary '{artifact_rel}' in {dir_path}")
        try:
            # Hash and deserialize the same bytes to avoid replacement between reads.
            artifact_bytes = model_path.read_bytes()
        except OSError as exc:
            raise ModelLoadError(f"Failed to read model binary: {exc}") from exc
        actual_sha = hashlib.sha256(artifact_bytes).hexdigest()
        if verify_sha256 or expected_artifact_sha256 is not None:
            expected_sha = expected_artifact_sha256 or manifest.get("artifact_sha256")
            if (not isinstance(expected_sha, str) or len(expected_sha) != 64
                    or any(c not in "0123456789abcdef" for c in expected_sha.lower())):
                raise ModelLoadError("Missing or invalid artifact_sha256.")
            if actual_sha != expected_sha.lower():
                raise ModelLoadError(f"Model artifact SHA-256 mismatch: expected '{expected_sha}', got '{actual_sha}'.")
        try:
            payload = joblib.load(io.BytesIO(artifact_bytes))
        except Exception as exc:
            raise ModelLoadError(f"Failed to deserialize model artifact: {exc}") from exc

        return cls._from_loaded_payload(
            payload,
            manifest=manifest,
            allowed_online_types=allowed_online_types,
        )

    @classmethod
    def try_load(
        cls,
        artifact_dir: str | Path,
        *,
        allowed_online_types: set[str] | None = None,
        trusted: bool = False,
        expected_artifact_sha256: str | None = None,
    ) -> FraudPredictor:
        """Attempt to load an artifact directory; return a safe degraded predictor on failure."""
        try:
            return cls.from_artifact_dir(
                artifact_dir,
                allowed_online_types=allowed_online_types,
                verify_sha256=True,
                trusted=trusted,
                expected_artifact_sha256=expected_artifact_sha256,
            )
        except Exception as exc:
            return cls(
                pipeline=None,
                model_version="unavailable",
                feature_schema_version=FEATURE_SCHEMA_VERSION,
                threshold_version="unavailable",
                selected_threshold=None,
                review_threshold=None,
                supported_transaction_types=set(allowed_online_types or VALID_PAYSIM_TYPES),
                load_error=str(exc),
            )

    @classmethod
    def _from_loaded_payload(
        cls,
        payload: Any,
        *,
        manifest: dict[str, Any] | None = None,
        allowed_online_types: set[str] | None = None,
    ) -> FraudPredictor:
        if not isinstance(payload, dict):
            raise ModelLoadError("Serialized model payload must be a dictionary bundle.")

        fmt_version = payload.get("artifact_format_version")
        if fmt_version != MODEL_ARTIFACT_FORMAT_VERSION:
            raise ModelLoadError(
                f"Unsupported artifact_format_version '{fmt_version}'. "
                f"Expected '{MODEL_ARTIFACT_FORMAT_VERSION}'."
            )

        schema_version = payload.get("feature_schema_version")
        if schema_version != FEATURE_SCHEMA_VERSION:
            raise ModelLoadError(
                f"Incompatible feature_schema_version '{schema_version}'. "
                f"Expected '{FEATURE_SCHEMA_VERSION}'."
            )

        pipeline = payload.get("pipeline")
        if pipeline is None or not hasattr(pipeline, "predict_proba"):
            raise ModelLoadError("Model payload does not contain a valid scikit-learn estimator with predict_proba.")

        if not np.array_equal(getattr(pipeline, "classes_", None), [0, 1]):
            raise ModelLoadError("Model must expose binary classes_ in [0, 1] order.")

        threshold_policy = payload.get("threshold_policy")
        if not isinstance(threshold_policy, dict):
            raise ModelLoadError("Model payload is missing 'threshold_policy'.")

        selected_threshold = threshold_policy.get("selected_threshold")
        review_threshold = threshold_policy.get("review_threshold")
        threshold_version = str(threshold_policy.get("threshold_version", "unknown"))

        if (
            isinstance(selected_threshold, bool)
            or not isinstance(selected_threshold, (int, float))
            or not np.isfinite(selected_threshold)
            or not (0.0 < float(selected_threshold) < 1.0)
        ):
            raise ModelLoadError(f"Invalid selected_threshold in artifact: {selected_threshold}")

        selected_t = float(selected_threshold)
        if (isinstance(review_threshold, bool) or not isinstance(review_threshold, (int, float))
                or not np.isfinite(review_threshold) or not 0 <= review_threshold <= selected_t):
            raise ModelLoadError("Invalid review_threshold in artifact.")
        review_t = float(review_threshold)
        if not isinstance(threshold_policy.get("threshold_version"), str) or not threshold_version:
            raise ModelLoadError("Invalid threshold_version.")
        model_version = payload.get("model_version")
        if not isinstance(model_version, str) or not model_version:
            raise ModelLoadError("Invalid model_version.")
        if manifest is not None:
            for key in ("model_version", "feature_schema_version", "artifact_format_version",
                        "permitted_preauth_columns", "supported_transaction_types", "threshold_policy",
                        "seed", "input_dataset_sha256"):
                if manifest.get(key) != payload.get(key):
                    raise ModelLoadError(f"Metadata mismatch between manifest and artifact: {key}.")
            for key in ("selected_threshold", "review_threshold", "threshold_version"):
                if manifest.get(key) != threshold_policy.get(key):
                    raise ModelLoadError(f"Threshold metadata mismatch: {key}.")
        if payload.get("permitted_preauth_columns") != list(PERMITTED_PREAUTH_COLUMNS):
            raise ModelLoadError("Invalid permitted_preauth_columns.")
        types = payload.get("supported_transaction_types")
        if (not isinstance(types, list) or not types or any(not isinstance(t, str) for t in types)
                or not set(types).issubset(VALID_PAYSIM_TYPES)):
            raise ModelLoadError("Invalid supported_transaction_types.")
        artifact_types = set(types)
        if allowed_online_types is not None:
            unknown = set(allowed_online_types) - set(VALID_PAYSIM_TYPES)
            if unknown:
                raise ModelLoadError(f"Invalid allowed_online_types: {sorted(unknown)}")
            supported_types = artifact_types & set(allowed_online_types)
        else:
            supported_types = artifact_types

        return cls(
            pipeline=pipeline,
            model_version=model_version,
            feature_schema_version=str(schema_version),
            threshold_version=threshold_version,
            selected_threshold=selected_t,
            review_threshold=review_t,
            supported_transaction_types=supported_types,
            load_error=None,
        )

    def predict_transaction(
        self,
        transaction: Mapping[str, Any],
        *,
        override_threshold: float | None = None,
    ) -> PredictionResult:
        """Score a single pre-authorization transaction dictionary and return a `PredictionResult`."""
        if not self.is_ready:
            return self._build_result(
                status=PredictionStatus.MODEL_ERROR,
                probability_score=None,
                threshold=None,
                review_threshold=None,
                threshold_version=self.threshold_version,
                risk_decision=AdvisoryRiskDecision.NOT_APPLICABLE,
                reason=f"Model artifact is unavailable or failed integrity verification: {self._load_error}",
                errors=(self._load_error or "Model not loaded.",),
            )

        if not isinstance(transaction, Mapping):
            return self._build_result(
                status=PredictionStatus.INVALID_INPUT,
                probability_score=None,
                threshold=self.selected_threshold,
                review_threshold=self.review_threshold,
                threshold_version=self.threshold_version,
                risk_decision=AdvisoryRiskDecision.NOT_APPLICABLE,
                reason="Transaction payload must be a mapping/dictionary.",
                errors=("Transaction payload must be a mapping/dictionary.",),
            )

        # Validate override_threshold if provided
        active_threshold = self.selected_threshold
        active_review_threshold = self.review_threshold
        active_threshold_version = self.threshold_version
        if override_threshold is not None:
            if (
                not isinstance(override_threshold, (int, float))
                or not np.isfinite(override_threshold)
                or not (0.0 < float(override_threshold) < 1.0)
            ):
                return self._build_result(
                    status=PredictionStatus.INVALID_INPUT,
                    probability_score=None,
                    threshold=None,
                    review_threshold=None,
                    threshold_version="custom-invalid",
                    risk_decision=AdvisoryRiskDecision.NOT_APPLICABLE,
                    reason=f"override_threshold must be in (0.0, 1.0); got {override_threshold}.",
                    errors=(f"override_threshold must be in (0.0, 1.0); got {override_threshold}.",),
                )
            active_threshold = float(override_threshold)
            active_review_threshold = float(active_threshold * 0.5)
            active_threshold_version = f"{self.threshold_version}+override({active_threshold:.4f})"

        validation_status, errors, normalized_row = self._validate_single_transaction(transaction)
        if validation_status != PredictionStatus.SCORED or normalized_row is None:
            return self._build_result(
                status=validation_status,
                probability_score=None,
                threshold=active_threshold,
                review_threshold=active_review_threshold,
                threshold_version=active_threshold_version,
                risk_decision=AdvisoryRiskDecision.NOT_APPLICABLE,
                reason="; ".join(errors),
                errors=tuple(errors),
            )

        try:
            df = pd.DataFrame([normalized_row])
            X = select_preauth_columns(df)
            probabilities = np.asarray(self._pipeline.predict_proba(X), dtype=float)
            if (probabilities.shape != (1, 2) or not np.isfinite(probabilities).all()
                    or (probabilities < 0).any() or (probabilities > 1).any()
                    or not np.allclose(probabilities.sum(axis=1), 1)):
                raise ValueError("Model returned invalid binary probabilities.")
            proba = float(probabilities[0, 1])
        except Exception as exc:
            return self._build_result(
                status=PredictionStatus.MODEL_ERROR,
                probability_score=None,
                threshold=active_threshold,
                review_threshold=active_review_threshold,
                threshold_version=active_threshold_version,
                risk_decision=AdvisoryRiskDecision.NOT_APPLICABLE,
                reason=f"Model inference failed: {exc}",
                errors=(str(exc),),
            )

        assert active_threshold is not None
        assert active_review_threshold is not None
        decision, reason = self._classify_probability(
            proba=proba,
            threshold=active_threshold,
            review_threshold=active_review_threshold,
        )

        return self._build_result(
            status=PredictionStatus.SCORED,
            probability_score=proba,
            threshold=active_threshold,
            review_threshold=active_review_threshold,
            threshold_version=active_threshold_version,
            risk_decision=decision,
            reason=reason,
            errors=(),
        )

    def predict_batch(
        self,
        records: Sequence[Mapping[str, Any]] | pd.DataFrame,
        *,
        override_threshold: float | None = None,
    ) -> list[PredictionResult]:
        """Score a sequence of transaction mappings or a DataFrame row-by-row with full validation."""
        if isinstance(records, pd.DataFrame):
            row_dicts = records.to_dict(orient="records")
        else:
            row_dicts = list(records)
        return [
            self.predict_transaction(row, override_threshold=override_threshold)
            for row in row_dicts
        ]

    def _validate_single_transaction(
        self,
        tx: Mapping[str, Any],
    ) -> tuple[PredictionStatus, list[str], dict[str, Any] | None]:
        errors: list[str] = []

        # 1. Reject forbidden post-transaction or label columns
        present_forbidden = [c for c in FORBIDDEN_PREAUTH_COLUMNS if c in tx]
        if present_forbidden:
            errors.append(
                f"Forbidden leakage columns present in scoring request: {present_forbidden}."
            )
            return PredictionStatus.INVALID_INPUT, errors, None

        # 2. Check missing required columns
        missing = [c for c in PERMITTED_PREAUTH_COLUMNS if c not in tx or tx[c] is None]
        if missing:
            errors.append(f"Missing required pre-authorization fields: {missing}.")
            return PredictionStatus.INVALID_INPUT, errors, None

        # 3. Validate transaction type first to distinguish UNSUPPORTED_INPUT vs INVALID_INPUT
        raw_type = tx["type"]
        if not isinstance(raw_type, str) or not raw_type.strip():
            return (
                PredictionStatus.INVALID_INPUT,
                ["Field 'type' must be a non-empty string."],
                None,
            )
        tx_type = raw_type.strip()
        if tx_type not in VALID_PAYSIM_TYPES:
            return (
                PredictionStatus.UNSUPPORTED_INPUT,
                [
                    f"Transaction type '{tx_type}' is not a valid PaySim transaction type "
                    f"({list(VALID_PAYSIM_TYPES)})."
                ],
                None,
            )
        if tx_type not in self.supported_transaction_types:
            return (
                PredictionStatus.UNSUPPORTED_INPUT,
                [
                    f"Transaction type '{tx_type}' is excluded by online predictor policy "
                    f"(supported: {sorted(self.supported_transaction_types)})."
                ],
                None,
            )

        # 4. Validate step
        raw_step = tx["step"]
        if isinstance(raw_step, bool) or not isinstance(raw_step, (int, np.integer)):
            errors.append("Field 'step' must be a positive integer >= 1.")
        elif not 1 <= int(raw_step) <= 2_147_483_647:
            errors.append("Field 'step' must be a positive integer >= 1.")

        # 5. Validate monetary fields
        monetary_values: dict[str, float] = {}
        for col, allow_zero in (
            ("amount", False),
            ("oldbalanceOrg", True),
            ("oldbalanceDest", True),
        ):
            val = tx[col]
            if isinstance(val, bool) or not isinstance(val, (int, float, Decimal, np.number, str)):
                errors.append(f"Field '{col}' must be a valid finite number.")
                continue
            try:
                dec = Decimal(str(val).strip())
            except InvalidOperation:
                errors.append(f"Field '{col}' must be a valid decimal number.")
                continue
            if not dec.is_finite():
                errors.append(f"Field '{col}' must be finite.")
                continue
            if _has_more_than_two_decimals(val):
                errors.append(f"Field '{col}' must have at most two decimal places.")
                continue
            if allow_zero:
                if dec < Decimal("0") or dec > MAX_MONETARY_AMOUNT:
                    errors.append(
                        f"Field '{col}' must be between 0.00 and {MAX_MONETARY_AMOUNT}."
                    )
                    continue
            else:
                if dec <= Decimal("0") or dec > MAX_MONETARY_AMOUNT:
                    errors.append(
                        f"Field '{col}' must be > 0.00 and <= {MAX_MONETARY_AMOUNT}."
                    )
                    continue
            monetary_values[col] = float(dec)

        # 6. Validate participant identifiers
        for id_col in ("nameOrig", "nameDest"):
            raw_id = tx[id_col]
            if not isinstance(raw_id, str) or not raw_id.strip():
                errors.append(f"Field '{id_col}' must be a non-empty string.")
                continue
            cleaned_id = raw_id.strip()
            if len(cleaned_id) > MAX_IDENTIFIER_LENGTH:
                errors.append(
                    f"Field '{id_col}' exceeds maximum length of {MAX_IDENTIFIER_LENGTH} characters."
                )
            elif cleaned_id[0] not in ("C", "M"):
                errors.append(
                    f"Field '{id_col}' must start with participant prefix 'C' or 'M'."
                )

        if not errors and tx_type == "TRANSFER":
            orig_id = str(tx["nameOrig"]).strip()
            dest_id = str(tx["nameDest"]).strip()
            if not orig_id.startswith("C") or not dest_id.startswith("C"):
                errors.append(
                    "TRANSFER transaction participants must both have customer identifiers starting with 'C'."
                )

        if errors:
            return PredictionStatus.INVALID_INPUT, errors, None

        normalized = {
            "step": int(tx["step"]),
            "type": tx_type,
            "amount": monetary_values["amount"],
            "nameOrig": str(tx["nameOrig"]).strip(),
            "oldbalanceOrg": monetary_values["oldbalanceOrg"],
            "nameDest": str(tx["nameDest"]).strip(),
            "oldbalanceDest": monetary_values["oldbalanceDest"],
        }
        return PredictionStatus.SCORED, [], normalized

    @staticmethod
    def _classify_probability(
        *,
        proba: float,
        threshold: float,
        review_threshold: float,
    ) -> tuple[AdvisoryRiskDecision, str]:
        if proba >= threshold:
            return (
                AdvisoryRiskDecision.ADVISORY_HIGH_RISK,
                f"Advisory fraud probability {proba:.4f} >= high-risk threshold {threshold:.4f}.",
            )
        if proba >= review_threshold:
            return (
                AdvisoryRiskDecision.ADVISORY_REVIEW,
                f"Advisory fraud probability {proba:.4f} >= review threshold {review_threshold:.4f} "
                f"and < high-risk threshold {threshold:.4f}.",
            )
        return (
            AdvisoryRiskDecision.ADVISORY_ALLOW,
            f"Advisory fraud probability {proba:.4f} < review threshold {review_threshold:.4f}.",
        )

    def _build_result(
        self,
        *,
        status: PredictionStatus,
        probability_score: float | None,
        threshold: float | None,
        review_threshold: float | None,
        threshold_version: str,
        risk_decision: AdvisoryRiskDecision,
        reason: str,
        errors: tuple[str, ...],
    ) -> PredictionResult:
        return PredictionResult(
            model_version=self.model_version,
            feature_schema_version=self.feature_schema_version,
            threshold_version=threshold_version,
            status=status,
            probability_score=probability_score,
            selected_threshold=threshold,
            review_threshold=review_threshold,
            risk_decision=risk_decision,
            is_advisory_only=True,
            authoritative_accounting_impact="NONE",
            reason=reason,
            errors=errors,
        )
