import importlib.util
import io
import json
import os
import sys
import tempfile
import threading
import time
import unittest
from contextlib import contextmanager, redirect_stdout
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any, Iterator
from unittest.mock import patch
from urllib.error import URLError


ROOT = Path(__file__).resolve().parents[1]
CLOSED_PORT = 1
RESOLVER_PATHS = [
    ROOT / "Packages/com.sputnicyoji.u3d-dev-tools-ai/Agent~/skills/test-runner-mcp/port_resolver.py",
    ROOT / "Packages/com.sputnicyoji.u3d-dev-tools-ai/Agent~/skills/unity-editor-debug-mcp/port_resolver.py",
    ROOT / "Packages/com.sputnicyoji.u3d-dev-tools-ai/Agent~/skills/unity-lua-device-debug/port_resolver.py",
    ROOT / "Packages/com.sputnicyoji.u3d-dev-tools-ai/Agent~/skills/unity-ui-observe/port_resolver.py",
]


def load_resolver(path: Path, index: int = 0) -> Any:
    spec = importlib.util.spec_from_file_location(f"agent_port_resolver_{index}", path)
    module = importlib.util.module_from_spec(spec)
    assert spec.loader is not None
    spec.loader.exec_module(module)
    return module


class _PingHandler(BaseHTTPRequestHandler):
    service_id = ""
    delay = 0.0
    project_root = ""
    process_id = 0
    envelope = None

    def _send(self) -> None:
        if self.delay > 0:
            time.sleep(self.delay)
        payload = {"serviceId": self.service_id, "projectRoot": self.project_root, "processId": self.process_id}
        body = json.dumps({"ok": True, self.envelope: payload} if self.envelope else {"ok": True, **payload}).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        try:
            self.wfile.write(body)
        except (BrokenPipeError, ConnectionAbortedError, ConnectionResetError):
            return

    def do_GET(self) -> None:
        if self.path != "/ping":
            self.send_error(404)
            return
        self._send()

    def do_POST(self) -> None:
        if self.path != "/ping":
            self.send_error(404)
            return
        length = int(self.headers.get("Content-Length") or 0)
        if length:
            self.rfile.read(length)
        self._send()

    def log_message(self, format: str, *args: Any) -> None:
        return


class _Server(ThreadingHTTPServer):
    allow_reuse_address = True


@contextmanager
def ping_server(service_id: str, delay: float = 0.0, *, project_root: str = "", process_id: int = 0, envelope: str | None = None) -> Iterator[int]:
    handler = type("Handler", (_PingHandler,), {"service_id": service_id, "delay": delay, "project_root": project_root, "process_id": process_id, "envelope": envelope})
    server = _Server(("127.0.0.1", 0), handler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    try:
        yield server.server_address[1]
    finally:
        server.shutdown()
        server.server_close()
        thread.join(timeout=2)


def write_json(path: Path, payload: Any) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(payload), encoding="utf-8")


def make_project(root: Path) -> Path:
    (root / "ProjectSettings").mkdir(parents=True, exist_ok=True)
    (root / "ProjectSettings" / "ProjectVersion.txt").write_text("m_EditorVersion: 2022.3.62f2c1", encoding="utf-8")
    return root


def registry_path(local_appdata: Path) -> Path:
    return local_appdata / "Yoji" / "U3D-Dev-Tools-AI" / "instances.json"


