"""PaySim CSV dataset ingestion, SHA-256 fingerprinting, and schema validation.

Uses the column contract and a stricter supported-type/participant subset of
`Banking.Infrastructure.PaySim.PaySimCsvParser` in the .NET backend.
"""

from __future__ import annotations

from dataclasses import asdict, dataclass
from decimal import Decimal, InvalidOperation
import hashlib
import re
from pathlib import Path
from typing import Any

import numpy as np
import pandas as pd

EXPECTED_PAYSIM_HEADER: str = (
    "step,type,amount,nameOrig,oldbalanceOrg,newbalanceOrig,"
    "nameDest,oldbalanceDest,newbalanceDest,isFraud,isFlaggedFraud"
)

EXPECTED_PAYSIM_COLUMNS: tuple[str, ...] = (
    "step",
    "type",
    "amount",
    "nameOrig",
    "oldbalanceOrg",
    "newbalanceOrig",
    "nameDest",
    "oldbalanceDest",
    "newbalanceDest",
    "isFraud",
    "isFlaggedFraud",
)

VALID_PAYSIM_TYPES: tuple[str, ...] = (
    "CASH_IN",
    "CASH_OUT",
    "DEBIT",
    "PAYMENT",
    "TRANSFER",
)

MAX_MONETARY_AMOUNT: Decimal = Decimal("999999999.99")
MAX_IDENTIFIER_LENGTH: int = 64


class PaySimSchemaError(ValueError):
    """Raised when a PaySim CSV header or DataFrame column schema is invalid."""


class PaySimDataValidationError(ValueError):
    """Raised when PaySim rows fail domain or type validation in strict mode."""


@dataclass(frozen=True)
class PaySimRowError:
    """Structured validation failure for a single CSV line."""

    source_row_number: int
    raw_row_sha256: str
    error_reason: str
    raw_line: str

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


@dataclass(frozen=True)
class DatasetLoadResult:
    """Result of loading and validating a PaySim CSV dataset."""

    dataframe: pd.DataFrame
    dataset_sha256: str
    source_path: str
    total_rows_read: int
    valid_row_count: int
    invalid_row_count: int
    invalid_rows: tuple[PaySimRowError, ...]

    def summary_dict(self) -> dict[str, Any]:
        fraud_count = int(self.dataframe["isFraud"].sum()) if not self.dataframe.empty else 0
        flagged_count = int(self.dataframe["isFlaggedFraud"].sum()) if not self.dataframe.empty else 0
        type_counts = (
            {str(k): int(v) for k, v in self.dataframe["type"].value_counts().to_dict().items()}
            if not self.dataframe.empty
            else {}
        )
        return {
            "source_path": self.source_path,
            "dataset_sha256": self.dataset_sha256,
            "total_rows_read": self.total_rows_read,
            "valid_row_count": self.valid_row_count,
            "invalid_row_count": self.invalid_row_count,
            "fraud_count": fraud_count,
            "non_fraud_count": self.valid_row_count - fraud_count,
            "fraud_rate": float(fraud_count / self.valid_row_count) if self.valid_row_count > 0 else 0.0,
            "flagged_fraud_count": flagged_count,
            "transaction_type_counts": type_counts,
        }


def compute_file_sha256(file_path: str | Path) -> str:
    """Compute lowercase hex SHA-256 digest of a file."""
    path = Path(file_path)
    if not path.is_file():
        raise FileNotFoundError(f"PaySim CSV file not found: {path}")

    hasher = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(64 * 1024), b""):
            hasher.update(chunk)
    return hasher.hexdigest().lower()


def compute_line_sha256(raw_line: str) -> str:
    """Compute lowercase hex SHA-256 digest of a raw CSV line (matching .NET parser)."""
    return hashlib.sha256(raw_line.encode("utf-8")).hexdigest().lower()


def _has_more_than_two_decimal_places(raw_num: str) -> bool:
    dot_index = raw_num.find(".")
    if dot_index < 0:
        return False
    return (len(raw_num) - dot_index - 1) > 2


