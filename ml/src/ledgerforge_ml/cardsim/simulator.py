"""CardSim simulator wrapper and deterministic dataset generator.

Integrates with upstream cardsim (Allen, 2025, FEDS 2025-017) and provides
a fallback synthetic generator when cardsim is executed in offline test environments.
"""

from __future__ import annotations

from dataclasses import asdict, dataclass
import importlib
import logging
from pathlib import Path
from typing import Any

import numpy as np
import pandas as pd

logger = logging.getLogger(__name__)


UPSTREAM_CARDSIM_REVISION: str = "eb8b73cf78a6f3267c219417a79b9d1e4d8c9c5e"


def resolve_cardsim_dcpc_folder(explicit_folder: str | None = None) -> str:
    """Resolves the absolute path to bundled or configured CardSim DCPC data.

    Parameters
    ----------
    explicit_folder : str or None
        Explicit path provided by configuration.

    Returns
    -------
    str
        Path to directory containing Diary of Consumer Payment Choice CSV files.

    Raises
    ------
    FileNotFoundError
        If the directory does not exist or lacks required DCPC CSV files.
    """
    if explicit_folder is not None:
        p = Path(explicit_folder).resolve()
        if not p.exists():
            raise FileNotFoundError(f"Configured CardSim DCPC folder does not exist: {explicit_folder}")
        csv_files = list(p.glob("dcpc_*.csv"))
        if not csv_files:
            raise FileNotFoundError(f"No dcpc_*.csv files found in configured DCPC folder: {explicit_folder}")
        return str(p)

    try:
        from importlib import resources

        # dcpc is bundled package data, not a regular Python package. Resolving
        # the parent avoids converting a namespace MultiplexedPath repr into a path.
        p = Path(str(resources.files("cardsim").joinpath("dcpc"))).resolve()
        if p.exists() and list(p.glob("dcpc_*.csv")):
            return str(p)
    except Exception as exc:
        logger.debug("Failed resolving cardsim.dcpc resource: %s", exc)

    raise FileNotFoundError(
        "Could not resolve bundled CardSim DCPC data in 'cardsim.dcpc'. "
        "Ensure upstream CardSim is installed with bundled data, or set "
        "CardSimConfig.dcpc_folder to the directory containing DCPC CSV files."
    )


@dataclass(frozen=True)
class CardSimConfig:
    """Explicit configuration parameters for CardSim payment card simulation."""

    seed: int = 42
    n_payers: int = 1000
    n_days: int = 60
    start_date: str = "2024-01-01"
    fraud_rate: float = 0.01
    fraud_flag_threshold: float = 0.01
    lr_cap: float = 5.0
    debit_fraud_mult: float = 1.5
    credit_fraud_mult: float = 2.5
    remote_marginal_p: float = 0.36
    remote_conditional_p: float = 0.70
    credit_card_marginal_p: float = 0.38
    credit_card_conditional_p: float = 0.60
    dcpc_folder: str | None = None
    allow_synthetic_fallback: bool = False

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


