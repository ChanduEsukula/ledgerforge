"""Shared pytest fixtures and deterministic synthetic PaySim CSV generator."""

from __future__ import annotations

from pathlib import Path
import random

import pytest

from ledgerforge_ml.data import EXPECTED_PAYSIM_HEADER
from ledgerforge_ml.train import TrainingConfig, run_training_pipeline

FIXTURE_CSV_PATH = Path(__file__).parent / "fixtures" / "paysim_synthetic_fixture.csv"


def generate_deterministic_paysim_csv_lines(seed: int = 20261029) -> list[str]:
    """Generate a deterministic 240-row synthetic PaySim CSV across steps 1..20."""
    rng = random.Random(seed)
    lines = [EXPECTED_PAYSIM_HEADER]

    tx_types_normal = ["PAYMENT", "TRANSFER", "CASH_OUT", "CASH_IN", "DEBIT"]

    row_idx = 0
    for step in range(1, 21):
        # 12 rows per step -> 240 rows total
        # Steps 1..14 = Train (168 rows, 70%)
        # Steps 15..17 = Validation (36 rows, 15%)
        # Steps 18..20 = Test (36 rows, 15%)
        for slot in range(12):
            row_idx += 1
            is_fraud = 1 if slot in (4, 10) else 0

            if is_fraud == 1:
                tx_type = "TRANSFER" if slot == 4 else "CASH_OUT"
                old_orig = round(rng.uniform(3500.0, 350000.0), 2)
                if slot == 4 and step % 4 == 0:
                    # Harder partial-drain fraud case (60%-82% of balance)
                    amount = round(old_orig * rng.uniform(0.60, 0.82), 2)
                    new_orig = round(old_orig - amount, 2)
                elif rng.random() < 0.78:
                    # Classic PaySim full-balance drain
                    amount = old_orig
                    new_orig = 0.00
                else:
                    amount = round(old_orig * rng.uniform(0.85, 0.99), 2)
                    new_orig = round(old_orig - amount, 2)

                old_dest = 0.00 if rng.random() < 0.75 else round(rng.uniform(100.0, 5000.0), 2)
                new_dest = old_dest if tx_type == "TRANSFER" else round(old_dest + amount, 2)
                is_flagged = 1 if (tx_type == "TRANSFER" and amount > 200000.0) else 0
                name_orig = f"C{100000000 + row_idx * 17}"
                name_dest = f"C{200000000 + row_idx * 23}"
            else:
                tx_type = tx_types_normal[(step + slot) % len(tx_types_normal)]
                if slot == 1 and tx_type in ("TRANSFER", "CASH_OUT"):
                    # Legitimate small-balance full or high-ratio transfer (challenging negative)
                    old_orig = round(rng.uniform(150.0, 2200.0), 2)
                    amount = old_orig if step % 3 == 0 else round(old_orig * 0.90, 2)
                else:
                    old_orig = round(rng.uniform(500.0, 120000.0), 2)
                    fraction = rng.uniform(0.02, 0.45)
                    amount = max(10.00, round(old_orig * fraction, 2))

                if tx_type == "CASH_IN":
                    new_orig = round(old_orig + amount, 2)
                else:
                    new_orig = max(0.00, round(old_orig - amount, 2))

                old_dest = round(rng.uniform(500.0, 80000.0), 2)
                if tx_type == "PAYMENT":
                    name_orig = f"C{300000000 + row_idx * 13}"
                    name_dest = f"M{400000000 + row_idx * 19}"
                    old_dest = 0.00
                    new_dest = 0.00
                else:
                    name_orig = f"C{300000000 + row_idx * 13}"
                    name_dest = f"C{500000000 + row_idx * 29}"
                    new_dest = (
                        round(old_dest + amount, 2)
                        if tx_type in ("TRANSFER", "CASH_OUT", "DEBIT")
                        else old_dest
                    )
                is_flagged = 0

            line = (
                f"{step},{tx_type},{amount:.2f},{name_orig},"
                f"{old_orig:.2f},{new_orig:.2f},{name_dest},"
                f"{old_dest:.2f},{new_dest:.2f},{is_fraud},{is_flagged}"
            )
            lines.append(line)

    return lines


@pytest.fixture(scope="session")
def paysim_fixture_csv_path() -> Path:
    """Return the path to the committed synthetic PaySim CSV fixture."""
    if not FIXTURE_CSV_PATH.is_file():
        FIXTURE_CSV_PATH.parent.mkdir(parents=True, exist_ok=True)
        lines = generate_deterministic_paysim_csv_lines()
        FIXTURE_CSV_PATH.write_text("\n".join(lines) + "\n", encoding="utf-8")
    return FIXTURE_CSV_PATH


@pytest.fixture(scope="session")
def trained_artifact_dir(
    paysim_fixture_csv_path: Path,
    tmp_path_factory: pytest.TempPathFactory,
) -> Path:
    out_dir = tmp_path_factory.mktemp("artifact_fixture")
    cfg = TrainingConfig(
        data_path=str(paysim_fixture_csv_path),
        output_dir=str(out_dir),
        seed=42,
        primary_model="random_forest",
    )
    run_training_pipeline(cfg)
    return out_dir
