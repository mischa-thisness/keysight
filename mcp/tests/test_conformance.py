"""The Python server against spec/*.json and the shared conformance corpus in tests/conformance.

The same corpus runs in CI against KeySightWin (--mcp and the live HTTP server) and KeySight.app.
"""
from __future__ import annotations

import json
import os
import subprocess
import sys
import threading
import unittest

from _support import REPO_ROOT, IsolatedConfigTestCase, ks

sys.path.insert(0, str(REPO_ROOT / "tests" / "conformance"))
import conformance  # noqa: E402  (needs the sys.path entry above)

SPEC = conformance.load_spec_context()


class SpecFileTests(unittest.TestCase):
    """spec/ is internally consistent and the server exposes exactly what it says."""

    def test_python_server_loads_spec_unchanged(self) -> None:
        self.assertEqual(ks.TOOLS_SPEC, SPEC["tools"])
        self.assertEqual(ks.RESOURCES_SPEC, SPEC["resources"])
        self.assertEqual(ks.PROMPTS_SPEC, SPEC["prompts"])
        self.assertEqual(ks.SERVER_VERSION, SPEC["server"]["version"])
        self.assertEqual(set(ks.SUPPORTED_PROTOCOLS), set(SPEC["server"]["protocolVersions"]))
        self.assertEqual(ks.DEFAULT_CONFIG, SPEC["config"]["defaults"])
        self.assertEqual(set(ks.AGENT_WRITABLE_CONFIG_KEYS), set(SPEC["config"]["writableKeys"]))
        self.assertEqual(ks.DEFAULT_CONFIG["agent_mcp_port"], ks.DEFAULT_PORT)

    def test_example_config_lists_every_key_with_its_default(self) -> None:
        example = json.loads((REPO_ROOT / "config" / "config.example.json").read_text(encoding="utf-8"))
        self.assertEqual(example, SPEC["config"]["defaults"])

    def test_read_only_keys_are_exactly_the_agent_guardrails_and_privacy_switches(self) -> None:
        user_only = {"keystroke_echo_only_known_shortcuts"}
        self.assertEqual(SPEC["config"]["readOnlyKeys"],
                         [k for k in SPEC["config"]["keys"] if k.startswith("agent_") or k in user_only])

    def test_defaults_satisfy_their_own_schema(self) -> None:
        types = {"string": str, "boolean": bool, "integer": int, "number": (int, float)}
        props = json.loads((REPO_ROOT / "spec" / "config.schema.json").read_text(encoding="utf-8"))["properties"]
        for key, p in props.items():
            with self.subTest(key=key):
                d = p["default"]
                self.assertIsInstance(d, types[p["type"]])
                if p["type"] != "boolean":
                    self.assertNotIsInstance(d, bool)
                if "enum" in p:
                    self.assertIn(d, p["enum"])
                if "minimum" in p:
                    self.assertGreaterEqual(d, p["minimum"])
                if "maximum" in p:
                    self.assertLessEqual(d, p["maximum"])

    def test_tool_definitions_are_well_formed(self) -> None:
        names = [t["name"] for t in SPEC["tools"]]
        self.assertEqual(len(names), len(set(names)))
        for t in SPEC["tools"]:
            with self.subTest(tool=t["name"]):
                self.assertTrue(t["name"].startswith("keysight_"))
                self.assertEqual(t["inputSchema"]["type"], "object")
                self.assertTrue(set(t["inputSchema"].get("required", [])) <= set(t["inputSchema"]["properties"]))
                self.assertEqual(t["annotations"]["title"], t["title"])
                for hint in ("readOnlyHint", "destructiveHint", "idempotentHint", "openWorldHint"):
                    self.assertIsInstance(t["annotations"][hint], bool)

    def test_fallback_protocol_is_supported(self) -> None:
        self.assertIn(SPEC["server"]["fallbackProtocolVersion"], SPEC["server"]["protocolVersions"])

    def test_generated_swift_copy_is_up_to_date(self) -> None:
        r = subprocess.run([sys.executable, str(REPO_ROOT / "spec" / "generate.py"), "--check"],
                           capture_output=True, text=True)
        self.assertEqual(r.returncode, 0, r.stderr)


class ConformanceTestCase(IsolatedConfigTestCase):
    def assert_conformant(self, send: conformance.Send) -> None:
        results = conformance.run_conformance(send, SPEC)
        self.assertGreater(len(results), 20)
        failures = [f"{label}: {why}" for label, why in results if why]
        self.assertEqual(failures, [], "\n".join(failures))


class InProcessConformanceTests(ConformanceTestCase):
    def test_engine(self) -> None:
        self.assert_conformant(self.engine.handle_jsonrpc)


class HttpConformanceTests(ConformanceTestCase):
    def test_http_server(self) -> None:
        srv = ks.make_http_server("127.0.0.1", 0, self.engine)
        threading.Thread(target=srv.serve_forever, daemon=True).start()
        self.addCleanup(srv.server_close)
        self.addCleanup(srv.shutdown)
        token = self.store.load_or_create_local_token()
        self.assert_conformant(conformance.http_sender(f"http://127.0.0.1:{self.engine.port}/mcp", token, timeout=30.0))


class StdioConformanceTests(ConformanceTestCase):
    def test_stdio_process(self) -> None:
        # The child inherits the isolated KEYSIGHT_CONFIG_DIR and the closed KEYSIGHT_MCP_PORT from setUp,
        # so the standalone stdio engine answers and only the temp config dir is written.
        self.assertTrue(os.environ["KEYSIGHT_CONFIG_DIR"])
        target = conformance.StdioTarget([sys.executable, str(REPO_ROOT / "mcp" / "keysight_mcp.py")], timeout=30.0)
        self.addCleanup(target.close)
        self.assert_conformant(target.send)


if __name__ == "__main__":
    unittest.main()