def _generate_synthetic_cardsim_fallback(config: CardSimConfig) -> pd.DataFrame:
    """Generates a schema-identical synthetic CardSim dataset when upstream package is missing."""
    rng = np.random.default_rng(config.seed)
    # Estimate ~1 transaction per payer per day on average
    avg_txns_per_payer_per_day = 1.0
    total_samples = int(config.n_payers * config.n_days * avg_txns_per_payer_per_day)

    day_indices = rng.integers(0, config.n_days, size=total_samples)
    day_indices.sort()
    start_dt = pd.to_datetime(config.start_date)
    dates = start_dt + pd.to_timedelta(day_indices, unit="D")

    time_seconds = rng.integers(0, 86400, size=total_samples)
    date_times = dates + pd.to_timedelta(time_seconds, unit="s")
    hours = np.asarray(date_times.hour, dtype="int32")

    payer_ids = rng.integers(0, config.n_payers, size=total_samples, dtype="int64")
    n_payees = max(10, int(config.n_payers / 10))
    payee_ids = rng.integers(0, n_payees, size=total_samples, dtype="int64")

    credit_card = rng.binomial(1, config.credit_card_marginal_p, size=total_samples).astype("int64")
    remote = rng.binomial(1, config.remote_marginal_p, size=total_samples).astype("int64")
    distance = rng.exponential(scale=25.0, size=total_samples).astype("float32")

    # Lognormal amount distribution parameterized around typical card spend ($35 median)
    amount = rng.lognormal(mean=3.2, sigma=0.9, size=total_samples).astype("float64")

    # Bayesian posterior odds approximation
    lr_card = np.where(credit_card == 1, config.credit_card_conditional_p / config.credit_card_marginal_p, (1 - config.credit_card_conditional_p) / (1 - config.credit_card_marginal_p))
    lr_remote = np.where(remote == 1, config.remote_conditional_p / config.remote_marginal_p, (1 - config.remote_conditional_p) / (1 - config.remote_marginal_p))
    lr_val = np.clip(amount / 50.0, 0.2, config.lr_cap)
    lr_dist = np.clip(distance / 20.0, 0.5, config.lr_cap)
    lr_tod = np.where((hours >= 1) & (hours <= 5), 2.5, 0.8)

    lr_total = np.clip(lr_card * lr_remote * lr_val * lr_dist * lr_tod, 0.01, config.lr_cap ** 4)
    prior_odds = config.fraud_rate / (1.0 - config.fraud_rate)
    posterior_odds = prior_odds * lr_total

    threshold_odds = np.percentile(posterior_odds, (1.0 - config.fraud_flag_threshold) * 100.0)
    fraud = (posterior_odds >= threshold_odds).astype("int64")

    run_id = f"S{config.seed}P{config.n_payers}D{config.n_days}"

    df = pd.DataFrame({
        "run_id": run_id,
        "day_index": day_indices,
        "date": dates,
        "time_seconds": time_seconds,
        "hour": hours,
        "date_time": date_times,
        "payer_id": payer_ids,
        "payee_id": payee_ids,
        "credit_card": credit_card,
        "remote": remote,
        "distance": distance,
        "amount": amount,
        "fraud": fraud,
    })
    df.attrs["generator_type"] = "cardsim_synthetic_fallback"
    return df


def generate_cardsim_dataset(config: CardSimConfig) -> pd.DataFrame:
    """Generates a raw CardSim dataset using upstream cardsim or the validated fallback if opted in.

    Parameters
    ----------
    config : CardSimConfig
        Parameters for the simulation run.

    Returns
    -------
    pd.DataFrame
        DataFrame with the official 13-column CardSim schema.

    Raises
    ------
    RuntimeError
        If upstream CardSim fails and config.allow_synthetic_fallback is False.
    """
    try:
        cardsim_module = importlib.import_module("cardsim")
        cardsim_cls = getattr(cardsim_module, "Cardsim")

        # Explicitly resolve DCPC data folder
        dcpc_folder = resolve_cardsim_dcpc_folder(config.dcpc_folder)

        kwargs: dict[str, Any] = {
            "seed": config.seed,
            "fraud_rate": config.fraud_rate,
            "fraud_flag_threshold": config.fraud_flag_threshold,
            "lr_cap": config.lr_cap,
            "debit_fraud_mult": config.debit_fraud_mult,
            "credit_fraud_mult": config.credit_fraud_mult,
            "remote_marginal_p": config.remote_marginal_p,
            "remote_conditional_p": config.remote_conditional_p,
            "credit_card_marginal_p": config.credit_card_marginal_p,
            "credit_card_conditional_p": config.credit_card_conditional_p,
            "dcpc_folder": dcpc_folder,
            "log_level": logging.WARNING,
        }

        sim = cardsim_cls(**kwargs)
        df = sim.simulate(
            n_payers=config.n_payers,
            n_days=config.n_days,
            start_date=config.start_date,
        )
        if df is None or len(df) == 0:
            raise RuntimeError("Upstream cardsim.simulate returned an empty DataFrame.")

        df.attrs["generator_type"] = "cardsim_upstream"
        return df

    except Exception as exc:
        if not config.allow_synthetic_fallback:
            raise RuntimeError(
                f"Failed to generate dataset using upstream CardSim ({exc}). "
                "Silent fallback is disabled by default for scientific provenance. "
                "To explicitly allow synthetic fallback generation, set "
                "CardSimConfig(allow_synthetic_fallback=True)."
            ) from exc

        logger.warning(
            "Upstream cardsim unavailable or failed (%s). Using explicit synthetic fallback.",
            exc,
        )
        return _generate_synthetic_cardsim_fallback(config)
