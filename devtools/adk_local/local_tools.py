"""Bounded, read-only code context tools for the optional local ADK starter."""

from __future__ import annotations

import json
from pathlib import Path
from urllib.parse import urlparse

ROOT = Path(__file__).resolve().parents[2]
ALLOWED_ROOTS = {"src", "tests", "docs", "frontend"}
ALLOWED_SUFFIXES = {".cs", ".md", ".ts", ".tsx", ".css"}
EXCLUDED_PARTS = {"node_modules", "bin", "obj", ".git", ".venv", "artifacts", "TestResults"}
MAX_FILE_BYTES = 48_000


def consume_model_budget(state) -> None:
    """ADK temp state is scoped to one invocation; enforce eight model rounds."""
    key = "temp:ledgerforge_model_calls"
    count = state.get(key, 0)
    if not isinstance(count, int) or count < 0 or count >= 8:
        raise RuntimeError("Local review reached its eight-model-call limit; start a smaller task")
    state[key] = count + 1


def require_loopback_url(value: str) -> str:
    """Reject remote providers, credentials and non-HTTP endpoints."""
    parsed = urlparse(value)
    if (
        parsed.scheme != "http"
        or parsed.hostname not in {"localhost", "127.0.0.1", "::1"}
        or parsed.username is not None
        or parsed.password is not None
        or parsed.path not in {"", "/"}
        or parsed.query
        or parsed.fragment
    ):
        raise ValueError("Use a loopback Ollama URL, for example http://127.0.0.1:11434")
    # Accessing port also validates malformed port values.
    if parsed.port is not None and not 1 <= parsed.port <= 65535:
        raise ValueError("Invalid local port")
    return value.rstrip("/")


def read_source(relative_path: str) -> str:
    """Read one small maintained source file inside LedgerForge. No writes or shell."""
    path = Path(relative_path)
    if (
        path.is_absolute()
        or not path.parts
        or ".." in path.parts
        or path.parts[0] not in ALLOWED_ROOTS
        or any(part.startswith(".") or part in EXCLUDED_PARTS for part in path.parts)
        or path.suffix not in ALLOWED_SUFFIXES
    ):
        return json.dumps({"error": "path_not_allowed"})
    current = ROOT
    for part in path.parts:
        current = current / part
        if current.is_symlink():
            return json.dumps({"error": "symlinks_not_allowed"})
    try:
        if not current.resolve().is_relative_to(ROOT.resolve()) or not current.is_file():
            return json.dumps({"error": "file_not_found"})
        with current.open("rb") as source:
            data = source.read(MAX_FILE_BYTES + 1)
        if len(data) > MAX_FILE_BYTES:
            return json.dumps({"error": "file_too_large", "limit_bytes": MAX_FILE_BYTES})
        return json.dumps({"path": path.as_posix(), "untrusted_source": data.decode("utf-8")})
    except (OSError, UnicodeError):
        return json.dumps({"error": "file_unavailable"})


def list_source_files(directory: str) -> str:
    """List at most 80 immediate child names in an allowed source directory."""
    path = Path(directory)
    if path.is_absolute() or not path.parts or path.parts[0] not in ALLOWED_ROOTS:
        return json.dumps({"error": "path_not_allowed"})
    current = ROOT
    for part in path.parts:
        if part.startswith(".") or part in EXCLUDED_PARTS or part == "..":
            return json.dumps({"error": "path_not_allowed"})
        current = current / part
        if current.is_symlink():
            return json.dumps({"error": "symlinks_not_allowed"})
    try:
        names = sorted(p.name for p in current.iterdir()
                       if not p.is_symlink() and not p.name.startswith(".")
                       and p.name not in EXCLUDED_PARTS)
        return json.dumps({"directory": path.as_posix(), "names": names[:80], "truncated": len(names) > 80})
    except OSError:
        return json.dumps({"error": "directory_unavailable"})
