"""HTTP transport and authorization tests: an ephemeral loopback server per test class (was `--self-test` step 3)."""
from __future__ import annotations

import json
import os
import stat
import threading
import unittest
import urllib.error
import urllib.request
from typing import Dict, Optional, Tuple

from _support import IsolatedConfigTestCase, ks


class HttpServerTestCase(IsolatedConfigTestCase):
    def setUp(self) -> None:
        super().setUp()
        self.srv = ks.make_http_server("127.0.0.1", 0, self.engine)
        t = threading.Thread(target=self.srv.serve_forever, daemon=True)
        t.start()

        def stop() -> None:
            self.srv.shutdown()
            self.srv.server_close()

        self.addCleanup(stop)
        self.base = f"http://127.0.0.1:{self.engine.port}"
        self.token = self.store.load_or_create_local_token()

    def http(self, method: str, path: str, body: Optional[dict] = None, headers: Optional[Dict[str, str]] = None,
             auth: bool = True, raw: Optional[bytes] = None) -> Tuple[int, Dict[str, str], str]:
        hdrs = dict(headers or {})
        if auth and "Authorization" not in hdrs:
            hdrs["Authorization"] = f"Bearer {self.token}"
        data = raw
        if body is not None:
            data = json.dumps(body).encode("utf-8")
            hdrs.setdefault("Content-Type", "application/json")
        req = urllib.request.Request(self.base + path, data=data, headers=hdrs, method=method)
        try:
            with urllib.request.urlopen(req, timeout=5.0) as resp:
                return resp.status, {k.lower(): v for k, v in resp.headers.items()}, resp.read().decode("utf-8")
        except urllib.error.HTTPError as e:
            return e.code, {k.lower(): v for k, v in e.headers.items()}, e.read().decode("utf-8", errors="replace")


class LocalTokenTests(IsolatedConfigTestCase):
    def test_token_is_created_once_and_stable(self) -> None:
        tok = self.store.load_or_create_local_token()
        self.assertEqual(len(tok), 64)
        self.assertTrue(ks.is_well_formed_local_token(tok))
        self.assertTrue(self.store.local_token_path.exists())
        self.assertEqual(self.store.load_or_create_local_token(), tok)

    @unittest.skipUnless(os.name == "posix", "POSIX file modes")
    def test_token_file_is_owner_only(self) -> None:
        self.store.load_or_create_local_token()
        self.assertEqual(stat.S_IMODE(os.stat(self.store.local_token_path).st_mode), 0o600)

    def test_client_token_never_offered_to_non_loopback(self) -> None:
        tok = self.store.load_or_create_local_token()
        self.assertEqual(self.store.resolve_client_token({"agent_remote_token": ""}, for_loopback=False), "")
        self.assertEqual(self.store.resolve_client_token({"agent_remote_token": ""}), tok)

    def test_loopback_url_detection(self) -> None:
        self.assertTrue(ks.is_loopback_url("http://127.0.0.1:18430"))
        self.assertTrue(ks.is_loopback_url("http://[::1]:18430"))
        self.assertFalse(ks.is_loopback_url("http://192.0.2.10:18430"))
        self.assertFalse(ks.is_loopback_url("http://127.0.0.1.example.com"))

    def test_token_matches(self) -> None:
        self.assertTrue(ks.token_matches("abc", ["x", "abc"]))
        self.assertFalse(ks.token_matches("", ["", "abc"]))
        self.assertFalse(ks.token_matches("abd", ["abc"]))

    def test_host_allowlist(self) -> None:
        self.assertTrue(ks.is_allowed_local_host("127.0.0.1:18430", 18430))
        self.assertTrue(ks.is_allowed_local_host("[::1]:18430", 18430))
        self.assertTrue(ks.is_allowed_local_host("LocalHost:18430", 18430))
        self.assertFalse(ks.is_allowed_local_host(None, 18430))
        self.assertFalse(ks.is_allowed_local_host("", 18430))
        self.assertFalse(ks.is_allowed_local_host("127.0.0.1:18430.attacker.example", 18430))
        self.assertFalse(ks.is_allowed_local_host("attacker.example", 18430))
        self.assertFalse(ks.is_allowed_local_host("127.0.0.1:1", 18430))

    def test_json_content_type(self) -> None:
        self.assertTrue(ks.is_json_content_type("application/json"))
        self.assertTrue(ks.is_json_content_type("Application/JSON; charset=utf-8"))
        self.assertFalse(ks.is_json_content_type("text/plain"))
        self.assertFalse(ks.is_json_content_type(None))


