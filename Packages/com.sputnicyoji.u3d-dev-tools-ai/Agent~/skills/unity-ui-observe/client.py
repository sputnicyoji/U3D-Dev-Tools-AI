#!/usr/bin/env python3
"""
语义 UI 观测 CLI：读 EditorDebugMCP 的 /ui/snapshot 与 /ui/hit。

与 unity-editor-debug-mcp 是同一个 Editor 服务，端口解析同一套（service id unity-editor-debug-mcp）。
响应原样以 JSON 打到 stdout；失败走非零退出码。
"""

from __future__ import annotations

import argparse
import json
import sys
import urllib.error
import urllib.parse
import urllib.request
from typing import Any

from port_resolver import EndpointResolutionError, resolve_endpoint

DEFAULT_HOST = "127.0.0.1"
DEFAULT_PORT = 21891
LEGACY_PORTS = (21891, 21892, 21893)
SERVICE_ID = "unity-editor-debug-mcp"
# An Editor that starts a domain reload cuts pending requests off with an empty HTTP 200.
NOT_JSON = "the reply is not JSON; the Editor is probably reloading scripts. Poll guide until the service is back; this request may not have run"


def get(args: argparse.Namespace, path: str, query: dict[str, Any]) -> dict[str, Any]:
    params = {k: v for k, v in query.items() if v is not None}
    suffix = "?" + urllib.parse.urlencode(params) if params else ""
    return request(args, path + suffix, None)


def post(args: argparse.Namespace, path: str, body: dict[str, Any]) -> dict[str, Any]:
    """/ui/act 只收 POST + application/json（服务端拒绝 GET 与 form 编码）。"""
    return request(args, path, json.dumps({k: v for k, v in body.items() if v is not None}).encode("utf-8"))


def request(args: argparse.Namespace, path: str, data: bytes | None, *, socket_timeout: float | None = None) -> dict[str, Any]:
    effective_timeout = max(args.timeout, socket_timeout) if socket_timeout is not None else args.timeout
    host, port, source = resolve_endpoint(
        SERVICE_ID, args.host, args.port, DEFAULT_PORT, args.project, args.pid, effective_timeout, LEGACY_PORTS
    )
    req = urllib.request.Request(f"http://{host}:{port}{path}", data=data,
                                 headers={"Content-Type": "application/json"} if data is not None else {})
    try:
        with urllib.request.urlopen(req, timeout=effective_timeout) as resp:
            return json.loads(resp.read().decode("utf-8"))
    except (urllib.error.URLError, TimeoutError, OSError, ValueError) as e:
        reason = NOT_JSON if isinstance(e, ValueError) else getattr(e, "reason", e)
        return {"ok": False, "error": {"type": e.__class__.__name__, "message": str(reason),
                                       "context": {"port": port, "source": source}}}


def post_with_timeout(args: argparse.Namespace, path: str, body: dict[str, Any], socket_timeout: float) -> dict[str, Any]:
    return request(
        args,
        path,
        json.dumps({k: v for k, v in body.items() if v is not None}).encode("utf-8"),
        socket_timeout=socket_timeout,
    )


def cmd_snapshot(args: argparse.Namespace) -> dict[str, Any]:
    return get(args, "/ui/snapshot", {
        "include": "all" if args.all else None,
        "detail": args.detail,
        "max": args.max,
        "offset": args.offset,
        "step": args.step,
    })


def cmd_guide(args: argparse.Namespace) -> dict[str, Any]:
    """只回答"有没有被引导抢占"：guide 块 + 顶层 layer，省掉 nodes。"""
    body = get(args, "/ui/snapshot", {"max": 1, "step": args.step})
    result = body.get("result") if body.get("ok") else None
    if not isinstance(result, dict):
        return body
    top = next((layer for layer in result.get("layers") or [] if layer.get("topmost")), None)
    body["result"] = {"meta": result.get("meta"), "topLayer": top, "guide": result.get("guide")}
    return body


def cmd_hit(args: argparse.Namespace) -> dict[str, Any]:
    return get(args, "/ui/hit", {"x": args.x, "y": args.y})


def point(xy: list[float] | None) -> dict[str, float] | None:
    return {"x": xy[0], "y": xy[1]} if xy else None


