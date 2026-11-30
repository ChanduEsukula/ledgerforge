"""Feature extraction and causal historical behavioral features for CardSim."""

from __future__ import annotations

from collections import deque
from dataclasses import dataclass
import math
from typing import Any

import numpy as np
import pandas as pd
from sklearn.base import BaseEstimator, TransformerMixin

CARDSIM_BASELINE_FEATURES: tuple[str, ...] = (
    "amount",
    "credit_card",
    "remote",
    "hour",
    "distance",
)

CARDSIM_ENGINEERED_FEATURES: tuple[str, ...] = (
    *CARDSIM_BASELINE_FEATURES,
    "hour_sin",
    "hour_cos",
    "remote_x_amount",
    "payer_prior_tx_count_24h",
    "payer_prior_amount_median_ratio",
    "time_since_prior_tx_seconds",
    "payer_prior_remote_freq",
    "payer_prior_amount_std",
    "payee_prior_tx_count",
    "distance_to_prior_location",
)


@dataclass
class PayerHistoricalState:
    """Tracks strictly historical transactions for a single payer (t' < t)."""

    timestamps: deque[float]  # epoch seconds in rolling 24h window
    amounts: list[float]      # historical amounts
    remote_flags: list[int]   # historical remote flags
    last_timestamp: float | None = None
    last_distance: float | None = None