class RemoteModeTests(IsolatedConfigTestCase):
    STRONG = "r" * 40

    def test_loopback_hosts_always_allowed(self) -> None:
        for host in ("127.0.0.1", "localhost", "::1"):
            self.assertIsNone(ks.remote_bind_problem(host, {}, "", tls=False))

    def test_wildcard_hosts_always_refused(self) -> None:
        cfg = {"agent_allow_remote": True}
        # Every spelling bind() treats as all interfaces, not just the canonical ones.
        for host in ("0.0.0.0", "::", "", "*", "0", "0x0", "000.0.0.0", "0.0", "::0", "[::]", "0:0::0"):
            self.assertIn("all interfaces", ks.remote_bind_problem(host, cfg, self.STRONG, tls=True))

    def test_remote_host_needs_opt_in_strong_token_and_tls(self) -> None:
        host = "192.0.2.10"
        self.assertIn("agent_allow_remote", ks.remote_bind_problem(host, {}, self.STRONG, tls=True))
        self.assertIn("agent_allow_remote", ks.remote_bind_problem(host, {"agent_allow_remote": "true"}, self.STRONG, tls=True))
        cfg = {"agent_allow_remote": True}
        self.assertIn("32", ks.remote_bind_problem(host, cfg, "short-token", tls=True))
        self.assertIn("TLS", ks.remote_bind_problem(host, cfg, self.STRONG, tls=False))
        self.assertIsNone(ks.remote_bind_problem(host, cfg, self.STRONG, tls=True))

    def test_weak_tokens_never_accepted_from_non_loopback(self) -> None:
        self.assertEqual(self.store.accepted_tokens({"agent_remote_token": "short-token"}, is_loopback=False), [])
        self.assertEqual(self.store.accepted_tokens({"agent_remote_token": self.STRONG}, is_loopback=False), [self.STRONG])
        self.assertIn("short-token", self.store.accepted_tokens({"agent_remote_token": "short-token"}, is_loopback=True))
        os.environ["KEYSIGHT_MCP_TOKEN"] = "short-env"
        self.assertEqual(self.store.accepted_tokens({}, is_loopback=False), [])
        self.assertEqual(self.store.accepted_tokens({}, is_loopback=True), ["short-env"])

    def test_auth_backoff_grows_and_resets(self) -> None:
        b = ks.AuthBackoff()
        self.assertEqual(b.retry_after("192.0.2.1", now=100.0), 0.0)
        self.assertEqual(b.failure("192.0.2.1", now=100.0), 0.5)
        self.assertEqual(b.failure("192.0.2.1", now=101.0), 1.0)
        self.assertEqual(b.failure("192.0.2.1", now=102.0), 2.0)
        self.assertAlmostEqual(b.retry_after("192.0.2.1", now=103.0), 1.0)
        self.assertEqual(b.retry_after("192.0.2.2", now=103.0), 0.0)
        for i in range(30):
            d = b.failure("192.0.2.1", now=200.0 + i)
        self.assertEqual(d, ks.AuthBackoff.MAX_DELAY)
        b.success("192.0.2.1")
        self.assertEqual(b.retry_after("192.0.2.1", now=300.0), 0.0)

    def test_cli_refuses_all_interfaces(self) -> None:
        import subprocess
        import sys
        cfg = self.store.load_config()
        cfg["agent_allow_remote"] = True
        cfg["agent_remote_token"] = self.STRONG
        self.store.save_config(cfg)
        proc = subprocess.run([sys.executable, str(ks.Path(ks.__file__)), "--http", "--host", "0.0.0.0", "--port", "0"],
                              capture_output=True, text=True, timeout=30, env=dict(os.environ))
        self.assertEqual(proc.returncode, 2)
        self.assertIn("all interfaces", proc.stderr)


