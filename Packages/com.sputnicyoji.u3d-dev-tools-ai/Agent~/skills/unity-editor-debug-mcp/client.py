#!/usr/bin/env python3
# 版权所有[成都创人所爱科技股份有限公司]
"""
EditorDebugMCP 客户端 CLI。

通过 HTTP 调本地 Unity Editor 内的 EditorDebugMCP 服务，规避 Bash/curl 中的 JSON 转义地狱。
所有命令默认连 127.0.0.1:21891；可通过 --port 切换。
所有响应原样以 JSON 形式打印到 stdout，错误走非零退出码。
"""

from __future__ import annotations

import argparse
import json
import sys
import urllib.error
import urllib.request
from typing import Any

from port_resolver import EndpointResolutionError, resolve_endpoint

DEFAULT_HOST = "127.0.0.1"
DEFAULT_PORT = 21891
LEGACY_PORTS = (21891, 21892, 21893)
SERVICE_ID = "unity-editor-debug-mcp"
# An Editor that starts a domain reload cuts pending requests off with an empty HTTP 200.
NOT_JSON = "the reply is not JSON; the Editor is probably reloading scripts. Poll ping until the service is back; this request may not have run"


def endpoint_context(port: int | None, source: str | None) -> dict[str, Any]:
    context: dict[str, Any] = {}
    if port is not None:
        context["port"] = port
    if source is not None:
        context["source"] = source
    return context


def error_response(
    error_type: str,
    message: str,
    *,
    port: int | None = None,
    source: str | None = None,
) -> dict[str, Any]:
    error: dict[str, Any] = {"type": error_type, "message": message}
    context = endpoint_context(port, source)
    if context:
        error["context"] = context
    return {"ok": False, "error": error}


def with_endpoint_context(body: Any, port: int | None, source: str | None) -> Any:
    if isinstance(body, dict) and body.get("ok") is False:
        error = body.get("error")
        if isinstance(error, dict):
            context = error.setdefault("context", {})
            if isinstance(context, dict):
                context.update(endpoint_context(port, source))
    return body


def http_post(
    url: str,
    payload: dict[str, Any],
    timeout: float = 30.0,
    *,
    port: int | None = None,
    source: str | None = None,
) -> dict[str, Any]:
    """POST JSON 并返回反序列化后的 dict。HTTP 非 200 时仍尝试解析 body。"""
    body = json.dumps(payload).encode("utf-8")
    req = urllib.request.Request(
        url,
        data=body,
        headers={"Content-Type": "application/json; charset=utf-8"},
        method="POST",
    )
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            return json.loads(resp.read().decode("utf-8"))
    except urllib.error.HTTPError as e:
        # 服务端永远应该返回 200；走到这里通常是奇怪的网关错误，仍尝试读 body
        try:
            return with_endpoint_context(json.loads(e.read().decode("utf-8")), port, source)
        except Exception:
            return error_response("HTTPError", str(e), port=port, source=source)
    except urllib.error.URLError as e:
        return error_response("URLError", str(e.reason), port=port, source=source)
    except (TimeoutError, OSError) as e:
        return error_response(e.__class__.__name__, str(e), port=port, source=source)
    except ValueError as e:
        return error_response(e.__class__.__name__, NOT_JSON, port=port, source=source)


def http_get(
    url: str,
    timeout: float = 5.0,
    *,
    port: int | None = None,
    source: str | None = None,
) -> dict[str, Any]:
    """GET JSON。"""
    try:
        with urllib.request.urlopen(url, timeout=timeout) as resp:
            return json.loads(resp.read().decode("utf-8"))
    except urllib.error.URLError as e:
        return error_response("URLError", str(e.reason), port=port, source=source)
    except (TimeoutError, OSError) as e:
        return error_response(e.__class__.__name__, str(e), port=port, source=source)
    except ValueError as e:
        return error_response(e.__class__.__name__, NOT_JSON, port=port, source=source)


def endpoint(args: argparse.Namespace) -> tuple[str, int, str]:
    return resolve_endpoint(
        SERVICE_ID,
        args.host,
        args.port,
        DEFAULT_PORT,
        getattr(args, "project", None),
        getattr(args, "pid", None),
        getattr(args, "timeout", None),
        LEGACY_PORTS,
    )


def request_base(args: argparse.Namespace) -> tuple[str, int, str]:
    host, port, source = endpoint(args)
    return f"http://{host}:{port}", port, source