def _parse_monetary_field(
    raw_value: str,
    field_name: str,
    *,
    allow_zero: bool,
) -> tuple[float | None, str | None]:
    cleaned = raw_value.strip()
    if not cleaned:
        return None, f"{field_name} cannot be empty."
    if _has_more_than_two_decimal_places(cleaned):
        return (
            None,
            f"{field_name} must have at most two decimal places.",
        )
    try:
        dec = Decimal(cleaned)
    except InvalidOperation:
        return None, f"{field_name} must be a valid decimal number."

    if not dec.is_finite():
        return None, f"{field_name} must be finite."

    if allow_zero:
        if dec < Decimal("0") or dec > MAX_MONETARY_AMOUNT:
            return (
                None,
                f"{field_name} must be a non-negative decimal with at most two decimal places and within range.",
            )
    else:
        if dec <= Decimal("0") or dec > MAX_MONETARY_AMOUNT:
            return (
                None,
                f"{field_name} must be greater than zero with at most two decimal places and within range.",
            )

    if re.fullmatch(r"[0-9]+(?:\.[0-9]{0,2})?", cleaned) is None:
        return None, f"{field_name} must be a valid decimal number."
    return float(dec), None


def load_paysim_csv(
    file_path: str | Path,
    *,
    strict: bool = True,
    max_rows: int | None = None,
    allowed_types: set[str] | None = None,
) -> DatasetLoadResult:
    """Load and validate a PaySim CSV file according to the verified LedgerForge schema.

    Parameters
    ----------
    file_path:
        Path to the PaySim CSV file.
    strict:
        If True (default), raises `PaySimDataValidationError` if any row is malformed
        or violates domain constraints. If False, records invalid rows in `invalid_rows`
        and returns only valid rows in `dataframe`.
    max_rows:
        Optional maximum number of data rows to read.
    allowed_types:
        Optional subset of valid PaySim transaction types to retain.
    """
    path = Path(file_path)
    if not path.is_file():
        raise FileNotFoundError(f"PaySim CSV file not found: {path}")

    if max_rows is not None and max_rows <= 0:
        raise ValueError("max_rows must be greater than zero when specified.")

    dataset_sha256 = compute_file_sha256(path)
    valid_type_set = set(VALID_PAYSIM_TYPES)
    if allowed_types is not None:
        unknown = set(allowed_types) - valid_type_set
        if unknown:
            raise ValueError(f"Unsupported transaction types in allowed_types: {sorted(unknown)}")

    valid_records: list[dict[str, Any]] = []
    invalid_rows: list[PaySimRowError] = []
    total_rows_read = 0
    last_valid_step = 1

    with path.open("r", encoding="utf-8") as f:
        header_line = f.readline()
        if not header_line:
            raise PaySimSchemaError("PaySim CSV file is empty; expected header row.")

        cleaned_header = header_line.lstrip("\ufeff").strip()
        if cleaned_header != EXPECTED_PAYSIM_HEADER:
            raise PaySimSchemaError(
                f"Invalid PaySim CSV header. Expected: '{EXPECTED_PAYSIM_HEADER}', Actual: '{cleaned_header}'"
            )

        line_number = 1
        for raw_line_with_newline in f:
            line_number += 1
            raw_line = raw_line_with_newline.rstrip("\r\n")
            if not raw_line.strip():
                continue

            total_rows_read += 1
            if max_rows is not None and total_rows_read > max_rows:
                total_rows_read -= 1
                break

            row_sha256 = compute_line_sha256(raw_line)
            parsed_row, error_reason, updated_step = _parse_and_validate_row(
                line_number=line_number,
                raw_line=raw_line,
                row_sha256=row_sha256,
                last_valid_step=last_valid_step,
                valid_type_set=valid_type_set,
            )

            if error_reason is not None or parsed_row is None:
                err = PaySimRowError(
                    source_row_number=line_number,
                    raw_row_sha256=row_sha256,
                    error_reason=error_reason or "Unknown row validation error.",
                    raw_line=raw_line,
                )
                if strict:
                    raise PaySimDataValidationError(
                        f"Row {line_number} failed PaySim validation: {err.error_reason}"
                    )
                invalid_rows.append(err)
                continue

            last_valid_step = updated_step
            if allowed_types is not None and parsed_row["type"] not in allowed_types:
                continue

            valid_records.append(parsed_row)

    if not valid_records:
        raise PaySimDataValidationError("PaySim CSV contained zero valid data rows.")

    df = pd.DataFrame.from_records(valid_records)
    df = _enforce_dataframe_dtypes(df)
    reject_duplicate_events(df)

    return DatasetLoadResult(
        dataframe=df,
        dataset_sha256=dataset_sha256,
        source_path=str(path.resolve()),
        total_rows_read=total_rows_read,
        valid_row_count=len(df),
        invalid_row_count=len(invalid_rows),
        invalid_rows=tuple(invalid_rows),
    )


