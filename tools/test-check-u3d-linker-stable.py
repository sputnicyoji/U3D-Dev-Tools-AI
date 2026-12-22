"""check-u3d-linker-stable.py accepts a consistent release and names each inconsistency (runs on a throwaway git repo)."""
from __future__ import annotations

import json
import os
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SCRIPT = ROOT / "tools" / "check-u3d-linker-stable.py"
PKG = "Packages/com.sputnicyoji.u3d-dev-tools-ai"
TAG = "u3d-dev-tools-ai-v9.9.9"


def git(repo: Path, *args: str) -> str:
    return subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false",
                           "-c", "tag.gpgsign=false", *args], cwd=repo, check=True, capture_output=True, text=True).stdout.strip()


def write_registry(repo: Path, channel: str, revision: str, **overrides: str) -> None:
    entry = {"id": "u3d-dev-tools-ai", "status": "ready", "packageName": "com.sputnicyoji.u3d-dev-tools-ai", "packagePath": PKG,
             "revision": revision, **overrides}
    for folder in (repo / "Registry", repo / PKG / "Registry"):
        folder.mkdir(parents=True, exist_ok=True)
        (folder / f"{channel}.json").write_text(json.dumps({"entries": [entry]}), encoding="utf-8")


def check(repo: Path) -> tuple[int, str]:
    result = subprocess.run([sys.executable, "-B", str(SCRIPT), "--repo-root", str(repo)], capture_output=True, text=True)
    return result.returncode, result.stdout + result.stderr


def main() -> None:
    for name in ("GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE"):
        os.environ.pop(name, None)  # set when a git hook runs this; they would point git at the outer repo
    with tempfile.TemporaryDirectory(prefix="stable-check-test-") as tmp:
        repo = Path(tmp)
        git(repo, "init", "-q")
        git(repo, "commit", "-q", "--allow-empty", "-m", "release")
        git(repo, "tag", TAG)
        sha = git(repo, "rev-parse", "HEAD")
        write_registry(repo, "stable", TAG)
        write_registry(repo, "dev", sha)
        (repo / PKG / "package.json").write_text('{"version": "9.9.9"}', encoding="utf-8")
        (repo / "README.md").write_text(f"https://example.com/repo.git?path=/x#{TAG}\n", encoding="utf-8")
        (repo / "changelog.md").write_text("## [9.9.9] - 2026-01-01\n", encoding="utf-8")
        code, out = check(repo)
        assert code == 0, out

        def rejects(expected: str) -> None:
            code, out = check(repo)
            assert code != 0 and expected in out, (expected, out)

        for revision in (sha[:12], TAG):
            write_registry(repo, "dev", revision)
            rejects("40-hex commit SHA")
        write_registry(repo, "dev", "0" * 40)
        rejects("dev registry commit not found")
        write_registry(repo, "dev", sha, status="draft")
        rejects("dev registry entry must be ready")
        write_registry(repo, "dev", sha)
        (repo / "Registry" / "dev.json").write_text('{"entries": []}', encoding="utf-8")
        rejects("dev registry snapshot differs")
        write_registry(repo, "dev", sha)

        (repo / "README.md").write_text("no tag\n", encoding="utf-8")
        rejects("README.md does not reference")
        (repo / "README.md").write_text(f"#{TAG}\n", encoding="utf-8")
        (repo / "changelog.md").write_text("## [Unreleased]\n", encoding="utf-8")
        rejects("changelog.md does not contain ## [9.9.9]")
        (repo / PKG / "package.json").write_text('{"version": "9.9.10"}', encoding="utf-8")
        rejects("revision mismatch")


if __name__ == "__main__":
    main()
    print("OK check-u3d-linker-stable")
