"""Stdio transport and desktop-proxy tests: forwarded calls are never re-run, and bad input never kills the loop."""
from __future__ import annotations

import io
import json
import os
import socket
import threading
import time
import unittest
from pathlib import Path
from typing import Any, List

from _support import IsolatedConfigTestCase, ks, unused_local_port


def run_stdio(lines: List[Any], store: "ks.KeySightStore") -> List[dict]:
    """Feeds raw lines (dicts are JSON-encoded) to serve_stdio and returns the decoded output lines."""
    raw = "".join((x if isinstance(x, str) else json.dumps(x)) + "\n" for x in lines)
    out = io.StringIO()
    rc = ks.serve_stdio(io.StringIO(raw), out, store)
    assert rc == 0
    return [json.loads(x) for x in out.getvalue().splitlines() if x.strip()]


class StdioInputTests(IsolatedConfigTestCase):
    """No desktop app is reachable here (closed port), so the standalone engine answers every line."""

    def test_array_request_gets_error_and_loop_continues(self) -> None:
        out = run_stdio([[{"jsonrpc": "2.0", "id": 1, "method": "ping"}], {"jsonrpc": "2.0", "id": 2, "method": "ping"}], self.store)
        self.assertEqual(len(out), 2)
        self.assertEqual(out[0]["error"]["code"], -32600)
        self.assertEqual(out[1], {"jsonrpc": "2.0", "id": 2, "result": {}})

    def test_non_numeric_limit_gets_error_and_loop_continues(self) -> None:
        bad = {"jsonrpc": "2.0", "id": 3, "method": "tools/call",
               "params": {"name": "keysight_search_shortcuts", "arguments": {"limit": "abc"}}}
        out = run_stdio([bad, {"jsonrpc": "2.0", "id": 4, "method": "ping"}], self.store)
        self.assertEqual([o["id"] for o in out], [3, 4])
        self.assertEqual(out[0]["error"]["code"], -32602)
        self.assertEqual(out[1]["result"], {})

    def test_array_arguments_get_error_and_loop_continues(self) -> None:
        bad = {"jsonrpc": "2.0", "id": 5, "method": "tools/call", "params": {"name": "keysight_status", "arguments": []}}
        out = run_stdio([bad, {"jsonrpc": "2.0", "id": 6, "method": "ping"}], self.store)
        self.assertEqual(out[0]["error"]["code"], -32602)
        self.assertEqual(out[1]["result"], {})

    def test_garbage_and_scalars_get_errors(self) -> None:
        out = run_stdio(["{not json", "42", "null", '"ping"', {"jsonrpc": "2.0", "id": 9, "method": "ping"}], self.store)
        self.assertEqual([o.get("error", {}).get("code") for o in out[:4]], [-32700, -32600, -32600, -32600])
        self.assertEqual(out[4]["result"], {})

    def test_blank_lines_and_notifications_produce_no_output(self) -> None:
        out = run_stdio(["", "   ", {"jsonrpc": "2.0", "method": "notifications/initialized"}], self.store)
        self.assertEqual(out, [])


class DesktopProxyTests(IsolatedConfigTestCase):
    def setUp(self) -> None:
        super().setUp()
        self.srv = ks.make_http_server("127.0.0.1", 0, self.engine)
        threading.Thread(target=self.srv.serve_forever, daemon=True).start()

        def stop() -> None:
            self.srv.shutdown()
            self.srv.server_close()

        self.addCleanup(stop)
        self.store.load_or_create_local_token()
        os.environ["KEYSIGHT_MCP_PORT"] = str(self.engine.port)

    def test_proxy_authenticates_with_local_token(self) -> None:
        prox = ks.proxy_to_desktop_mcp(json.dumps({"jsonrpc": "2.0", "id": 103, "method": "ping"}), timeout=5.0, store=self.store)
        self.assertIsNotNone(prox)
        self.assertEqual(prox[0], 200)
        self.assertEqual(json.loads(prox[1]).get("result"), {})

    def test_proxy_falls_back_when_token_not_accepted(self) -> None:
        other = ks.KeySightStore(self.tmpdir / "other-user")  # separate config dir -> different token
        prox = ks.proxy_to_desktop_mcp(json.dumps({"jsonrpc": "2.0", "id": 104, "method": "ping"}), timeout=5.0, store=other)
        self.assertIsNone(prox)

    def test_proxy_passes_desktop_errors_through(self) -> None:
        prox = ks.proxy_to_desktop_mcp("[1,2]", timeout=5.0, store=self.store)
        self.assertEqual(prox[0], 400)
        self.assertEqual(json.loads(prox[1])["error"]["code"], -32600)


class StalledDesktopTests(IsolatedConfigTestCase):
    """A listener that accepts the request but never answers."""

    def setUp(self) -> None:
        super().setUp()
        self.stall = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        self.stall.bind(("127.0.0.1", 0))
        self.stall.listen(4)
        self.addCleanup(self.stall.close)
        os.environ["KEYSIGHT_MCP_PORT"] = str(self.stall.getsockname()[1])
        os.environ["KEYSIGHT_MCP_LIVE_TIMEOUT"] = "1"

    def test_proxy_raises_instead_of_falling_back(self) -> None:
        with self.assertRaises(ks.LiveCallError):
            ks.proxy_to_desktop_mcp(json.dumps({"jsonrpc": "2.0", "id": 105, "method": "ping"}), timeout=0.4, store=self.store)

    def test_stdio_answers_error_and_does_not_rerun_locally(self) -> None:
        stall_store = ks.KeySightStore(self.tmpdir / "stall-user")
        write_call = {"jsonrpc": "2.0", "id": 106, "method": "tools/call", "params": {
            "name": "keysight_custom_shortcuts", "arguments": {
                "action": "upsert", "id": "stall.probe", "title": "Stall Probe", "tokens": ["Ctrl", "Alt", "9"]}}}
        out = run_stdio([write_call, {"jsonrpc": "2.0", "method": "notifications/initialized"}], stall_store)
        self.assertEqual(len(out), 1)
        self.assertEqual(out[0].get("id"), 106)
        self.assertEqual(out[0].get("error", {}).get("code"), -32000)
        self.assertFalse(stall_store.custom_shortcuts_path.exists())


class NoDesktopTests(IsolatedConfigTestCase):
    def test_connect_failure_falls_back_quickly(self) -> None:
        os.environ["KEYSIGHT_MCP_PORT"] = str(unused_local_port())
        t0 = time.monotonic()
        prox = ks.proxy_to_desktop_mcp(json.dumps({"jsonrpc": "2.0", "id": 107, "method": "ping"}), store=self.store)
        out = run_stdio([{"jsonrpc": "2.0", "id": 108, "method": "ping"}], ks.KeySightStore(Path(self.tmpdir) / "stall-user"))
        self.assertIsNone(prox)
        self.assertEqual(out[0].get("result"), {})
        self.assertLess(time.monotonic() - t0, 5.0)

    def test_live_error_response_shape(self) -> None:
        err = ks.live_error_response(json.dumps({"jsonrpc": "2.0", "id": 5, "method": "ping"}), RuntimeError("boom"))
        self.assertEqual(err, {"jsonrpc": "2.0", "id": 5, "error": {"code": -32000, "message": "boom"}})
        self.assertIsNone(ks.live_error_response(json.dumps({"jsonrpc": "2.0", "method": "notifications/x"}), RuntimeError("x")))
        self.assertIsNone(ks.live_error_response("[1]", RuntimeError("x"))["id"])


if __name__ == "__main__":
    unittest.main()
