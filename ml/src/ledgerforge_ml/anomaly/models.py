"""Anomaly detection algorithms for financial transactions.

Implements three approaches for unsupervised transaction anomaly detection:
1. Statistical quantile & robust z-score baseline.
2. Isolation Forest (ensemble tree partitioning).
3. Tabular Autoencoder (PyTorch encoder-decoder reconstruction error).
"""

from __future__ import annotations

from dataclasses import asdict, dataclass
import time
from typing import Any

import numpy as np
import pandas as pd
from sklearn.base import BaseEstimator
from sklearn.ensemble import IsolationForest
from sklearn.preprocessing import StandardScaler
import torch
import torch.nn as nn
from torch.utils.data import DataLoader, TensorDataset


@dataclass(frozen=True)
class AnomalyPredictionResult:
    """Standardized prediction outcome for anomaly detection."""

    anomaly_score: float
    is_anomaly: bool
    threshold: float
    method: str
    reconstruction_error: float | None = None
    feature_contributions: dict[str, float] | None = None

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


class StatisticalAnomalyBaseline(BaseEstimator):
    """Statistical anomaly detector based on robust median and MAD deviation.

    For each feature j, computes:
        z_j = |x_j - median_j| / (1.4826 * MAD_j + eps)
    Anomaly score is the mean of the top feature deviations, scaled to [0, 1].
    """

    def __init__(self, top_k_features: int = 3, threshold_quantile: float = 0.95) -> None:
        self.top_k_features = top_k_features
        self.threshold_quantile = threshold_quantile
        self.medians_: np.ndarray | None = None
        self.mads_: np.ndarray | None = None
        self.threshold_: float = 0.5
        self.feature_names_: list[str] = []

    def fit(self, X: pd.DataFrame | np.ndarray, y: Any = None) -> StatisticalAnomalyBaseline:
        if isinstance(X, pd.DataFrame):
            self.feature_names_ = list(X.columns)
            arr = X.to_numpy(dtype="float64")
        else:
            arr = np.asarray(X, dtype="float64")
            self.feature_names_ = [f"f_{i}" for i in range(arr.shape[1])]

        self.medians_ = np.median(arr, axis=0)
        deviations = np.abs(arr - self.medians_)
        mad = np.median(deviations, axis=0)
        self.mads_ = np.where(mad == 0, 1.0, mad) * 1.4826

        # Compute scores on training data to establish threshold
        scores = self.score_samples(arr)
        self.threshold_ = float(np.quantile(scores, self.threshold_quantile))
        return self

    def score_samples(self, X: pd.DataFrame | np.ndarray) -> np.ndarray:
        if isinstance(X, pd.DataFrame):
            arr = X.to_numpy(dtype="float64")
        else:
            arr = np.asarray(X, dtype="float64")

        assert self.medians_ is not None and self.mads_ is not None
        z_scores = np.abs(arr - self.medians_) / self.mads_
        # Sort along feature axis descending to pick highest deviations
        sorted_z = np.sort(z_scores, axis=1)[:, ::-1]
        top_k = min(self.top_k_features, arr.shape[1])
        mean_top_z = np.mean(sorted_z[:, :top_k], axis=1)

        # Sigmoid squash z-scores into [0, 1]
        scores = 1.0 / (1.0 + np.exp(-0.5 * (mean_top_z - 3.0)))
        return np.clip(scores, 0.0, 1.0)

    def predict(self, X: pd.DataFrame | np.ndarray) -> np.ndarray:
        scores = self.score_samples(X)
        return (scores >= self.threshold_).astype("int64")