def cmd_ping(args: argparse.Namespace) -> dict[str, Any]:
    """/ping —— 健康检查。Server 端 GET 也走同一 handler。"""
    base, port, source = request_base(args)
    return http_post(f"{base}/ping", payload={}, timeout=args.timeout, port=port, source=source)


def parse_target(target_object_id: str | None) -> dict[str, Any] | None:
    """把对象 ID 翻译成 {instanceID:xxx}，超出 Int32 时保留十进制字符串。"""
    if target_object_id is None:
        return None
    value = int(target_object_id)
    wire_value: int | str = value if -(2**31) <= value < 2**31 else target_object_id
    return {"instanceID": wire_value}


def parse_args_list(raw: list[str]) -> list[Any]:
    """把命令行 --args 列表里每项尝试 JSON 解析；失败的当字符串。"""
    out: list[Any] = []
    for item in raw or []:
        try:
            out.append(json.loads(item))
        except json.JSONDecodeError:
            out.append(item)
    return out


def cmd_invoke(args: argparse.Namespace) -> dict[str, Any]:
    """/invoke —— 单步反射调用。"""
    payload: dict[str, Any] = {
        "type": args.type,
        "member": args.member,
        "kind": args.kind,
    }
    if args.args:
        payload["args"] = parse_args_list(args.args)
    if args.arg_types:
        payload["argTypes"] = list(args.arg_types)
    if args.defer:
        payload["defer"] = True
    target = parse_target(args.target_object_id)
    if target is not None:
        payload["target"] = target
    base, port, source = request_base(args)
    return http_post(f"{base}/invoke", payload, timeout=args.timeout, port=port, source=source)


def cmd_invoke_chain(args: argparse.Namespace) -> dict[str, Any]:
    """/invoke 链式 steps —— 一次请求完成多步访问。

    --steps 接受形如 'member:kind' 或 'member:kind:arg1,arg2' 的字符串列表。
    """
    steps: list[dict[str, Any]] = []
    for raw in args.steps:
        parts = raw.split(":")
        if len(parts) < 2:
            raise SystemExit(f"steps 项格式错误，期望 'member:kind[:arg1,arg2]': {raw!r}")
        step: dict[str, Any] = {"member": parts[0], "kind": parts[1]}
        if len(parts) >= 3 and parts[2]:
            step["args"] = parse_args_list(parts[2].split(","))
        steps.append(step)

    payload: dict[str, Any] = {"type": args.type, "steps": steps}
    if args.defer:
        payload["defer"] = True
    target = parse_target(args.target_object_id)
    if target is not None:
        payload["target"] = target
    base, port, source = request_base(args)
    return http_post(f"{base}/invoke", payload, timeout=args.timeout, port=port, source=source)


def cmd_describe(args: argparse.Namespace) -> dict[str, Any]:
    """/describe —— 列出类型成员清单。"""
    base, port, source = request_base(args)
    return http_post(f"{base}/describe", payload={"type": args.type}, timeout=args.timeout, port=port, source=source)


def cmd_console(args: argparse.Namespace) -> dict[str, Any]:
    """/console —— 读 Console 真实日志条目（message/type/file/line/instanceID）。"""
    payload: dict[str, Any] = {"count": args.count, "filter": args.filter}
    if args.include_stack:
        payload["includeStack"] = True
    base, port, source = request_base(args)
    return http_post(f"{base}/console", payload, timeout=args.timeout, port=port, source=source)


def cmd_batch(args: argparse.Namespace) -> dict[str, Any]:
    """/batch —— 一次主线程跳执行多个 invoke 请求（读 JSON 数组，省略 --file 则读 stdin）。"""
    if args.file:
        with open(args.file, "r", encoding="utf-8") as f:
            requests = json.load(f)
    else:
        requests = json.load(sys.stdin)
    base, port, source = request_base(args)
    return http_post(f"{base}/batch", {"requests": requests}, timeout=args.timeout, port=port, source=source)


def cmd_recompile(args: argparse.Namespace) -> dict[str, Any]:
    """/recompile —— 触发脚本重编译。挂住直到完成（typically 30-60s）。"""
    base, port, source = request_base(args)
    return http_post(f"{base}/recompile", payload={}, timeout=args.timeout, port=port, source=source)


def cmd_eval(args: argparse.Namespace) -> dict[str, Any]:
    """/eval —— 轻量表达式求值（链式属性/方法访问；不支持 lambda/new/typeof）。请写类型全名。"""
    base, port, source = request_base(args)
    return http_post(f"{base}/eval", {"code": args.code}, timeout=args.timeout, port=port, source=source)