class PortResolverTests(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.project = make_project(self.root / "Project")
        self.local_appdata = self.root / "LocalAppData"
        # LOCALAPPDATA is read on Windows, XDG_DATA_HOME and the home folder elsewhere; all point at the temp dir so no test reads the real registry.
        self.env = patch.dict(os.environ, {"LOCALAPPDATA": str(self.local_appdata), "XDG_DATA_HOME": str(self.local_appdata)})
        self.env.start()
        self.addCleanup(self.env.stop)
        self.resolver = load_resolver(RESOLVER_PATHS[0])
        home = patch.object(self.resolver.Path, "home", return_value=self.root / "home")
        home.start()
        self.addCleanup(home.stop)

    def _resolve(
        self,
        *,
        port: int | None = None,
        explicit_port: int | None = None,
        project: str | None = None,
        pid: int | None = None,
        timeout: float = 1.0,
        default_port: int = 21890,
        legacy_ports: tuple[int, ...] | None = None,
    ) -> tuple[str, int, str]:
        return self.resolver.resolve_endpoint(
            "test-runner-mcp",
            "127.0.0.1",
            port,
            default_port,
            project,
            pid,
            timeout,
            legacy_ports,
            explicit_port=explicit_port,
        )

    def test_global_registry_folder_matches_mono_local_application_data(self) -> None:
        home = self.root / "home"
        cases = [
            ("win32", {"LOCALAPPDATA": "C:/LocalAppData", "XDG_DATA_HOME": "/xdg"}, Path("C:/LocalAppData")),
            ("win32", {"LOCALAPPDATA": "", "XDG_DATA_HOME": "/xdg"}, home / "AppData" / "Local"),
            ("darwin", {"LOCALAPPDATA": "C:/LocalAppData", "XDG_DATA_HOME": "/xdg"}, Path("/xdg")),
            ("darwin", {"LOCALAPPDATA": "C:/LocalAppData", "XDG_DATA_HOME": ""}, home / ".local" / "share"),
            ("linux", {"LOCALAPPDATA": "", "XDG_DATA_HOME": "/xdg"}, Path("/xdg")),
            ("linux", {"LOCALAPPDATA": "", "XDG_DATA_HOME": ""}, home / ".local" / "share"),
        ]
        for platform, env, expected in cases:
            with self.subTest(platform=platform, env=env):
                with patch.object(self.resolver.sys, "platform", platform), patch.dict(os.environ, env), patch.object(self.resolver.Path, "home", return_value=home):
                    self.assertEqual(expected, self.resolver._global_registry_dirs()[0])
        with patch.object(self.resolver.sys, "platform", "darwin"), patch.object(self.resolver.Path, "home", return_value=home):
            os.environ.pop("XDG_DATA_HOME", None)
            self.assertEqual(home / ".local" / "share", self.resolver._global_registry_dirs()[0])

    def test_all_resolver_copies_are_byte_identical(self) -> None:
        first = RESOLVER_PATHS[0].read_bytes()
        for path in RESOLVER_PATHS[1:]:
            self.assertEqual(first, path.read_bytes(), str(path))

    def test_all_resolver_copies_import(self) -> None:
        for index, path in enumerate(RESOLVER_PATHS):
            with self.subTest(path=path):
                module = load_resolver(path, index)
                self.assertTrue(hasattr(module, "resolve_endpoint"))
                self.assertTrue(hasattr(module, "EndpointResolutionError"))

    def test_project_ports_json_resolves_single_instance(self) -> None:
        with ping_server("test-runner-mcp", project_root=str(self.project), process_id=101) as port:
            write_json(
                self.project / ".u3d-ai-linker" / "ports.json",
                {"instances": [{"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port, "processId": 101, "projectRoot": str(self.project), "instanceId": "a"}]},
            )

            host, resolved_port, source = self._resolve(project=str(self.project))

            self.assertEqual(host, "127.0.0.1")
            self.assertEqual(resolved_port, port)
            self.assertEqual(source, "project-registry")

    def test_multiple_matching_records_require_pid(self) -> None:
        with ping_server("test-runner-mcp", project_root=str(self.project), process_id=101) as port1, ping_server("test-runner-mcp", project_root=str(self.project), process_id=202) as port2:
            write_json(
                self.project / ".u3d-ai-linker" / "ports.json",
                {"instances": [
                    {"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port1, "processId": 101, "projectRoot": str(self.project), "instanceId": "a"},
                    {"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port2, "processId": 202, "projectRoot": str(self.project), "instanceId": "b"},
                ]},
            )

            with self.assertRaises(self.resolver.EndpointResolutionError) as ctx:
                self._resolve(project=str(self.project))

            self.assertEqual(ctx.exception.code, "AMBIGUOUS_ENDPOINT")
            text = str(ctx.exception)
            self.assertIn("ambiguous test-runner-mcp instances", text)
            self.assertIn("pid=101", text)
            self.assertIn("pid=202", text)
            self.assertEqual(2, len(ctx.exception.context["candidates"]))

    def test_ambiguous_endpoint_cli_emits_structured_json_error(self) -> None:
        client_path = ROOT / "Packages/com.sputnicyoji.u3d-dev-tools-ai/Agent~/skills/test-runner-mcp/client.py"
        spec = importlib.util.spec_from_file_location("review_tr_client", client_path)
        client = importlib.util.module_from_spec(spec)
        with patch.dict(sys.modules, {"port_resolver": self.resolver}):
            spec.loader.exec_module(client)
        with ping_server("test-runner-mcp", project_root=str(self.project), process_id=101) as port1, ping_server("test-runner-mcp", project_root=str(self.project), process_id=202) as port2:
            write_json(
                self.project / ".u3d-ai-linker" / "ports.json",
                {"instances": [
                    {"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port1, "processId": 101, "projectRoot": str(self.project), "instanceId": "a"},
                    {"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port2, "processId": 202, "projectRoot": str(self.project), "instanceId": "b"},
                ]},
            )
            output = io.StringIO()
            with patch.object(sys, "argv", ["client.py", "--project", str(self.project), "ping"]), redirect_stdout(output):
                status = client.main()
        self.assertEqual(1, status)
        payload = json.loads(output.getvalue())
        self.assertEqual(0, payload["httpStatus"])
        self.assertEqual("AMBIGUOUS_ENDPOINT", payload["body"]["error"]["code"])
        self.assertEqual(2, len(payload["body"]["error"]["context"]["candidates"]))

    def test_posix_global_registry_dirs_follow_xdg_and_apple_locations(self) -> None:
        xdg_dir = self.root / "xdg"
        fake_home = self.root / "home"
        app_support = fake_home / "Library" / "Application Support"
        write_json(
            registry_path(app_support),
            {"instances": [{"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": 21955, "processId": 505, "projectRoot": str(self.project), "instanceId": "mac"}]},
        )
        with ping_server("test-runner-mcp", project_root=str(self.project), process_id=505) as port:
            write_json(
                registry_path(app_support),
                {"instances": [{"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port, "processId": 505, "projectRoot": str(self.project), "instanceId": "mac"}]},
            )
            with patch.object(self.resolver.sys, "platform", "darwin"), patch.object(self.resolver.Path, "home", return_value=fake_home), patch.dict(os.environ, {"XDG_DATA_HOME": str(xdg_dir)}):
                dirs = self.resolver._global_registry_dirs()
                self.assertEqual(dirs[0], xdg_dir)
                self.assertEqual(dirs[1], fake_home / ".local" / "share")
                self.assertEqual(dirs[2], app_support)
                host, resolved_port, source = self._resolve(project=str(self.project))
        self.assertEqual(("127.0.0.1", port, "global-registry"), (host, resolved_port, source))

        local_share = fake_home / ".local" / "share"
        with ping_server("test-runner-mcp", project_root=str(self.project), process_id=606) as port:
            write_json(
                registry_path(local_share),
                {"instances": [{"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port, "processId": 606, "projectRoot": str(self.project), "instanceId": "lin"}]},
            )
            with patch.object(self.resolver.sys, "platform", "linux"), patch.object(self.resolver.Path, "home", return_value=fake_home), patch.dict(os.environ, {}, clear=False):
                os.environ.pop("XDG_DATA_HOME", None)
                dirs = self.resolver._global_registry_dirs()
                self.assertEqual(dirs, [local_share])
                host, resolved_port, source = self._resolve(project=str(self.project))
        self.assertEqual(("127.0.0.1", port, "global-registry"), (host, resolved_port, source))

    def test_unique_direct_child_unity_project_is_inferred_when_upward_misses(self) -> None:
        workspace = self.root / "repo"
        child = make_project(workspace / "client")
        make_project(workspace / ".hidden-fixture")
        with ping_server("test-runner-mcp", project_root=str(child), process_id=707) as port:
            write_json(
                child / ".u3d-ai-linker" / "ports.json",
                {"instances": [{"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port, "processId": 707, "projectRoot": str(child), "instanceId": "child"}]},
            )
            with patch.object(self.resolver.Path, "cwd", return_value=workspace):
                host, resolved_port, source = self._resolve()
        self.assertEqual(("127.0.0.1", port, "project-registry"), (host, resolved_port, source))

    def test_multiple_direct_child_unity_projects_raise_ambiguous_project_root(self) -> None:
        workspace = self.root / "multi_repo"
        child_a = make_project(workspace / "client_a")
        child_b = make_project(workspace / "client_b")
        with patch.object(self.resolver.Path, "cwd", return_value=workspace):
            with self.assertRaises(self.resolver.EndpointResolutionError) as ctx:
                self._resolve()
        self.assertEqual(ctx.exception.code, "AMBIGUOUS_PROJECT_ROOT")
        self.assertEqual(ctx.exception.context["candidates"], [str(child_a.resolve()), str(child_b.resolve())])

    def test_pid_disambiguates(self) -> None:
        with ping_server("test-runner-mcp", project_root=str(self.project), process_id=101) as port1, ping_server("test-runner-mcp", project_root=str(self.project), process_id=202) as port2:
            write_json(
                self.project / ".u3d-ai-linker" / "ports.json",
                {"instances": [
                    {"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port1, "processId": 101, "projectRoot": str(self.project), "instanceId": "a"},
                    {"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port2, "processId": 202, "projectRoot": str(self.project), "instanceId": "b"},
                ]},
            )

            host, resolved_port, source = self._resolve(project=str(self.project), pid=202)

            self.assertEqual(host, "127.0.0.1")
            self.assertEqual(resolved_port, port2)
            self.assertEqual(source, "project-registry")

    def test_duplicate_instance_rows_same_pid_port_resolve_without_ambiguity(self) -> None:
        # domain reload / 崩溃残留会给同一 pid+port 留多个 instanceId 行; 它们指向同一监听器, 不应报 ambiguous.
        with ping_server("test-runner-mcp", project_root=str(self.project), process_id=101) as port:
            write_json(
                self.project / ".u3d-ai-linker" / "ports.json",
                {"instances": [
                    {"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port, "processId": 101, "projectRoot": str(self.project), "instanceId": "old"},
                    {"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port, "processId": 101, "projectRoot": str(self.project), "instanceId": "new"},
                ]},
            )

            host, resolved_port, source = self._resolve(project=str(self.project))

            self.assertEqual(host, "127.0.0.1")
            self.assertEqual(resolved_port, port)
            self.assertEqual(source, "project-registry")

    def test_scoped_malformed_registry_does_not_return_an_unverified_port(self) -> None:
        ports = self.project / ".u3d-ai-linker" / "ports.json"
        ports.parent.mkdir(parents=True, exist_ok=True)
        ports.write_text("{broken", encoding="utf-8")
        default_port = CLOSED_PORT

        with patch.object(self.resolver.urllib.request, "urlopen", side_effect=URLError(ConnectionRefusedError("refused"))):
            with self.assertRaises(self.resolver.EndpointResolutionError) as ctx:
                self._resolve(project=str(self.project), default_port=default_port, legacy_ports=(default_port,))
        self.assertEqual(ctx.exception.code, "ENDPOINT_NOT_FOUND")

    def test_stale_registry_candidate_is_skipped_then_legacy_healthy(self) -> None:
        with ping_server("other-service") as stale_port, ping_server("test-runner-mcp", project_root=str(self.project), process_id=333) as legacy_port:
            write_json(
                registry_path(self.local_appdata),
                {"instances": [{"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": stale_port, "processId": 333, "projectRoot": str(self.project), "instanceId": "stale"}]},
            )
            host, resolved_port, source = self._resolve(project=str(self.project), default_port=stale_port, legacy_ports=(stale_port, legacy_port))
            self.assertEqual(host, "127.0.0.1")
            self.assertEqual(resolved_port, legacy_port)
            self.assertEqual(source, "legacy-healthy")

    def test_scoped_registry_connection_failure_does_not_return_an_unverified_port(self) -> None:
        default_port = CLOSED_PORT
        write_json(
            registry_path(self.local_appdata),
            {"instances": [{"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": 22001, "processId": 444, "projectRoot": str(self.project), "instanceId": "dead"}]},
        )
        with patch.object(self.resolver.urllib.request, "urlopen", side_effect=URLError("boom")):
            with self.assertRaises(self.resolver.EndpointResolutionError) as ctx:
                self._resolve(project=str(self.project), default_port=default_port, legacy_ports=(default_port,))
            self.assertEqual(ctx.exception.code, "ENDPOINT_NOT_FOUND")

    def test_legacy_ping_identity_must_match_project_and_pid(self) -> None:
        for project_root, process_id in [(str(self.root / "OtherProject"), 111), (str(self.project), 222), ("", 0)]:
            with self.subTest(project_root=project_root, process_id=process_id):
                with ping_server("test-runner-mcp", project_root=project_root, process_id=process_id) as port:
                    with self.assertRaises(self.resolver.EndpointResolutionError) as ctx:
                        self._resolve(project=str(self.project), pid=111, default_port=port, legacy_ports=(port,))
                self.assertEqual(ctx.exception.code, "ENDPOINT_IDENTITY_MISMATCH")

    def test_legacy_accepts_matching_identity_in_each_ping_envelope(self) -> None:
        for envelope in (None, "result", "body"):
            with self.subTest(envelope=envelope):
                with ping_server("test-runner-mcp", project_root=str(self.project), process_id=111, envelope=envelope) as port:
                    self.assertEqual(("127.0.0.1", port, "legacy-healthy"), self._resolve(project=str(self.project), pid=111, default_port=port, legacy_ports=(port,)))

    def test_pid_only_legacy_resolution_rejects_a_different_process(self) -> None:
        with ping_server("test-runner-mcp", process_id=222) as port:
            with self.assertRaises(self.resolver.EndpointResolutionError) as ctx:
                self._resolve(pid=111, default_port=port, legacy_ports=(port,))
        self.assertEqual(ctx.exception.code, "ENDPOINT_IDENTITY_MISMATCH")

    def test_implicit_project_scope_is_not_lost_during_legacy_fallback(self) -> None:
        with ping_server("test-runner-mcp", project_root=str(self.root / "OtherProject")) as port:
            with patch.object(self.resolver.Path, "cwd", return_value=self.project):
                with self.assertRaises(self.resolver.EndpointResolutionError) as ctx:
                    self._resolve(default_port=port, legacy_ports=(port,))
        self.assertEqual(ctx.exception.code, "ENDPOINT_IDENTITY_MISMATCH")

    def test_stale_registry_identity_cannot_override_the_ping_identity(self) -> None:
        with ping_server("test-runner-mcp", project_root=str(self.root / "OtherProject"), process_id=222) as port:
            write_json(self.project / ".u3d-ai-linker" / "ports.json", {"instances": [{"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": port, "processId": 111, "projectRoot": str(self.project), "instanceId": "stale"}]})
            with self.assertRaises(self.resolver.EndpointResolutionError) as ctx:
                self._resolve(project=str(self.project), pid=111, default_port=port, legacy_ports=(port,))
        self.assertEqual(ctx.exception.code, "ENDPOINT_IDENTITY_MISMATCH")

    def test_ui_act_refuses_wrong_identity_before_sending_the_action(self) -> None:
        path = ROOT / "Packages/com.sputnicyoji.u3d-dev-tools-ai/Agent~/skills/unity-ui-observe/client.py"
        spec = importlib.util.spec_from_file_location("review_ui_client", path)
        client = importlib.util.module_from_spec(spec)
        with patch.dict(sys.modules, {"port_resolver": self.resolver}):
            spec.loader.exec_module(client)
        with ping_server("unity-editor-debug-mcp", project_root=str(self.root / "OtherProject"), process_id=222) as port:
            with patch.object(client, "LEGACY_PORTS", (port,)), patch.object(sys, "argv", ["client.py", "--project", str(self.project), "--pid", "111", "act", "--id", "Canvas/Submit"]):
                output = io.StringIO()
                with patch.object(client.urllib.request, "urlopen", wraps=client.urllib.request.urlopen) as requests, redirect_stdout(output):
                    status = client.main()
        self.assertEqual(1, status)
        self.assertEqual("ENDPOINT_IDENTITY_MISMATCH", json.loads(output.getvalue())["error"]["type"])
        self.assertFalse(any(call.args[0].full_url.endswith("/ui/act") for call in requests.call_args_list))

    def test_e2e_scripts_report_identity_errors_without_running_cases(self) -> None:
        for skill in ("test-runner-mcp", "unity-editor-debug-mcp"):
            with self.subTest(skill=skill):
                path = ROOT / "Packages/com.sputnicyoji.u3d-dev-tools-ai/Agent~/skills" / skill / "references/run-e2e.py"
                spec = importlib.util.spec_from_file_location("review_e2e", path)
                e2e = importlib.util.module_from_spec(spec)
                with patch.dict(sys.modules, {"port_resolver": self.resolver, spec.name: e2e}), patch.object(sys, "path", sys.path.copy()):
                    spec.loader.exec_module(e2e)
                    with ping_server(e2e.SERVICE_ID, project_root=str(self.root / "OtherProject"), process_id=222) as port:
                        with patch.object(e2e, "LEGACY_PORTS", (port,)), redirect_stdout(io.StringIO()) as output:
                            try:
                                status = e2e.main(["run-e2e.py", "--project", str(self.project), "--pid", "111"])
                            except self.resolver.EndpointResolutionError as exc:
                                self.fail("endpoint error escaped the e2e entry point: " + exc.code)
                self.assertEqual(2, status)
                self.assertIn("ENDPOINT_IDENTITY_MISMATCH", output.getvalue())

    def test_explicit_port_wins_without_ping(self) -> None:
        write_json(
            self.project / ".u3d-ai-linker" / "ports.json",
            {"instances": [{"serviceId": "test-runner-mcp", "host": "127.0.0.1", "port": 21900, "processId": 111, "projectRoot": str(self.project), "instanceId": "a"}]},
        )

        with patch.object(self.resolver.urllib.request, "urlopen", side_effect=AssertionError("should not ping")):
            host, resolved_port, source = self._resolve(port=29999, project=str(self.project), pid=111)

        self.assertEqual(host, "127.0.0.1")
        self.assertEqual(resolved_port, 29999)
        self.assertEqual(source, "explicit")

    def test_keyword_explicit_port_wins_without_ping(self) -> None:
        with patch.object(self.resolver.urllib.request, "urlopen", side_effect=AssertionError("should not ping")):
            host, resolved_port, source = self._resolve(explicit_port=29998, project=str(self.project))

        self.assertEqual(host, "127.0.0.1")
        self.assertEqual(resolved_port, 29998)
        self.assertEqual(source, "explicit")

    def test_keyword_explicit_port_does_not_require_default_port(self) -> None:
        with patch.object(self.resolver.urllib.request, "urlopen", side_effect=AssertionError("should not ping")):
            host, resolved_port, source = self.resolver.resolve_endpoint(
                "test-runner-mcp",
                "127.0.0.1",
                explicit_port=29997,
            )

        self.assertEqual(host, "127.0.0.1")
        self.assertEqual(resolved_port, 29997)
        self.assertEqual(source, "explicit")

    def test_port_and_keyword_explicit_port_must_match(self) -> None:
        with self.assertRaises(ValueError):
            self._resolve(port=29999, explicit_port=29998)

    def test_legacy_timeout_candidate_is_skipped_then_healthy_found(self) -> None:
        with ping_server("test-runner-mcp", delay=0.25) as slow_port, ping_server("test-runner-mcp") as healthy_port:
            host, resolved_port, source = self._resolve(
                default_port=slow_port,
                legacy_ports=(slow_port, healthy_port),
                timeout=0.01,
            )

        self.assertEqual(host, "127.0.0.1")
        self.assertEqual(resolved_port, healthy_port)
        self.assertEqual(source, "legacy-healthy")

    def test_legacy_scan_finds_healthy_non_default_candidate(self) -> None:
        with ping_server("other-service") as default_port, ping_server("test-runner-mcp") as legacy_port:
            host, resolved_port, source = self._resolve(default_port=default_port, legacy_ports=(default_port, legacy_port))

        self.assertEqual(host, "127.0.0.1")
        self.assertEqual(resolved_port, legacy_port)
        self.assertEqual(source, "legacy-healthy")

    def test_legacy_scan_multiple_healthy_uses_list_order(self) -> None:
        with ping_server("other-service") as default_port, ping_server("test-runner-mcp") as first, ping_server("test-runner-mcp") as second:
            host, resolved_port, source = self._resolve(default_port=default_port, legacy_ports=(default_port, first, second))

        self.assertEqual(host, "127.0.0.1")
        self.assertEqual(resolved_port, first)
        self.assertEqual(source, "legacy-healthy")

    def test_legacy_scan_respects_provided_ports_without_default_insertion(self) -> None:
        seen = []

        def fake_probe(service_id: str, host: str, port: int, timeout: float | None, **scope: Any) -> dict[str, Any]:
            seen.append(port)
            if port == 45678:
                return {"status": "healthy"}
            return {"status": "connection_failed"}

        with patch.object(self.resolver, "_probe_candidate", side_effect=fake_probe):
            host, resolved_port, source = self._resolve(default_port=12345, legacy_ports=(45678,))

        self.assertEqual(host, "127.0.0.1")
        self.assertEqual(resolved_port, 45678)
        self.assertEqual(source, "legacy-healthy")
        self.assertEqual(seen, [45678])

    def test_legacy_scan_rejects_service_mismatch(self) -> None:
        with ping_server("other-service") as legacy_port:
            with self.assertRaises(self.resolver.EndpointResolutionError) as ctx:
                self._resolve(default_port=legacy_port, legacy_ports=(legacy_port,))

        self.assertEqual(ctx.exception.code, "SERVICE_MISMATCH")

    def test_timeout_candidate_raises_structured_error(self) -> None:
        with ping_server("test-runner-mcp", delay=0.25) as slow_port:
            with self.assertRaises(self.resolver.EndpointResolutionError) as ctx:
                self._resolve(default_port=slow_port, legacy_ports=(slow_port,), timeout=0.01)

        self.assertEqual(ctx.exception.code, "ENDPOINT_TIMEOUT")
        self.assertIn("candidates", ctx.exception.context)


if __name__ == "__main__":
    unittest.main(verbosity=2)