def _parse_and_validate_row(
    *,
    line_number: int,
    raw_line: str,
    row_sha256: str,
    last_valid_step: int,
    valid_type_set: set[str],
) -> tuple[dict[str, Any] | None, str | None, int]:
    parts = raw_line.split(",")
    if len(parts) != 11:
        return (
            None,
            f"Row contains {len(parts)} columns; expected 11.",
            last_valid_step,
        )

    # 0: step
    step_str = parts[0].strip()
    if len(step_str) > 10 or re.fullmatch(r"[0-9]+", step_str) is None:
        return None, "Step must be a positive integer.", last_valid_step
    step = int(step_str)
    if step < 1 or step > 2_147_483_647:
        return None, "Step must be a positive integer.", last_valid_step
    if step < last_valid_step:
        return (
            None,
            f"Step value {step} decreases from previous step {last_valid_step}.",
            last_valid_step,
        )

    # 1: type
    tx_type = parts[1].strip()
    if not tx_type:
        return None, "Type cannot be empty.", last_valid_step
    if tx_type not in valid_type_set:
        return (
            None,
            f"Unsupported transaction type '{tx_type}'. Expected one of {sorted(valid_type_set)}.",
            last_valid_step,
        )

    # 2: amount
    amount, err = _parse_monetary_field(parts[2], "Amount", allow_zero=False)
    if err is not None or amount is None:
        return None, err, last_valid_step

    # 3: nameOrig
    name_orig = parts[3].strip()
    if not name_orig or len(name_orig) > MAX_IDENTIFIER_LENGTH:
        return None, "nameOrig must be non-empty and at most 64 characters.", last_valid_step
    if name_orig[0] not in ("C", "M"):
        return None, "nameOrig must start with participant prefix 'C' or 'M'.", last_valid_step

    # 4: oldbalanceOrg
    oldbalance_org, err = _parse_monetary_field(parts[4], "oldbalanceOrg", allow_zero=True)
    if err is not None or oldbalance_org is None:
        return None, err, last_valid_step

    # 5: newbalanceOrig
    newbalance_orig, err = _parse_monetary_field(parts[5], "newbalanceOrig", allow_zero=True)
    if err is not None or newbalance_orig is None:
        return None, err, last_valid_step

    # 6: nameDest
    name_dest = parts[6].strip()
    if not name_dest or len(name_dest) > MAX_IDENTIFIER_LENGTH:
        return None, "nameDest must be non-empty and at most 64 characters.", last_valid_step
    if name_dest[0] not in ("C", "M"):
        return None, "nameDest must start with participant prefix 'C' or 'M'.", last_valid_step

    # 7: oldbalanceDest
    oldbalance_dest, err = _parse_monetary_field(parts[7], "oldbalanceDest", allow_zero=True)
    if err is not None or oldbalance_dest is None:
        return None, err, last_valid_step

    # 8: newbalanceDest
    newbalance_dest, err = _parse_monetary_field(parts[8], "newbalanceDest", allow_zero=True)
    if err is not None or newbalance_dest is None:
        return None, err, last_valid_step

    # 9: isFraud
    is_fraud_str = parts[9].strip()
    if is_fraud_str not in ("0", "1"):
        return None, "isFraud must be 0 or 1.", last_valid_step
    is_fraud = int(is_fraud_str)

    # 10: isFlaggedFraud
    is_flagged_str = parts[10].strip()
    if is_flagged_str not in ("0", "1"):
        return None, "isFlaggedFraud must be 0 or 1.", last_valid_step
    is_flagged_fraud = int(is_flagged_str)

    # TRANSFER customer identifier requirement (matching PaySimCsvParser.cs)
    if tx_type == "TRANSFER":
        if not name_orig.startswith("C") or not name_dest.startswith("C"):
            return (
                None,
                "TRANSFER transaction participants must both have customer identifiers starting with 'C'.",
                last_valid_step,
            )

    return (
        {
            "source_row_number": line_number,
            "raw_row_sha256": row_sha256,
            "step": step,
            "type": tx_type,
            "amount": amount,
            "nameOrig": name_orig,
            "oldbalanceOrg": oldbalance_org,
            "newbalanceOrig": newbalance_orig,
            "nameDest": name_dest,
            "oldbalanceDest": oldbalance_dest,
            "newbalanceDest": newbalance_dest,
            "isFraud": is_fraud,
            "isFlaggedFraud": is_flagged_fraud,
        },
        None,
        step,
    )