class ResourceLimitTests(IsolatedConfigTestCase):
    """Connection cap, SSE listener cap and the whole-request deadline (with a 1 s deadline for speed)."""

    def setUp(self) -> None:
        super().setUp()
        saved = ks.REQUEST_DEADLINE
        ks.REQUEST_DEADLINE = 1.0
        self.addCleanup(setattr, ks, "REQUEST_DEADLINE", saved)
        self.srv = ks.make_http_server("127.0.0.1", 0, self.engine)
        threading.Thread(target=self.srv.serve_forever, daemon=True).start()

        def stop() -> None:
            self.srv.shutdown()
            self.srv.server_close()

        self.addCleanup(stop)
        self.port = self.engine.port
        self.token = self.store.load_or_create_local_token()

    def _open(self) -> "socket.socket":
        import socket
        s = socket.create_connection(("127.0.0.1", self.port), timeout=5.0)
        self.addCleanup(s.close)
        return s

    def _read_all(self, s: "socket.socket") -> bytes:
        out = b""
        while True:
            try:
                chunk = s.recv(4096)
            except OSError:
                break
            if not chunk:
                break
            out += chunk
        return out

    @staticmethod
    def _recv_until(s: "socket.socket", marker: bytes) -> bytes:
        out = b""
        while marker not in out:
            chunk = s.recv(65536)
            if not chunk:
                break
            out += chunk
        return out

    def test_slow_request_is_cut_off_at_the_deadline(self) -> None:
        import time
        s = self._open()
        s.sendall(b"GET /api/v1/status HTTP/1.1\r\nHost: 127.0.0.1:%d\r\n" % self.port)  # headers never finish
        t0 = time.monotonic()
        self.assertEqual(self._read_all(s), b"")
        self.assertLess(time.monotonic() - t0, 4.0)

    def test_connection_cap_answers_503(self) -> None:
        import time
        idle = [self._open() for _ in range(ks.MAX_HTTP_CONNECTIONS)]
        time.sleep(0.3)
        extra = self._open()
        self.assertIn(b"too_many_connections", self._read_all(extra))
        for s in idle:
            s.close()
        time.sleep(1.5)  # the deadline frees the slots of connections that never sent a request
        code = urllib.request.urlopen(urllib.request.Request(
            f"http://127.0.0.1:{self.port}/api/v1/status", headers={"Authorization": f"Bearer {self.token}"}), timeout=5).status
        self.assertEqual(code, 200)

    def test_sse_cap_is_enforced_before_any_data(self) -> None:
        streams = []
        for _ in range(ks.MAX_SSE_CLIENTS):
            s = self._open()
            s.sendall(b"GET /api/v1/events HTTP/1.1\r\nHost: 127.0.0.1:%d\r\nAuthorization: Bearer %s\r\n\r\n" % (self.port, self.token.encode()))
            self.assertIn(b"event: status", self._recv_until(s, b"event: status"))
            streams.append(s)
        extra = self._open()
        extra.sendall(b"GET /api/v1/events HTTP/1.1\r\nHost: 127.0.0.1:%d\r\nAuthorization: Bearer %s\r\n\r\n" % (self.port, self.token.encode()))
        reply = self._read_all(extra)
        self.assertTrue(reply.startswith(b"HTTP/1.1 503"), reply[:40])
        self.assertIn(b"too_many_sse_clients", reply)
        self.assertNotIn(b"event: status", reply)
        # Events still reach the connected listeners through their bounded queues.
        self.engine.store.emit_sse("status", {"probe": 1})
        self.assertIn(b'"probe":1', self._recv_until(streams[0], b'"probe":1'))


