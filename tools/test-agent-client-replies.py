"""The bundled clients report a reply that is not JSON as a JSON error, not as a traceback.

An Editor that starts a domain reload cuts pending requests off with an empty HTTP 200.
"""
from __future__ import annotations

import json
import subprocess
import sys
import threading
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SKILLS = ROOT / "Packages" / "com.sputnicyoji.u3d-dev-tools-ai" / "Agent~" / "skills"
COMMANDS = [
    ("test-runner-mcp", ["list-tests"]),
    ("test-runner-mcp", ["run-tests"]),
    ("unity-editor-debug-mcp", ["ping"]),
    ("unity-lua-device-debug", ["commands"]),
    ("unity-ui-observe", ["guide"]),
]


class EmptyOk(BaseHTTPRequestHandler):
    def do_GET(self) -> None:
        self.rfile.read(int(self.headers.get("Content-Length", "0")))
        self.send_response(200)
        self.send_header("Content-Length", "0")
        self.end_headers()

    do_POST = do_GET

    def log_message(self, *args) -> None:
        pass


def test_empty_reply_is_a_json_error() -> None:
    server = HTTPServer(("127.0.0.1", 0), EmptyOk)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    try:
        for skill, command in COMMANDS:
            result = subprocess.run(
                [sys.executable, "-B", str(SKILLS / skill / "client.py"), "--port", str(server.server_port), *command],
                capture_output=True, text=True, encoding="utf-8")
            assert result.returncode == 1 and "Traceback" not in result.stderr, (skill, command, result.stderr)
            assert "not JSON" in json.dumps(json.loads(result.stdout)), (skill, command, result.stdout)
    finally:
        server.shutdown()


if __name__ == "__main__":
    test_empty_reply_is_a_json_error()
    print("OK test_empty_reply_is_a_json_error")