def _enforce_dataframe_dtypes(df: pd.DataFrame) -> pd.DataFrame:
    result = df.copy()
    result["step"] = result["step"].astype("int64")
    result["type"] = result["type"].astype("string")
    result["amount"] = result["amount"].astype("float64")
    result["nameOrig"] = result["nameOrig"].astype("string")
    result["oldbalanceOrg"] = result["oldbalanceOrg"].astype("float64")
    result["newbalanceOrig"] = result["newbalanceOrig"].astype("float64")
    result["nameDest"] = result["nameDest"].astype("string")
    result["oldbalanceDest"] = result["oldbalanceDest"].astype("float64")
    result["newbalanceDest"] = result["newbalanceDest"].astype("float64")
    result["isFraud"] = result["isFraud"].astype("int64")
    result["isFlaggedFraud"] = result["isFlaggedFraud"].astype("int64")
    return result


def validate_paysim_dataframe(
    df: pd.DataFrame,
    *,
    require_target: bool = True,
    enforce_monotonic_step: bool = True,
) -> None:
    """Validate an in-memory DataFrame against the PaySim schema and domain rules."""
    if not isinstance(df, pd.DataFrame):
        raise PaySimSchemaError("Expected a pandas DataFrame.")
    if df.empty:
        raise PaySimDataValidationError("DataFrame cannot be empty.")

    required_cols = list(EXPECTED_PAYSIM_COLUMNS) if require_target else [
        c for c in EXPECTED_PAYSIM_COLUMNS if c not in ("isFraud", "isFlaggedFraud")
    ]
    missing = [c for c in required_cols if c not in df.columns]
    if missing:
        raise PaySimSchemaError(f"Missing required PaySim columns: {missing}")

    if df[required_cols].isna().any().any():
        na_cols = [c for c in required_cols if df[c].isna().any()]
        raise PaySimDataValidationError(f"Null/NaN values found in columns: {na_cols}")

    if not pd.api.types.is_integer_dtype(df["step"]) or (df["step"] < 1).any():
        raise PaySimDataValidationError("Column 'step' must contain positive integers >= 1.")

    if enforce_monotonic_step and not df["step"].is_monotonic_increasing:
        raise PaySimDataValidationError("Column 'step' must be monotonically non-decreasing.")

    invalid_types = set(df["type"].astype(str).unique()) - set(VALID_PAYSIM_TYPES)
    if invalid_types:
        raise PaySimDataValidationError(f"Invalid transaction types found: {sorted(invalid_types)}")

    numeric_cols = ["amount", "oldbalanceOrg", "oldbalanceDest"]
    if "newbalanceOrig" in df.columns:
        numeric_cols.append("newbalanceOrig")
    if "newbalanceDest" in df.columns:
        numeric_cols.append("newbalanceDest")

    for col in numeric_cols:
        if not pd.api.types.is_numeric_dtype(df[col]):
            raise PaySimDataValidationError(f"Column '{col}' must be numeric.")
        values = df[col].to_numpy(dtype="float64")
        if not np.isfinite(values).all():
            raise PaySimDataValidationError(f"Column '{col}' contains non-finite values.")
        if col == "amount":
            if (values <= 0.0).any() or (values > float(MAX_MONETARY_AMOUNT)).any():
                raise PaySimDataValidationError("Column 'amount' must be > 0 and <= 999,999,999.99.")
        else:
            if (values < 0.0).any() or (values > float(MAX_MONETARY_AMOUNT)).any():
                raise PaySimDataValidationError(f"Column '{col}' must be >= 0 and <= 999,999,999.99.")

    from ledgerforge_ml.features import validate_scoring_inputs, FeatureSchemaValidationError
    try:
        validate_scoring_inputs(df, reject_forbidden_columns=False)
    except FeatureSchemaValidationError as exc:
        raise PaySimDataValidationError(str(exc)) from exc
    for col in numeric_cols:
        values = df[col].to_numpy(dtype="float64")
        if not np.equal(values, np.round(values, 2)).all():
            raise PaySimDataValidationError(f"Column '{col}' must have at most two decimal places.")
    reject_duplicate_events(df)

    if require_target:
        for label_col in ("isFraud", "isFlaggedFraud"):
            unique_vals = set(df[label_col].unique())
            if not unique_vals.issubset({0, 1, False, True}):
                raise PaySimDataValidationError(f"Column '{label_col}' must contain only 0 or 1.")


def reject_duplicate_events(df: pd.DataFrame) -> None:
    """Fail closed on ambiguous duplicate preauth events; no silent deduplication.

    PaySim has no transaction ID. Identical preauth observations, including step
    and both participant IDs, require source investigation before evaluation.
    """
    identity = ["step", "type", "amount", "nameOrig", "oldbalanceOrg", "nameDest", "oldbalanceDest"]
    if df.duplicated(subset=identity).any():
        raise PaySimDataValidationError("Duplicate or conflicting pre-authorization events found.")