def build_parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(prog="client.py", description="EditorDebugMCP CLI client")
    p.add_argument("--host", default=DEFAULT_HOST, help="目标主机，默认 127.0.0.1")
    p.add_argument("--port", type=int, default=None, help="目标端口，默认走项目感知解析")
    p.add_argument("--project", help="Unity project root. Defaults to walking up from cwd.")
    p.add_argument("--pid", type=int, help="Unity Editor process id when multiple instances are open.")
    p.add_argument("--timeout", type=float, default=30.0, help="单次请求超时秒，默认 30")

    sub = p.add_subparsers(dest="cmd", required=True)

    sp_ping = sub.add_parser("ping", help="健康检查")
    sp_ping.set_defaults(func=cmd_ping)

    sp_invoke = sub.add_parser("invoke", help="反射调用单步")
    sp_invoke.add_argument("--type", required=True, help="目标类型全名（可带 ', AssemblyName'）")
    sp_invoke.add_argument("--member", required=True, help="成员名")
    sp_invoke.add_argument("--kind", default="get", choices=["get", "set", "call", "index"], help="操作类型")
    sp_invoke.add_argument("--args", nargs="*", help="实参列表（每项尝试 JSON 解析，失败按字符串）")
    sp_invoke.add_argument("--arg-types", nargs="*", help="参数类型列表，重载决议用")
    sp_invoke.add_argument("--target-instance-id", "--target-entity-id",
                           dest="target_object_id",
                           help="实例调用时的对象 ID；Unity 6.4+ 可传 UInt64 十进制字符串")
    sp_invoke.add_argument("--defer", action="store_true",
                           help="延迟到下一 editor tick 执行（响应先回）；EnterPlaymode/ExitPlaymode 等会触发 "
                                "domain reload 的调用必须用此开关，否则响应写回与 reload 互等")
    sp_invoke.set_defaults(func=cmd_invoke)

    sp_chain = sub.add_parser("invoke-chain", help="反射链式调用（多步）")
    sp_chain.add_argument("--type", required=True, help="起点类型全名")
    sp_chain.add_argument("--steps", nargs="+", required=True,
                          help="形如 'member:kind' 或 'member:kind:arg1,arg2' 的步骤列表")
    sp_chain.add_argument("--target-instance-id", "--target-entity-id",
                          dest="target_object_id",
                          help="起点对象 ID；Unity 6.4+ 可传 UInt64 十进制字符串")
    sp_chain.add_argument("--defer", action="store_true",
                          help="延迟到下一 editor tick 执行（响应先回）；会触发 domain reload 的链尾调用用此开关")
    sp_chain.set_defaults(func=cmd_invoke_chain)

    sp_desc = sub.add_parser("describe", help="列出类型成员清单")
    sp_desc.add_argument("--type", required=True, help="类型全名")
    sp_desc.set_defaults(func=cmd_describe)

    sp_console = sub.add_parser("console", help="读 Console 日志条目")
    sp_console.add_argument("--count", type=int, default=50, help="最多返回最近 N 条，默认 50")
    sp_console.add_argument("--filter", default="all", choices=["all", "warning", "error"],
                            help="all=全部 / warning=警告及以上 / error=仅错误")
    sp_console.add_argument("--include-stack", action="store_true",
                            help="尽力附带 stackTrace（无稳定字段时省略）")
    sp_console.set_defaults(func=cmd_console)

    sp_batch = sub.add_parser("batch", help="一次跳执行多个 invoke（读 JSON requests 数组）")
    sp_batch.add_argument("--file", help="含 invoke 请求数组的 JSON 文件；省略则读 stdin")
    sp_batch.set_defaults(func=cmd_batch)

    sp_rec = sub.add_parser("recompile", help="触发脚本重编译并等待完成")
    sp_rec.set_defaults(func=cmd_recompile)

    sp_eval = sub.add_parser("eval", help="表达式求值")
    sp_eval.add_argument("--code", required=True, help="C# 表达式字符串（链式属性/方法访问，类型写全名）")
    sp_eval.set_defaults(func=cmd_eval)

    return p


def main() -> int:
    parser = build_parser()
    args = parser.parse_args()
    try:
        result = args.func(args)
    except EndpointResolutionError as exc:
        result = {"ok": False, "error": {"type": exc.code, "message": str(exc), "context": exc.context}}
    json.dump(result, sys.stdout, ensure_ascii=False, indent=2)
    sys.stdout.write("\n")
    return 0 if result.get("ok") else 1


if __name__ == "__main__":
    sys.exit(main())
