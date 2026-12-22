"""Numbered act/shot evidence for unity-ui-observe; never overwrites silently.

    python evidence.py act  --dir <evidence dir> --label <text> [--project <root>] [--pid N] [--mode auto|ui|world] [--snapshot] -- <act/world args>
    python evidence.py shot --dir <evidence dir> --label <text> [--project <root>] [--pid N] [--snapshot]

Each run takes the next free number in --dir (001, 002, ...) and writes
<NNN>-<label>.json (act result), <NNN>-<label>.png (Game view screenshot),
<NNN>-<label>.frame.json (Time.frameCount before/after capture), and with
--snapshot <NNN>-<label>.snapshot.json (semantic UI tree paired under the same index).
--seq N picks the number; an existing target file then refuses (exit 3) unless --force.
Screenshots go through the EditorDebug service (unity-editor-debug-mcp client.py, a sibling skill).
"""
from __future__ import annotations

import argparse
import contextlib
import datetime as _dt
import json
import re
import subprocess
import sys
import time
from pathlib import Path
from typing import Any

HERE = Path(__file__).resolve().parent
DEFAULT_UI_CLIENT = HERE / "client.py"
DEFAULT_DEBUG_CLIENT = HERE.parent / "unity-editor-debug-mcp" / "client.py"
SUFFIXES = (".json", ".png", ".frame.json", ".snapshot.json")
EXIT_EXISTS = 3
EXIT_NO_SHOT = 4


class EvidenceExists(Exception):
    pass


class InvokeError(RuntimeError):
    pass


def slug(label: str) -> str:
    text = re.sub(r"[^A-Za-z0-9._-]+", "-", label).strip("-.")
    if not text:
        raise SystemExit("--label must contain at least one letter or digit")
    return text


def next_seq(directory: Path) -> int:
    highest = 0
    for path in directory.iterdir():
        match = re.match(r"^(\d{3,})-", path.name)
        if match:
            highest = max(highest, int(match.group(1)))
    return highest + 1


def reserve(directory: Path, label: str, seq: int | None, force: bool) -> Path:
    directory.mkdir(parents=True, exist_ok=True)
    number = seq if seq is not None else next_seq(directory)
    stem = directory / f"{number:03d}-{slug(label)}"
    existing = [stem.name + s for s in SUFFIXES if Path(str(stem) + s).exists()]
    if existing and not force:
        raise EvidenceExists(f"evidence exists: {', '.join(existing)} (pass --force to overwrite, or omit --seq)")
    return stem


def client_base(client: Path, args: argparse.Namespace) -> list[str]:
    base = [sys.executable, str(client)]
    if args.project:
        base += ["--project", args.project]
    if args.pid:
        base += ["--pid", str(args.pid)]
    return base + ["--timeout", str(args.timeout)]


def invoke(args: argparse.Namespace, type_name: str, member: str, kind: str, *call_args: str,
           arg_types: tuple[str, ...] | None = None) -> Any:
    cmd = client_base(Path(args.debug_client), args) + ["invoke", "--type", type_name, "--member", member, "--kind", kind]
    if call_args:
        cmd += ["--args", *call_args]
        types = ("System.String",) * len(call_args) if arg_types is None else arg_types
        if types:
            cmd += ["--arg-types", *types]
    proc = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8")
    reply: dict[str, Any] | None = None
    if proc.stdout.strip():
        try:
            parsed = json.loads(proc.stdout)
            if isinstance(parsed, dict):
                reply = parsed
        except json.JSONDecodeError:
            reply = None

    if proc.returncode != 0 or reply is None or reply.get("ok") is False:
        detail = ""
        if reply and isinstance(reply.get("error"), dict):
            detail = reply["error"].get("message") or json.dumps(reply["error"], ensure_ascii=False)
        elif proc.stderr.strip():
            detail = proc.stderr.strip()
        elif proc.stdout.strip():
            detail = proc.stdout.strip()
        else:
            detail = "empty or invalid JSON response"
        raise InvokeError(f"EditorDebug invoke {type_name}.{member} failed (exit {proc.returncode}): {detail}")

    data = reply.get("data") if isinstance(reply.get("data"), dict) else reply
    return data.get("result")