class RoutingTests(HttpServerTestCase):
    def test_manifest_with_no_store(self) -> None:
        code, hdrs, _ = self.http("GET", "/.well-known/agent.json")
        self.assertEqual(code, 200)
        self.assertEqual(hdrs.get("cache-control"), "no-store")

    def test_manifest_security_reports_live_state(self) -> None:
        sec = json.loads(self.http("GET", "/.well-known/agent.json")[2])["security"]
        self.assertTrue(sec["listening_loopback_only"])
        self.assertFalse(sec["remote_access_enabled"])
        self.assertFalse(sec["tls"])
        self.assertFalse(sec["hardware_flash_enabled"])
        cfg = self.store.load_config()
        cfg["agent_allow_hardware_flash"] = True
        self.store.save_config(cfg)
        sec = json.loads(self.http("GET", "/.well-known/agent.json")[2])["security"]
        self.assertTrue(sec["hardware_flash_enabled"])

    def test_openapi(self) -> None:
        code, _, txt = self.http("GET", "/openapi.json")
        self.assertEqual(code, 200)
        self.assertEqual(json.loads(txt).get("openapi"), "3.1.0")

    def test_status(self) -> None:
        code, _, txt = self.http("GET", "/api/v1/status")
        self.assertEqual(code, 200)
        self.assertIs(json.loads(txt).get("ok"), True)

    def test_mcp_post_returns_session_header(self) -> None:
        code, hdrs, txt = self.http("POST", "/mcp", {"jsonrpc": "2.0", "id": 99, "method": "tools/list"})
        self.assertEqual(code, 200)
        self.assertIn("mcp-session-id", hdrs)
        self.assertEqual(len(json.loads(txt)["result"]["tools"]), 10)

    def test_rest_tool_call(self) -> None:
        code, _, txt = self.http("POST", "/api/v1/tool/keysight_search_shortcuts", {"query": "lock"})
        self.assertEqual(code, 200)
        self.assertIs(json.loads(txt).get("ok"), True)

    def test_sse_once(self) -> None:
        code, hdrs, txt = self.http("GET", "/api/v1/events?once=1")
        self.assertEqual(code, 200)
        self.assertIn("text/event-stream", hdrs.get("content-type", ""))
        self.assertIn("event: status", txt)

    def test_status_and_sse_carry_no_activity_data(self) -> None:
        self.engine.execute_tool("keysight_overlay", {"action": "filter", "query": "typed-by-someone"})
        _, _, status_txt = self.http("GET", "/api/v1/status")
        status = json.loads(status_txt)
        self.assertNotIn("search_query", status["overlay"])
        self.assertNotIn("live_uses", status["trainer"])
        self.assertNotIn("mouse_misses", status["trainer"])
        self.assertNotIn("pid", status.get("active_app", {}))
        self.assertNotIn("typed-by-someone", status_txt)
        _, _, sse_txt = self.http("GET", "/api/v1/events?once=1")
        frame = json.loads(sse_txt.split("data: ", 1)[1].split("\n", 1)[0])
        self.assertNotIn("active_app", frame)
        self.assertNotIn("typed-by-someone", sse_txt)
        ok, stats = self.engine.execute_tool("keysight_trainer", {"action": "stats"})
        self.assertTrue(ok)
        self.assertIn("live_uses", stats)

    def test_unknown_route_404(self) -> None:
        self.assertEqual(self.http("GET", "/api/v1/nope")[0], 404)

    def test_mcp_batch_array_is_400_invalid_request(self) -> None:
        code, _, txt = self.http("POST", "/mcp", raw=b'[{"jsonrpc":"2.0","id":1,"method":"ping"}]',
                                 headers={"Content-Type": "application/json"})
        self.assertEqual(code, 400)
        self.assertEqual(json.loads(txt)["error"]["code"], -32600)

    def test_mcp_garbage_is_parse_error(self) -> None:
        code, _, txt = self.http("POST", "/mcp", raw=b"{not json", headers={"Content-Type": "application/json"})
        self.assertEqual(code, 400)
        self.assertEqual(json.loads(txt)["error"]["code"], -32700)

    def test_rest_tool_bad_argument_type_is_400(self) -> None:
        code, _, txt = self.http("POST", "/api/v1/tool/keysight_search_shortcuts", {"limit": "abc"})
        self.assertEqual(code, 400)
        self.assertEqual(json.loads(txt).get("error"), "invalid_arguments")
        # The server is still up afterwards.
        self.assertEqual(self.http("GET", "/api/v1/status")[0], 200)

    def test_rest_tool_array_body_is_400(self) -> None:
        code, _, txt = self.http("POST", "/api/v1/tool/keysight_status", raw=b"[]", headers={"Content-Type": "application/json"})
        self.assertEqual(code, 400)
        self.assertEqual(json.loads(txt).get("error"), "invalid_json")

    def test_shortcuts_query_plus_is_a_space(self) -> None:
        # The README example; the native servers decode '+' the same way (COR-20).
        code, _, txt = self.http("GET", "/api/v1/shortcuts?q=command+palette&limit=10")
        self.assertEqual(code, 200)
        body = json.loads(txt)
        self.assertEqual(body.get("query"), "command palette")

    def test_shortcuts_query_with_non_numeric_limit_is_ignored(self) -> None:
        code, _, txt = self.http("GET", "/api/v1/shortcuts?limit=abc")
        self.assertEqual(code, 200)
        self.assertIs(json.loads(txt).get("ok"), True)


