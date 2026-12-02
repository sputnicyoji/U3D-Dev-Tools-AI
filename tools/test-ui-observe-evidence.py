"""unity-ui-observe evidence helper: auto-numbered act/shot evidence that never overwrites silently.

Runs evidence.py against fake ui-observe / editor-debug clients, so no Unity Editor is needed.
"""
from __future__ import annotations

import json
import os
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SKILL = ROOT / "Packages" / "com.sputnicyoji.u3d-dev-tools-ai" / "Agent~" / "skills" / "unity-ui-observe"
EVIDENCE = SKILL / "evidence.py"
ACT_PS1 = SKILL / "act.ps1"

FAKE_DEBUG = r'''
import json, os, pathlib, sys
args = sys.argv[1:]
counter = pathlib.Path(__file__).with_name("frame.txt")
invocations = pathlib.Path(__file__).with_name("invocations.log")
fail_mode = os.environ.get("FAKE_DEBUG_FAIL", "")
unfocused = os.environ.get("FAKE_PLAYING_UNFOCUSED", "") == "1"
member = args[args.index("--member") + 1] if "--member" in args else ""
kind = args[args.index("--kind") + 1] if "--kind" in args else ""
raw_args = args[args.index("--args") + 1:] if "--args" in args else []
with invocations.open("a", encoding="utf-8") as fh:
    fh.write(f"{member}:{kind}:{','.join(raw_args)}\n" if member == "runInBackground" else member + "\n")
if member == "frameCount" and fail_mode == "ok_false":
    print(json.dumps({"ok": False, "error": {"type": "InvalidOperationException", "message": "boom"}}))
    sys.exit(0)
if member == "frameCount" and fail_mode == "exit_1":
    print(json.dumps({"ok": True, "data": {"result": 123}}))
    sys.exit(1)
if member == "frameCount":
    n = int(counter.read_text()) if counter.exists() else 100
    counter.write_text(str(n + 3))
    print(json.dumps({"ok": True, "data": {"result": n}}))
elif member == "isPlaying":
    print(json.dumps({"ok": True, "data": {"result": unfocused}}))
elif member == "runInBackground" and kind == "get":
    print(json.dumps({"ok": True, "data": {"result": False if unfocused else True}}))
elif member == "CaptureScreenshot":
    path = pathlib.Path(args[args.index("--args") + 1])
    path.write_bytes(b"\x89PNG fake")
    print(json.dumps({"ok": True, "data": {"void": True, "result": None}}))
else:
    print(json.dumps({"ok": True, "data": {"void": True, "result": None}}))
'''

FAKE_UI = r'''
import json, sys
args = sys.argv[1:]
if "snapshot" in args:
    print(json.dumps({"ok": True, "result": {"meta": {"frame": 102}, "nodes": []}}))
else:
    print(json.dumps({"ok": True, "result": {"acted": True, "argv": args}}))
'''


def sandbox() -> Path:
    tmp = Path(tempfile.mkdtemp(prefix="ui-evidence-test-"))
    (tmp / "debug.py").write_text(FAKE_DEBUG, encoding="utf-8")
    (tmp / "ui.py").write_text(FAKE_UI, encoding="utf-8")
    (tmp / "out").mkdir()
    return tmp


def run(tmp: Path, command: str, *args: str, env: dict[str, str] | None = None) -> subprocess.CompletedProcess:
    merged_env = os.environ.copy()
    if env:
        merged_env.update(env)
    return subprocess.run(
        [sys.executable, str(EVIDENCE), command,
         "--dir", str(tmp / "out"), "--project", str(tmp), "--settle", "0",
         "--debug-client", str(tmp / "debug.py"), "--ui-client", str(tmp / "ui.py"), *args],
        capture_output=True, text=True, env=merged_env)