def frame_count(args: argparse.Namespace) -> int:
    value = invoke(args, "UnityEngine.Time, UnityEngine.CoreModule", "frameCount", "get")
    if type(value) is not int:
        raise InvokeError(f"expected int frameCount, got {value!r}")
    return value


def capture_snapshot(args: argparse.Namespace, stem: Path) -> str:
    cmd = client_base(Path(args.ui_client), args) + ["snapshot"]
    proc = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8")
    reply: dict[str, Any] | None = None
    if proc.stdout.strip():
        try:
            parsed = json.loads(proc.stdout)
            if isinstance(parsed, dict):
                reply = parsed
        except json.JSONDecodeError:
            reply = None
    if proc.returncode != 0 or reply is None or reply.get("ok") is False:
        detail = proc.stderr.strip() or proc.stdout.strip() or "snapshot command failed"
        raise InvokeError(f"ui-observe snapshot failed (exit {proc.returncode}): {detail}")
    snap_path = Path(str(stem) + ".snapshot.json")
    snap_path.write_text(proc.stdout, encoding="utf-8")
    return snap_path.name


def nudge_editor_frame(args: argparse.Namespace) -> None:
    invoke(args, "UnityEditor.EditorApplication, UnityEditor.CoreModule", "QueuePlayerLoopUpdate", "call")
    invoke(args, "UnityEditorInternal.InternalEditorUtility, UnityEditor", "RepaintAllViews", "call")


@contextlib.contextmanager
def background_play_scope(args: argparse.Namespace):
    """While Unity is unfocused with runInBackground=False, enable it briefly during settle + capture."""
    changed = False
    playing = invoke(args, "UnityEditor.EditorApplication, UnityEditor.CoreModule", "isPlaying", "get")
    if playing is True:
        current = invoke(args, "UnityEngine.Application, UnityEngine.CoreModule", "runInBackground", "get")
        if current is False:
            invoke(args, "UnityEngine.Application, UnityEngine.CoreModule", "runInBackground", "set", "true", arg_types=())
            changed = True
    try:
        yield
    finally:
        if changed:
            try:
                invoke(args, "UnityEngine.Application, UnityEngine.CoreModule", "runInBackground", "set", "false", arg_types=())
            except InvokeError:
                pass


def shoot(args: argparse.Namespace, stem: Path) -> dict[str, Any]:
    png = Path(str(stem) + ".png")
    if png.exists():
        png.unlink()  # reserve() already refused unless --force
    invoke(args, "UnityEditorInternal.InternalEditorUtility, UnityEditor", "RepaintAllViews", "call")
    time.sleep(min(args.settle, 1.0))
    before = frame_count(args)
    requested = _dt.datetime.now().astimezone().isoformat(timespec="milliseconds")
    invoke(args, "UnityEngine.ScreenCapture, UnityEngine.ScreenCaptureModule", "CaptureScreenshot", "call",
           png.resolve().as_posix())
    nudge_editor_frame(args)
    deadline = time.time() + args.shot_timeout
    next_nudge = time.time() + 1.0
    last_size = -1
    while time.time() < deadline:
        if png.exists():
            size = png.stat().st_size
            if size > 0 and size == last_size:
                break
            last_size = size
        elif time.time() >= next_nudge:
            nudge_editor_frame(args)
            next_nudge = time.time() + 1.0
        time.sleep(0.25)
    after = frame_count(args)
    snapshot_name = capture_snapshot(args, stem) if args.snapshot else None
    sidecar: dict[str, Any] = {
        "png": png.name if png.exists() else None,
        "frameBefore": before,
        "frameAfter": after,
        "requestedAt": requested,
        "note": "captured frame is in (frameBefore, frameAfter]",
    }
    if snapshot_name is not None:
        sidecar["snapshot"] = snapshot_name
    Path(str(stem) + ".frame.json").write_text(json.dumps(sidecar, indent=2) + "\n", encoding="utf-8")
    return sidecar