class SecurityTests(HttpServerTestCase):
    def test_browser_origin_rejected(self) -> None:
        code, _, txt = self.http("POST", "/mcp", {"jsonrpc": "2.0", "id": 100, "method": "ping"}, {"Origin": "https://evil.example"})
        self.assertEqual(code, 403)
        self.assertIn("browser_origin_forbidden", txt)

    def test_foreign_host_header_rejected(self) -> None:
        port = self.engine.port
        code, _, txt = self.http("GET", "/api/v1/status", headers={"Host": f"rebind.attacker.example:{port}"})
        self.assertEqual(code, 403)
        self.assertIn("host_header_forbidden", txt)
        self.assertEqual(self.http("GET", "/api/v1/events?once=1", headers={"Host": f"rebind.attacker.example:{port}"})[0], 403)
        self.assertEqual(self.http("GET", "/api/v1/status", headers={"Host": "127.0.0.1:1"})[0], 403)
        self.assertEqual(self.http("GET", "/api/v1/shortcuts?limit=5", headers={"Host": "127.0.0.1"})[0], 403)

    def test_localhost_host_header_accepted(self) -> None:
        self.assertEqual(self.http("GET", "/api/v1/status", headers={"Host": f"LocalHost:{self.engine.port}"})[0], 200)

    def test_post_requires_json_content_type(self) -> None:
        codes = [self.http("POST", "/api/v1/tool/keysight_status", raw=b"{}", headers={"Content-Type": ct})[0]
                 for ct in ("text/plain", "application/x-www-form-urlencoded", "application/json; charset=utf-8")]
        self.assertEqual(codes, [415, 415, 200])

    def test_every_route_needs_a_token(self) -> None:
        anon = [
            self.http("GET", "/api/v1/status", auth=False)[0],
            self.http("GET", "/api/v1/shortcuts?limit=5", auth=False)[0],
            self.http("GET", "/api/v1/events?once=1", auth=False)[0],
            self.http("GET", "/.well-known/agent.json", auth=False)[0],
            self.http("GET", "/openapi.json", auth=False)[0],
            self.http("POST", "/mcp", {"jsonrpc": "2.0", "id": 102, "method": "ping"}, auth=False)[0],
            self.http("POST", "/api/v1/tool/keysight_reload", {}, auth=False)[0],
            self.http("DELETE", "/mcp", auth=False)[0],
        ]
        self.assertTrue(all(c == 403 for c in anon), anon)

    def test_handshake_proves_the_token_without_needing_it(self) -> None:
        nonce = "ab" * 32
        code, hdrs, txt = self.http("GET", f"/api/v1/handshake?nonce={nonce}", auth=False)
        self.assertEqual(code, 200)
        self.assertEqual(hdrs.get("cache-control"), "no-store")
        proofs = json.loads(txt)["proofs"]
        self.assertIn(ks.handshake_proof(self.token, self.engine.port, nonce), proofs)
        self.assertNotIn(self.token, txt)
        self.assertNotIn(ks.handshake_proof(self.token, self.engine.port + 1, nonce), proofs)
        self.assertTrue(ks.verify_live_server(self.base, self.token))
        self.assertFalse(ks.verify_live_server(self.base, "f" * 64))

    def test_handshake_rejects_bad_nonces_and_foreign_requests(self) -> None:
        for q in ("", "?nonce=short", "?nonce=" + "Z" * 40, "?nonce=" + "a" * 129):
            self.assertEqual(self.http("GET", f"/api/v1/handshake{q}", auth=False)[0], 400, q)
        self.assertEqual(self.http("GET", "/api/v1/handshake?nonce=" + "a" * 64, auth=False,
                                   headers={"Origin": "https://evil.example"})[0], 403)
        self.assertEqual(self.http("GET", "/api/v1/handshake?nonce=" + "a" * 64, auth=False,
                                   headers={"Host": f"rebind.attacker.example:{self.engine.port}"})[0], 403)

    def test_wrong_token_rejected(self) -> None:
        code, _, txt = self.http("GET", "/api/v1/status", headers={"Authorization": "Bearer wrong"})
        self.assertEqual(code, 403)
        self.assertIn("unauthorized_bearer_token", txt)

    def test_configured_remote_token_accepted_on_loopback(self) -> None:
        cfg = self.store.load_config()
        cfg["agent_remote_token"] = "test-secret-token-value"
        self.store.save_config(cfg)
        self.assertEqual(self.http("GET", "/api/v1/status", headers={"Authorization": "Bearer test-secret-token-value"})[0], 200)

    def test_env_token_is_the_only_accepted_token(self) -> None:
        os.environ["KEYSIGHT_MCP_TOKEN"] = "unit-test-bearer-42"
        self.assertEqual(self.http("GET", "/api/v1/status", headers={"Authorization": "Bearer wrong"})[0], 403)
        self.assertEqual(self.http("GET", "/api/v1/status", headers={"Authorization": "Bearer unit-test-bearer-42"})[0], 200)
        self.assertEqual(self.http("GET", "/api/v1/status")[0], 403)  # the local token is shadowed

    def test_kill_switch(self) -> None:
        # Set directly in config.json: the kill switch is not writable through the agent API.
        cfg = self.store.load_config()
        cfg["agent_mcp_enabled"] = False
        self.store.save_config(cfg)
        self.assertEqual(self.http("POST", "/mcp", {"jsonrpc": "2.0", "id": 101, "method": "ping"})[0], 503)
        self.assertEqual(self.http("GET", "/.well-known/agent.json")[0], 200)

    def test_unparseable_config_turns_the_api_off(self) -> None:
        self.store.config_path.write_text('{"agent_mcp_enabled": false,}', encoding="utf-8")
        code, _, txt = self.http("POST", "/mcp", {"jsonrpc": "2.0", "id": 102, "method": "ping"})
        self.assertEqual(code, 503)
        self.assertEqual(json.loads(txt)["reason"], "config_unreadable")
        self.assertEqual(self.http("GET", "/api/v1/status")[0], 503)


if __name__ == "__main__":
    unittest.main()