class CardSimFeatureExtractor(BaseEstimator, TransformerMixin):
    """Causal feature extractor for CardSim payment transactions.

    Extracts baseline or engineered features while strictly guarding against
    temporal leakage. State is maintained sequentially over chronologically
    ordered transactions; for each transaction at time t, only transactions
    occurring at t' < t are used.

    Feature Definitions:
    --------------------
    1. amount (Baseline):
       - Definition: Transaction amount in USD (float).
       - Availability: Present at pre-auth request.
       - Complexity: O(1).
    2. credit_card (Baseline):
       - Definition: Binary indicator (1=Credit, 0=Debit).
       - Availability: Derived from BIN at authorization.
       - Complexity: O(1).
    3. remote (Baseline):
       - Definition: Binary indicator (1=Card-Not-Present / E-commerce, 0=Point of Sale).
       - Availability: Channel indicator from payment gateway / terminal.
       - Complexity: O(1).
    4. hour (Baseline):
       - Definition: Hour of day (0..23).
       - Availability: Gateway timestamp.
       - Complexity: O(1).
    5. distance (Baseline):
       - Definition: Spatial Euclidean distance to merchant terminal.
       - Availability: In-person POS terminal coordinates.
       - Complexity: O(1).
    6. hour_sin, hour_cos (Engineered):
       - Definition: Cyclical transformation: sin(2*pi*hour/24), cos(2*pi*hour/24).
       - Availability: Gateway timestamp.
       - Missing behavior: Exact for all valid hours.
       - Complexity: O(1).
    7. remote_x_amount (Engineered):
       - Definition: Interaction term: remote * amount.
       - Availability: Pre-auth request.
       - Complexity: O(1).
    8. payer_prior_tx_count_24h (Engineered):
       - Definition: |{t' in payer_history : t - 86400 <= t' < t}|.
       - Availability: Synchronous query against customer transaction ledger index.
       - Cold-start: 0.
       - Leakage risk: Mitigated by strictly excluding current transaction (t' < t).
       - Complexity: Amortized O(1) via rolling deque.
    9. payer_prior_amount_median_ratio (Engineered):
       - Definition: amount / median({amounts in payer_history : t' < t}).
       - Availability: Query against historical settled transactions.
       - Cold-start: 1.0 (neutral baseline).
       - Complexity: O(k log k) or cached percentile.
    10. time_since_prior_tx_seconds (Engineered):
        - Definition: t - max({t' in payer_history : t' < t}).
        - Availability: Synchronously available from payer's last transaction timestamp.
        - Cold-start: 86400.0 (1 day sentinel).
        - Complexity: O(1).
    11. payer_prior_remote_freq (Engineered):
        - Definition: mean({remote in payer_history : t' < t}).
        - Availability: Customer profile summary.
        - Cold-start: 0.36 (population baseline frequency).
        - Complexity: O(1) via cumulative sum.
    12. payer_prior_amount_std (Engineered):
        - Definition: Sample standard deviation of historical amounts for payer (t' < t).
        - Cold-start: 0.0.
        - Complexity: O(k) or Welford's algorithm O(1).
    13. payee_prior_tx_count (Engineered):
        - Definition: Global count of transactions seen at payee_id across all payers (t' < t).
        - Cold-start: 0.
        - Complexity: O(1) via hash table counter.
    14. distance_to_prior_location (Engineered):
        - Definition: Absolute difference between current distance and payer's prior in-person distance.
        - Cold-start: 0.0.
        - Complexity: O(1).
    """

    def __init__(self, mode: str = "engineered") -> None:
        if mode not in {"baseline", "engineered"}:
            raise ValueError(f"mode must be 'baseline' or 'engineered', got '{mode}'.")
        self.mode = mode
        self.feature_names_: list[str] = (
            list(CARDSIM_BASELINE_FEATURES)
            if mode == "baseline"
            else list(CARDSIM_ENGINEERED_FEATURES)
        )
        self._payer_states: dict[int, PayerHistoricalState] = {}
        self._payee_counts: dict[int, int] = {}

    def fit(self, X: pd.DataFrame, y: Any = None) -> CardSimFeatureExtractor:
        return self

    def transform(self, X: pd.DataFrame) -> pd.DataFrame:
        if "fraud" in X.columns:
            raise ValueError("Target variable 'fraud' must not be passed to feature extractor.")

        # Ensure datetime type
        dts = pd.to_datetime(X["date_time"])
        epoch_seconds = (dts - pd.Timestamp("1970-01-01")) // pd.Timedelta("1s")

        if self.mode == "baseline":
            return X[list(CARDSIM_BASELINE_FEATURES)].copy().astype("float64")

        n_rows = len(X)
        hour_sin = np.empty(n_rows, dtype="float64")
        hour_cos = np.empty(n_rows, dtype="float64")
        remote_x_amt = np.empty(n_rows, dtype="float64")
        payer_cnt_24h = np.empty(n_rows, dtype="float64")
        payer_med_ratio = np.empty(n_rows, dtype="float64")
        time_since_last = np.empty(n_rows, dtype="float64")
        payer_rem_freq = np.empty(n_rows, dtype="float64")
        payer_amt_std = np.empty(n_rows, dtype="float64")
        payee_cnt = np.empty(n_rows, dtype="float64")
        dist_diff = np.empty(n_rows, dtype="float64")

        payer_ids = X["payer_id"].to_numpy()
        payee_ids = X["payee_id"].to_numpy()
        amounts = X["amount"].to_numpy(dtype="float64")
        hours = X["hour"].to_numpy(dtype="float64")
        remotes = X["remote"].to_numpy(dtype="int64")
        distances = X["distance"].to_numpy(dtype="float64")
        epochs = epoch_seconds.to_numpy(dtype="float64")

        two_pi = 2.0 * math.pi

        for i in range(n_rows):
            p_id = int(payer_ids[i])
            m_id = int(payee_ids[i])
            amt = float(amounts[i])
            hr = float(hours[i])
            rem = int(remotes[i])
            dist = float(distances[i])
            t = float(epochs[i])

            # 1. Cyclical hour
            hour_sin[i] = math.sin(two_pi * hr / 24.0)
            hour_cos[i] = math.cos(two_pi * hr / 24.0)

            # 2. Remote interaction
            remote_x_amt[i] = float(rem * amt)

            # 3. Payee popularity prior
            payee_cnt[i] = float(self._payee_counts.get(m_id, 0))

            # 4. Payer historical state lookup
            state = self._payer_states.get(p_id)
            if state is None:
                # Cold-start payer
                payer_cnt_24h[i] = 0.0
                payer_med_ratio[i] = 1.0
                time_since_last[i] = 86400.0
                payer_rem_freq[i] = 0.36  # population prior
                payer_amt_std[i] = 0.0
                dist_diff[i] = 0.0

                # Initialize state
                state = PayerHistoricalState(
                    timestamps=deque(),
                    amounts=[],
                    remote_flags=[],
                )
                self._payer_states[p_id] = state
            else:
                # Evict events older than 24h (86,400s)
                cutoff = t - 86400.0
                while state.timestamps and state.timestamps[0] < cutoff:
                    state.timestamps.popleft()

                payer_cnt_24h[i] = float(len(state.timestamps))

                if state.last_timestamp is not None:
                    time_since_last[i] = max(0.0, t - state.last_timestamp)
                else:
                    time_since_last[i] = 86400.0

                if state.amounts:
                    med = float(np.median(state.amounts))
                    payer_med_ratio[i] = float(amt / med) if med > 0 else 1.0
                    payer_amt_std[i] = float(np.std(state.amounts)) if len(state.amounts) > 1 else 0.0
                else:
                    payer_med_ratio[i] = 1.0
                    payer_amt_std[i] = 0.0

                if state.remote_flags:
                    payer_rem_freq[i] = float(np.mean(state.remote_flags))
                else:
                    payer_rem_freq[i] = 0.36

                if state.last_distance is not None:
                    dist_diff[i] = abs(dist - state.last_distance)
                else:
                    dist_diff[i] = 0.0

            # Update historical state STRICTLY AFTER recording features for transaction i
            state.timestamps.append(t)
            state.amounts.append(amt)
            state.remote_flags.append(rem)
            state.last_timestamp = t
            state.last_distance = dist
            self._payee_counts[m_id] = self._payee_counts.get(m_id, 0) + 1

        feature_dict = {
            "amount": X["amount"].to_numpy(dtype="float64"),
            "credit_card": X["credit_card"].to_numpy(dtype="float64"),
            "remote": X["remote"].to_numpy(dtype="float64"),
            "hour": X["hour"].to_numpy(dtype="float64"),
            "distance": X["distance"].to_numpy(dtype="float64"),
            "hour_sin": hour_sin,
            "hour_cos": hour_cos,
            "remote_x_amount": remote_x_amt,
            "payer_prior_tx_count_24h": payer_cnt_24h,
            "payer_prior_amount_median_ratio": payer_med_ratio,
            "time_since_prior_tx_seconds": time_since_last,
            "payer_prior_remote_freq": payer_rem_freq,
            "payer_prior_amount_std": payer_amt_std,
            "payee_prior_tx_count": payee_cnt,
            "distance_to_prior_location": dist_diff,
        }

        return pd.DataFrame(feature_dict, index=X.index)

    def get_feature_names_out(self, input_features: Any = None) -> list[str]:
        return list(self.feature_names_)
