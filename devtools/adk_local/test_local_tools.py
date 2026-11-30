import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from devtools.adk_local import local_tools


class LocalToolsTests(unittest.TestCase):
    def test_model_round_budget_is_enforced(self):
        state = {}
        for _ in range(8):
            local_tools.consume_model_budget(state)
        with self.assertRaises(RuntimeError):
            local_tools.consume_model_budget(state)

    def test_only_loopback_urls_are_accepted(self):
        self.assertEqual(local_tools.require_loopback_url("http://127.0.0.1:11434/"), "http://127.0.0.1:11434")
        for value in ["https://api.openai.com", "http://example.com", "http://user:pass@localhost:11434",
                      "file:///tmp", "http://127.0.0.1:11434/api", "http://localhost:11434?proxy=remote"]:
            with self.subTest(value=value), self.assertRaises(ValueError):
                local_tools.require_loopback_url(value)

    def test_paths_secrets_generated_files_and_symlinks_are_rejected(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(local_tools, "ROOT", Path(temp)):
            root = Path(temp)
            (root / "src").mkdir()
            (root / "src" / "Example.cs").write_text("class Example {}")
            self.assertIn("class Example", local_tools.read_source("src/Example.cs"))
            for path in [".env", "/etc/passwd", "src/../private.md", "src/appsettings.json", "src/obj/Example.cs"]:
                self.assertIn("error", json.loads(local_tools.read_source(path)))
            (root / "src" / "linked.cs").symlink_to(root / "src" / "Example.cs")
            self.assertEqual(json.loads(local_tools.read_source("src/linked.cs"))["error"], "symlinks_not_allowed")
            self.assertIn("error", json.loads(local_tools.list_source_files("src/..")))

    def test_large_files_are_not_loaded_and_listing_is_bounded(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(local_tools, "ROOT", Path(temp)):
            directory = Path(temp) / "docs"
            directory.mkdir()
            (directory / "large.md").write_bytes(b"x" * (local_tools.MAX_FILE_BYTES + 1))
            self.assertEqual(json.loads(local_tools.read_source("docs/large.md"))["error"], "file_too_large")
            for i in range(90):
                (directory / f"file{i}.md").touch()
            result = json.loads(local_tools.list_source_files("docs"))
            self.assertEqual(len(result["names"]), 80)
            self.assertTrue(result["truncated"])


if __name__ == "__main__":
    unittest.main()
