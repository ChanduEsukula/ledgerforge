#!/usr/bin/env python3
"""Exercise the real Bash entry point in temporary repositories with fake tools.

No .NET, Docker, network, optional packages, or existing evidence are used.
"""

import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


SCRIPT = Path(__file__).with_name("verify-release.sh")
REAL_PYTHON = shutil.which("python3")
REAL_TEE = shutil.which("tee")

FAKE_DOTNET = r'''#!PYTHON
import os
from pathlib import Path
import signal
import sys

args = sys.argv[1:]
stage = args[0]
if stage == "--version":
    print("10.0.test")
    sys.exit(0)
if stage == "test":
    stage = "architecture" if "Architecture" in args[1] else "integration" if "Integration" in args[1] else "unit"
if os.environ.get("FAIL_STAGE") == stage:
    sys.exit(23)
if os.environ.get("SIGNAL_STAGE") == stage:
    os.kill(os.getppid(), signal.SIGTERM)
    sys.exit(0)
if args[0] != "test":
    sys.exit(0)
directory = Path(args[args.index("--results-directory") + 1])
path = directory / f"{stage}.trx"
mode = os.environ.get("TRX_MODE", "valid") if stage == "unit" else "valid"
if mode == "missing":
    sys.exit(0)
if mode in ("empty", "malformed"):
    path.write_text("" if mode == "empty" else "<broken")
    sys.exit(0)
counts = dict(total="1", executed="1", passed="1", failed="0", notExecuted="0")
outcome = "Completed"
result = "Passed"
if mode == "zero":
    counts.update(total="0", executed="0", passed="0")
if mode == "skipped":
    counts.update(total="2", notExecuted="1")
if mode == "failed":
    counts.update(total="2", executed="2", failed="1")
if mode == "inconsistent":
    counts.update(total="2")
if mode == "aborted":
    outcome = "Aborted"
if mode == "result_failed":
    result = "Failed"
if mode == "negative":
    counts["failed"] = "-1"
if mode == "nonnumeric":
    counts["total"] = "oops"
if mode == "missing_counter":
    del counts["notExecuted"]
if mode == "timeout":
    counts["timeout"] = "1"
attrs = " ".join(f'{k}="{v}"' for k, v in counts.items())
ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"
if mode == "wrong_root":
    ns = "wrong"
results = f'<UnitTestResult outcome="{result}"/>' if mode != "missing_results" else ""
path.write_text(f'<TestRun xmlns="{ns}"><Results>{results}</Results><ResultSummary outcome="{outcome}"><Counters {attrs}/></ResultSummary></TestRun>')
if os.environ.get("SUMMARY_WRITE_FAIL"):
    (directory / "summary.json.tmp").mkdir(exist_ok=True)
'''


class VerificationTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="ledgerforge-verification-")
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        (self.root / "scripts").mkdir()
        shutil.copy2(SCRIPT, self.root / "scripts/verify-release.sh")
        self.bin = self.root / "bin"
        self.bin.mkdir()
        self.tool("dotnet", FAKE_DOTNET.replace("#!PYTHON", f"#!{REAL_PYTHON}"))
        self.tool("docker", "#!/bin/bash\nexit 0\n")
        self.tool("git", "#!/bin/bash\nexit 0\n")
        # Only the summary invocation fails; version metadata still works.
        self.tool("python3", f'#!/bin/bash\nif [[ "$1" == "-" && "${{SUMMARY_FAIL:-}}" == 1 ]]; then exit 31; fi\nexec "{REAL_PYTHON}" "$@"\n')
        self.tool("tee", f'#!/bin/bash\nif [[ "${{TEE_FAIL:-}}" == 1 ]]; then cat >/dev/null; exit 29; fi\nexec "{REAL_TEE}" "$@"\n')
        self.env = {**os.environ, "PATH": f"{self.bin}:{os.environ['PATH']}"}

    def tool(self, name, source):
        path = self.bin / name
        path.write_text(source)
        path.chmod(0o755)

    def run_script(self, *args, **env):
        return subprocess.run(
            ["/bin/bash", str(self.root / "scripts/verify-release.sh"), *args],
            cwd=self.root,
            env={**self.env, **env},
            capture_output=True,
            text=True,
            timeout=30,
        )

    def summary(self, run_id):
        return json.loads((self.root / f"TestResults/release-{run_id}/summary.json").read_text())

    def test_success_and_reused_id(self):
        result = self.run_script("success")
        self.assertEqual(result.returncode, 0, result.stderr)
        summary = self.summary("success")
        self.assertEqual(summary["status"], "passed")
        self.assertEqual(summary["verification_exit_code"], 0)
        self.assertEqual(summary["totals"]["passed"], 3)
        self.assertEqual(summary["evidence_errors"], [])
        before = (self.root / "TestResults/release-success/summary.json").read_bytes()
        self.assertEqual(self.run_script("success").returncode, 2)
        self.assertEqual((self.root / "TestResults/release-success/summary.json").read_bytes(), before)

    def test_invalid_identifiers_and_extra_arguments(self):
        for args in (("",), ("../escape",), ("a b",), ("a/b",), ("x" * 101,), ("ok", "extra")):
            with self.subTest(args=args):
                self.assertEqual(self.run_script(*args).returncode, 2)
        self.assertFalse((self.root / "TestResults").exists())

    def test_every_dotnet_stage_failure(self):
        for stage in ("restore", "build", "format", "unit", "architecture", "integration"):
            with self.subTest(stage=stage):
                result = self.run_script(stage, FAIL_STAGE=stage)
                self.assertEqual(result.returncode, 23, result.stderr)
                summary = self.summary(stage)
                self.assertEqual(summary["verification_exit_code"], 23)
                self.assertEqual(summary["stages"][stage], 23)
                self.assertEqual(summary["status"], "failed")
                self.assertTrue((self.root / f"TestResults/release-{stage}/{stage}.log").exists())
                if stage != "integration":
                    self.assertIsNone(summary["stages"]["integration"])

    def test_invalid_evidence_with_successful_processes(self):
        for mode in ("missing", "empty", "malformed", "zero", "skipped", "failed",
                     "inconsistent", "aborted", "result_failed", "negative",
                     "nonnumeric", "missing_counter", "timeout", "wrong_root", "missing_results"):
            with self.subTest(mode=mode):
                result = self.run_script(mode, TRX_MODE=mode)
                self.assertEqual(result.returncode, 1, result.stderr)
                summary = self.summary(mode)
                self.assertEqual(summary["status"], "failed")
                self.assertEqual(summary["verification_exit_code"], 1)
                self.assertTrue(summary["evidence_errors"])

    def test_tee_failure(self):
        result = self.run_script("tee", TEE_FAIL="1")
        self.assertEqual(result.returncode, 29, result.stderr)
        self.assertEqual(self.summary("tee")["stages"]["sdk"], 29)

    def test_summary_process_failure(self):
        self.assertEqual(self.run_script("summary", SUMMARY_FAIL="1").returncode, 31)
        # A summary failure must not erase an original stage failure.
        self.assertEqual(self.run_script("both", SUMMARY_FAIL="1", FAIL_STAGE="build").returncode, 23)

    def test_summary_write_failure(self):
        result = self.run_script("write", SUMMARY_WRITE_FAIL="1")
        self.assertNotEqual(result.returncode, 0)
        self.assertFalse((self.root / "TestResults/release-write/summary.json").exists())

    def test_signal_is_incomplete(self):
        result = self.run_script("signal", SIGNAL_STAGE="restore")
        self.assertEqual(result.returncode, 143, result.stderr)
        summary = self.summary("signal")
        self.assertEqual(summary["status"], "incomplete")
        self.assertEqual(summary["verification_exit_code"], 143)

    def test_preflight_failure(self):
        self.tool("docker", "#!/bin/bash\nexit 17\n")
        result = self.run_script("docker")
        self.assertEqual(result.returncode, 17)
        self.assertEqual(self.summary("docker")["stages"]["docker"], 17)


if __name__ == "__main__":
    unittest.main(verbosity=2)
