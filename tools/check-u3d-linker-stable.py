#!/usr/bin/env python3
"""Check the stable and dev registries, README and changelog before a release.

  python tools/check-u3d-linker-stable.py [--repo-root <repo-root>] [--require-remote-tags]

Registry/stable.json and Registry/dev.json must each match the package snapshot and hold exactly one
ready entry for this package. The stable revision must be u3d-dev-tools-ai-v<package.json version> with
that local tag present (and on origin with --require-remote-tags). The dev revision must be a 40-hex
commit SHA present in the local git object database. README.md must reference #<stable revision> and
changelog.md must have a "## [<version>]" header.

Needs tags and history, so it is not part of tools/verify-repo.py (CI checks out a shallow clone).
"""
from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
from pathlib import Path

PACKAGE_NAME = "com.sputnicyoji.u3d-dev-tools-ai"
PACKAGE_PATH = "Packages/com.sputnicyoji.u3d-dev-tools-ai"
ENTRY_ID = "u3d-dev-tools-ai"


def read_text(path: Path) -> str:
    if not path.is_file():
        raise SystemExit(f"missing {path}")
    return path.read_text(encoding="utf-8-sig")


def run_git(root: Path, *args: str) -> subprocess.CompletedProcess:
    # GIT_TERMINAL_PROMPT=0: fail instead of waiting on a hidden credential prompt for ls-remote.
    return subprocess.run(["git", "-C", str(root), *args], capture_output=True, text=True,
                          env=dict(os.environ, GIT_TERMINAL_PROMPT="0"))


def git(root: Path, *args: str) -> str:
    result = run_git(root, *args)
    if result.returncode != 0:
        raise SystemExit(f"git {' '.join(args)} failed: {result.stderr.strip()}")
    return result.stdout


def registry_revision(root: Path, channel: str) -> str:
    """Check one registry channel against its package snapshot and return its entry's revision."""
    text = read_text(root / "Registry" / f"{channel}.json")
    snapshot = read_text(root / PACKAGE_PATH / "Registry" / f"{channel}.json")
    registry = json.loads(text)
    json.loads(snapshot)

    if text.replace("\r\n", "\n").rstrip("\n") != snapshot.replace("\r\n", "\n").rstrip("\n"):
        raise SystemExit(f"{channel} registry snapshot differs from root Registry/{channel}.json")

    entries = registry.get("entries") or []
    if len(entries) != 1:
        raise SystemExit(f"{channel} registry must contain exactly one package entry")
    entry = entries[0]
    if entry.get("id") != ENTRY_ID:
        raise SystemExit(f"unexpected {channel} entry id: {entry.get('id')}")
    if entry.get("status") != "ready":
        raise SystemExit(f"{channel} registry entry must be ready")
    if entry.get("packageName") != PACKAGE_NAME:
        raise SystemExit(f"unexpected {channel} packageName: {entry.get('packageName')}")
    if entry.get("packagePath") != PACKAGE_PATH:
        raise SystemExit(f"unexpected {channel} packagePath: {entry.get('packagePath')}")
    return entry.get("revision") or ""


def check(root: Path, require_remote_tags: bool) -> None:
    version = json.loads(read_text(root / PACKAGE_PATH / "package.json")).get("version")

    revision = registry_revision(root, "stable")
    expected_revision = f"{ENTRY_ID}-v{version}"
    if revision != expected_revision:
        raise SystemExit(f"revision mismatch: registry={revision} expected={expected_revision}")
    if not git(root, "tag", "--list", revision).strip():
        raise SystemExit(f"missing local tag {revision}")
    if require_remote_tags and not git(root, "ls-remote", "--tags", "origin", revision).strip():
        raise SystemExit(f"missing remote origin tag {revision}")

    dev_revision = registry_revision(root, "dev")
    if not re.fullmatch(r"[0-9a-f]{40}", dev_revision):
        raise SystemExit(f"dev registry revision must be a 40-hex commit SHA: {dev_revision}")
    if run_git(root, "cat-file", "-e", dev_revision + "^{commit}").returncode != 0:
        raise SystemExit(f"dev registry commit not found in the git object database: {dev_revision}")

    if f"#{expected_revision}" not in read_text(root / "README.md"):
        raise SystemExit(f"README.md does not reference #{expected_revision}")
    if f"## [{version}]" not in read_text(root / "changelog.md"):
        raise SystemExit(f"changelog.md does not contain ## [{version}]")


def main() -> int:
    parser = argparse.ArgumentParser(description="Check the stable and dev registries, README and changelog before a release.")
    parser.add_argument("--repo-root", default=".", help="repository root (default: current directory)")
    parser.add_argument("--require-remote-tags", action="store_true")
    args = parser.parse_args()
    check(Path(args.repo_root).resolve(), args.require_remote_tags)
    print("stable and dev release checks passed")
    return 0


if __name__ == "__main__":
    sys.exit(main())
