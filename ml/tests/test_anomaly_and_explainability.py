"""Tests for unsupervised anomaly detection (Statistical, Isolation Forest, PyTorch Autoencoder) and SHAP explainability."""

from __future__ import annotations

import numpy as np
import pandas as pd
import pytest

from ledgerforge_ml.anomaly.evaluation import evaluate_anomaly_detector
from ledgerforge_ml.anomaly.models import (
    AutoencoderAnomalyDetector,
    IsolationForestAnomalyDetector,
    StatisticalAnomalyBaseline,
)
from ledgerforge_ml.explain import TransactionExplainer


@pytest.fixture
def synthetic_transaction_data() -> tuple[pd.DataFrame, pd.DataFrame, np.ndarray]:
    """Generates synthetic normal and anomalous transaction data for testing."""
    np.random.seed(42)
    n_train = 500
    n_test = 200

    features = ["amount", "distance", "remote", "credit_card", "hour"]

    # Normal transactions: amount ~ N(35, 10), distance ~ Exp(5), remote ~ Bern(0.3), hour ~ Discrete(8..20)
    train_df = pd.DataFrame({
        "amount": np.clip(np.random.normal(35.0, 10.0, n_train), 1.0, 200.0),
        "distance": np.random.exponential(5.0, n_train),
        "remote": np.random.binomial(1, 0.3, n_train).astype("float64"),
        "credit_card": np.random.binomial(1, 0.5, n_train).astype("float64"),
        "hour": np.random.randint(8, 21, n_train).astype("float64"),
    })

    # Test set: 180 normal + 20 anomalies (huge amounts, huge distances, nighttime)
    test_normal = pd.DataFrame({
        "amount": np.clip(np.random.normal(35.0, 10.0, 180), 1.0, 200.0),
        "distance": np.random.exponential(5.0, 180),
        "remote": np.random.binomial(1, 0.3, 180).astype("float64"),
        "credit_card": np.random.binomial(1, 0.5, 180).astype("float64"),
        "hour": np.random.randint(8, 21, 180).astype("float64"),
    })
    test_anom = pd.DataFrame({
        "amount": np.random.uniform(500.0, 2000.0, 20),
        "distance": np.random.uniform(150.0, 500.0, 20),
        "remote": np.ones(20, dtype="float64"),
        "credit_card": np.ones(20, dtype="float64"),
        "hour": np.random.choice([2.0, 3.0, 4.0], 20),
    })

    test_df = pd.concat([test_normal, test_anom], ignore_index=True)
    y_test = np.array([0] * 180 + [1] * 20, dtype="int64")

    return train_df, test_df, y_test


def test_statistical_anomaly_baseline(synthetic_transaction_data):
    train_df, test_df, y_test = synthetic_transaction_data
    detector = StatisticalAnomalyBaseline(top_k_features=2, threshold_quantile=0.90)
    detector.fit(train_df)

    scores = detector.score_samples(test_df)
    assert len(scores) == len(test_df)
    assert np.all((scores >= 0.0) & (scores <= 1.0))

    preds = detector.predict(test_df)
    assert len(preds) == len(test_df)
    # Check that anomalies receive higher average scores than normals
    assert np.mean(scores[y_test == 1]) > np.mean(scores[y_test == 0])


def test_isolation_forest_anomaly_detector(synthetic_transaction_data):
    train_df, test_df, y_test = synthetic_transaction_data
    detector = IsolationForestAnomalyDetector(n_estimators=50, contamination=0.1, random_state=42)
    detector.fit(train_df)

    scores = detector.score_samples(test_df)
    assert len(scores) == len(test_df)
    assert np.all((scores >= 0.0) & (scores <= 1.0))

    preds = detector.predict(test_df)
    assert len(preds) == len(test_df)
    assert np.mean(scores[y_test == 1]) > np.mean(scores[y_test == 0])


def test_autoencoder_anomaly_detector_pytorch(synthetic_transaction_data):
    train_df, test_df, y_test = synthetic_transaction_data
    detector = AutoencoderAnomalyDetector(
        latent_dim=4,
        hidden_dim=16,
        epochs=10,
        batch_size=32,
        contamination=0.1,
        random_state=42,
    )
    detector.fit(train_df)

    assert len(detector.train_losses_) == 10
    assert detector.train_losses_[-1] < detector.train_losses_[0]

    recon_errors = detector.compute_reconstruction_errors(test_df)
    assert len(recon_errors) == len(test_df)
    assert np.all(recon_errors >= 0.0)

    # Anomalies should have significantly higher reconstruction error
    assert np.mean(recon_errors[y_test == 1]) > np.mean(recon_errors[y_test == 0])

    scores = detector.score_samples(test_df)
    assert len(scores) == len(test_df)
    assert np.all((scores >= 0.0) & (scores <= 1.0))


def test_anomaly_evaluation_report(synthetic_transaction_data):
    train_df, test_df, y_test = synthetic_transaction_data
    detector = IsolationForestAnomalyDetector(n_estimators=50, contamination=0.1, random_state=42)
    detector.fit(train_df)

    report = evaluate_anomaly_detector("IsolationForest", detector, test_df, y_test)
    assert report.method_name == "IsolationForest"
    assert report.sample_count == len(test_df)
    assert report.anomaly_count == 20
    assert report.normal_count == 180
    assert report.roc_auc is not None and report.roc_auc > 0.70
    assert report.latency_ms_per_1k > 0.0


def test_transaction_explainer_shap(synthetic_transaction_data):
    train_df, _, _ = synthetic_transaction_data
    from sklearn.ensemble import RandomForestClassifier

    X = train_df[["amount", "distance", "remote", "credit_card", "hour"]]
    y = np.random.binomial(1, 0.05, len(train_df))
    rf = RandomForestClassifier(n_estimators=10, random_state=42)
    rf.fit(X, y)

    explainer = TransactionExplainer(
        model=rf,
        feature_names=list(X.columns),
        background_data=train_df,
    )

    test_tx = {
        "amount": 1250.0,
        "distance": 85.0,
        "remote": 1.0,
        "credit_card": 1.0,
        "hour": 3.0,
    }
    explanation = explainer.explain_transaction(test_tx, top_k=3)

    assert 0.0 <= explanation.predicted_probability <= 1.0
    assert explanation.risk_band in ["Low", "Medium", "High"]
    assert len(explanation.top_contributions) == 3
    assert explanation.top_contributions[0].feature_name in X.columns
    assert explanation.top_contributions[0].narrative != ""
