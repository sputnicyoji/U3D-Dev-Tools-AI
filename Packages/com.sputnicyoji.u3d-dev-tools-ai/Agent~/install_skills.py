#!/usr/bin/env python3
"""Copy the bundled agent skills to ~/.agents/skills/<skill> and ~/.claude/skills/<skill> so agents load them.

Usage:
    python install_skills.py                      # every skill folder that has a SKILL.md
    python install_skills.py unity-ui-observe     # only the named skills
    python install_skills.py --home <dir>         # use <dir> instead of the user home
    python install_skills.py --dest <dir>         # install only into <dir>/<skill>

Each destination skill folder is deleted and recreated. Copied: SKILL.md, the top-level *.py
files and every file in references/ except .meta and .pyc.
Run it again after editing a skill. The U3D AI Linker settings page installs skills per project.
"""
from __future__ import annotations

import argparse
import os
import shutil
import stat
import sys
from pathlib import Path

SKILLS_ROOT = Path(__file__).resolve().parent / "skills"
HOME_ROOTS = (".agents/skills", ".claude/skills")


def available_skills() -> list[str]:
    return sorted(p.name for p in SKILLS_ROOT.iterdir() if (p / "SKILL.md").is_file())


def delete_read_only(func, path, _exc_info) -> None:
    """rmtree onerror: Windows refuses to delete read-only files, which installs from a Perforce workspace leave behind."""
    if func not in (os.unlink, os.rmdir):
        raise  # not a failed delete: keep the original error
    os.chmod(path, stat.S_IWRITE)
    func(path)


def install(skill: str, dest_root: Path) -> None:
    src = SKILLS_ROOT / skill
    dst = dest_root / skill
    print("src: " + str(src))
    print("dst: " + str(dst))
    if dst.is_symlink() or dst.exists():
        print("  removing existing destination...")
    if dst.is_symlink() or dst.is_file():
        dst.unlink()  # a link: remove the link only, never what it points to
    elif dst.exists():
        shutil.rmtree(dst, onerror=delete_read_only)  # Python 3.8+ refuses a Windows junction instead of emptying its target

    (dst / "references").mkdir(parents=True)
    for path in sorted(src.iterdir()):
        if path.is_file() and (path.name == "SKILL.md" or path.suffix == ".py"):
            shutil.copy2(path, dst)
    refs = src / "references"
    if refs.is_dir():
        for path in sorted(refs.iterdir()):
            if path.is_file() and path.suffix not in (".meta", ".pyc"):
                shutil.copy2(path, dst / "references")

    print("done. installed files:")
    for path in sorted(p for p in dst.rglob("*") if p.is_file()):
        print("  " + str(path))


def main(argv: list[str] | None = None) -> int:
    known = available_skills()
    parser = argparse.ArgumentParser(description="Install the bundled agent skills for local agents.")
    parser.add_argument("skills", nargs="*", metavar="skill", help="skill names (default: all of " + ", ".join(known) + ")")
    where = parser.add_mutually_exclusive_group()
    where.add_argument("--home", help="home folder that gets .agents/skills and .claude/skills (default: the user home)")
    where.add_argument("--dest", help="install only into this skills folder")
    args = parser.parse_args(argv)

    unknown = [name for name in args.skills if name not in known]
    if unknown:
        parser.error("unknown skill(s): " + ", ".join(unknown))
    if args.dest:
        dest_roots = [Path(args.dest).expanduser()]
    else:
        home = Path(args.home).expanduser() if args.home else Path.home()
        dest_roots = [home / root for root in HOME_ROOTS]
    for dest_root in dest_roots:
        for skill in args.skills or known:
            install(skill, dest_root)
    return 0


if __name__ == "__main__":
    sys.exit(main())
