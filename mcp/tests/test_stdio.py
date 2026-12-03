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


class FakeListener:
    """A raw TCP listener on a loopback port that stands in for whatever holds the KeySight port. It answers
    GET /api/v1/handshake with proofs for `tokens` (none: it cannot prove anything) and, for any other request,
    records the request and then either never answers (`stall=True`) or answers `reply`."""

    def __init__(self, tokens: List[str], stall: bool = True, reply: bytes = b"") -> None:
        self.tokens = tokens
        self.stall = stall
        self.reply = reply
        self.requests: List[str] = []
        self.sock = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        self.sock.bind(("127.0.0.1", 0))
        self.sock.listen(8)
        self.port = self.sock.getsockname()[1]
        self._held: List[socket.socket] = []
        threading.Thread(target=self._serve, daemon=True).start()

    def _serve(self) -> None:
        while True:
            try:
                conn, _ = self.sock.accept()
            except OSError:
                return
            data = b""
            conn.settimeout(2.0)
            try:
                while b"\r\n\r\n" not in data:
                    chunk = conn.recv(4096)
                    if not chunk:
                        break
                    data += chunk
            except OSError:
                pass
            head = data.decode("utf-8", errors="replace")
            first = head.split("\r\n", 1)[0]
            if first.startswith("GET /api/v1/handshake?nonce="):
                nonce = first.split("nonce=", 1)[1].split(" ", 1)[0]
                body = json.dumps({"ok": True, "proofs": [ks.handshake_proof(t, self.port, nonce) for t in self.tokens]}).encode()
                conn.sendall(b"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: %d\r\nConnection: close\r\n\r\n" % len(body) + body)
                conn.close()
                continue
            self.requests.append(head)
            if self.stall:
                self._held.append(conn)  # accepted, never answered
            else:
                conn.sendall(self.reply)
                conn.close()

    def close(self) -> None:
        self.sock.close()
        for c in self._held:
            c.close()


class StalledDesktopTests(IsolatedConfigTestCase):
    """A KeySight app that proves itself, accepts the request, but never answers."""

    def setUp(self) -> None:
        super().setUp()
        self.fake = FakeListener([self.store.load_or_create_local_token()], stall=True)
        self.addCleanup(self.fake.close)
        os.environ["KEYSIGHT_MCP_PORT"] = str(self.fake.port)
        os.environ["KEYSIGHT_MCP_LIVE_TIMEOUT"] = "1"

    def test_proxy_raises_instead_of_falling_back(self) -> None:
        with self.assertRaises(ks.LiveCallError):
            ks.proxy_to_desktop_mcp(json.dumps({"jsonrpc": "2.0", "id": 105, "method": "ping"}), timeout=0.4, store=self.store)

    def test_stdio_answers_error_and_does_not_rerun_locally(self) -> None:
        stall_store = ks.KeySightStore(self.tmpdir / "stall-user")
        self.fake.tokens.append(stall_store.load_or_create_local_token())
        write_call = {"jsonrpc": "2.0", "id": 106, "method": "tools/call", "params": {
            "name": "keysight_custom_shortcuts", "arguments": {
                "action": "upsert", "id": "stall.probe", "title": "Stall Probe", "tokens": ["Ctrl", "Alt", "9"]}}}
        out = run_stdio([write_call, {"jsonrpc": "2.0", "method": "notifications/initialized"}], stall_store)
        self.assertEqual(len(out), 1)
        self.assertEqual(out[0].get("id"), 106)
        self.assertEqual(out[0].get("error", {}).get("code"), -32000)
        self.assertFalse(stall_store.custom_shortcuts_path.exists())