class IsolationForestAnomalyDetector(BaseEstimator):
    """Calibrated Isolation Forest anomaly detector.

    Converts raw decision_function scores (where negative indicates anomalies)
    into a monotonically increasing anomaly score in [0, 1].
    """

    def __init__(
        self,
        n_estimators: int = 150,
        contamination: float = 0.05,
        random_state: int = 42,
    ) -> None:
        self.n_estimators = n_estimators
        self.contamination = contamination
        self.random_state = random_state
        self.model = IsolationForest(
            n_estimators=self.n_estimators,
            contamination=self.contamination,
            random_state=self.random_state,
            n_jobs=-1,
        )
        self.scaler = StandardScaler()
        self.threshold_: float = 0.5
        self.feature_names_: list[str] = []

    def fit(self, X: pd.DataFrame | np.ndarray, y: Any = None) -> IsolationForestAnomalyDetector:
        if isinstance(X, pd.DataFrame):
            self.feature_names_ = list(X.columns)
            arr = X.to_numpy(dtype="float64")
        else:
            arr = np.asarray(X, dtype="float64")
            self.feature_names_ = [f"f_{i}" for i in range(arr.shape[1])]

        scaled = self.scaler.fit_transform(arr)
        self.model.fit(scaled)

        # Raw decision function: higher is normal, lower is anomalous
        raw_scores = self.model.decision_function(scaled)
        # Flip: higher is anomalous
        anomaly_scores = self._raw_to_anomaly_score(raw_scores)
        self.threshold_ = float(np.quantile(anomaly_scores, 1.0 - self.contamination))
        return self

    def _raw_to_anomaly_score(self, raw_scores: np.ndarray) -> np.ndarray:
        # In sklearn, decision_function is around [-0.5, 0.5].
        # Negative means anomaly. Invert and sigmoid-scale into [0, 1].
        scaled = -raw_scores * 6.0
        return 1.0 / (1.0 + np.exp(-scaled))

    def score_samples(self, X: pd.DataFrame | np.ndarray) -> np.ndarray:
        if isinstance(X, pd.DataFrame):
            arr = X.to_numpy(dtype="float64")
        else:
            arr = np.asarray(X, dtype="float64")
        scaled = self.scaler.transform(arr)
        raw_scores = self.model.decision_function(scaled)
        return self._raw_to_anomaly_score(raw_scores)

    def predict(self, X: pd.DataFrame | np.ndarray) -> np.ndarray:
        scores = self.score_samples(X)
        return (scores >= self.threshold_).astype("int64")