def cmd_act(args: argparse.Namespace) -> dict[str, Any]:
    if args.to and args.to_id:
        return {"ok": False, "error": {"type": "ArgumentException", "message": "--to and --to-id are mutually exclusive"}}
    if args.to_iid is not None and not args.to_id:
        return {"ok": False, "error": {"type": "ArgumentException", "message": "--to-iid requires --to-id"}}
    action = "drag" if (args.to or args.to_id) else "click"
    return post(args, "/ui/act", {"id": args.id, "iid": args.iid, "action": action, "at": point(args.at),
                                  "to": point(args.to), "toId": args.to_id, "toIid": args.to_iid, "steps": args.steps})


def cmd_world(args: argparse.Namespace) -> dict[str, Any]:
    """世界目标（Phase 3）：按场景路径 / iid 点世界物体，或在屏幕点上拖动、滚轮、双指缩放。"""
    if args.cell:
        target = {"cell": {"x": args.cell[0], "y": args.cell[1]}}
    else:
        target = {"path": args.path, "iid": args.iid} if (args.path or args.iid is not None) else None
    return post(args, "/ui/act", {"target": target, "at": point(args.at), "action": args.action,
                                  "to": point(args.to), "by": point(args.by), "steps": args.steps,
                                  "scroll": args.scroll, "scale": args.scale, "span": args.span,
                                  "camera": args.camera})


def cmd_viewport(args: argparse.Namespace) -> dict[str, Any]:
    has_size = args.size is not None
    has_wh = args.w is not None or args.h is not None
    if args.reset and (has_size or has_wh):
        return {"ok": False, "error": {"type": "ArgumentException", "message": "--reset cannot be combined with --size/--w/--h"}}
    if has_size and has_wh:
        return {"ok": False, "error": {"type": "ArgumentException", "message": "--size and --w/--h are mutually exclusive"}}
    if has_wh and (args.w is None or args.h is None):
        return {"ok": False, "error": {"type": "ArgumentException", "message": "--w and --h must both be provided"}}
    if args.reset:
        return post(args, "/ui/viewport", {"reset": True})
    if has_size:
        return post(args, "/ui/viewport", {"w": args.size[0], "h": args.size[1]})
    if has_wh:
        return post(args, "/ui/viewport", {"w": args.w, "h": args.h})
    return get(args, "/ui/viewport", {})


def cmd_wait(args: argparse.Namespace) -> dict[str, Any]:
    timeout_ms = args.timeout_ms
    return post_with_timeout(
        args,
        "/ui/wait",
        {
            "id": args.id,
            "iid": args.iid,
            "until": args.until,
            "textContains": args.text_contains,
            "textEquals": args.text_equals,
            "guide": args.guide,
            "timeoutMs": timeout_ms,
        },
        socket_timeout=(timeout_ms or 5000) / 1000.0 + 5.0,
    )