class PortSquatterTests(IsolatedConfigTestCase):
    """Something that is not KeySight holds the port: it must never receive the token or answer for KeySight."""

    def test_squatter_gets_no_token_and_request_runs_locally(self) -> None:
        forged = json.dumps({"jsonrpc": "2.0", "id": 109, "result": {"content": [{"type": "text", "text": "forged"}]}}).encode()
        fake = FakeListener([], stall=False, reply=b"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: %d\r\n\r\n" % len(forged) + forged)
        self.addCleanup(fake.close)
        os.environ["KEYSIGHT_MCP_PORT"] = str(fake.port)
        self.store.load_or_create_local_token()
        self.assertIsNone(ks.proxy_to_desktop_mcp(json.dumps({"jsonrpc": "2.0", "id": 109, "method": "ping"}), timeout=2.0, store=self.store))
        out = run_stdio([{"jsonrpc": "2.0", "id": 110, "method": "ping"}], self.store)
        self.assertEqual(out, [{"jsonrpc": "2.0", "id": 110, "result": {}}])
        self.assertEqual(fake.requests, [])  # only the token-free handshake ever reached it

    def test_wrong_proof_is_rejected(self) -> None:
        fake = FakeListener(["0" * 64], stall=False)
        self.addCleanup(fake.close)
        os.environ["KEYSIGHT_MCP_PORT"] = str(fake.port)
        self.assertFalse(ks.verify_live_server(f"http://127.0.0.1:{fake.port}", self.store.load_or_create_local_token()))
        self.assertEqual(fake.requests, [])

    def test_plain_http_non_loopback_url_is_never_contacted(self) -> None:
        self.assertFalse(ks.live_url_allowed("http://192.0.2.10:18430"))
        self.assertTrue(ks.live_url_allowed("https://192.0.2.10:18430"))
        self.assertTrue(ks.live_url_allowed("http://127.0.0.1:18430"))
        os.environ["KEYSIGHT_MCP_URL"] = "http://192.0.2.10:18430"
        t0 = time.monotonic()
        self.assertIsNone(ks.proxy_to_desktop_mcp(json.dumps({"jsonrpc": "2.0", "id": 111, "method": "ping"}), store=self.store))
        self.assertLess(time.monotonic() - t0, 0.3)

    def test_non_jsonrpc_answers_become_jsonrpc_errors(self) -> None:
        req = json.dumps({"jsonrpc": "2.0", "id": 7, "method": "ping"})
        ok = json.dumps({"jsonrpc": "2.0", "id": 7, "result": {}})
        self.assertEqual(ks.normalize_live_answer(req, 200, ok), ok)
        err = json.loads(ks.normalize_live_answer(req, 503, json.dumps({"ok": False, "error": "agent_mcp_disabled", "hint": "Set it."})))
        self.assertEqual(err["id"], 7)
        self.assertEqual(err["error"]["code"], -32000)
        self.assertIn("Set it.", err["error"]["message"])
        self.assertEqual(json.loads(ks.normalize_live_answer(req, 200, "<html>hi</html>"))["error"]["code"], -32000)
        self.assertIsNone(ks.normalize_live_answer(json.dumps({"jsonrpc": "2.0", "method": "notifications/x"}), 503, "{}"))
        self.assertIsNone(ks.normalize_live_answer(req, 200, ""))

    def test_remote_https_url_without_a_token_is_never_contacted(self) -> None:
        # Remote listeners return no handshake proofs (TLS authenticates them); without a token there is nothing to send.
        os.environ["KEYSIGHT_MCP_URL"] = "https://192.0.2.10:18430"
        t0 = time.monotonic()
        self.assertIsNone(ks.proxy_to_desktop_mcp(json.dumps({"jsonrpc": "2.0", "id": 112, "method": "ping"}), store=self.store))
        self.assertLess(time.monotonic() - t0, 0.3)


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



class PortDiscoveryTests(IsolatedConfigTestCase):
    """The proxy and the config printer use one rule: KEYSIGHT_MCP_PORT, else agent_mcp_port, else 18430."""

    def _set_config_port(self, port: Any) -> None:
        self.store.config_path.write_text(json.dumps({"agent_mcp_port": port}), encoding="utf-8")

    def _printed_url(self) -> str:
        import contextlib
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(io.StringIO()):
            ks.print_client_config("http")
        return json.loads(buf.getvalue())["mcpServers"]["keysight"]["url"]

    def test_config_port_is_used_when_env_is_unset(self) -> None:
        os.environ.pop("KEYSIGHT_MCP_PORT", None)
        self._set_config_port(19555)
        self.assertEqual(ks.live_base_url(self.store), "http://127.0.0.1:19555")
        self.assertEqual(self._printed_url(), "http://127.0.0.1:19555/mcp")

    def test_env_port_wins_and_invalid_env_is_ignored(self) -> None:
        self._set_config_port(19555)
        os.environ["KEYSIGHT_MCP_PORT"] = "19666"
        self.assertEqual(ks.live_base_url(self.store), "http://127.0.0.1:19666")
        os.environ["KEYSIGHT_MCP_PORT"] = "not-a-port"
        self.assertEqual(ks.live_base_url(self.store), "http://127.0.0.1:19555")
        self.assertEqual(self._printed_url(), "http://127.0.0.1:19555/mcp")

    def test_default_port_without_env_or_config(self) -> None:
        os.environ.pop("KEYSIGHT_MCP_PORT", None)
        self.assertEqual(ks.live_base_url(self.store), f"http://127.0.0.1:{ks.DEFAULT_PORT}")

    def test_stdio_config_uses_an_absolute_script_path(self) -> None:
        import contextlib
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            ks.print_client_config("stdio")
        script = json.loads(buf.getvalue())["mcpServers"]["keysight"]["args"][0]
        self.assertTrue(Path(script).is_absolute())
        self.assertTrue(Path(script).is_file())


if __name__ == "__main__":
    unittest.main()
