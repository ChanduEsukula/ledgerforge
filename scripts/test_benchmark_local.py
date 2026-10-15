import contextlib
import importlib.util
import io
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("benchmark_local", Path(__file__).with_name("benchmark-local.py"))
benchmark = importlib.util.module_from_spec(spec)
spec.loader.exec_module(benchmark)


class FakeApi:
    def __init__(self, destination_balance=1, destination_operation="transfer-1"):
        self.destination_balance = destination_balance
        self.destination_operation = destination_operation

    def request(self, method, path, **kwargs):
        if path == "/health/ready":
            return "Healthy"
        source = "/source" in path
        if "/statement" not in path:
            return {"balance": 999 if source else self.destination_balance}
        transfer = {"operationType": "Transfer", "amount": 1,
                    "direction": "Debit" if source else "Credit",
                    "operationId": "transfer-1" if source else self.destination_operation}
        funding = {"operationType": "Deposit", "amount": 1000, "direction": "Credit"}
        return {"entries": [funding, transfer] if source else [transfer]}


class BenchmarkSafetyTests(unittest.TestCase):
    values = {"SOURCE_ACCOUNT_ID": "source", "DESTINATION_ACCOUNT_ID": "destination",
              "TOKEN": "source-token", "STATEMENT_TOKEN": "destination-token"}

    def test_refuses_remote_and_credentialed_urls(self):
        for url in ("https://example.com", "http://localhost.example.com:5001",
                    "http://user:password@localhost:5001", "http://localhost:5001/path"):
            with self.subTest(url=url), self.assertRaises(ValueError):
                benchmark.LocalApi(url)

    def test_accepts_loopback_urls(self):
        for host in ("localhost", "127.0.0.1", "[::1]"):
            self.assertEqual(benchmark.LocalApi(f"http://{host}:5001").base, f"http://{host}:5001")

    def test_reconciles_observed_transfers(self):
        with contextlib.redirect_stdout(io.StringIO()):
            benchmark.verify(FakeApi(), self.values, 1, 600)

    def test_stops_on_incorrect_balance(self):
        with self.assertRaisesRegex(RuntimeError, "Financial invariant failed"):
            benchmark.verify(FakeApi(destination_balance=2), self.values, 1)

    def test_stops_on_mismatched_statement_operation(self):
        with self.assertRaisesRegex(RuntimeError, "transfer IDs must match"):
            benchmark.verify(FakeApi(destination_operation="unexpected"), self.values, 1)

    def test_stops_on_insufficient_reserve(self):
        with self.assertRaisesRegex(RuntimeError, "source needs"):
            benchmark.verify(FakeApi(), self.values, 1, 1000)

    def test_refuses_overwriting_existing_environment_before_api_calls(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / ".env.benchmark"
            path.write_text("existing")
            with self.assertRaisesRegex(ValueError, "already exists"):
                benchmark.prepare(None, path)
            self.assertEqual(path.read_text(), "existing")

    def test_k6_fails_during_initialization_for_missing_inputs_and_remote_urls(self):
        root = Path(__file__).resolve().parents[1]
        clean_env = {key: value for key, value in os.environ.items()
                     if key not in {"TOKEN", "STATEMENT_TOKEN", "SOURCE_ACCOUNT_ID",
                                    "DESTINATION_ACCOUNT_ID", "ACCOUNT_ID", "BASE_URL"}}
        cases = [
            ("transfer", {}, "TOKEN"),
            ("transfer", {"TOKEN": "test"}, "SOURCE_ACCOUNT_ID"),
            ("transfer", {"TOKEN": "test", "SOURCE_ACCOUNT_ID": "source"}, "DESTINATION_ACCOUNT_ID"),
            ("statement", {}, "TOKEN"),
            ("statement", {"TOKEN": "test"}, "ACCOUNT_ID"),
            ("statement", {"STATEMENT_TOKEN": " "}, "STATEMENT_TOKEN"),
            ("transfer", {"BASE_URL": "https://example.com"}, "local HTTP loopback"),
            ("statement", {"BASE_URL": "https://example.com"}, "local HTTP loopback"),
        ]
        for script, variables, message in cases:
            with self.subTest(script=script, message=message):
                command = ["k6", "inspect"]
                for name, value in variables.items():
                    command.extend(["-e", f"{name}={value}"])
                command.append(str(root / "performance" / f"k6-{script}-test.js"))
                result = subprocess.run(
                    command, env=clean_env, capture_output=True, text=True, timeout=10)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn(message, result.stderr)


if __name__ == "__main__":
    unittest.main()
