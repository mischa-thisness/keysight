"""Shared fixtures for the KeySight MCP unit tests (stdlib unittest only, no third-party packages).

Every test runs against a throwaway config directory: KEYSIGHT_CONFIG_DIR points at a fresh temp
folder, and KEYSIGHT_MCP_PORT points at a port nothing listens on, so no test ever reads or writes the
real ~/.config/keysight or talks to a running KeySight desktop app.
"""
from __future__ import annotations

import os
import socket
import sys
import tempfile
import unittest
import uuid
from pathlib import Path
from typing import Any, Dict, Optional

MCP_DIR = Path(__file__).resolve().parent.parent
REPO_ROOT = MCP_DIR.parent
if str(MCP_DIR) not in sys.path:
    sys.path.insert(0, str(MCP_DIR))

import keysight_mcp as ks  # noqa: E402  (needs the sys.path entry above)

ISOLATED_ENV_VARS = (
    "KEYSIGHT_CONFIG_DIR",
    "KEYSIGHT_MCP_TOKEN",
    "KEYSIGHT_MCP_PORT",
    "KEYSIGHT_MCP_URL",
    "KEYSIGHT_MCP_LIVE_TIMEOUT",
)


def unused_local_port() -> int:
    """A loopback port that was free a moment ago (nothing listens on it afterwards)."""
    s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    try:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]
    finally:
        s.close()


class IsolatedConfigTestCase(unittest.TestCase):
    """Gives each test its own config dir, store and standalone engine; restores the environment after."""

    def setUp(self) -> None:
        saved = {k: os.environ.get(k) for k in ISOLATED_ENV_VARS}

        def restore_env() -> None:
            for k, v in saved.items():
                if v is None:
                    os.environ.pop(k, None)
                else:
                    os.environ[k] = v

        self.addCleanup(restore_env)
        tmp = tempfile.TemporaryDirectory(prefix="keysight-mcp-test-")
        self.addCleanup(tmp.cleanup)
        self.tmpdir = Path(tmp.name)
        for k in ISOLATED_ENV_VARS:
            os.environ.pop(k, None)
        os.environ["KEYSIGHT_CONFIG_DIR"] = str(self.tmpdir)
        # The stdio proxy probes the desktop app first: aim it at a closed port so the standalone engine answers.
        os.environ["KEYSIGHT_MCP_PORT"] = str(unused_local_port())
        # Overlay tools try the KeySightWin named pipe on Windows: aim them at a pipe name nothing serves.
        saved_pipe = ks.WINDOWS_IPC_PIPE_NAME
        self.addCleanup(setattr, ks, "WINDOWS_IPC_PIPE_NAME", saved_pipe)
        ks.WINDOWS_IPC_PIPE_NAME = r"\\.\pipe\KeySightWin_IPC_test_absent_" + uuid.uuid4().hex
        self.store = ks.KeySightStore(self.tmpdir)
        self.engine = ks.KeySightMcpEngine(self.store, port=0, mode="self_test")

    def rpc(self, method: str, params: Optional[Dict[str, Any]] = None, rid: Any = 1) -> Optional[Dict[str, Any]]:
        req: Dict[str, Any] = {"jsonrpc": "2.0", "id": rid, "method": method}
        if params is not None:
            req["params"] = params
        return self.engine.handle_jsonrpc(req)