def test_next_number_continues_after_the_highest_existing_prefix() -> None:
    tmp = sandbox()
    try:
        (tmp / "out" / "001-start.png").write_bytes(b"x")
        (tmp / "out" / "007-drag.json").write_text("{}")
        (tmp / "out" / "notes.txt").write_text("")
        result = run(tmp, "shot", "--label", "after drag")
        assert result.returncode == 0, result.stdout + result.stderr
        assert (tmp / "out" / "008-after-drag.png").is_file()
        sidecar = json.loads((tmp / "out" / "008-after-drag.frame.json").read_text())
        assert sidecar["frameBefore"] == 100 and sidecar["frameAfter"] == 103, sidecar
        assert sidecar["png"] == "008-after-drag.png"
        log = (tmp / "invocations.log").read_text(encoding="utf-8").splitlines()
        cap_idx = log.index("CaptureScreenshot")
        assert log[cap_idx + 1:cap_idx + 3] == ["QueuePlayerLoopUpdate", "RepaintAllViews"], log
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def test_explicit_number_refuses_to_overwrite_without_force() -> None:
    tmp = sandbox()
    try:
        (tmp / "out" / "004-cell.png").write_bytes(b"old")
        refused = run(tmp, "shot", "--label", "cell", "--seq", "4")
        assert refused.returncode == 3, refused.stdout + refused.stderr
        assert "exists" in (refused.stdout + refused.stderr)
        assert (tmp / "out" / "004-cell.png").read_bytes() == b"old"

        (tmp / "out" / "005-snap.snapshot.json").write_text("{}")
        refused_snap = run(tmp, "shot", "--label", "snap", "--seq", "5", "--snapshot")
        assert refused_snap.returncode == 3, refused_snap.stdout + refused_snap.stderr

        forced = run(tmp, "shot", "--label", "cell", "--seq", "4", "--force")
        assert forced.returncode == 0, forced.stdout + forced.stderr
        assert (tmp / "out" / "004-cell.png").read_bytes() != b"old"
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def test_act_writes_result_and_screenshot_under_one_number() -> None:
    tmp = sandbox()
    try:
        result = run(tmp, "act", "--label", "cell 498 503", "--", "--cell", "498", "503")
        assert result.returncode == 0, result.stdout + result.stderr
        act = json.loads((tmp / "out" / "001-cell-498-503.json").read_text())
        assert act["result"]["acted"] is True
        assert act["result"]["argv"][-4:] == ["world", "--cell", "498", "503"], act
        assert (tmp / "out" / "001-cell-498-503.png").is_file()
        assert (tmp / "out" / "001-cell-498-503.frame.json").is_file()
        again = run(tmp, "act", "--label", "cell 498 503", "--", "--cell", "498", "503")
        assert again.returncode == 0
        assert (tmp / "out" / "002-cell-498-503.json").is_file(), "same label gets the next number, no overwrite"
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def test_act_supports_ugui_auto_and_explicit_mode_with_snapshot() -> None:
    tmp = sandbox()
    try:
        auto_ui = run(
            tmp,
            "act",
            "--label",
            "drag card",
            "--snapshot",
            "--",
            "--id",
            "Canvas/Order Card 1/Item",
            "--to-id",
            "Canvas/Drop Zone 2",
        )
        assert auto_ui.returncode == 0, auto_ui.stdout + auto_ui.stderr
        act = json.loads((tmp / "out" / "001-drag-card.json").read_text())
        assert act["result"]["argv"][-5:] == [
            "act",
            "--id",
            "Canvas/Order Card 1/Item",
            "--to-id",
            "Canvas/Drop Zone 2",
        ], act
        assert (tmp / "out" / "001-drag-card.snapshot.json").is_file()
        frame = json.loads((tmp / "out" / "001-drag-card.frame.json").read_text())
        assert frame["snapshot"] == "001-drag-card.snapshot.json"

        explicit_ui = run(tmp, "act", "--label", "explicit", "--mode", "ui", "--", "--id", "Canvas/Btn")
        assert explicit_ui.returncode == 0, explicit_ui.stdout + explicit_ui.stderr
        act2 = json.loads((tmp / "out" / "002-explicit.json").read_text())
        assert act2["result"]["argv"][-3:] == ["act", "--id", "Canvas/Btn"], act2
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def test_invoke_failure_raises_nonzero_instead_of_null_frames() -> None:
    tmp = sandbox()
    try:
        for mode in ("ok_false", "exit_1"):
            res = run(tmp, "shot", "--label", f"fail-{mode}", env={"FAKE_DEBUG_FAIL": mode})
            assert res.returncode != 0, f"expected nonzero failure for {mode}, got {res.returncode}"
            assert not (tmp / "out" / f"001-fail-{mode}.frame.json").exists()
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def test_powershell_wrapper_preserves_whitespace_in_arguments() -> None:
    pwsh = shutil.which("pwsh") or shutil.which("powershell")
    if not pwsh:
        return
    tmp = sandbox()
    try:
        res = subprocess.run(
            [
                pwsh, "-NoProfile", "-File", str(ACT_PS1),
                "-Dir", str(tmp / "out"),
                "-Label", "pwsh ui",
                "-Project", str(tmp),
                "-Settle", "0",
                "-Snapshot",
                "-UiClient", str(tmp / "ui.py"),
                "-DebugClient", str(tmp / "debug.py"),
                "--", "--id", "Canvas/Card With Spaces/Btn", "--to-id", "Canvas/Target Slot 1",
            ],
            capture_output=True, text=True,
        )
        assert res.returncode == 0, res.stdout + res.stderr
        act = json.loads((tmp / "out" / "001-pwsh-ui.json").read_text())
        assert act["result"]["argv"][-5:] == [
            "act",
            "--id",
            "Canvas/Card With Spaces/Btn",
            "--to-id",
            "Canvas/Target Slot 1",
        ], act
        assert (tmp / "out" / "001-pwsh-ui.snapshot.json").is_file()

        res_world = subprocess.run(
            [
                pwsh, "-NoProfile", "-File", str(ACT_PS1),
                "-Dir", str(tmp / "out"),
                "-Label", "pwsh neg",
                "-Project", str(tmp),
                "-Settle", "0",
                "-UiClient", str(tmp / "ui.py"),
                "-DebugClient", str(tmp / "debug.py"),
                "--at", "500", "500", "--action", "drag", "--by", "-120", "-40",
            ],
            capture_output=True, text=True,
        )
        assert res_world.returncode == 0, res_world.stdout + res_world.stderr
        act_world = json.loads((tmp / "out" / "002-pwsh-neg.json").read_text())
        assert act_world["result"]["argv"][-9:] == [
            "world", "--at", "500", "500", "--action", "drag", "--by", "-120", "-40",
        ], act_world

        res_arr = subprocess.run(
            [
                pwsh, "-NoProfile", "-Command",
                f"& '{ACT_PS1}' -Dir '{tmp / 'out'}' -Label 'pwsh array' -Project '{tmp}' -Settle 0 "
                f"-UiClient '{tmp / 'ui.py'}' -DebugClient '{tmp / 'debug.py'}' "
                f"-PassArgs @('--id', 'Canvas/Card With Spaces/Btn', '--to-id', 'Canvas/Target Slot 1')",
            ],
            capture_output=True, text=True,
        )
        assert res_arr.returncode == 0, res_arr.stdout + res_arr.stderr
        act_arr = json.loads((tmp / "out" / "003-pwsh-array.json").read_text())
        assert act_arr["result"]["argv"][-5:] == [
            "act",
            "--id",
            "Canvas/Card With Spaces/Btn",
            "--to-id",
            "Canvas/Target Slot 1",
        ], act_arr
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def test_ui_observe_client_new_commands_and_exit_codes() -> None:
    import threading
    from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

    received: list[tuple[str, str, dict | None]] = []

    class Handler(BaseHTTPRequestHandler):
        def _send(self, payload: dict) -> None:
            body = json.dumps(payload).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def do_GET(self) -> None:
            received.append(("GET", self.path, None))
            if self.path == "/ping":
                self._send({"ok": True, "result": {"serviceId": "unity-editor-debug-mcp", "projectRoot": "", "processId": 1}})
            elif self.path.startswith("/ui/snapshot"):
                self._send({"ok": True, "result": {"meta": {"frame": 1}, "nodes": []}})
            elif self.path == "/ui/viewport":
                self._send({"ok": True, "result": {"screen": {"w": 1080, "h": 1920}, "selectedIndex": 0, "customSlotActive": False}})
            else:
                self.send_error(404)

        def do_POST(self) -> None:
            length = int(self.headers.get("Content-Length") or 0)
            data = json.loads(self.rfile.read(length).decode("utf-8")) if length else {}
            received.append(("POST", self.path, data))
            if self.path == "/ui/act":
                acted = data.get("toId") != "CoveredZone"
                self._send({"ok": True, "result": {"acted": acted, "reason": None if acted else "to_covered"}})
            elif self.path == "/ui/viewport":
                self._send({"ok": True, "result": {"screen": {"w": 1080, "h": 1920}, "customSlotActive": not data.get("reset", False)}})
            elif self.path == "/ui/wait":
                ok = data.get("until") != "gone"
                self._send({"ok": True, "result": {"satisfied": ok, "reason": None if ok else "timeout"}})
            else:
                self.send_error(404)

        def log_message(self, format: str, *args: object) -> None:
            return

    server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    client_py = str(SKILL / "client.py")
    port = str(server.server_address[1])
    try:
        r_snap = subprocess.run([sys.executable, client_py, "--port", port, "snapshot", "--detail", "visual"], capture_output=True, text=True)
        assert r_snap.returncode == 0, r_snap.stdout + r_snap.stderr
        assert any(path == "/ui/snapshot?detail=visual" for _, path, _ in received), received

        r_act_ok = subprocess.run([sys.executable, client_py, "--port", port, "act", "--id", "A", "--to-id", "B"], capture_output=True, text=True)
        assert r_act_ok.returncode == 0
        r_act_refuse = subprocess.run([sys.executable, client_py, "--port", port, "act", "--id", "A", "--to-id", "CoveredZone"], capture_output=True, text=True)
        assert r_act_refuse.returncode == 2

        r_vp_get = subprocess.run([sys.executable, client_py, "--port", port, "viewport"], capture_output=True, text=True)
        assert r_vp_get.returncode == 0
        r_vp_set = subprocess.run([sys.executable, client_py, "--port", port, "viewport", "--size", "1080", "1920"], capture_output=True, text=True)
        assert r_vp_set.returncode == 0
        r_vp_reset = subprocess.run([sys.executable, client_py, "--port", port, "viewport", "--reset"], capture_output=True, text=True)
        assert r_vp_reset.returncode == 0

        r_wait_ok = subprocess.run([sys.executable, client_py, "--port", port, "wait", "--id", "Btn", "--until", "clickable"], capture_output=True, text=True)
        assert r_wait_ok.returncode == 0
        r_wait_to = subprocess.run([sys.executable, client_py, "--port", port, "wait", "--id", "Btn", "--until", "gone", "--timeout-ms", "150"], capture_output=True, text=True)
        assert r_wait_to.returncode == 2
    finally:
        server.shutdown()
        server.server_close()
        thread.join(timeout=2)


def test_shot_temporarily_enables_and_restores_run_in_background_when_playing() -> None:
    tmp = sandbox()
    try:
        res = run(tmp, "shot", "--label", "unfocused", env={"FAKE_PLAYING_UNFOCUSED": "1"})
        assert res.returncode == 0, res.stdout + res.stderr
        log = (tmp / "invocations.log").read_text(encoding="utf-8").splitlines()
        enable_idx = log.index("runInBackground:set:true")
        cap_idx = log.index("CaptureScreenshot")
        restore_idx = log.index("runInBackground:set:false")
        assert enable_idx < cap_idx < restore_idx, log
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    for test in [
        test_next_number_continues_after_the_highest_existing_prefix,
        test_explicit_number_refuses_to_overwrite_without_force,
        test_act_writes_result_and_screenshot_under_one_number,
        test_act_supports_ugui_auto_and_explicit_mode_with_snapshot,
        test_invoke_failure_raises_nonzero_instead_of_null_frames,
        test_powershell_wrapper_preserves_whitespace_in_arguments,
        test_ui_observe_client_new_commands_and_exit_codes,
        test_shot_temporarily_enables_and_restores_run_in_background_when_playing,
    ]:
        test()
        print("OK", test.__name__)
