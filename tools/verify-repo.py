#!/usr/bin/env python3
"""Fast repository verification: compile Python, validate JSON, check maintainer skills, run tools/test-*.py."""
from __future__ import annotations

import json
import py_compile
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PKG = ROOT / "Packages" / "com.sputnicyoji.u3d-dev-tools-ai"


def compile_python_trees() -> int:
    py_files = sorted(
        list((PKG / "Agent~").rglob("*.py")) + list((ROOT / "tools").rglob("*.py"))
    )
    for py_file in py_files:
        py_compile.compile(str(py_file), doraise=True)
    return len(py_files)


def validate_json_files() -> int:
    json_files = [
        ROOT / "Registry" / "stable.json",
        ROOT / "Registry" / "dev.json",
        PKG / "Registry" / "stable.json",
        PKG / "Registry" / "dev.json",
        PKG / "package.json",
        *sorted((ROOT / "TestProjects").glob("*/Packages/manifest.json")),
    ]
    for json_file in json_files:
        if not json_file.is_file():
            raise FileNotFoundError(f"missing JSON file: {json_file}")
        json.loads(json_file.read_text(encoding="utf-8-sig"))
    return len(json_files)


def verify_maintainer_skills_and_package_hygiene() -> None:
    agents_skill = ROOT / ".agents" / "skills" / "u3d-dev-tools-maintainer" / "SKILL.md"
    claude_skill = ROOT / ".claude" / "skills" / "u3d-dev-tools-maintainer" / "SKILL.md"
    for skill_path in (agents_skill, claude_skill):
        if not skill_path.is_file():
            raise FileNotFoundError(f"missing maintainer skill: {skill_path}")
        line_count = len(skill_path.read_text(encoding="utf-8").splitlines())
        if line_count > 60:
            raise AssertionError(f"{skill_path} exceeds 60 lines ({line_count})")

    if agents_skill.read_bytes() != claude_skill.read_bytes():
        raise AssertionError("maintainer SKILL.md copies differ between .agents and .claude")

    for forbidden_name in (".claude", ".agents"):
        forbidden_path = PKG / forbidden_name
        if forbidden_path.exists() or forbidden_path.is_symlink():
            raise AssertionError(f"forbidden directory inside package tree: {forbidden_path}")


def run_tool_tests() -> int:
    scripts = sorted((ROOT / "tools").glob("test-*.py"), key=lambda p: p.name)
    for script in scripts:
        print(f"Running {script.relative_to(ROOT)}...", flush=True)
        subprocess.run([sys.executable, str(script)], cwd=ROOT, check=True)
    return len(scripts)


def main() -> int:
    compiled_count = compile_python_trees()
    print(f"OK py_compile ({compiled_count} files)")
    json_count = validate_json_files()
    print(f"OK json ({json_count} files)")
    verify_maintainer_skills_and_package_hygiene()
    print("OK maintainer skill & package hygiene")
    test_count = run_tool_tests()
    print(f"OK tools/test-*.py ({test_count} scripts passed)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