class TabularAutoencoderNetwork(nn.Module):
    """Deep tabular autoencoder network with bottleneck compression.

    Architecture:
    Input D -> Linear(32) -> BatchNorm -> GELU -> Dropout(0.1)
            -> Linear(16) -> GELU
            -> Linear(8)  [Bottleneck Latent Space]
            -> Linear(16) -> GELU
            -> Linear(32) -> GELU
            -> Linear(D)  [Reconstruction]
    """

    def __init__(self, input_dim: int, latent_dim: int = 8, hidden_dim: int = 32) -> None:
        super().__init__()
        self.encoder = nn.Sequential(
            nn.Linear(input_dim, hidden_dim),
            nn.BatchNorm1d(hidden_dim),
            nn.GELU(),
            nn.Dropout(0.1),
            nn.Linear(hidden_dim, hidden_dim // 2),
            nn.GELU(),
            nn.Linear(hidden_dim // 2, latent_dim),
        )
        self.decoder = nn.Sequential(
            nn.Linear(latent_dim, hidden_dim // 2),
            nn.GELU(),
            nn.Linear(hidden_dim // 2, hidden_dim),
            nn.GELU(),
            nn.Linear(hidden_dim, input_dim),
        )

    def forward(self, x: torch.Tensor) -> torch.Tensor:
        latent = self.encoder(x)
        reconstruction = self.decoder(latent)
        return reconstruction


class AutoencoderAnomalyDetector(BaseEstimator):
    """PyTorch-based tabular autoencoder for reconstruction-based anomaly detection.

    Trained on normal financial transactions. High reconstruction MSE indicates
    an unexpected transaction pattern differing from the learned manifold.
    """

    def __init__(
        self,
        latent_dim: int = 8,
        hidden_dim: int = 32,
        learning_rate: float = 1e-3,
        batch_size: int = 64,
        epochs: int = 25,
        contamination: float = 0.05,
        random_state: int = 42,
    ) -> None:
        self.latent_dim = latent_dim
        self.hidden_dim = hidden_dim
        self.learning_rate = learning_rate
        self.batch_size = batch_size
        self.epochs = epochs
        self.contamination = contamination
        self.random_state = random_state

        self.scaler = StandardScaler()
        self.network: TabularAutoencoderNetwork | None = None
        self.threshold_: float = 0.5
        self.input_dim_: int = 0
        self.feature_names_: list[str] = []
        self.train_losses_: list[float] = []

    def fit(self, X: pd.DataFrame | np.ndarray, y: Any = None) -> AutoencoderAnomalyDetector:
        torch.manual_seed(self.random_state)
        np.random.seed(self.random_state)

        if isinstance(X, pd.DataFrame):
            self.feature_names_ = list(X.columns)
            arr = X.to_numpy(dtype="float64")
        else:
            arr = np.asarray(X, dtype="float64")
            self.feature_names_ = [f"f_{i}" for i in range(arr.shape[1])]

        self.input_dim_ = arr.shape[1]
        scaled = self.scaler.fit_transform(arr)

        device = torch.device("mps" if torch.backends.mps.is_available() else "cpu")
        self.network = TabularAutoencoderNetwork(
            input_dim=self.input_dim_,
            latent_dim=self.latent_dim,
            hidden_dim=self.hidden_dim,
        ).to(device)

        dataset = TensorDataset(torch.tensor(scaled, dtype=torch.float32))
        dataloader = DataLoader(dataset, batch_size=self.batch_size, shuffle=True)

        optimizer = torch.optim.AdamW(
            self.network.parameters(),
            lr=self.learning_rate,
            weight_decay=1e-4,
        )
        criterion = nn.MSELoss()

        self.network.train()
        self.train_losses_ = []
        for epoch in range(self.epochs):
            epoch_loss = 0.0
            batches = 0
            for (batch_x,) in dataloader:
                batch_x = batch_x.to(device)
                optimizer.zero_grad()
                recon = self.network(batch_x)
                loss = criterion(recon, batch_x)
                loss.backward()
                optimizer.step()
                epoch_loss += float(loss.item())
                batches += 1
            self.train_losses_.append(epoch_loss / max(1, batches))

        # Evaluate reconstruction errors on training set to find anomaly threshold
        recon_errors = self.compute_reconstruction_errors(arr)
        self.threshold_ = float(np.quantile(recon_errors, 1.0 - self.contamination))
        return self

    def compute_reconstruction_errors(self, X: pd.DataFrame | np.ndarray) -> np.ndarray:
        assert self.network is not None
        if isinstance(X, pd.DataFrame):
            arr = X.to_numpy(dtype="float64")
        else:
            arr = np.asarray(X, dtype="float64")

        scaled = self.scaler.transform(arr)
        device = next(self.network.parameters()).device

        self.network.eval()
        with torch.no_grad():
            tensor_x = torch.tensor(scaled, dtype=torch.float32).to(device)
            recon = self.network(tensor_x)
            # Row-wise MSE
            mse = torch.mean((tensor_x - recon) ** 2, dim=1).cpu().numpy()
        return mse

    def score_samples(self, X: pd.DataFrame | np.ndarray) -> np.ndarray:
        """Computes normalized anomaly score in [0, 1] from reconstruction MSE."""
        mse = self.compute_reconstruction_errors(X)
        # Scaled relative to threshold such that score=0.5 at threshold
        scaled = (mse - self.threshold_) / (self.threshold_ + 1e-6)
        scores = 1.0 / (1.0 + np.exp(-3.0 * scaled))
        return np.clip(scores, 0.0, 1.0)

    def predict(self, X: pd.DataFrame | np.ndarray) -> np.ndarray:
        mse = self.compute_reconstruction_errors(X)
        return (mse >= self.threshold_).astype("int64")
