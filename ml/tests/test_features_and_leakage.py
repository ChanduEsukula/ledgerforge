"""Automated tests verifying zero label leakage, zero post-tx balance leakage,
zero future-data leakage, and training-only preprocessing fit."""

from __future__ import annotations

from pathlib import Path

import numpy as np
import pandas as pd
import pytest

from ledgerforge_ml.data import load_paysim_csv
from ledgerforge_ml.features import (
    DERIVED_NUMERIC_FEATURES,
    FORBIDDEN_PREAUTH_COLUMNS,
    FeatureLeakageError,
    PaySimPreAuthFeatureExtractor,
    build_feature_pipeline,
    select_preauth_columns,
)
from ledgerforge_ml.splits import chronological_train_val_test_split


@pytest.mark.parametrize("forbidden_col", list(FORBIDDEN_PREAUTH_COLUMNS))
def test_feature_extractor_rejects_forbidden_leakage_columns(
    paysim_fixture_csv_path: Path,
    forbidden_col: str,
) -> None:
    df = load_paysim_csv(paysim_fixture_csv_path).dataframe
    X_clean = select_preauth_columns(df.iloc[:10])
    X_leaked = X_clean.copy()
    X_leaked[forbidden_col] = df.iloc[:10][forbidden_col]

    extractor = PaySimPreAuthFeatureExtractor(reject_forbidden_columns=True)
    with pytest.raises(FeatureLeakageError, match=forbidden_col):
        extractor.fit(X_leaked)

    pipeline = build_feature_pipeline(reject_forbidden_columns=True)
    with pytest.raises(FeatureLeakageError, match=forbidden_col):
        pipeline.fit(X_leaked)


def test_participant_identifiers_are_never_memorized(
    paysim_fixture_csv_path: Path,
) -> None:
    df = load_paysim_csv(paysim_fixture_csv_path).dataframe
    X = select_preauth_columns(df.iloc[:20])

    pipeline = build_feature_pipeline()
    pipeline.fit(X)
    transformed_original = pipeline.transform(X)

    # Replace customer IDs with completely unseen customer IDs (preserving C/M role prefix)
    X_renamed = X.copy()
    X_renamed["nameOrig"] = [f"C999999{i:03d}" for i in range(len(X))]
    X_renamed["nameDest"] = [
        f"{orig_dest[0]}888888{i:03d}"
        for i, orig_dest in enumerate(X["nameDest"].astype(str))
    ]
    transformed_renamed = pipeline.transform(X_renamed)

    np.testing.assert_allclose(transformed_original, transformed_renamed, rtol=0.0, atol=0.0)


def test_no_future_data_leakage_in_feature_extraction(
    paysim_fixture_csv_path: Path,
) -> None:
    df = load_paysim_csv(paysim_fixture_csv_path).dataframe
    X_full = select_preauth_columns(df)

    extractor = PaySimPreAuthFeatureExtractor()
    extractor.fit(X_full.iloc[:50])

    # Transform first 10 rows alone vs inside a 240-row batch with modified future rows
    first_10_alone = extractor.transform(X_full.iloc[:10])

    X_mutated_future = X_full.copy()
    X_mutated_future.iloc[10:, X_mutated_future.columns.get_loc("amount")] = 9999999.00
    X_mutated_future.iloc[10:, X_mutated_future.columns.get_loc("oldbalanceOrg")] = 9999999.00
    first_10_with_mutated_future = extractor.transform(X_mutated_future).iloc[:10]

    pd.testing.assert_frame_equal(first_10_alone, first_10_with_mutated_future)


def test_preprocessing_fitted_strictly_on_training_split(
    paysim_fixture_csv_path: Path,
) -> None:
    df = load_paysim_csv(paysim_fixture_csv_path).dataframe
    split = chronological_train_val_test_split(df)

    X_train = select_preauth_columns(split.train_df)
    X_val = select_preauth_columns(split.val_df)
    X_test = select_preauth_columns(split.test_df)

    pipeline = build_feature_pipeline(scale_numeric=True)
    pipeline.fit(X_train)

    # Extract fitted StandardScaler from the ColumnTransformer inside the Pipeline
    col_transformer = pipeline.named_steps["preprocessor"]
    numeric_pipeline = col_transformer.named_transformers_["numeric"]
    scaler = numeric_pipeline.named_steps["scaler"]
    imputer = numeric_pipeline.named_steps["imputer"]

    # Manually compute expected training-only statistics
    extractor = PaySimPreAuthFeatureExtractor()
    train_derived = extractor.fit_transform(X_train)[list(DERIVED_NUMERIC_FEATURES)].to_numpy()
    expected_medians = np.median(train_derived, axis=0)
    expected_means = np.mean(train_derived, axis=0)
    expected_vars = np.var(train_derived, axis=0)

    np.testing.assert_allclose(imputer.statistics_, expected_medians, rtol=1e-12, atol=1e-12)
    np.testing.assert_allclose(scaler.mean_, expected_means, rtol=1e-12, atol=1e-12)
    np.testing.assert_allclose(scaler.var_, expected_vars, rtol=1e-12, atol=1e-12)
    assert scaler.n_samples_seen_ == len(X_train)

    # Verify transforming extreme validation/test data does not mutate fitted scaler parameters
    X_test_extreme = X_test.copy()
    X_test_extreme["amount"] = 500_000_000.00
    _ = pipeline.transform(X_val)
    _ = pipeline.transform(X_test_extreme)

    np.testing.assert_allclose(scaler.mean_, expected_means, rtol=1e-12, atol=1e-12)
    assert scaler.n_samples_seen_ == len(X_train)
