#!/usr/bin/env python3
"""Unit tests for deploy/azure/migration-gate.sh using a fake az CLI stub.
Verifies fail-closed behavior on timeout, empty status, unrecognized status,
failed/canceled status, invalid execution name, and Azure CLI errors.
Never invokes real Azure CLI or cloud APIs.
"""
import os
from pathlib import Path
import stat
import subprocess
import tempfile
import unittest

SCRIPT = Path(__file__).resolve().parent / "migration-gate.sh"


class MigrationGateTests(unittest.TestCase):
    def _run_with_fake_az(self, start_output, statuses, start_exit=0, show_exit=0, timeout=2, poll_interval=0):
        with tempfile.TemporaryDirectory(prefix="ledgerforge-mgate-") as td:
            td_path = Path(td)
            state_file = td_path / "idx.txt"
            state_file.write_text("0", encoding="utf-8")
            statuses_file = td_path / "statuses.txt"
            statuses_file.write_text("\n".join(statuses) + "\n", encoding="utf-8")
            az_bin = td_path / "az"
            az_bin.write_text(
                f"""#!/usr/bin/env python3
import sys
from pathlib import Path

args = sys.argv[1:]
if args[:3] == ["containerapp", "job", "start"]:
    sys.stdout.write({start_output!r} + "\\n")
    sys.exit({start_exit})
if args[:4] == ["containerapp", "job", "execution", "show"]:
    if {show_exit} != 0:
        sys.exit({show_exit})
    idx_path = Path({str(state_file)!r})
    idx = int(idx_path.read_text().strip())
    lines = Path({str(statuses_file)!r}).read_text().splitlines()
    val = lines[min(idx, len(lines) - 1)] if lines else ""
    idx_path.write_text(str(idx + 1))
    sys.stdout.write(val + "\\n")
    sys.exit(0)
sys.stderr.write("Unexpected az command: " + " ".join(args) + "\\n")
sys.exit(2)
""",
                encoding="utf-8",
            )
            az_bin.chmod(az_bin.stat().st_mode | stat.S_IEXEC)
            env = os.environ.copy()
            env["PATH"] = f"{td}:{env.get('PATH', '')}"
            return subprocess.run(
                ["bash", str(SCRIPT), "rg-test", "ledgerforge-migrate", str(timeout), str(poll_interval)],
                env=env,
                capture_output=True,
                text=True,
                timeout=15,
            )

    def test_succeeds_after_running_then_succeeded(self):
        result = self._run_with_fake_az("ledgerforge-migrate-abc123", ["Pending", "Running", "Succeeded"])
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("PASS: Migration job execution ledgerforge-migrate-abc123 succeeded.", result.stdout)

    def test_succeeds_after_transient_unknown_then_running_then_succeeded(self):
        result = self._run_with_fake_az("ledgerforge-migrate-unk1", ["Unknown", "Running", "Succeeded"])
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("PASS: Migration job execution ledgerforge-migrate-unk1 succeeded.", result.stdout)

    def test_fails_closed_on_unknown_then_failed(self):
        result = self._run_with_fake_az("ledgerforge-migrate-unk2", ["Unknown", "Failed"])
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("terminated with status 'Failed'", result.stderr)

    def test_fails_closed_on_persistent_unknown_timeout(self):
        result = self._run_with_fake_az("ledgerforge-migrate-unk3", ["Unknown"], timeout=1, poll_interval=1)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("timed out", result.stderr)

    def test_fails_closed_on_failed_status(self):
        result = self._run_with_fake_az("ledgerforge-migrate-001", ["Running", "Failed"])
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("terminated with status 'Failed'", result.stderr)

    def test_fails_closed_on_canceled_status(self):
        result = self._run_with_fake_az("ledgerforge-migrate-002", ["Canceled"])
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("terminated with status 'Canceled'", result.stderr)

    def test_fails_closed_on_empty_status(self):
        result = self._run_with_fake_az("ledgerforge-migrate-003", [""])
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("returned an empty status", result.stderr)

    def test_fails_closed_on_unrecognized_status(self):
        result = self._run_with_fake_az("ledgerforge-migrate-004", ["UnknownState"])
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("unrecognized status 'UnknownState'", result.stderr)

    def test_fails_closed_on_timeout(self):
        result = self._run_with_fake_az("ledgerforge-migrate-005", ["Running"], timeout=1, poll_interval=1)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("timed out", result.stderr)

    def test_fails_closed_on_invalid_execution_name(self):
        result = self._run_with_fake_az("bad execution name!", ["Succeeded"])
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Missing or invalid migration execution name", result.stderr)

    def test_fails_closed_on_az_cli_error(self):
        result = self._run_with_fake_az("ledgerforge-migrate-006", ["Succeeded"], show_exit=1)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Azure CLI query failed", result.stderr)


if __name__ == "__main__":
    unittest.main()
