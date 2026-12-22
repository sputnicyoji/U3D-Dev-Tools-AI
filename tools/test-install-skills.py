"""Agent~/install_skills.py installs the expected files into both agent homes, or into one --dest folder."""
from __future__ import annotations

import importlib.util
import os
import shutil
import stat
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SCRIPT = ROOT / "Packages" / "com.sputnicyoji.u3d-dev-tools-ai" / "Agent~" / "install_skills.py"
EXPECTED = {
    "test-runner-mcp": {
        "SKILL.md", "client.py", "port_resolver.py",
        "references/protocol.md", "references/run-e2e.py", "references/troubleshooting.md",
    },
    "unity-editor-debug-mcp": {
        "SKILL.md", "client.py", "port_resolver.py",
        "references/api-cookbook.md", "references/manual-verification.md",
        "references/protocol.md", "references/run-e2e.py", "references/troubleshooting.md",
    },
    "unity-lua-device-debug": {
        "SKILL.md", "client.py", "port_resolver.py",
        "references/android-adb-forwarding.md", "references/protocol.md",
    },
    "unity-ui-observe": {
        "SKILL.md", "client.py", "evidence.py", "port_resolver.py",
        "references/protocol.md", "references/troubleshooting.md",
    },
}


def install(dest: Path, *skills: str) -> subprocess.CompletedProcess:
    return run("--dest", str(dest), *skills)


def run(*args: str, env: dict[str, str] | None = None) -> subprocess.CompletedProcess:
    return subprocess.run([sys.executable, "-B", str(SCRIPT), *args], capture_output=True, text=True,
                          env={**os.environ, **(env or {})})


def installed(path: Path) -> set[str]:
    return {p.relative_to(path).as_posix() for p in path.rglob("*") if p.is_file()}


def test_installs_into_both_agent_homes_by_default() -> None:
    tmp = Path(tempfile.mkdtemp(prefix="install-skills-test-"))
    try:
        for name, args, env in (
            ("default", [], {"HOME": str(tmp / "default"), "USERPROFILE": str(tmp / "default")}),
            ("option", ["--home", str(tmp / "option")], {}),
        ):
            result = run(*args, env=env)
            assert result.returncode == 0, result.stdout + result.stderr
            assert installed(tmp / name) == {
                f"{root}/skills/{skill}/{file}"
                for root in (".agents", ".claude") for skill, files in EXPECTED.items() for file in files
            }, (name, sorted(installed(tmp / name)))
        assert run("--home", str(tmp / "x"), "--dest", str(tmp / "y")).returncode == 2
        assert not (tmp / "x").exists() and not (tmp / "y").exists()
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def test_installs_every_skill_into_one_dest() -> None:
    dest = Path(tempfile.mkdtemp(prefix="install-skills-test-"))
    try:
        result = install(dest)
        assert result.returncode == 0, result.stdout + result.stderr
        assert {p.name for p in dest.iterdir()} == set(EXPECTED)
        for skill, files in EXPECTED.items():
            assert installed(dest / skill) == files, (skill, sorted(installed(dest / skill)))
            assert (dest / skill / "SKILL.md").read_bytes() == (SCRIPT.parent / "skills" / skill / "SKILL.md").read_bytes()
    finally:
        shutil.rmtree(dest, ignore_errors=True)


def test_reinstall_replaces_the_folder_and_only_unlinks_a_symlinked_destination() -> None:
    tmp = Path(tempfile.mkdtemp(prefix="install-skills-test-"))
    try:
        dest = tmp / "skills"
        stale = dest / "unity-ui-observe" / "stale.txt"
        stale.parent.mkdir(parents=True)
        stale.write_text("old")
        kept = tmp / "elsewhere" / "keep.txt"
        kept.parent.mkdir()
        kept.write_text("user data")
        if os.name != "nt":
            os.symlink(str(kept.parent), str(dest / "test-runner-mcp"))
        result = install(dest, "unity-ui-observe", "test-runner-mcp")
        assert result.returncode == 0, result.stdout + result.stderr
        assert "removing existing destination" in result.stdout
        assert installed(dest / "unity-ui-observe") == EXPECTED["unity-ui-observe"]
        assert not (dest / "test-runner-mcp").is_symlink()
        assert installed(dest / "test-runner-mcp") == EXPECTED["test-runner-mcp"]
        assert kept.read_text() == "user data"
        assert install(dest, "no-such-skill").returncode == 2
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def test_reinstall_replaces_read_only_files() -> None:
    dest = Path(tempfile.mkdtemp(prefix="install-skills-test-"))
    real_unlink = os.unlink

    def windows_unlink(path, *, dir_fd=None):  # Windows refuses to delete a read-only file, POSIX does not
        if not os.stat(path, dir_fd=dir_fd).st_mode & stat.S_IWRITE:
            raise PermissionError(13, "read-only", str(path))
        real_unlink(path, dir_fd=dir_fd)

    try:
        old = dest / "test-runner-mcp" / "references" / "old.md"  # as copied from a read-only (Perforce) package
        old.parent.mkdir(parents=True)
        old.write_text("old")
        old.chmod(stat.S_IREAD)
        spec = importlib.util.spec_from_file_location("install_skills", SCRIPT)
        script = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(script)
        os.unlink = windows_unlink
        try:
            assert script.main(["--dest", str(dest), "test-runner-mcp"]) == 0
        finally:
            os.unlink = real_unlink
        assert installed(dest / "test-runner-mcp") == EXPECTED["test-runner-mcp"]
    finally:
        shutil.rmtree(dest, ignore_errors=True)


if __name__ == "__main__":
    for test in [
        test_installs_into_both_agent_homes_by_default,
        test_installs_every_skill_into_one_dest,
        test_reinstall_replaces_the_folder_and_only_unlinks_a_symlinked_destination,
        test_reinstall_replaces_read_only_files,
    ]:
        test()
        print("OK", test.__name__)
