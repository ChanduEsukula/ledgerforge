"""Automated tests for PaySim CSV schema validation, SHA-256 hashing, and row validation."""

from __future__ import annotations

import hashlib
from pathlib import Path

import pandas as pd
import pytest

from ledgerforge_ml.data import (
    EXPECTED_PAYSIM_HEADER,
    PaySimDataValidationError,
    PaySimSchemaError,
    compute_file_sha256,
    compute_line_sha256,
    load_paysim_csv,
    validate_paysim_dataframe,
)


def test_load_paysim_csv_valid_fixture(paysim_fixture_csv_path: Path) -> None:
    result = load_paysim_csv(paysim_fixture_csv_path, strict=True)
    assert result.valid_row_count == 240
    assert result.invalid_row_count == 0
    assert len(result.invalid_rows) == 0
    assert len(result.dataset_sha256) == 64
    assert result.dataset_sha256 == compute_file_sha256(paysim_fixture_csv_path)

    summary = result.summary_dict()
    assert summary["valid_row_count"] == 240
    assert summary["fraud_count"] == 40
    assert summary["non_fraud_count"] == 200


def test_load_paysim_csv_strips_utf8_bom(tmp_path: Path) -> None:
    csv_path = tmp_path / "bom.csv"
    raw_row = "1,TRANSFER,50.00,C100,100.00,50.00,C200,0.00,50.00,0,0"
    content = f"\ufeff{EXPECTED_PAYSIM_HEADER}\n{raw_row}\n"
    csv_path.write_text(content, encoding="utf-8")

    result = load_paysim_csv(csv_path, strict=True)
    assert result.valid_row_count == 1
    assert result.dataframe.iloc[0]["type"] == "TRANSFER"
    assert result.dataframe.iloc[0]["raw_row_sha256"] == compute_line_sha256(raw_row)
    assert result.dataframe.iloc[0]["raw_row_sha256"] == hashlib.sha256(raw_row.encode("utf-8")).hexdigest()


def test_load_paysim_csv_rejects_empty_file_and_invalid_header(tmp_path: Path) -> None:
    empty_path = tmp_path / "empty.csv"
    empty_path.write_text("", encoding="utf-8")
    with pytest.raises(PaySimSchemaError, match="empty"):
        load_paysim_csv(empty_path)

    bad_header_path = tmp_path / "bad_header.csv"
    bad_header_path.write_text("step,type,amount\n1,TRANSFER,10.00\n", encoding="utf-8")
    with pytest.raises(PaySimSchemaError, match="Invalid PaySim CSV header"):
        load_paysim_csv(bad_header_path)


@pytest.mark.parametrize(
    ("bad_line", "expected_reason_fragment"),
    [
        ("1,TRANSFER,50.00,C1,100.00,50.00,C2,0.00,50.00,0", "expected 11"),
        ("0,TRANSFER,50.00,C1,100.00,50.00,C2,0.00,50.00,0,0", "Step must be a positive integer"),
        ("-1,TRANSFER,50.00,C1,100.00,50.00,C2,0.00,50.00,0,0", "Step must be a positive integer"),
        ("1,WIRE,50.00,C1,100.00,50.00,C2,0.00,50.00,0,0", "Unsupported transaction type"),
        ("1,TRANSFER,0.00,C1,100.00,50.00,C2,0.00,50.00,0,0", "Amount must be greater than zero"),
        ("1,TRANSFER,-10.00,C1,100.00,50.00,C2,0.00,50.00,0,0", "Amount must be greater than zero"),
        ("1,TRANSFER,10.123,C1,100.00,50.00,C2,0.00,50.00,0,0", "at most two decimal places"),
        ("1,TRANSFER,50.00,X1,100.00,50.00,C2,0.00,50.00,0,0", "participant prefix 'C' or 'M'"),
        ("1,TRANSFER,50.00,M1,100.00,50.00,C2,0.00,50.00,0,0", "customer identifiers starting with 'C'"),
        ("1,TRANSFER,50.00,C1,-1.00,50.00,C2,0.00,50.00,0,0", "oldbalanceOrg must be a non-negative"),
        ("1,TRANSFER,50.00,C1,100.00,50.00,C2,0.00,50.00,2,0", "isFraud must be 0 or 1"),
        ("1,TRANSFER,50.00,C1,100.00,50.00,C2,0.00,50.00,0,9", "isFlaggedFraud must be 0 or 1"),
    ],
)
def test_load_paysim_csv_rejects_invalid_rows(
    tmp_path: Path,
    bad_line: str,
    expected_reason_fragment: str,
) -> None:
    csv_path = tmp_path / "invalid_row.csv"
    valid_line = "1,TRANSFER,50.00,C1,100.00,50.00,C2,0.00,50.00,0,0"
    csv_path.write_text(f"{EXPECTED_PAYSIM_HEADER}\n{valid_line}\n{bad_line}\n", encoding="utf-8")

    # Strict mode raises
    with pytest.raises(PaySimDataValidationError, match=expected_reason_fragment):
        load_paysim_csv(csv_path, strict=True)

    # Non-strict mode quarantines the bad row and keeps the valid row
    res = load_paysim_csv(csv_path, strict=False)
    assert res.valid_row_count == 1
    assert res.invalid_row_count == 1
    assert expected_reason_fragment in res.invalid_rows[0].error_reason
    assert res.invalid_rows[0].source_row_number == 3


def test_load_paysim_csv_rejects_decreasing_step(tmp_path: Path) -> None:
    csv_path = tmp_path / "decreasing_step.csv"
    csv_path.write_text(
        f"{EXPECTED_PAYSIM_HEADER}\n"
        "2,TRANSFER,50.00,C1,100.00,50.00,C2,0.00,50.00,0,0\n"
        "1,TRANSFER,50.00,C1,50.00,0.00,C2,50.00,100.00,0,0\n",
        encoding="utf-8",
    )
    with pytest.raises(PaySimDataValidationError, match="decreases from previous step"):
        load_paysim_csv(csv_path, strict=True)


def test_validate_paysim_dataframe_detects_missing_and_null_fields(
    paysim_fixture_csv_path: Path,
) -> None:
    res = load_paysim_csv(paysim_fixture_csv_path)
    df = res.dataframe.copy()
    validate_paysim_dataframe(df)

    # Missing column
    with pytest.raises(PaySimSchemaError, match="Missing required PaySim columns"):
        validate_paysim_dataframe(df.drop(columns=["amount"]))

    # Null value injection
    df_with_na = df.copy()
    df_with_na.loc[0, "oldbalanceOrg"] = float("nan")
    with pytest.raises(PaySimDataValidationError, match="Null/NaN values found"):
        validate_paysim_dataframe(df_with_na)