def resolve_act_target(mode: str, raw_args: list[str]) -> tuple[str, list[str]]:
    forwarded = list(raw_args)
    if forwarded and forwarded[0] == "--":
        forwarded = forwarded[1:]

    if mode == "ui":
        if forwarded and forwarded[0] == "act":
            forwarded = forwarded[1:]
        return "act", forwarded
    if mode == "world":
        if forwarded and forwarded[0] == "world":
            forwarded = forwarded[1:]
        return "world", forwarded

    if forwarded and forwarded[0] in ("act", "world"):
        return forwarded[0], forwarded[1:]

    ui_flags = ("--id", "--to-id", "--to-iid")
    world_flags = ("--path", "--cell", "--by", "--scroll", "--scale", "--span", "--camera")
    has_ui = any(tok in ui_flags or any(tok.startswith(flag + "=") for flag in ui_flags) for tok in forwarded)
    has_world = any(tok in world_flags or any(tok.startswith(flag + "=") for flag in world_flags) for tok in forwarded)
    if has_ui and not has_world:
        return "act", forwarded
    if has_world or (not has_ui and any(tok == "--at" or tok.startswith("--at=") for tok in forwarded)):
        return "world", forwarded
    raise SystemExit("cannot infer --mode from arguments; pass --mode ui or --mode world, or include --id / --path / --cell")


def cmd_shot(args: argparse.Namespace, stem: Path) -> int:
    with background_play_scope(args):
        sidecar = shoot(args, stem)
    out: dict[str, Any] = {"png": sidecar["png"], "frame": sidecar, "dir": str(stem.parent)}
    if "snapshot" in sidecar:
        out["snapshot"] = sidecar["snapshot"]
    print(json.dumps(out, ensure_ascii=False))
    return 0 if sidecar["png"] else EXIT_NO_SHOT


def cmd_act(args: argparse.Namespace, stem: Path) -> int:
    subcmd, forwarded = resolve_act_target(args.mode, args.act_args)
    proc = subprocess.run(client_base(Path(args.ui_client), args) + [subcmd, *forwarded],
                          capture_output=True, text=True, encoding="utf-8")
    out = proc.stdout + (proc.stderr if proc.stderr.strip() else "")
    Path(str(stem) + ".json").write_text(out, encoding="utf-8")
    with background_play_scope(args):
        time.sleep(args.settle)
        sidecar = shoot(args, stem)
    sys.stdout.write(out)
    summary: dict[str, Any] = {"evidence": stem.name, "png": sidecar["png"], "frame": sidecar}
    if "snapshot" in sidecar:
        summary["snapshot"] = sidecar["snapshot"]
    print(json.dumps(summary, ensure_ascii=False))
    if not sidecar["png"]:
        return EXIT_NO_SHOT
    return proc.returncode


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="command", required=True)
    for name in ("act", "shot"):
        p = sub.add_parser(name)
        p.add_argument("--dir", required=True, help="evidence directory")
        p.add_argument("--label", required=True, help="short description; becomes part of the file name")
        p.add_argument("--seq", type=int, help="use this number instead of the next free one")
        p.add_argument("--force", action="store_true", help="overwrite existing evidence with the same number and label")
        p.add_argument("--project", default=None, help="Unity project root (optional when auto-discovery resolves)")
        p.add_argument("--pid", type=int, help="Unity Editor process id when several Editors are open")
        p.add_argument("--timeout", type=float, default=40.0)
        p.add_argument("--settle", type=float, default=2.0, help="seconds to wait after the act before the screenshot")
        p.add_argument("--shot-timeout", type=float, default=15.0)
        p.add_argument("--snapshot", action="store_true", help="also capture <NNN>-<label>.snapshot.json under the same seq")
        p.add_argument("--ui-client", default=str(DEFAULT_UI_CLIENT))
        p.add_argument("--debug-client", default=str(DEFAULT_DEBUG_CLIENT))
        if name == "act":
            p.add_argument("--mode", choices=["auto", "ui", "world"], default="auto",
                           help="dispatch target subcommand: uGUI act, world gesture, or auto-detect (default)")
            p.add_argument("act_args", nargs=argparse.REMAINDER, help="-- then arguments for `client.py act` or `client.py world`")
    return parser


def main() -> int:
    args = build_parser().parse_args()
    try:
        stem = reserve(Path(args.dir), args.label, args.seq, args.force)
    except EvidenceExists as exc:
        print(str(exc), file=sys.stderr)
        return EXIT_EXISTS
    try:
        return cmd_act(args, stem) if args.command == "act" else cmd_shot(args, stem)
    except InvokeError as exc:
        print(str(exc), file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