def build_parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(prog="client.py", description="Semantic uGUI observation (read-only)")
    p.add_argument("--host", default=DEFAULT_HOST)
    p.add_argument("--port", type=int, default=None, help="force a port; default is project-aware resolution")
    p.add_argument("--project", help="Unity project root. Defaults to walking up from cwd.")
    p.add_argument("--pid", type=int, help="Unity Editor process id when several Editors are open.")
    p.add_argument("--timeout", type=float, default=30.0)
    sub = p.add_subparsers(dest="cmd", required=True)

    sp = sub.add_parser("snapshot", help="layers stack + interactive nodes (hitTop/coveredBy) + guide")
    sp.add_argument("--all", action="store_true", help="every Graphic, not only interactive controls")
    sp.add_argument("--detail", choices=["visual"], help="opt-in visual asset metadata (sprite, fontSize)")
    sp.add_argument("--max", type=int, help="page size (server default 500)")
    sp.add_argument("--offset", type=int, help="page start")
    sp.add_argument("--step", type=int, help="guide hole probe grid in pixels (default 24)")
    sp.set_defaults(func=cmd_snapshot)

    sg = sub.add_parser("guide", help="is a guide mask stealing input? guide block + top layer only")
    sg.add_argument("--step", type=int)
    sg.set_defaults(func=cmd_guide)

    sh = sub.add_parser("hit", help="who receives a click at screen pixel (top-left origin)")
    sh.add_argument("--x", type=float, required=True)
    sh.add_argument("--y", type=float, required=True)
    sh.set_defaults(func=cmd_hit)

    sa = sub.add_parser("act", help="click (or drag with --to or --to-id) a control by snapshot id; refused if a real click could not reach it")
    sa.add_argument("--id", required=True, help="node id from snapshot")
    sa.add_argument("--iid", type=int, help="node iid from the same snapshot, to pick one of several objects sharing an id")
    sa.add_argument("--at", type=float, nargs=2, metavar=("X", "Y"), help="press point inside the control (default: its center)")
    sa.add_argument("--to", type=float, nargs=2, metavar=("X", "Y"), help="drag to this screen point instead of clicking")
    sa.add_argument("--to-id", help="drag to this destination node id (mutually exclusive with --to)")
    sa.add_argument("--to-iid", type=int, help="destination node iid to disambiguate --to-id")
    sa.add_argument("--steps", type=int, help="drag move events (default 8)")
    sa.set_defaults(func=cmd_act)

    sw = sub.add_parser("world", help="drive the game's scripted pointer at a world object (path/iid) or screen point; "
                                      "click checks the game's actual hit against the target")
    sw.add_argument("--path", help="scene path of the world object (hierarchy path, [i] for same-name siblings)")
    sw.add_argument("--iid", type=int, help="instance id of the world object")
    sw.add_argument("--cell", type=int, nargs=2, metavar=("X", "Y"),
                    help="map cell to click (the game resolves cells; click only, verified by the cell the game reports)")
    sw.add_argument("--at", type=float, nargs=2, metavar=("X", "Y"), help="screen point instead of a target (drag/scroll/pinch only)")
    sw.add_argument("--action", choices=["click", "drag", "scroll", "pinch"], default="click")
    sw.add_argument("--to", type=float, nargs=2, metavar=("X", "Y"), help="drag end point")
    sw.add_argument("--by", type=float, nargs=2, metavar=("DX", "DY"), help="drag offset in pixels (top-left origin)")
    sw.add_argument("--scroll", type=float, help="wheel notches, positive = away from the user (zoom in)")
    sw.add_argument("--scale", type=float, help="pinch finger span end/start; > 1 spreads the fingers")
    sw.add_argument("--span", type=float, help="pinch start span in pixels (default 200)")
    sw.add_argument("--steps", type=int, help="frames for the move/scroll/pinch")
    sw.add_argument("--camera", help="scene path of the camera to project with (default: Camera.main, then by depth)")
    sw.set_defaults(func=cmd_world)

    svp = sub.add_parser("viewport", help="query or set fixed GameView pixel resolution, or --reset back to the prior preset")
    svp.add_argument("--size", type=int, nargs=2, metavar=("W", "H"), help="switch GameView to fixed WxH pixels")
    svp.add_argument("--w", type=int, help="width in pixels (pair with --h)")
    svp.add_argument("--h", type=int, help="height in pixels (pair with --w)")
    svp.add_argument("--reset", action="store_true", help="restore saved preset and remove temporary slot")
    svp.set_defaults(func=cmd_viewport)

    swait = sub.add_parser("wait", help="wait per PlayMode frame until a deterministic UI or guide predicate holds")
    swait.add_argument("--id", help="target node id for --until / --text-contains / --text-equals")
    swait.add_argument("--iid", type=int, help="node iid to disambiguate --id")
    swait.add_argument("--until", choices=["clickable", "visible", "gone"], help="node state predicate")
    swait.add_argument("--text-contains", help="substring match on node text")
    swait.add_argument("--text-equals", help="exact match on node text")
    swait.add_argument("--guide", choices=["active", "inactive"], help="guide state predicate (cannot combine with --id)")
    swait.add_argument("--timeout-ms", type=int, default=5000, help="bounded timeout in milliseconds (1..15000, default 5000)")
    swait.set_defaults(func=cmd_wait)
    return p


def main() -> int:
    args = build_parser().parse_args()
    try:
        result = args.func(args)
    except EndpointResolutionError as exc:
        result = {"ok": False, "error": {"type": exc.code, "message": str(exc), "context": exc.context}}
    # snapshot 在大界面上可达百 KB，紧凑输出省 token；其余命令保留缩进便于阅读
    if args.cmd == "snapshot":
        json.dump(result, sys.stdout, ensure_ascii=False, separators=(",", ":"))
    else:
        json.dump(result, sys.stdout, ensure_ascii=False, indent=2)
    sys.stdout.write("\n")
    if not result.get("ok"):
        return 1
    # act 被拒（被遮、离屏等）是语义失败：ok=true 但 acted=false，退出码 2 与传输/参数错误区分
    if args.cmd == "act" and not (result.get("result") or {}).get("acted"):
        return 2
    # world：被拒或点中的不是目标（hit_mismatch / unverified）都带 reason
    if args.cmd == "world" and (result.get("result") or {}).get("reason"):
        return 2
    # wait：超时（satisfied=false）同样以退出码 2 区分传输/参数错误
    if args.cmd == "wait" and not (result.get("result") or {}).get("satisfied"):
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())
