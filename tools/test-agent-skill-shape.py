from __future__ import annotations

import re
import shutil
import subprocess
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SKILLS_ROOT = ROOT / "Packages" / "com.sputnicyoji.u3d-dev-tools-ai" / "Agent~" / "skills"
EXPECTED = {
    "test-runner-mcp",
    "unity-editor-debug-mcp",
    "unity-lua-device-debug",
    "unity-ui-observe",
}
MAX_DESCRIPTION_CHARS = 260


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8")


def fail(message: str) -> None:
    raise AssertionError(message)


def parse_frontmatter(text: str) -> dict[str, str]:
    if not text.startswith("---\n"):
        fail("missing opening frontmatter fence")
    end = text.find("\n---\n", 4)
    if end < 0:
        fail("missing closing frontmatter fence")
    result: dict[str, str] = {}
    for line in text[4:end].splitlines():
        if not line.strip():
            continue
        if ":" not in line:
            fail(f"invalid frontmatter line: {line}")
        key, value = line.split(":", 1)
        result[key.strip()] = value.strip().strip('"')
    return result


def test_exact_skill_directories() -> None:
    actual = {p.name for p in SKILLS_ROOT.iterdir() if (p / "SKILL.md").is_file()}
    assert actual == EXPECTED, f"unexpected skills: {sorted(actual)}"


def test_each_skill_is_operational_and_project_aware() -> None:
    for skill in sorted(EXPECTED):
        path = SKILLS_ROOT / skill / "SKILL.md"
        text = read(path)
        frontmatter = parse_frontmatter(text)
        assert frontmatter.get("name") == skill
        description = frontmatter.get("description", "")
        assert 40 <= len(description) <= MAX_DESCRIPTION_CHARS, f"{skill} description length={len(description)}"
        assert "## Operational loop" in text, f"{skill} missing operational loop"
        assert "## References" in text, f"{skill} missing references"
        assert "Completion:" in text, f"{skill} missing completion criteria"
        assert "--project" in text, f"{skill} must prefer project-aware endpoint resolution"
        assert "## Protocol" not in text, f"{skill} protocol detail belongs in references"


def test_reference_files_exist_for_long_protocols() -> None:
    required = [
        SKILLS_ROOT / "test-runner-mcp" / "references" / "protocol.md",
        SKILLS_ROOT / "test-runner-mcp" / "references" / "troubleshooting.md",
        SKILLS_ROOT / "unity-editor-debug-mcp" / "references" / "protocol.md",
        SKILLS_ROOT / "unity-editor-debug-mcp" / "references" / "troubleshooting.md",
        SKILLS_ROOT / "unity-lua-device-debug" / "references" / "protocol.md",
        SKILLS_ROOT / "unity-lua-device-debug" / "references" / "android-adb-forwarding.md",
        SKILLS_ROOT / "unity-ui-observe" / "references" / "protocol.md",
        SKILLS_ROOT / "unity-ui-observe" / "references" / "troubleshooting.md",
    ]
    missing = [str(p.relative_to(ROOT)) for p in required if not p.is_file()]
    assert not missing, "missing references: " + ", ".join(missing)


def test_no_tracked_python_bytecode_under_agent_assets() -> None:
    result = subprocess.run(
        ["git", "ls-files", "Packages/com.sputnicyoji.u3d-dev-tools-ai/Agent~"],
        cwd=ROOT,
        check=True,
        text=True,
        capture_output=True,
    )
    offenders = [line for line in result.stdout.splitlines() if re.search(r"(__pycache__|\.pyc$)", line)]
    assert offenders == [], "tracked bytecode under Agent~: " + ", ".join(offenders)


def test_global_skill_installers_exist_and_install_to_both_homes() -> None:
    tmp = Path(tempfile.mkdtemp(prefix="skill-install-test-"))
    try:
        pwsh = shutil.which("pwsh") or shutil.which("powershell")
        sh = shutil.which("sh")
        for skill in sorted(EXPECTED):
            skill_dir = SKILLS_ROOT / skill
            install_sh = skill_dir / "install.sh"
            install_ps1 = skill_dir / "install.ps1"
            assert install_sh.is_file(), f"missing {install_sh}"
            assert install_ps1.is_file(), f"missing {install_ps1}"
            raw_sh = install_sh.read_bytes()
            assert b"\r" not in raw_sh, f"{install_sh} must use LF line endings for POSIX sh"
            text_sh = raw_sh.decode("utf-8")
            assert ".agents/skills" in text_sh and ".claude/skills" in text_sh

            if pwsh:
                ps_home = tmp / "ps_home"
                subprocess.run([pwsh, "-NoProfile", "-File", str(install_ps1), "-HomeDir", str(ps_home)], check=True, capture_output=True, text=True)
                for root_name in (".agents", ".claude"):
                    dst = ps_home / root_name / "skills" / skill
                    assert (dst / "SKILL.md").is_file(), f"missing {dst / 'SKILL.md'}"
                    assert (dst / "client.py").is_file(), f"missing {dst / 'client.py'}"
                    assert (dst / "port_resolver.py").is_file(), f"missing {dst / 'port_resolver.py'}"

            if sh:
                sh_home = tmp / "sh_home"
                subprocess.run([sh, str(install_sh), str(sh_home)], check=True, capture_output=True, text=True)
                for root_name in (".agents", ".claude"):
                    dst = sh_home / root_name / "skills" / skill
                    assert (dst / "SKILL.md").is_file(), f"missing {dst / 'SKILL.md'}"
                    assert (dst / "client.py").is_file(), f"missing {dst / 'client.py'}"
                    assert (dst / "port_resolver.py").is_file(), f"missing {dst / 'port_resolver.py'}"
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    for test in [
        test_exact_skill_directories,
        test_each_skill_is_operational_and_project_aware,
        test_reference_files_exist_for_long_protocols,
        test_no_tracked_python_bytecode_under_agent_assets,
        test_global_skill_installers_exist_and_install_to_both_homes,
    ]:
        test()
        print("OK", test.__name__)
