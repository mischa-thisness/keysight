#!/usr/bin/env python3
"""
keysight_mcp.py — Universal Zero-Dependency Stdio & Streamable HTTP MCP Server for KeySight (v1.2.0).

Pure Python 3.9+ stdlib (zero pip packages required). Works on macOS, Windows 11, and Linux:
  1. Fast Path (Live Desktop App): Proxies MCP JSON-RPC 2.0 to the embedded Streamable HTTP MCP
     endpoint inside KeySight.app (macOS) or KeySightWin.exe (Windows) at http://127.0.0.1:18430/mcp
     (override via KEYSIGHT_MCP_URL / KEYSIGHT_MCP_PORT and optional KEYSIGHT_MCP_TOKEN). Every HTTP route
     requires "Authorization: Bearer <token>"; the per-install token in ~/.config/keysight/agent_token is
     created on first run and picked up automatically by this proxy and by --print-config.
  2. Standalone / Headless Mode (App Closed or --http): Full real catalog, live config parsers,
     conflict auditor, custom shortcuts CRUD, SM-2 spaced-repetition trainer, Keychron QMK/VIA
     profile studio, and config store backed by ~/.config/keysight/ (override via KEYSIGHT_CONFIG_DIR).

Usage:
  python3 mcp/keysight_mcp.py                          # Start MCP stdio server
  python3 mcp/keysight_mcp.py --http --port 18430      # Run standalone Streamable HTTP MCP + REST + SSE server
  python3 mcp/keysight_mcp.py --print-config http      # Print MCP client JSON snippet
  python3 mcp/keysight_mcp.py --self-test              # Run isolated end-to-end self-test (zero user config mutation)
"""
from __future__ import annotations

import argparse
import copy
import datetime
import hashlib
import hmac
import http.client
import ipaddress
import json
import math
import os
import platform
import queue
import re
import secrets
import socket
import ssl
import stat
import subprocess
import sys
import threading
import time
import unicodedata
import urllib.parse
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any, Dict, Iterable, List, Optional, Tuple

DEFAULT_PORT = 18430

# Resource limits of the --http server (the same in the desktop apps): at most MAX_HTTP_CONNECTIONS requests
# in flight (SSE streams included), at most MAX_SSE_CLIENTS of them event streams, and every request's
# headers and body must arrive within REQUEST_DEADLINE seconds.
MAX_HTTP_CONNECTIONS = 32
MAX_SSE_CLIENTS = 16
SSE_QUEUE_LIMIT = 64
REQUEST_DEADLINE = 10.0


# ---------------------------------------------------------------------------
# Shared spec (spec/*.json): tools, resources, prompts, config keys and defaults, server version and
# protocols. The same files are embedded in KeySightWin and KeySight.app; tests/conformance checks all three.
# ---------------------------------------------------------------------------

SPEC_FILES = ("server.json", "mcp-tools.json", "resources.json", "prompts.json", "config.schema.json")


def find_spec_dir() -> Path:
    """spec/ next to this script, or one level up (the repository layout: mcp/keysight_mcp.py + spec/)."""
    here = Path(__file__).resolve().parent
    for cand in (here / "spec", here.parent / "spec"):
        if all((cand / f).is_file() for f in SPEC_FILES):
            return cand
    raise SystemExit(
        f"ERROR: KeySight spec files ({', '.join(SPEC_FILES)}) not found in {here / 'spec'} or {here.parent / 'spec'}. "
        "Run keysight_mcp.py from a checkout, or copy the repository's spec/ folder next to it."
    )


SPEC_DIR = find_spec_dir()


def load_spec(name: str) -> Any:
    return json.loads((SPEC_DIR / name).read_text(encoding="utf-8"))


SERVER_SPEC: Dict[str, Any] = load_spec("server.json")
SERVER_VERSION: str = str(SERVER_SPEC["version"])
SUPPORTED_PROTOCOLS = frozenset(SERVER_SPEC["protocolVersions"])
FALLBACK_PROTOCOL: str = str(SERVER_SPEC["fallbackProtocolVersion"])
CONFIG_SCHEMA: Dict[str, Any] = load_spec("config.schema.json")
TOOLS_SPEC: List[Dict[str, Any]] = load_spec("mcp-tools.json")["tools"]
RESOURCES_SPEC: List[Dict[str, Any]] = load_spec("resources.json")["resources"]
PROMPTS_SPEC: List[Dict[str, Any]] = load_spec("prompts.json")["prompts"]

LAYER_NAMES = [
    "L0: Mac Base",
    "L1: Mac Fn",
    "L2: Win Base",
    "L3: Win Fn",
    "L4: Custom 1",
    "L5: Custom 2",
    "L6: Custom 3",
    "L7: Custom 4",
]

Q12_PHYSICAL_KEYS: Dict[str, Tuple[int, int]] = {
    "knob": (0, 0), "f13": (0, 1), "f14": (0, 2), "f15": (0, 3), "esc": (0, 4),
    "f1": (0, 5), "f2": (0, 6), "f3": (0, 7), "f4": (0, 8), "f5": (0, 9), "f6": (0, 10),
    "f7": (0, 11), "f8": (0, 12), "f9": (0, 13), "f10": (0, 14), "f11": (0, 15), "f12": (0, 16),
    "del": (0, 17), "rgb": (0, 18), "caps": (3, 4), "enter": (3, 16), "space": (5, 10),
}

HID_LABELS: Dict[int, str] = {
    0x00: "None", 0x01: "Transparent",
    **{0x04 + i: chr(ord("A") + i) for i in range(26)},
    0x1E: "1", 0x1F: "2", 0x20: "3", 0x21: "4", 0x22: "5",
    0x23: "6", 0x24: "7", 0x25: "8", 0x26: "9", 0x27: "0",
    0x28: "Enter", 0x29: "Esc", 0x2A: "Backspace", 0x2B: "Tab", 0x2C: "Space",
    0x2D: "-", 0x2E: "=", 0x2F: "[", 0x30: "]", 0x31: "\\", 0x33: ";", 0x34: "'",
    0x35: "`", 0x36: ",", 0x37: ".", 0x38: "/", 0x39: "Caps",
    **{0x3A + i: f"F{i + 1}" for i in range(12)},
    **{0x68 + i: f"F{i + 13}" for i in range(12)},
    0xA8: "Mute", 0xA9: "Vol+", 0xAA: "Vol-", 0xAB: "Next", 0xAC: "Prev", 0xAE: "Play",
    0xE0: "LCtrl", 0xE1: "LShift", 0xE2: "LAlt", 0xE3: "LWin",
    0xE4: "RCtrl", 0xE5: "RShift", 0xE6: "RAlt", 0xE7: "RWin",
}
LABEL_TO_HID: Dict[str, int] = {v.upper(): k for k, v in HID_LABELS.items()}
LABEL_TO_HID.update({"SLASH": 0x38, "RETURN": 0x28, "ESCAPE": 0x29, "KC_MUTE": 0xA8, "KC_VOLU": 0xA9, "KC_VOLD": 0xAA, "KC_NO": 0x00, "KC_TRNS": 0x01})
# Shifted punctuation is its base key plus the Shift bit (0x02), as in the Swift and C# codecs.
SHIFTED_SYMBOL_TO_HID: Dict[str, int] = {"?": 0x38, "+": 0x2E, "_": 0x2D, "~": 0x35, "!": 0x1E, "@": 0x1F, "#": 0x20, "|": 0x31}

# Per-install local API token file (inside the KeySight config directory, owner-only permissions).
LOCAL_TOKEN_FILENAME = "agent_token"
LOCAL_TOKEN_MIN_LENGTH = 32


def is_well_formed_local_token(tok: str) -> bool:
    return len(tok) >= LOCAL_TOKEN_MIN_LENGTH and tok.isascii() and tok.isalnum()


def ensure_private_dir(path: Path) -> None:
    """Creates `path` owner-only (0700 on POSIX) and tightens it when an older version left it
    readable by other users. On Windows the user-profile ACL already protects it."""
    path.mkdir(mode=0o700, parents=True, exist_ok=True)
    if os.name == "posix":
        try:
            mode = stat.S_IMODE(os.stat(path).st_mode)
            if mode & 0o077:
                os.chmod(path, mode & 0o700)
        except OSError:
            pass


# Remote access (a non-loopback --host) needs a shared token of at least this many characters, for
# example the output of: python3 -c "import secrets; print(secrets.token_hex(32))".
REMOTE_TOKEN_MIN_LENGTH = 32
WILDCARD_HOSTS = ("", "0.0.0.0", "::", "*", "[::]")
LOOPBACK_HOSTS = ("127.0.0.1", "localhost", "::1")


def is_unspecified_host(host: str) -> bool:
    """True for any spelling of the all-interfaces address ("0", "0x0", "000.0.0.0", "::0", ...), which
    bind() accepts as 0.0.0.0 or ::. Host names are not resolved here; main() checks the bound address too."""
    try:
        infos = socket.getaddrinfo((host or "").strip().strip("[]"), None, 0, 0, 0, socket.AI_NUMERICHOST)
    except (OSError, UnicodeError, ValueError):
        return False
    return any(ipaddress.ip_address(str(i[4][0]).split("%")[0]).is_unspecified for i in infos)


def is_strong_remote_token(tok: str) -> bool:
    return len(tok or "") >= REMOTE_TOKEN_MIN_LENGTH


def remote_bind_problem(host: str, cfg: Dict[str, Any], token: str, tls: bool) -> Optional[str]:
    """Why --http must not bind `host`, or None when it may. Loopback hosts are always allowed. Any other
    host needs agent_allow_remote=true, a token of at least REMOTE_TOKEN_MIN_LENGTH characters, an explicit
    interface address (never all interfaces) and TLS, so the token never crosses the network in clear text."""
    h = (host or "").strip().lower()
    if h in LOOPBACK_HOSTS:
        return None
    if h in WILDCARD_HOSTS or is_unspecified_host(h):
        return "binding all interfaces is not supported; give the address of one interface (for example a VPN address)"
    if not config_flag(cfg, "agent_allow_remote"):
        return "agent_allow_remote is not true in config.json"
    if not is_strong_remote_token(token):
        return f"KEYSIGHT_MCP_TOKEN or agent_remote_token must be set and at least {REMOTE_TOKEN_MIN_LENGTH} characters long"
    if not tls:
        return "a non-loopback bind needs TLS: pass --tls-cert and --tls-key"
    return None


class AuthBackoff:
    """Exponential lockout for non-loopback callers that present a wrong token: after each failure the
    address is refused (429) for 0.5 s, 1 s, 2 s, ... up to 5 minutes. A correct token clears it."""

    MAX_DELAY = 300.0
    MAX_ENTRIES = 4096

    def __init__(self) -> None:
        self._lock = threading.Lock()
        self._state: Dict[str, Tuple[int, float]] = {}

    def retry_after(self, ip: str, now: Optional[float] = None) -> float:
        """Seconds this address must still wait (0 when it may try again)."""
        t = time.monotonic() if now is None else now
        with self._lock:
            entry = self._state.get(ip)
            return max(0.0, entry[1] - t) if entry else 0.0

    def failure(self, ip: str, now: Optional[float] = None) -> float:
        t = time.monotonic() if now is None else now
        with self._lock:
            if len(self._state) >= self.MAX_ENTRIES:
                for k in [k for k, (_, until) in self._state.items() if until + self.MAX_DELAY < t]:
                    del self._state[k]
                if len(self._state) >= self.MAX_ENTRIES:
                    self._state.pop(next(iter(self._state)))
            count = self._state.get(ip, (0, 0.0))[0] + 1
            delay = min(0.5 * (2 ** min(count - 1, 20)), self.MAX_DELAY)
            self._state[ip] = (count, t + delay)
            return delay

    def success(self, ip: str) -> None:
        with self._lock:
            self._state.pop(ip, None)


# Config keys that guard the agent API itself (kill switch, port, remote access, tokens, hardware
# flash opt-in). They are never writable through keysight_config(action="set"): only the user can
# change them, by editing config.json by hand.
AGENT_GUARDED_CONFIG_PREFIX = "agent_"


def is_agent_writable_config_key(key: str) -> bool:
    k = str(key).lower()
    return k in AGENT_WRITABLE_CONFIG_KEYS and not k.startswith(AGENT_GUARDED_CONFIG_PREFIX)


WINDOWS_IPC_PIPE_NAME = r"\\.\pipe\KeySightWin_IPC_v1"


def windows_pipe_request(pipe_path: str, cmd: str, timeout_ms: int = 1500, max_reply: int = 1 << 20) -> Optional[bytes]:
    """Send one command over a KeySightWin named pipe and return the raw reply (Windows only, None on failure).

    The pipe is opened with SECURITY_IDENTIFICATION, so the server can identify this process but never
    impersonate it, and it is used only if it is owned by the current user (KeySightWin sets itself as owner).
    A pipe that another account created under the same name is never trusted.
    """
    if platform.system() != "Windows":
        return None
    import ctypes
    import msvcrt
    from ctypes import wintypes

    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    adv = ctypes.WinDLL("advapi32", use_last_error=True)
    k32.CreateFileW.restype = wintypes.HANDLE
    k32.CreateFileW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p,
                                wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE]
    k32.WaitNamedPipeW.restype = wintypes.BOOL
    k32.WaitNamedPipeW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD]
    k32.CloseHandle.argtypes = [wintypes.HANDLE]
    k32.GetCurrentProcess.restype = wintypes.HANDLE
    k32.LocalFree.argtypes = [ctypes.c_void_p]
    adv.GetSecurityInfo.restype = wintypes.DWORD
    adv.GetSecurityInfo.argtypes = [wintypes.HANDLE, ctypes.c_int, wintypes.DWORD,
                                    ctypes.POINTER(ctypes.c_void_p), ctypes.POINTER(ctypes.c_void_p),
                                    ctypes.POINTER(ctypes.c_void_p), ctypes.POINTER(ctypes.c_void_p),
                                    ctypes.POINTER(ctypes.c_void_p)]
    adv.OpenProcessToken.argtypes = [wintypes.HANDLE, wintypes.DWORD, ctypes.POINTER(wintypes.HANDLE)]
    adv.GetTokenInformation.argtypes = [wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p, wintypes.DWORD,
                                        ctypes.POINTER(wintypes.DWORD)]
    adv.EqualSid.argtypes = [ctypes.c_void_p, ctypes.c_void_p]

    generic_rw = 0x80000000 | 0x40000000
    open_existing = 3
    sqos_identification = 0x00100000 | 0x00010000  # SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION
    invalid_handle = wintypes.HANDLE(-1).value
    error_pipe_busy = 231

    handle = k32.CreateFileW(pipe_path, generic_rw, 0, None, open_existing, sqos_identification, None)
    if handle == invalid_handle and ctypes.get_last_error() == error_pipe_busy and k32.WaitNamedPipeW(pipe_path, timeout_ms):
        handle = k32.CreateFileW(pipe_path, generic_rw, 0, None, open_existing, sqos_identification, None)
    if handle in (None, 0, invalid_handle):
        return None

    owned_by_me = False
    owner = ctypes.c_void_p()
    sd = ctypes.c_void_p()
    token = wintypes.HANDLE()
    try:
        # SE_KERNEL_OBJECT = 6, OWNER_SECURITY_INFORMATION = 1, TOKEN_QUERY = 0x0008, TokenUser = 1
        if adv.GetSecurityInfo(handle, 6, 1, ctypes.byref(owner), None, None, None, ctypes.byref(sd)) == 0 \
                and adv.OpenProcessToken(k32.GetCurrentProcess(), 0x0008, ctypes.byref(token)):
            size = wintypes.DWORD()
            adv.GetTokenInformation(token, 1, None, 0, ctypes.byref(size))
            buf = ctypes.create_string_buffer(max(size.value, 1))
            if adv.GetTokenInformation(token, 1, buf, size, ctypes.byref(size)):
                user_sid = ctypes.cast(buf, ctypes.POINTER(ctypes.c_void_p))[0]  # TOKEN_USER.User.Sid
                owned_by_me = bool(owner.value) and bool(adv.EqualSid(owner, user_sid))
    finally:
        if sd.value:
            k32.LocalFree(sd)
        if token.value:
            k32.CloseHandle(token)
    if not owned_by_me:
        k32.CloseHandle(handle)
        return None

    fd = msvcrt.open_osfhandle(handle, 0)
    with os.fdopen(fd, "r+b", buffering=0) as pipe:
        pipe.write((cmd + "\n").encode("utf-8"))
        chunks: List[bytes] = []
        total = 0
        while total < max_reply:
            try:
                chunk = pipe.read(65536)
            except OSError:
                break
            if not chunk:
                break
            chunks.append(chunk)
            total += len(chunk)
        return b"".join(chunks)


def is_agent_safe_keycode(code: int) -> bool:
    """Allowlist of QMK keycodes an agent may bind: basic HID (incl. media, mouse and modifiers),
    modifier-wrapped basic, mod-tap, layer-tap, layer-mod, layer switching and macros M0-M15.
    Everything else is rejected: persistent default layer, magic, lighting, the quantum range
    (bootloader, reboot, EEPROM clear) and the keyboard- and user-defined ranges."""
    if not (0 <= code <= 0xFFFF):
        return False
    if code <= 0x00E7:
        return True
    if 0x0100 <= code <= 0x4FFF:
        return (code & 0xFF) <= 0xE7
    if 0x5000 <= code <= 0x52DF:
        return True
    return 0x7700 <= code <= 0x770F


def is_allowed_local_host(host_header: Optional[str], port: int) -> bool:
    """True only for the exact loopback authorities a local client uses to reach this listener.
    A page that reached the port through DNS rebinding sends its own hostname here instead."""
    h = (host_header or "").strip().lower()
    return h in (f"127.0.0.1:{port}", f"localhost:{port}", f"[::1]:{port}")


def is_json_content_type(value: Optional[str]) -> bool:
    return (value or "").split(";", 1)[0].strip().lower() == "application/json"


def is_loopback_url(url: str) -> bool:
    try:
        host = (urllib.parse.urlsplit(url).hostname or "").lower()
    except ValueError:
        return False
    return host in ("127.0.0.1", "localhost", "::1")


# GET /api/v1/handshake?nonce=<hex> needs no token. It answers HMAC-SHA256 proofs, one per token the listener
# accepts from the caller, so the stdio proxy can check that the listener already knows the token it is about
# to send. A program squatting on the port cannot produce a matching proof. Same format in all three servers.
HANDSHAKE_ROUTE = "api/v1/handshake"


def is_valid_handshake_nonce(nonce: Optional[str]) -> bool:
    return isinstance(nonce, str) and 32 <= len(nonce) <= 128 and all(c in "0123456789abcdef" for c in nonce)


def handshake_proof(token: str, port: int, nonce: str) -> str:
    """hex(HMAC-SHA256(key=token, msg="keysight-handshake-v1:<port>:<nonce>"))."""
    return hmac.new(token.encode("utf-8"), f"keysight-handshake-v1:{port}:{nonce}".encode("utf-8"), hashlib.sha256).hexdigest()


def token_matches(presented: str, accepted: List[str]) -> bool:
    """Constant-time comparison of a presented bearer token against every accepted token."""
    if not presented:
        return False
    ok = False
    pb = presented.encode("utf-8")
    for cand in accepted:
        if cand and hmac.compare_digest(pb, cand.encode("utf-8")):
            ok = True
    return ok


# Every config.json key with its default (spec/config.schema.json). The readOnly keys are the agent_*
# guardrails; every other key may be changed through keysight_config(action="set").
DEFAULT_CONFIG: Dict[str, Any] = {k: v["default"] for k, v in CONFIG_SCHEMA["properties"].items()}
AGENT_WRITABLE_CONFIG_KEYS = frozenset(k for k, v in CONFIG_SCHEMA["properties"].items() if not v.get("readOnly"))

# When config.json exists but cannot be parsed, these guardrails fail closed instead of falling back to
# their defaults, and load_config() reports the reason under CONFIG_ERROR_KEY (never written to disk).
FAIL_CLOSED_CONFIG: Dict[str, Any] = {"agent_mcp_enabled": False, "agent_allow_hardware_flash": False, "agent_allow_remote": False}
CONFIG_ERROR_KEY = "config_error"
# Most ids custom_shortcuts.json remembers in "deleted_ids" (same limit in both native apps).
MAX_CUSTOM_SHORTCUT_TOMBSTONES = 500


def config_flag(cfg: Dict[str, Any], key: str) -> bool:
    """True only for a literal JSON true. Any other value (the string "false", a number, null) is off, so a
    mistyped guardrail such as "agent_mcp_enabled": "false" never leaves the agent API running."""
    return cfg.get(key) is True


def validate_config_value(key: str, value: Any) -> Tuple[bool, Any]:
    """Checks a keysight_config(action="set") value against spec/config.schema.json and returns (ok, value
    to store). Booleans must be JSON booleans and strings JSON strings (enum values match case-insensitively
    and are stored in their spec spelling); numbers must be finite JSON numbers (integers whole numbers) and
    are clamped to the schema's minimum/maximum. Anything else is rejected."""
    prop = CONFIG_SCHEMA["properties"].get(key)
    if prop is None:
        return False, None
    kind = prop.get("type")
    if kind == "boolean":
        return (True, value) if isinstance(value, bool) else (False, None)
    if kind == "string":
        if not isinstance(value, str):
            return False, None
        options = prop.get("enum")
        if options:
            wanted = value.strip().lower()
            match = next((o for o in options if o.lower() == wanted), None)
            return (match is not None), match
        return True, value
    if kind in ("number", "integer"):
        if isinstance(value, bool) or not isinstance(value, (int, float)):
            return False, None
        if isinstance(value, float):
            if not math.isfinite(value):
                return False, None
            if kind == "integer":
                if not value.is_integer():
                    return False, None
                value = int(value)
        if prop.get("minimum") is not None:
            value = max(prop["minimum"], value)
        if prop.get("maximum") is not None:
            value = min(prop["maximum"], value)
        return True, value
    return True, value


def _reject_duplicate_keys(pairs: List[Tuple[str, Any]]) -> Dict[str, Any]:
    out: Dict[str, Any] = {}
    for k, v in pairs:
        if k in out:
            raise ValueError(f"duplicate key {k!r}")
        out[k] = v
    return out


def _reject_json_constant(name: str) -> Any:
    raise ValueError(f"{name} is not valid JSON")


class ConfigUnreadableError(Exception):
    """config.json exists but cannot be parsed, so KeySight refuses to overwrite it."""


def config_unreadable_error(detail: str) -> Dict[str, Any]:
    return {
        "ok": False,
        "error": "config_unreadable",
        "detail": detail,
        "hint": "config.json exists but cannot be parsed. KeySight will not overwrite it; the user must fix or remove ~/.config/keysight/config.json by hand.",
    }


def agent_disabled_response(cfg: Dict[str, Any]) -> Dict[str, Any]:
    if cfg.get(CONFIG_ERROR_KEY):
        return {"ok": False, "error": "agent_mcp_disabled", "reason": "config_unreadable", "detail": cfg[CONFIG_ERROR_KEY],
                "hint": "config.json cannot be parsed, so the agent API is off until the user fixes it."}
    return {"ok": False, "error": "agent_mcp_disabled", "hint": "Set agent_mcp_enabled=true in ~/.config/keysight/config.json."}

# Built-in portable curated catalog for standalone/headless mode (when GUI app is not running)
CURATED_PROFILES: List[Dict[str, Any]] = [
    {"id": "layer.keysight", "display_name": "KeySight Overlay & Trainer", "short_name": "KeySight", "is_global_layer": True, "summary": "Context HUD, Hold-Peek, Live Trainer, Spatial X-Ray, Practice Strip & Keychron Studio."},
    {"id": "layer.system", "display_name": "OS System & Power", "short_name": "System", "is_global_layer": True, "summary": "Lock screen, display sleep, virtual desktops, screenshots, clipboard history & text editing."},
    {"id": "layer.tiling", "display_name": "Window Tiling (SpaceWin / Spaceman)", "short_name": "Tiling", "is_global_layer": True, "summary": "Vim-style focus (Alt+H/J/K/L), move/swap tiles, float, flip split axis, resize & balance."},
    {"id": "layer.keychron", "display_name": "Keychron Q12 HE Firmware", "short_name": "Q12 HE", "is_global_layer": True, "summary": "USB Raw HID VIA v12 8-layer EEPROM, rotary knob, wireless channels & hardware macros."},
    {"id": "Antigravity", "display_name": "Antigravity", "short_name": "Antigravity", "is_global_layer": False, "summary": "Agent conversations, side panel, overview, inline quoting, splits & integrated terminal."},
    {"id": "Code", "display_name": "VS Code", "short_name": "VS Code", "is_global_layer": False, "summary": "Command Palette, multi-cursor, Go to Symbol, refactor & integrated terminal."},
    {"id": "chrome", "display_name": "Google Chrome", "short_name": "Chrome", "is_global_layer": False, "summary": "Tabs, Omnibox, DevTools, Tab Search, reopen closed tabs & installed extension hotkeys."},
    {"id": "terminal", "display_name": "Terminal / Ghostty / tmux", "short_name": "Terminal", "is_global_layer": False, "summary": "Split panes, tabs, scrollback search, command palette & tmux prefix chords."},
    {"id": "1Password", "display_name": "1Password 8", "short_name": "1Password", "is_global_layer": False, "summary": "Quick Access, universal autofill, password/TOTP copy & vault lock."},
]


# Where a catalog entry's text comes from. Anything that is not KeySight's own curated catalog was written by
# someone else (other apps' menus and configs, extensions, scripts, or whoever saved a custom shortcut), so it
# reaches agents as data: tagged with its provenance, stripped of control and invisible formatting characters,
# and length-limited. The same rules apply in the Swift and C# servers.
PROVENANCE_CURATED = "curated"
PROVENANCE_USER = "user"
PROVENANCE_THIRD_PARTY = "third_party_untrusted"
UNTRUSTED_TITLE_MAX = 160
UNTRUSTED_TEXT_MAX = 400
UNTRUSTED_NAME_MAX = 80


def untrusted_text(value: Any, max_len: int) -> str:
    """Control, format (zero-width, bidi, tag) and line/paragraph-separator characters become spaces, runs of
    whitespace collapse to one space, and the result is cut to max_len code points (ending in an ellipsis)."""
    s = "".join(" " if unicodedata.category(c) in ("Cc", "Cf", "Zl", "Zp") else c for c in str(value or ""))
    s = " ".join(s.split())
    return s if len(s) <= max_len else s[: max_len - 1].rstrip() + "…"


def _s(sid: str, app_id: str, app_name: str, cat: str, title: str, desc: str, tokens: List[str],
       source: str = "Curated", essential: bool = False, is_global: bool = False, keywords: Optional[List[str]] = None) -> Dict[str, Any]:
    if source != "Curated":
        app_name = untrusted_text(app_name, UNTRUSTED_NAME_MAX)
        cat = untrusted_text(cat, UNTRUSTED_NAME_MAX)
        title = untrusted_text(title, UNTRUSTED_TITLE_MAX)
        desc = untrusted_text(desc, UNTRUSTED_TEXT_MAX)
    return {
        "id": sid,
        "app_id": app_id,
        "app_name": app_name,
        "category": cat,
        "title": title,
        "description": desc,
        "tokens": tokens,
        "key_string": " ".join(tokens),
        "source": source,
        "provenance": PROVENANCE_CURATED if source == "Curated" else PROVENANCE_USER if source == "Custom" else PROVENANCE_THIRD_PARTY,
        "essential": essential,
        "is_global": is_global,
        "is_custom": source == "Custom",
        "is_overridden": False,
        "is_disabled": False,
        "keywords": keywords or [title.lower(), app_name.lower()],
    }


def build_curated_shortcuts() -> List[Dict[str, Any]]:
    is_mac = platform.system() == "Darwin"
    mod = "⌘" if is_mac else "Ctrl"
    alt = "⌥" if is_mac else "Alt"
    hyp = ["⌃", "⌥", "⌘"] if is_mac else ["Ctrl", "Alt", "Win"]
    return [
        _s("ks.toggle_hud", "layer.keysight", "KeySight", "Overlay & Peek", "Toggle Pinned Context HUD",
           "Opens or closes the interactive searchable shortcut overlay for the active app + global layers.", hyp + ["/"], "LiveConfig", True, True, ["keysight", "hud", "overlay", "shortcuts"]),
        _s("ks.trainer", "layer.keysight", "KeySight", "Training & Studio", "Open Interactive Live Trainer Arena",
           "Launches safe keypress practice, 4-Choice Speed Quiz, Guided Tours & SM-2 analytics.", hyp + ["L"], "LiveConfig", True, True, ["train", "practice", "quiz", "sm2"]),
        _s("ks.xray", "layer.keysight", "KeySight", "Overlay & Peek", "Toggle Spatial X-Ray On-UI Badges",
           "Floats keycap badges directly over visible toolbar and window controls.", hyp + ["X"], "LiveConfig", True, True, ["xray", "badges", "spatial"]),
        _s("ks.strip", "layer.keysight", "KeySight", "Training & Studio", "Toggle Always-On Pinned Practice Strip",
           "Shows or hides the whisper-thin floating strip of pinned shortcuts.", hyp + ["H"], "LiveConfig", True, True, ["strip", "pinned", "practice"]),
        _s("ks.keychron", "layer.keysight", "KeySight", "Training & Studio", "Open Keychron Q12 HE Firmware Studio",
           "Live USB Raw HID VIA v12 8-layer keymap, rotary knob, macros M0-M15 & EEPROM backup.", hyp + ["G"], "LiveConfig", True, True, ["keychron", "q12", "firmware", "via"]),
        _s("sys.lock_screen", "layer.system", "OS System", "Power & Security", "Lock Screen Immediately",
           "Immediately locks the workstation without suspending background tasks.", ["⌃", "⌘", "Q"] if is_mac else ["Win", "L"], "System", True, True, ["lock", "security", "away"]),
        _s("sys.screenshot", "layer.system", "OS System", "Capture", "Capture Screen Region",
           "Captures a selected screen region to clipboard or file.", ["⌘", "⇧", "4"] if is_mac else ["Win", "Shift", "S"], "System", True, True, ["screenshot", "snip", "capture"]),
        _s("sys.clipboard", "layer.system", "OS System", "Clipboard", "Clipboard History",
           "Opens multi-item clipboard history.", ["⌘", "Shift", "V"] if is_mac else ["Win", "V"], "System", True, True, ["clipboard", "history", "paste"]),
        _s("tile.focus_left", "layer.tiling", "Tiling WM", "Focus Navigation", "Focus Tile Left",
           "Moves keyboard focus to the tiled window directly to the left.", [alt, "H"], "LiveConfig", True, True, ["tiling", "spacewin", "spaceman", "focus", "left"]),
        _s("tile.focus_down", "layer.tiling", "Tiling WM", "Focus Navigation", "Focus Tile Down",
           "Moves keyboard focus to the tiled window directly below.", [alt, "J"], "LiveConfig", True, True, ["tiling", "spacewin", "spaceman", "focus", "down"]),
        _s("tile.focus_up", "layer.tiling", "Tiling WM", "Focus Navigation", "Focus Tile Up",
           "Moves keyboard focus to the tiled window directly above.", [alt, "K"], "LiveConfig", True, True, ["tiling", "spacewin", "spaceman", "focus", "up"]),
        _s("tile.focus_right", "layer.tiling", "Tiling WM", "Focus Navigation", "Focus Tile Right",
           "Moves keyboard focus to the tiled window directly to the right.", [alt, "L"], "LiveConfig", True, True, ["tiling", "spacewin", "spaceman", "focus", "right"]),
        _s("tile.flip_axis", "layer.tiling", "Tiling WM", "Layout", "Flip Split Axis",
           "Toggles split orientation between horizontal and vertical.", [alt, "/"], "LiveConfig", True, True, ["tiling", "flip", "split"]),
        _s("tile.toggle_float", "layer.tiling", "Tiling WM", "Layout", "Toggle Float Window",
           "Floats or re-tiles the currently focused window.", [alt, "Shift", "Space"], "LiveConfig", True, True, ["tiling", "float", "untile"]),
        _s("kc.knob_vol", "layer.keychron", "Keychron Q12 HE", "Rotary Knob", "Turn Rotary Knob (Volume)",
           "Adjusts audio volume using the southpaw rotary encoder.", ["Vol+", "/", "Vol-"], "Keychron", True, True, ["keychron", "knob", "volume"]),
        _s("kc.knob_mute", "layer.keychron", "Keychron Q12 HE", "Rotary Knob", "Press Rotary Knob (Mute)",
           "Mutes or unmutes audio when clicking the rotary encoder.", ["Mute"], "Keychron", True, True, ["keychron", "knob", "mute"]),
        _s("agy.new_conversation", "Antigravity", "Antigravity", "Conversations", "New Conversation",
           "Starts a fresh Antigravity agent conversation.", [mod, "N"], "Curated", True, False, ["antigravity", "chat", "new"]),
        _s("agy.search_conversations", "Antigravity", "Antigravity", "Search & Palettes", "Search & Switch Conversations",
           "Opens Conversation Picker to fuzzy-jump across titles and prompts.", [mod, "K"], "Curated", True, False, ["antigravity", "search", "conversation"]),
        _s("agy.command_palette", "Antigravity", "Antigravity", "Search & Palettes", "Command Palette",
           "Opens the full Antigravity / IDE command palette.", [mod, "Shift", "P"], "Curated", True, False, ["antigravity", "palette", "commands"]),
        _s("agy.prev_next_conversation", "Antigravity", "Antigravity", "Conversations", "Previous / Next Conversation",
           "Steps rapidly up or down through conversations in the left sidebar.", [alt, "↑", "/", "↓"], "Curated", True, False, ["antigravity", "switch", "conversation"]),
        _s("vsc.palette", "Code", "VS Code", "Palettes", "Command Palette",
           "Opens VS Code Command Palette.", [mod, "Shift", "P"], "Curated", True, False, ["vscode", "palette"]),
        _s("vsc.quick_open", "Code", "VS Code", "Navigation", "Quick Open File",
           "Fuzzy-opens any file in the current workspace.", [mod, "P"], "Curated", True, False, ["vscode", "file", "open"]),
        _s("vsc.terminal", "Code", "VS Code", "Terminal", "Toggle Integrated Terminal",
           "Shows or hides the integrated terminal panel.", ["Ctrl", "`"], "Curated", True, False, ["vscode", "terminal"]),
        _s("chr.tab_search", "chrome", "Google Chrome", "Tabs", "Tab Search",
           "Fuzzy-searches all open and recently closed browser tabs.", [mod, "Shift", "A"], "Curated", True, False, ["chrome", "tabs", "search"]),
        _s("chr.omnibox", "chrome", "Google Chrome", "Navigation", "Focus Address Bar (Omnibox)",
           "Highlights URL bar for instant navigation or search.", [mod, "L"], "Curated", True, False, ["chrome", "url", "omnibox"]),
        _s("chr.devtools", "chrome", "Google Chrome", "DevTools", "Toggle DevTools",
           "Opens or closes Chrome Developer Tools.", ["⌥", "⌘", "I"] if is_mac else ["Ctrl", "Shift", "I"], "Curated", True, False, ["chrome", "devtools", "inspect"]),
        _s("term.new_tab", "terminal", "Terminal", "Tabs", "New Terminal Tab",
           "Opens a new shell tab.", [mod, "T"] if is_mac else ["Ctrl", "Shift", "T"], "Curated", True, False, ["terminal", "tab", "new"]),
        _s("term.find", "terminal", "Terminal", "Search", "Search Scrollback",
           "Searches terminal scrollback history.", [mod, "F"] if is_mac else ["Ctrl", "Shift", "F"], "Curated", True, False, ["terminal", "find", "search"]),
        _s("1p.quick_access", "1Password", "1Password 8", "Vault", "1Password Quick Access",
           "Summons global 1Password Quick Access search.", ["⌘", "Shift", "Space"] if is_mac else ["Ctrl", "Shift", "Space"], "Curated", True, True, ["1password", "passwords", "vault"]),
    ]


def utc_now_iso() -> str:
    return datetime.datetime.now(datetime.timezone.utc).isoformat().replace("+00:00", "Z")


def record_activity_day(stats: Dict[str, Any], today: Optional[datetime.date] = None) -> bool:
    """Count a local day as active in trainer stats (daily_streak_days / last_active_day).

    Called when a drill is recorded, never at load, matching the native apps: launching alone is not
    activity, and a long-running process rolls the streak over at midnight. True when anything changed.
    """
    day = today or datetime.date.today()
    today_s = day.isoformat()
    last = str(stats.get("last_active_day") or "")
    if last == today_s:
        return False
    yesterday_s = (day - datetime.timedelta(days=1)).isoformat()
    try:
        streak = max(1, int(stats.get("daily_streak_days", 1)))
    except (TypeError, ValueError):
        streak = 1
    stats["daily_streak_days"] = streak + 1 if last == yesterday_s else 1
    stats["last_active_day"] = today_s
    return True


def parse_tokens(val: Any) -> List[str]:
    if isinstance(val, list):
        return [str(x).strip() for x in val if str(x).strip()]
    if isinstance(val, str):
        raw = val.strip()
        if not raw:
            return []
        if raw == "+":
            return ["+"]
        ends_plus = raw.endswith("++")
        parts = [p.strip() for p in re.split(r"[\+\s]+", raw) if p.strip()]
        norm: List[str] = []
        for p in parts:
            pl = p.lower()
            if pl in ("ctrl", "control", "⌃"):
                norm.append("Ctrl")
            elif pl in ("alt", "opt", "option", "⌥"):
                norm.append("Alt")
            elif pl in ("shift", "⇧"):
                norm.append("Shift")
            elif pl in ("win", "super", "meta", "cmd", "command", "⌘"):
                norm.append("Cmd" if platform.system() == "Darwin" else "Win")
            else:
                norm.append(p.upper() if len(p) == 1 else p)
        if ends_plus:
            norm.append("+")
        return norm
    return []


_MODIFIER_TOKENS = {"ctrl", "control", "⌃", "alt", "opt", "option", "⌥", "shift", "⇧",
                    "win", "super", "meta", "cmd", "command", "⌘", "hyper", "✦"}

# One name per physical modifier, whichever platform spelled it (Win and Cmd are the same key position).
_MODIFIER_CANON = {"ctrl": "ctrl", "control": "ctrl", "⌃": "ctrl", "alt": "alt", "opt": "alt", "option": "alt",
                   "⌥": "alt", "shift": "shift", "⇧": "shift", "win": "meta", "super": "meta", "meta": "meta",
                   "cmd": "meta", "command": "meta", "⌘": "meta", "hyper": "hyper", "✦": "hyper"}


def chord_signature(tokens: List[Any]) -> str:
    """Conflict key for a token list that does not depend on how it was spelled: Ctrl/⌃, Alt/Opt/⌥, Shift/⇧ and
    Win/Cmd/⌘ each map to one name, modifier order within a step does not matter, and keys compare
    case-insensitively. The steps of a multi-step sequence ("then") keep their order."""
    steps: List[List[str]] = [[]]
    for t in tokens:
        tl = str(t).strip().lower()
        if tl == "then":
            steps.append([])
        elif tl:
            steps[-1].append(tl)
    out: List[str] = []
    for step in steps:
        mods = sorted({_MODIFIER_CANON[t] for t in step if t in _MODIFIER_CANON})
        keys = [t for t in step if t not in _MODIFIER_CANON]
        out.append("+".join(mods + keys))
    return " then ".join(out)


def parse_key_sequence(raw: Any) -> List[str]:
    """A VS Code-style key sequence ("ctrl+k ctrl+s", "ctrl+k v") becomes each chord's tokens joined by "then", so
    conflict detection never treats it as the single chords Ctrl+K and Ctrl+S. Anything else is one chord
    (parse_tokens); spaces around '+' ("Ctrl + K") still mean one chord."""
    if not isinstance(raw, str):
        return parse_tokens(raw)
    steps = raw.split()
    if len(steps) > 1:
        parsed = [parse_tokens(st) for st in steps]
        every_step_has_key = all(any(t.lower() not in _MODIFIER_TOKENS for t in toks) for toks in parsed)
        no_dangling_plus = all(not st.startswith("+") and (not st.endswith("+") or st.endswith("++")) for st in steps)
        if every_step_has_key and no_dangling_plus:
            out: List[str] = []
            for i, toks in enumerate(parsed):
                if i:
                    out.append("then")
                out.extend(toks)
            return out
    return parse_tokens(raw)


# Ids of live VS Code / Antigravity keybindings.json entries. The rule is shared with the Swift and C# apps and
# pinned by spec/live_keybinding_ids.json: the id names the entry's content (command and when clause, plus the
# key only when that pair occurs more than once), so editing other lines of the file never moves overrides,
# pins or trainer cards to a different command.
LIVE_IDE_APP_SLUGS = {"Antigravity": "antigravity", "Code": "vscode"}
LIVE_ID_SCHEME = 2
LEGACY_LIVE_ID_RE = re.compile(r"^ide\.live\.(?:antigravity|code|vscode)\.\d{1,6}$", re.IGNORECASE)


def fnv1a64_hex(text: str) -> str:
    """64-bit FNV-1a of the UTF-8 bytes, as 16 lower-case hex digits."""
    h = 0xCBF29CE484222325
    for b in text.encode("utf-8"):
        h = ((h ^ b) * 0x100000001B3) & 0xFFFFFFFFFFFFFFFF
    return f"{h:016x}"


def keybinding_entries(arr: Any) -> List[Tuple[int, str, str, str]]:
    """(array index, key, command, when) for every keybindings.json entry that binds a key to a command, in file
    order. Removals ("-command") and entries without a string key and command are left out."""
    out: List[Tuple[int, str, str, str]] = []
    if not isinstance(arr, list):
        return out
    for idx, e in enumerate(arr):
        if not isinstance(e, dict):
            continue
        key, cmd, when = e.get("key"), e.get("command"), e.get("when")
        if not isinstance(key, str) or not isinstance(cmd, str):
            continue
        key, cmd = key.strip(), cmd.strip()
        if not key or not cmd or cmd.startswith("-"):
            continue
        out.append((idx, key, cmd, when if isinstance(when, str) else ""))
    return out


def live_keybinding_ids(app_slug: str, entries: List[Tuple[int, str, str, str]]) -> List[str]:
    """One stable id per entry of keybinding_entries(), in the same order."""
    bases = [f"{cmd}\n{' '.join(when.split())}" for _, _, cmd, when in entries]
    counts: Dict[str, int] = {}
    for b in bases:
        counts[b] = counts.get(b, 0) + 1
    seen: Dict[str, int] = {}
    ids: List[str] = []
    for (_, key, _, _), base in zip(entries, bases):
        material = base if counts[base] == 1 else f"{base}\n{' '.join(key.lower().split())}"
        n = seen.get(material, 0) + 1
        seen[material] = n
        if n > 1:
            material = f"{material}\n{n}"
        ids.append(f"ide.live.{app_slug}.{fnv1a64_hex(material)}")
    return ids


def remap_legacy_live_ids(cards: Dict[str, Any], id_lists: Iterable[List[str]], legacy_to_new: Dict[str, str]) -> int:
    """Moves state stored under positional ide.live ids (before LIVE_ID_SCHEME 2) to the stable ids.
    legacy_to_new is keyed by lower-cased legacy id. An entry already stored under the new id is kept."""
    moved = 0
    for old in [k for k in cards if LEGACY_LIVE_ID_RE.match(k)]:
        new = legacy_to_new.get(old.lower())
        if new is None:
            continue
        card = cards.pop(old)
        cards.setdefault(new, card)
        moved += 1
    for ids in id_lists:
        out: List[str] = []
        for sid in ids:
            new = legacy_to_new.get(sid.lower()) if isinstance(sid, str) and LEGACY_LIVE_ID_RE.match(sid) else None
            if new is not None:
                moved += 1
                sid = new
            if sid not in out:
                out.append(sid)
        ids[:] = out
    return moved


def live_ide_shortcuts(arr: Any, app_id: str, app_name: str) -> Tuple[List[Dict[str, Any]], Dict[str, str]]:
    """Shortcut items for a parsed keybindings.json array, plus a map from the positional ids this server used
    before LIVE_ID_SCHEME 2 (lower-cased) to the stable ids, for the one-time trainer stats migration."""
    entries = keybinding_entries(arr)
    ids = live_keybinding_ids(LIVE_IDE_APP_SLUGS.get(app_id, app_id.lower()), entries)
    items: List[Dict[str, Any]] = []
    legacy: Dict[str, str] = {}
    for (idx, key, cmd, _), sid in zip(entries, ids):
        legacy[f"ide.live.{app_id.lower()}.{idx}"] = sid
        toks = parse_key_sequence(key)
        if toks:
            items.append(_s(sid, app_id, app_name, "Live User Keybindings", cmd,
                            f"Live custom binding from {app_name} keybindings.json.", toks, "LiveConfig", False, False,
                            [cmd.lower(), app_name.lower()]))
    return items, legacy


def encode_qmk_keycode(raw: Any) -> Optional[int]:
    if isinstance(raw, int):
        return raw if 0 <= raw <= 0xFFFF else None
    s = str(raw or "").strip()
    if not s:
        return None
    if s.lower().startswith("0x"):
        try:
            v = int(s[2:], 16)
            return v if 0 <= v <= 0xFFFF else None
        except ValueError:
            return None
    if s.isdigit():
        v = int(s)
        return v if 0 <= v <= 0xFFFF else None
    if s.upper() in LABEL_TO_HID:
        return LABEL_TO_HID[s.upper()]
    toks = parse_tokens(s)
    if not toks:
        return None
    mod_bits = 0
    key_tok = ""
    for t in toks:
        tl = t.lower()
        if tl in ("ctrl", "control"):
            mod_bits |= 0x01
        elif tl == "shift":
            mod_bits |= 0x02
        elif tl in ("alt", "opt", "option"):
            mod_bits |= 0x04
        elif tl in ("win", "cmd", "command", "super", "meta"):
            mod_bits |= 0x08
        else:
            key_tok = t.upper()
    if key_tok in SHIFTED_SYMBOL_TO_HID:
        return ((mod_bits | 0x02) << 8) | SHIFTED_SYMBOL_TO_HID[key_tok]
    hid = LABEL_TO_HID.get(key_tok)
    if hid is None:
        return None
    return (mod_bits << 8) | hid


def decode_qmk_keycode(code: int) -> Tuple[str, str]:
    if code == 0x0000:
        return "None", "Unassigned (KC_NO)"
    if code == 0x0001:
        return "Transparent", "Transparent (KC_TRNS)"
    if code <= 0x00FF:
        lbl = HID_LABELS.get(code, f"0x{code:04X}")
        return lbl, f"HID Key {lbl}"
    if 0x0100 <= code <= 0x1FFF:
        mods = (code >> 8) & 0x1F
        basic = code & 0xFF
        toks = []
        if mods & 0x01:
            toks.append("Ctrl")
        if mods & 0x04:
            toks.append("Alt")
        if mods & 0x02:
            toks.append("Shift")
        if mods & 0x08:
            toks.append("Win")
        toks.append(HID_LABELS.get(basic, f"0x{basic:02X}"))
        joined = "+".join(toks)
        return joined, f"Hardware Chord {joined}"
    if 0x7700 <= code <= 0x771F:
        idx = code - 0x7700
        return f"M{idx}", f"Hardware Macro M{idx}"
    return f"0x{code:04X}", f"QMK Custom (0x{code:04X})"


# ---------------------------------------------------------------------------
# KeySight Standalone / Fallback Engine (Backed by ~/.config/keysight/)
# ---------------------------------------------------------------------------

class KeySightStore:
    def __init__(self, config_dir: Optional[Path] = None) -> None:
        self._explicit_dir = config_dir
        self._lock = threading.RLock()
        self._overlay_state: Dict[str, Any] = {
            "hud_visible": False,
            "peek_mode": False,
            "scope": "ActivePlus",
            "search_query": "",
            "selected_app_filter": "",
            "xray_active": False,
            "pinned_strip_visible": False,
            "trainer_open": False,
        }
        self._live_extra: List[Dict[str, Any]] = []
        self._synced_sources: List[str] = []
        self._sse_listeners: List[Any] = []
        self._sse_lock = threading.Lock()
        self._last_config_error: Optional[str] = None
        self.reload_live_parsers()

    @property
    def config_dir(self) -> Path:
        if self._explicit_dir is not None:
            return self._explicit_dir
        env_d = os.environ.get("KEYSIGHT_CONFIG_DIR", "").strip()
        if env_d:
            return Path(env_d).expanduser().resolve()
        return Path.home() / ".config" / "keysight"

    @property
    def config_path(self) -> Path:
        return self.config_dir / "config.json"

    @property
    def custom_shortcuts_path(self) -> Path:
        return self.config_dir / "custom_shortcuts.json"

    @property
    def trainer_stats_path(self) -> Path:
        return self.config_dir / "trainer_stats.json"

    @property
    def keychron_profiles_path(self) -> Path:
        return self.config_dir / "keychron_profiles.json"

    @property
    def keychron_backups_dir(self) -> Path:
        return self.config_dir / "keychron-backups"

    def _read_json(self, path: Path) -> Any:
        try:
            if path.exists():
                return json.loads(path.read_text(encoding="utf-8"))
        except Exception:
            pass
        return None

    def _write_json(self, path: Path, data: Any) -> None:
        """Atomic write into an owner-only folder; the file is created 0600 on POSIX. The temp file name is
        unique per write, so other processes writing the same file (a desktop app, a second server) never
        share it. Raises OSError when the write fails; the target is then left as it was."""
        with self._lock:
            ensure_private_dir(path.parent)
            tmp = path.with_name(f".{path.name}.{os.getpid()}.{uuid.uuid4().hex}.tmp")
            fd = os.open(str(tmp), os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
            try:
                with os.fdopen(fd, "w", encoding="utf-8") as fh:
                    fh.write(json.dumps(data, indent=2, sort_keys=True) + "\n")
                os.replace(tmp, path)
            except BaseException:
                try:
                    os.unlink(tmp)
                except OSError:
                    pass
                raise

    def _read_config_file(self) -> Tuple[Optional[Dict[str, Any]], Optional[str]]:
        """(contents, None) for a readable config.json, (None, None) when there is none, and
        (None, reason) when it exists but cannot be read or is not a JSON object."""
        path = self.config_path
        try:
            text = path.read_text(encoding="utf-8-sig")
        except FileNotFoundError:
            return None, None
        except OSError as e:
            return None, f"{path.name} cannot be read: {e.strerror or e}"
        try:
            # Strict like the C# loader: a duplicated key (for example "agent_mcp_enabled": false added above an
            # older true) or NaN/Infinity makes the file unusable instead of silently keeping the last value.
            raw = json.loads(text, object_pairs_hook=_reject_duplicate_keys, parse_constant=_reject_json_constant)
        except ValueError as e:
            return None, f"{path.name} is not valid JSON: {e}"
        if not isinstance(raw, dict):
            return None, f"{path.name} must contain a JSON object"
        return raw, None

    def load_config(self) -> Dict[str, Any]:
        """Defaults merged with config.json. If config.json exists but cannot be used, the agent_*
        guardrails fail closed (API off, no flashing, no remote access) and CONFIG_ERROR_KEY says why."""
        cfg = copy.deepcopy(DEFAULT_CONFIG)
        raw, err = self._read_config_file()
        if err:
            cfg.update(FAIL_CLOSED_CONFIG)
            cfg[CONFIG_ERROR_KEY] = err
            if err != self._last_config_error:
                print(f"KeySight: {err}. The agent API stays off and config.json will not be overwritten until it is fixed.", file=sys.stderr)
            self._last_config_error = err
            return cfg
        self._last_config_error = None
        if raw:
            for k, v in raw.items():
                if k != CONFIG_ERROR_KEY:
                    cfg[k] = v
        return cfg

    def save_config(self, cfg: Dict[str, Any]) -> None:
        """Writes config.json. Raises ConfigUnreadableError instead of replacing a config.json that
        exists but cannot be parsed, so the user's hand-written settings are never lost."""
        with self._lock:
            _, err = self._read_config_file()
            if err:
                raise ConfigUnreadableError(err)
            self._write_json(self.config_path, {k: v for k, v in cfg.items() if k != CONFIG_ERROR_KEY})

    def resolve_port(self, cfg: Optional[Dict[str, Any]] = None) -> int:
        env_p = os.environ.get("KEYSIGHT_MCP_PORT", "").strip()
        if env_p.isdigit() and 1024 <= int(env_p) <= 65535:
            return int(env_p)
        c = cfg if cfg is not None else self.load_config()
        try:
            p = int(c.get("agent_mcp_port", DEFAULT_PORT))
            return p if 1024 <= p <= 65535 else DEFAULT_PORT
        except Exception:
            return DEFAULT_PORT

    def resolve_token(self, cfg: Optional[Dict[str, Any]] = None) -> str:
        """Explicitly configured token (KEYSIGHT_MCP_TOKEN, else agent_remote_token); '' when unset."""
        env_t = os.environ.get("KEYSIGHT_MCP_TOKEN", "").strip()
        if env_t:
            return env_t
        c = cfg if cfg is not None else self.load_config()
        return str(c.get("agent_remote_token", "") or "").strip()

    @property
    def local_token_path(self) -> Path:
        return self.config_dir / LOCAL_TOKEN_FILENAME

    def load_or_create_local_token(self) -> str:
        """Per-install random token required on every loopback request. Stored in an owner-only
        file (0600 on POSIX; on Windows it inherits the user-profile ACL and the native app
        re-applies a current-user-only ACL). Returns '' only if the file cannot be read or written."""
        path = self.local_token_path
        with self._lock:
            for attempt in range(4):
                try:
                    tok = path.read_text(encoding="utf-8").strip()
                except FileNotFoundError:
                    tok = None
                except OSError:
                    time.sleep(0.05)  # locked by another KeySight process that is writing it
                    continue
                if tok is not None:
                    if is_well_formed_local_token(tok):
                        if os.name == "posix":
                            try:
                                if stat.S_IMODE(os.stat(path).st_mode) & 0o077:
                                    os.chmod(path, 0o600)
                            except OSError:
                                pass
                        return tok
                    if attempt < 2:
                        time.sleep(0.05)  # possibly mid-write by another process: look again
                        continue
                    try:
                        os.remove(path)  # empty or corrupt: regenerate
                    except OSError:
                        return ""
                try:
                    ensure_private_dir(path.parent)
                    fd = os.open(str(path), os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
                except FileExistsError:
                    continue
                except OSError:
                    return ""
                try:
                    fresh = secrets.token_hex(32)
                    with os.fdopen(fd, "w", encoding="utf-8", newline="\n") as fh:
                        fh.write(fresh + "\n")
                    return fresh
                except OSError:
                    return ""
            return ""

    def accepted_tokens(self, cfg: Optional[Dict[str, Any]], is_loopback: bool) -> List[str]:
        """Tokens the HTTP server accepts. KEYSIGHT_MCP_TOKEN (when set) is the only accepted token.
        Otherwise loopback callers may present the per-install token or agent_remote_token, and
        non-loopback callers must present agent_remote_token. A non-loopback caller is only ever
        accepted with a token of at least REMOTE_TOKEN_MIN_LENGTH characters."""
        env_t = os.environ.get("KEYSIGHT_MCP_TOKEN", "").strip()
        if env_t:
            return [env_t] if is_loopback or is_strong_remote_token(env_t) else []
        c = cfg if cfg is not None else self.load_config()
        out: List[str] = []
        remote = str(c.get("agent_remote_token", "") or "").strip()
        if remote and (is_loopback or is_strong_remote_token(remote)):
            out.append(remote)
        if is_loopback:
            local = self.load_or_create_local_token()
            if local:
                out.append(local)
        return out

    def resolve_client_token(self, cfg: Optional[Dict[str, Any]] = None, for_loopback: bool = True) -> str:
        """Token a local client (stdio proxy, --print-config) should send. The per-install token is
        only ever offered to loopback URLs."""
        explicit = self.resolve_token(cfg)
        if explicit:
            return explicit
        return self.load_or_create_local_token() if for_loopback else ""

    def redact_config(self, cfg: Dict[str, Any]) -> Dict[str, Any]:
        out = copy.deepcopy(cfg)
        if out.get("agent_remote_token"):
            out["agent_remote_token"] = "***REDACTED***"
        if os.environ.get("KEYSIGHT_MCP_TOKEN", "").strip():
            out["env_token_override"] = "***REDACTED***"
        out["config_dir"] = str(self.config_dir)
        out["config_path"] = str(self.config_path)
        return out

    def load_custom_shortcuts(self) -> List[Dict[str, Any]]:
        raw = self._read_json(self.custom_shortcuts_path)
        arr = raw if isinstance(raw, list) else (raw.get("shortcuts", []) if isinstance(raw, dict) else [])
        out: List[Dict[str, Any]] = []
        for it in arr:
            if not isinstance(it, dict):
                continue
            toks = parse_tokens(it.get("tokens") or it.get("keys") or [])
            title = untrusted_text(it.get("title", ""), UNTRUSTED_TITLE_MAX)
            if not title or not toks:
                continue
            app_id = str(it.get("app_id", "layer.custom")).strip() or "layer.custom"
            app_name = untrusted_text(it.get("app_name", app_id), UNTRUSTED_NAME_MAX) or app_id
            out.append({
                "id": str(it.get("id") or f"custom.{uuid.uuid4().hex[:8]}"),
                "app_id": app_id,
                "app_name": app_name,
                "category": untrusted_text(it.get("category", "Custom"), UNTRUSTED_NAME_MAX),
                "title": title,
                "description": untrusted_text(it.get("description", "Custom user shortcut."), UNTRUSTED_TEXT_MAX),
                "tokens": toks,
                "key_string": " ".join(toks),
                "source": "Custom",
                "provenance": PROVENANCE_USER,
                "essential": bool(it.get("essential", False)),
                "is_global": bool(it.get("is_global", app_id.startswith("layer."))),
                "is_custom": True,
                "is_overridden": False,
                "is_disabled": False,
                "keywords": list(it.get("keywords") or [title.lower(), app_name.lower(), "custom"]),
            })
        return out

    def load_custom_shortcut_tombstones(self) -> List[str]:
        """Lower-cased ids in custom_shortcuts.json's deleted_ids. The native apps drop these from their
        state.json copy at launch, so a deleted shortcut stays deleted."""
        raw = self._read_json(self.custom_shortcuts_path)
        ids = raw.get("deleted_ids") if isinstance(raw, dict) else None
        return [str(x).lower() for x in ids if isinstance(x, str) and x.strip()] if isinstance(ids, list) else []

    def save_custom_shortcuts(self, items: List[Dict[str, Any]], deleted_ids: Iterable[str] = ()) -> None:
        """Replaces the list. Existing deleted_ids are kept, deleted_ids are added, and ids that are live
        again are dropped from it (at most MAX_CUSTOM_SHORTCUT_TOMBSTONES, newest kept)."""
        with self._lock:
            live = {str(it.get("id", "")).lower() for it in items}
            tombstones: List[str] = []
            for sid in list(self.load_custom_shortcut_tombstones()) + [str(x).lower() for x in deleted_ids]:
                if sid and sid not in live and sid not in tombstones:
                    tombstones.append(sid)
            self._write_json(self.custom_shortcuts_path, {
                "schema_version": 1,
                "updated_utc": utc_now_iso(),
                "shortcuts": items,
                "deleted_ids": tombstones[-MAX_CUSTOM_SHORTCUT_TOMBSTONES:],
            })

    def load_trainer_stats(self) -> Dict[str, Any]:
        raw = self._read_json(self.trainer_stats_path)
        if isinstance(raw, dict):
            raw.setdefault("cards", {})
            raw.setdefault("mastered_ids", [])
            raw.setdefault("pinned_ids", [])
            raw.setdefault("total_shortcuts_used_live", 0)
            raw.setdefault("total_mouse_misses_caught", 0)
            raw.setdefault("daily_streak_days", 1)
            raw.setdefault("last_active_day", "")
            return raw
        return {
            "cards": {},
            "mastered_ids": [],
            "pinned_ids": ["ks.toggle_hud", "agy.search_conversations", "sys.lock_screen"],
            "total_shortcuts_used_live": 0,
            "total_mouse_misses_caught": 0,
            "daily_streak_days": 1,
            "last_active_day": "",
            "live_id_scheme": LIVE_ID_SCHEME,
            "updated_utc": utc_now_iso(),
        }

    def save_trainer_stats(self, st: Dict[str, Any]) -> None:
        st["updated_utc"] = utc_now_iso()
        self._write_json(self.trainer_stats_path, st)

    def load_keychron_profiles(self) -> Dict[str, Any]:
        raw = self._read_json(self.keychron_profiles_path)
        if isinstance(raw, dict) and isinstance(raw.get("layers"), list):
            return raw
        return {
            "product_name": "Keychron Q12 HE",
            "vendor_id": 0x3434,
            "product_id": 0x0BC0,
            "via_protocol_version": 12,
            "layer_count": 8,
            "layers": [
                {"index": i, "name": LAYER_NAMES[i], "bindings": {}, "encoder_cw": "0x00A9", "encoder_ccw": "0x00AA"}
                for i in range(8)
            ],
            "macros": [],
            "updated_utc": utc_now_iso(),
        }

    def save_keychron_profiles(self, prof: Dict[str, Any]) -> None:
        prof["updated_utc"] = utc_now_iso()
        self._write_json(self.keychron_profiles_path, prof)

    def reload_live_parsers(self) -> None:
        extras: List[Dict[str, Any]] = []
        sources: List[str] = ["Curated Catalog"]
        home = Path.home()

        # Parse VS Code & Antigravity user keybindings.json (non-fatal JSONC tolerant)
        if platform.system() == "Windows":
            roaming = Path(os.environ.get("APPDATA", str(home / "AppData" / "Roaming")))
            ide_targets = [
                (roaming / "Antigravity" / "User" / "keybindings.json", "Antigravity", "Antigravity"),
                (roaming / "Code" / "User" / "keybindings.json", "Code", "VS Code"),
            ]
        elif platform.system() == "Darwin":
            asup = home / "Library" / "Application Support"
            ide_targets = [
                (asup / "Antigravity" / "User" / "keybindings.json", "Antigravity", "Antigravity"),
                (asup / "Code" / "User" / "keybindings.json", "Code", "VS Code"),
            ]
        else:
            ide_targets = [
                (home / ".config" / "Code" / "User" / "keybindings.json", "Code", "VS Code"),
            ]

        legacy_live_ids: Dict[str, str] = {}
        for path, app_id, app_name in ide_targets:
            if not path.exists():
                continue
            try:
                raw = path.read_text(encoding="utf-8", errors="ignore")
                clean = "\n".join(ln for ln in raw.splitlines() if not ln.strip().startswith("//"))
                clean = re.sub(r",\s*([}\]])", r"\1", clean)
                arr = json.loads(clean)
                if isinstance(arr, list):
                    sources.append(f"{app_name} keybindings.json")
                    items, legacy = live_ide_shortcuts(arr, app_id, app_name)
                    extras.extend(items)
                    legacy_live_ids.update(legacy)
            except Exception:
                pass

        # Parse Ghostty config if present
        ghostty_cfg = home / ".config" / "ghostty" / "config"
        if ghostty_cfg.exists():
            try:
                sources.append("~/.config/ghostty/config")
                for idx, ln in enumerate(ghostty_cfg.read_text(encoding="utf-8", errors="ignore").splitlines()):
                    t = ln.strip()
                    if not t.startswith("keybind") or t.startswith("#") or "=" not in t:
                        continue
                    rhs = t.split("=", 1)[1].strip()
                    if "=" not in rhs:
                        continue
                    chord_s, act_s = [x.strip() for x in rhs.split("=", 1)]
                    toks = parse_tokens(chord_s)
                    if toks:
                        extras.append(_s(f"gh.live.{idx}", "terminal", "Ghostty", "Live Ghostty Config", act_s,
                                         f"Live Ghostty keybind ({act_s}).", toks, "LiveConfig", False, False, ["ghostty", act_s.lower()]))
            except Exception:
                pass

        if self.custom_shortcuts_path.exists():
            sources.append("~/.config/keysight/custom_shortcuts.json")

        with self._lock:
            self._live_extra = extras
            self._synced_sources = sources
        self.migrate_legacy_live_ids(legacy_live_ids)

    def migrate_legacy_live_ids(self, legacy_to_new: Dict[str, str]) -> None:
        """Once per trainer_stats.json: moves cards, mastered and pinned ids from the positional ide.live ids of
        older releases to the stable ones (matched against the keybindings.json read now) and stamps
        live_id_scheme. Unreadable stats files are left alone."""
        with self._lock:
            st = self._read_json(self.trainer_stats_path)
            if not isinstance(st, dict) or st.get("live_id_scheme") == LIVE_ID_SCHEME:
                return
            cards = st.get("cards") if isinstance(st.get("cards"), dict) else {}
            lists = [st[k] for k in ("mastered_ids", "pinned_ids") if isinstance(st.get(k), list)]
            remap_legacy_live_ids(cards, lists, legacy_to_new)
            st["live_id_scheme"] = LIVE_ID_SCHEME
            try:
                self.save_trainer_stats(st)
            except OSError:
                pass

    def all_shortcuts(self) -> List[Dict[str, Any]]:
        seen = set()
        merged: List[Dict[str, Any]] = []
        for item in build_curated_shortcuts() + self._live_extra + self.load_custom_shortcuts():
            key = item["id"].lower()
            if key not in seen:
                seen.add(key)
                merged.append(item)
        return merged

    def detect_conflicts(self, shortcuts: List[Dict[str, Any]], app_filter: str = "") -> List[Dict[str, Any]]:
        entries: List[Dict[str, Any]] = []
        # 1. Global chord collisions
        by_global: Dict[str, List[Dict[str, Any]]] = {}
        for s in shortcuts:
            if not s.get("is_global") or s.get("is_disabled"):
                continue
            toks = s.get("tokens") or []
            if len(toks) < 2 or "/" in toks[1:-1]:
                continue
            sig = chord_signature(toks)
            by_global.setdefault(sig, []).append(s)
        for sig, grp in sorted(by_global.items()):
            if len(grp) > 1:
                distinct_apps = {g["app_id"].lower() for g in grp}
                names = " vs ".join(f"{g['app_name']}: {g['title']}" for g in grp)
                entries.append({
                    "chord": grp[0]["key_string"],
                    "owner": names,
                    "status": "CONFLICT" if len(distinct_apps) > 1 else "DUPLICATE",
                    "scope": "Global",
                    "notes": f"Multiple active global shortcuts claim the exact same chord ({grp[0]['key_string']}).",
                    "is_conflict": True,
                })

        # 2. Per-app collisions
        by_app: Dict[str, List[Dict[str, Any]]] = {}
        for s in shortcuts:
            if s.get("is_global") or s.get("is_disabled"):
                continue
            by_app.setdefault(s["app_id"].lower(), []).append(s)
        for _, items in by_app.items():
            by_chord: Dict[str, List[Dict[str, Any]]] = {}
            for s in items:
                toks = s.get("tokens") or []
                if len(toks) < 2 or "/" in toks[1:-1]:
                    continue
                sig = chord_signature(toks)
                by_chord.setdefault(sig, []).append(s)
            for _, grp in by_chord.items():
                if len(grp) > 1:
                    names = " vs ".join(g["title"] for g in grp)
                    entries.append({
                        "chord": grp[0]["key_string"],
                        "owner": f"{grp[0]['app_name']}: {names}",
                        "status": "APP SHADOW",
                        "scope": grp[0]["app_name"],
                        "notes": f"Multiple shortcuts inside {grp[0]['app_name']} share chord ({grp[0]['key_string']}).",
                        "is_conflict": True,
                    })

        if app_filter:
            af = app_filter.lower()
            entries = [e for e in entries if af in e["owner"].lower() or af in e["scope"].lower()]
        return entries

    def emit_sse(self, event_name: str, payload: Dict[str, Any]) -> None:
        line = f"event: {event_name}\ndata: {json.dumps(payload, separators=(',', ':'))}\n\n".encode("utf-8")
        with self._sse_lock:
            for q in self._sse_listeners:
                try:
                    q.put_nowait(line)
                except queue.Full:
                    pass  # a listener that stopped reading misses events instead of growing without bound

    def add_sse_listener(self) -> Optional["queue.Queue[bytes]"]:
        """Registers an SSE listener, or returns None when MAX_SSE_CLIENTS are already connected."""
        with self._sse_lock:
            if len(self._sse_listeners) >= MAX_SSE_CLIENTS:
                return None
            q: "queue.Queue[bytes]" = queue.Queue(maxsize=SSE_QUEUE_LIMIT)
            self._sse_listeners.append(q)
            return q

    def remove_sse_listener(self, q: "queue.Queue[bytes]") -> None:
        with self._sse_lock:
            if q in self._sse_listeners:
                self._sse_listeners.remove(q)

    def try_named_pipe_overlay(self, verb: str, query: str = "") -> Optional[Dict[str, Any]]:
        """Optional fast path on Windows to forward overlay actions to KeySightWin Named Pipe if running."""
        if platform.system() != "Windows":
            return None
        cmd = f"{verb} {query}".strip() if query else verb
        try:
            raw = windows_pipe_request(WINDOWS_IPC_PIPE_NAME, cmd)
            if raw:
                return json.loads(raw.decode("utf-8", errors="replace").strip())
        except Exception:
            return None
        return None


# ---------------------------------------------------------------------------
# MCP tools, resources and prompts: TOOLS_SPEC, RESOURCES_SPEC and PROMPTS_SPEC come from spec/ (see top).
# ---------------------------------------------------------------------------


class KeySightMcpEngine:
    def __init__(self, store: KeySightStore, port: int = DEFAULT_PORT, mode: str = "standalone_python") -> None:
        self.store = store
        self.port = port
        self.mode = mode
        # Set by make_http_server() from the address actually bound; reported in /.well-known/agent.json.
        self.listening_loopback_only = True
        self.listening_tls = False
        self.session_id = f"keysightpy-{uuid.uuid4().hex[:12]}"

    def status_payload(self, include_sources: bool = True) -> Dict[str, Any]:
        cfg = self.store.load_config()
        all_sc = self.store.all_shortcuts()
        custom_sc = self.store.load_custom_shortcuts()
        conflicts = self.store.detect_conflicts(all_sc)
        tr = self.store.load_trainer_stats()
        kc = self.store.load_keychron_profiles()
        cards = tr.get("cards", {})
        now_iso = utc_now_iso()
        due_cards = sum(1 for s in all_sc if s["id"] not in cards or str(cards[s["id"]].get("next_review_utc") or "") <= now_iso)
        out: Dict[str, Any] = {
            "ok": True,
            "platform": platform.system().lower(),
            "version": SERVER_VERSION,
            "mode": self.mode,
            "running": True,
            "active_app": {"name": "Headless / Standalone", "process": ""},
            # The HUD search text is what the user typed: never part of the status.
            "overlay": {k: v for k, v in copy.deepcopy(self.store._overlay_state).items() if k != "search_query"},
            "catalog": {
                "total_shortcuts": len(all_sc),
                "apps_count": len({s["app_id"] for s in all_sc} | {p["id"] for p in CURATED_PROFILES}),
                "custom_shortcuts": len(custom_sc),
                "live_menu_items": 0,
                "keychron_shortcuts": sum(len((l.get("bindings") or {})) for l in kc.get("layers", [])),
            },
            "conflicts_count": sum(1 for c in conflicts if c.get("is_conflict")),
            "trainer": {
                "mastered": len(tr.get("mastered_ids", [])),
                "pinned": len(tr.get("pinned_ids", [])),
                "tracked_cards": len(cards),
                "due_cards": due_cards,
                "daily_streak_days": int(tr.get("daily_streak_days", 1)),
            },
            "keychron": {
                "connected": False,
                "product": kc.get("product_name", "Keychron Q12 HE"),
                "via_version": int(kc.get("via_protocol_version", 12)),
                "layers": int(kc.get("layer_count", 8)),
                "hardware_flash_enabled": config_flag(cfg, "agent_allow_hardware_flash"),
            },
            "mcp": {
                "enabled": config_flag(cfg, "agent_mcp_enabled"),
                "port": self.port,
                "endpoint": f"http://127.0.0.1:{self.port}/mcp",
                "sse_endpoint": f"http://127.0.0.1:{self.port}/api/v1/events",
                "openapi_endpoint": f"http://127.0.0.1:{self.port}/openapi.json",
                "auth_required": True,
                "auth_configured": True,
            },
            "config_dir": str(self.store.config_dir),
        }
        if include_sources:
            out["live_parsers"] = list(self.store._synced_sources)
        return out

    def sse_status_payload(self) -> Dict[str, Any]:
        """The status sent over SSE: the default status without the active app, so a listener cannot
        follow which app the user is in."""
        out = self.status_payload(True)
        out.pop("active_app", None)
        return out

    def execute_tool(self, name: str, args: Dict[str, Any]) -> Tuple[bool, Dict[str, Any]]:
        try:
            return self._execute_tool(name, args)
        except OSError as e:
            # A file under ~/.config/keysight could not be written (locked, read-only, disk full): report it
            # as a failed call instead of an internal error, and never as success.
            return False, {"ok": False, "error": "write_failed", "tool": name, "detail": e.strerror or str(e),
                           "hint": "A file in ~/.config/keysight could not be written; the change was not saved."}

    def _execute_tool(self, name: str, args: Dict[str, Any]) -> Tuple[bool, Dict[str, Any]]:
        if name == "keysight_status":
            return True, self.status_payload(bool(args.get("include_sources", True)))

        if name == "keysight_search_shortcuts":
            query = str(args.get("query", "")).strip()
            app = str(args.get("app", "")).strip()
            category = str(args.get("category", "")).strip()
            keys = str(args.get("keys", "")).strip()
            global_only = bool(args.get("global_only", False))
            essential_only = bool(args.get("essential_only", False))
            include_disabled = bool(args.get("include_disabled", True))
            limit = max(1, min(200, int(args.get("limit", 25))))

            pool = self.store.all_shortcuts()
            if global_only:
                pool = [s for s in pool if s.get("is_global")]
            if essential_only:
                pool = [s for s in pool if s.get("essential")]
            if not include_disabled:
                pool = [s for s in pool if not s.get("is_disabled")]
            if app:
                al = app.lower()
                pool = [s for s in pool if al in s["app_id"].lower() or al in s["app_name"].lower()]
            if category:
                cl = category.lower()
                pool = [s for s in pool if cl in s["category"].lower()]
            if keys:
                kl = keys.lower()
                kn = " ".join(parse_tokens(keys)).lower()
                pool = [
                    s for s in pool
                    if kl in s["key_string"].lower() or (kn and kn in s["key_string"].lower()) or kl in "+".join(s["tokens"]).lower()
                ]

            if query:
                ql = query.lower()
                terms = [t for t in ql.split() if t]
                scored: List[Tuple[int, Dict[str, Any]]] = []
                for s in pool:
                    hay = f"{s['title']} {s['description']} {s['app_name']} {s['app_id']} {s['category']} {s['key_string']} {' '.join(s.get('keywords', []))}".lower()
                    if not all(t in hay for t in terms):
                        continue
                    sc = 10
                    tl = s["title"].lower()
                    if tl == ql:
                        sc += 120
                    elif tl.startswith(ql):
                        sc += 80
                    elif ql in tl:
                        sc += 50
                    if ql in s["app_name"].lower():
                        sc += 35
                    if ql in s["key_string"].lower():
                        sc += 30
                    if s.get("essential"):
                        sc += 8
                    scored.append((sc, s))
                scored.sort(key=lambda x: (-x[0], x[1]["title"].lower()))
                matched = [x[1] for x in scored]
            else:
                matched = sorted(pool, key=lambda s: (not s.get("essential"), s["app_name"].lower(), s["title"].lower()))

            return True, {
                "ok": True,
                "total_matches": len(matched),
                "returned": min(limit, len(matched)),
                "query": query,
                "app": app,
                "shortcuts": matched[:limit],
            }

        if name == "keysight_list_apps":
            include_global = bool(args.get("include_global_layers", True))
            all_sc = self.store.all_shortcuts()
            by_app: Dict[str, List[Dict[str, Any]]] = {}
            for s in all_sc:
                by_app.setdefault(s["app_id"], []).append(s)
            apps = []
            covered = set()
            for p in CURATED_PROFILES:
                if not include_global and p["is_global_layer"]:
                    continue
                covered.add(p["id"])
                lst = by_app.get(p["id"], [])
                apps.append({
                    "id": p["id"],
                    "display_name": p["display_name"],
                    "short_name": p["short_name"],
                    "is_global_layer": p["is_global_layer"],
                    "running": False,
                    "shortcut_count": len(lst),
                    "essential_count": sum(1 for x in lst if x.get("essential")),
                    "summary": p["summary"],
                })
            for aid, lst in sorted(by_app.items()):
                if aid in covered:
                    continue
                apps.append({
                    "id": aid,
                    "display_name": lst[0]["app_name"],
                    "short_name": lst[0]["app_name"],
                    "is_global_layer": all(x.get("is_global") for x in lst),
                    "running": False,
                    "shortcut_count": len(lst),
                    "essential_count": sum(1 for x in lst if x.get("essential")),
                    "summary": "Custom or live-synced profile.",
                })
            return True, {"ok": True, "count": len(apps), "apps": apps}

        if name == "keysight_audit_conflicts":
            app_f = str(args.get("app", "")).strip()
            conflicts_only = bool(args.get("conflicts_only", False))
            include_erg = bool(args.get("include_ergonomic_suggestions", True))
            all_sc = self.store.all_shortcuts()
            entries = self.store.detect_conflicts(all_sc, app_f)
            if conflicts_only:
                entries = [e for e in entries if e.get("is_conflict")]
            suggestions = []
            if include_erg:
                if not any(s.get("is_custom") for s in all_sc):
                    suggestions.append({"area": "custom_shortcuts", "suggestion": "No custom shortcuts saved yet; add personal macros via keysight_custom_shortcuts."})
                if not any(e.get("is_conflict") for e in entries):
                    suggestions.append({"area": "conflict_hygiene", "suggestion": "Zero chord collisions detected across active global and per-app layers."})
            return True, {
                "ok": True,
                "total_entries": len(entries),
                "conflicts_count": sum(1 for e in entries if e.get("is_conflict")),
                "entries": entries,
                "ergonomic_suggestions": suggestions,
            }

        if name == "keysight_overlay":
            action = str(args.get("action", "toggle")).lower()
            if action not in ("show", "hide", "toggle", "filter", "xray", "strip"):
                return False, {"ok": False, "error": "invalid_action", "action": action}
            query = str(args.get("query", "") or "")
            app = str(args.get("app", "") or "")
            scope = str(args.get("scope", "") or "")

            # Attempt Windows Named Pipe forward if running
            pipe_verb = "search" if action == "filter" else action
            pipe_reply = self.store.try_named_pipe_overlay(pipe_verb, query if action == "filter" else "")

            ov = self.store._overlay_state
            if action == "show":
                ov["hud_visible"] = True
            elif action == "hide":
                ov["hud_visible"] = False
            elif action == "toggle":
                ov["hud_visible"] = not ov["hud_visible"]
            elif action == "filter":
                ov["hud_visible"] = True
                ov["search_query"] = query
                ov["selected_app_filter"] = app
                ov["scope"] = scope or "AllApps"
            elif action == "xray":
                ov["xray_active"] = not ov["xray_active"]
            elif action == "strip":
                ov["pinned_strip_visible"] = not ov["pinned_strip_visible"]
            if scope:
                ov["scope"] = scope
            if app:
                ov["selected_app_filter"] = app
            if query:
                ov["search_query"] = query

            res = {"ok": True, "action": action, "via_named_pipe": pipe_reply is not None, **copy.deepcopy(ov)}
            if pipe_reply is None:
                res["note"] = "Recorded overlay state in standalone mode; start KeySight.app or KeySightWin.exe --tray to render on desktop."
            self.store.emit_sse("overlay", res)
            return True, res

        if name == "keysight_custom_shortcuts":
            action = str(args.get("action", "list")).lower()
            items = self.store.load_custom_shortcuts()
            if action in ("list", "export"):
                return True, {"ok": True, "action": action, "path": str(self.store.custom_shortcuts_path), "count": len(items), "shortcuts": items}
            if action == "upsert":
                title = str(args.get("title", "")).strip()
                toks = parse_tokens(args.get("tokens") if args.get("tokens") is not None else args.get("keys"))
                if not title:
                    return False, {"ok": False, "error": "missing_title"}
                if not toks:
                    return False, {"ok": False, "error": "missing_tokens"}
                sid = str(args.get("id", "")).strip() or f"custom.{uuid.uuid4().hex[:8]}"
                app_id = str(args.get("app_id", "layer.custom")).strip() or "layer.custom"
                app_name = str(args.get("app_name", app_id)).strip() or app_id
                item = _s(
                    sid, app_id, app_name,
                    str(args.get("category", "Custom")).strip() or "Custom",
                    title,
                    str(args.get("description", "Custom user shortcut.")).strip() or "Custom user shortcut.",
                    toks, "Custom", bool(args.get("essential", False)),
                    bool(args.get("is_global", app_id.startswith("layer."))),
                    list(args.get("keywords") or [title.lower(), app_name.lower(), "custom"]),
                )
                created = True
                for i, existing in enumerate(items):
                    if existing["id"].lower() == sid.lower():
                        items[i] = item
                        created = False
                        break
                if created:
                    items.append(item)
                self.store.save_custom_shortcuts(items)
                self.store.emit_sse("custom_shortcuts", {"action": "upsert", "id": sid, "count": len(items)})
                return True, {"ok": True, "created": created, "shortcut": item, "total_custom": len(items)}
            if action == "delete":
                sid = str(args.get("id", "")).strip()
                if not sid:
                    return False, {"ok": False, "error": "missing_id"}
                new_items = [x for x in items if x["id"].lower() != sid.lower()]
                if len(new_items) == len(items):
                    return False, {"ok": False, "error": "not_found", "id": sid}
                # Recorded in deleted_ids so a native app's state.json copy does not bring it back.
                self.store.save_custom_shortcuts(new_items, deleted_ids=[sid])
                self.store.emit_sse("custom_shortcuts", {"action": "delete", "id": sid, "count": len(new_items)})
                return True, {"ok": True, "deleted": sid, "remaining_custom": len(new_items)}
            if action == "import":
                arr = args.get("shortcuts")
                if not isinstance(arr, list):
                    return False, {"ok": False, "error": "missing_shortcuts_array"}
                merge = bool(args.get("merge", True))
                replaced_ids = [] if merge else [x["id"] for x in items]
                base = items if merge else []
                imported = 0
                for raw in arr:
                    if not isinstance(raw, dict):
                        continue
                    title = str(raw.get("title", "")).strip()
                    toks = parse_tokens(raw.get("tokens") if raw.get("tokens") is not None else raw.get("keys"))
                    if not title or not toks:
                        continue
                    sid = str(raw.get("id") or f"custom.{uuid.uuid4().hex[:8]}").strip()
                    app_id = str(raw.get("app_id", "layer.custom")).strip()
                    app_name = str(raw.get("app_name", app_id)).strip()
                    it = _s(sid, app_id, app_name, str(raw.get("category", "Custom")), title,
                            str(raw.get("description", "Imported custom shortcut.")), toks, "Custom",
                            False, bool(raw.get("is_global", False)), list(raw.get("keywords") or []))
                    replaced = False
                    for i, ex in enumerate(base):
                        if ex["id"].lower() == sid.lower():
                            base[i] = it
                            replaced = True
                            break
                    if not replaced:
                        base.append(it)
                    imported += 1
                self.store.save_custom_shortcuts(base, deleted_ids=replaced_ids)
                return True, {"ok": True, "imported": imported, "total_custom": len(base), "merge": merge}
            return False, {"ok": False, "error": "invalid_action", "action": action}

        if name == "keysight_trainer":
            action = str(args.get("action", "stats")).lower()
            app_f = str(args.get("app", "")).strip()
            all_sc = [s for s in self.store.all_shortcuts() if not s.get("is_disabled") and s.get("tokens")]
            pool = [s for s in all_sc if app_f.lower() in s["app_id"].lower() or app_f.lower() in s["app_name"].lower()] if app_f else all_sc
            if app_f and not pool:
                # Never fall back to the whole deck for an app that matches nothing: a typo would make
                # reset_deck wipe every card while reporting a scoped reset.
                return False, {"ok": False, "error": "app_not_found", "app": app_f,
                               "hint": "No shortcut matches this app id or name. Call keysight_list_apps for the exact names."}
            st = self.store.load_trainer_stats()
            cards: Dict[str, Dict[str, Any]] = st.setdefault("cards", {})
            mastered: List[str] = st.setdefault("mastered_ids", [])
            pinned: List[str] = st.setdefault("pinned_ids", [])

            if action == "stats":
                tc = sum(int(c.get("total_correct", 0)) for c in cards.values())
                tw = sum(int(c.get("total_wrong", 0)) for c in cards.values())
                acc = round(100.0 * tc / (tc + tw), 1) if (tc + tw) > 0 else 100.0
                now_iso = utc_now_iso()
                due = sum(1 for s in pool if s["id"] not in cards or str(cards[s["id"]].get("next_review_utc") or "") <= now_iso)
                return True, {
                    "ok": True, "action": "stats", "deck_size": len(pool), "tracked_cards": len(cards),
                    "due_cards": due, "mastered_count": len(mastered), "pinned_count": len(pinned),
                    "total_correct": tc, "total_wrong": tw, "accuracy_pct": acc,
                    "live_uses": int(st.get("total_shortcuts_used_live", 0)),
                    "mouse_misses": int(st.get("total_mouse_misses_caught", 0)),
                    "daily_streak_days": int(st.get("daily_streak_days", 1)),
                }

            if action == "next_card":
                if not pool:
                    return False, {"ok": False, "error": "empty_deck"}
                now_iso = utc_now_iso()
                mset = {x.lower() for x in mastered}
                pset = {x.lower() for x in pinned}

                def rank(s: Dict[str, Any]) -> int:
                    c = cards.get(s["id"], {})
                    is_due = (not c) or str(c.get("next_review_utc") or "") <= now_iso
                    return (
                        int(c.get("mouse_misses", 0)) * 40
                        + (20 if is_due else 0)
                        + (18 if s["id"].lower() in pset else 0)
                        + (12 if s["id"].lower() not in mset else 0)
                        + (6 if s.get("essential") else 0)
                    )

                ranked = sorted(pool, key=lambda s: (-rank(s), s["id"]))
                chosen = ranked[0]
                distractors = [x for x in pool if x["id"] != chosen["id"] and x["key_string"] != chosen["key_string"]][:3]
                choices = sorted(distractors + [chosen], key=lambda x: x["id"])
                cur = cards.get(chosen["id"], {})
                return True, {
                    "ok": True,
                    "action": "next_card",
                    "card": {
                        "shortcut_id": chosen["id"],
                        "app_id": chosen["app_id"],
                        "app_name": chosen["app_name"],
                        "category": chosen["category"],
                        "title": chosen["title"],
                        "description": chosen["description"],
                        "provenance": chosen.get("provenance", PROVENANCE_THIRD_PARTY),
                        "essential": chosen["essential"],
                        "repetitions": int(cur.get("repetitions", 0)),
                        "streak": int(cur.get("streak", 0)),
                        "ease_factor": float(cur.get("ease_factor", 2.5)),
                    },
                    "choices": [{"shortcut_id": c["id"], "key_string": c["key_string"], "tokens": c["tokens"]} for c in choices],
                }

            if action == "submit_answer":
                sid = str(args.get("shortcut_id", "")).strip()
                if not sid:
                    return False, {"ok": False, "error": "missing_shortcut_id"}
                target = next((s for s in pool if s["id"].lower() == sid.lower()), None)
                if target is None:
                    return False, {"ok": False, "error": "shortcut_not_found", "shortcut_id": sid}

                exp_correct = args.get("correct")
                exp_quality = args.get("quality")
                reaction_ms = args.get("reaction_ms")
                if isinstance(exp_correct, bool):
                    is_correct = exp_correct
                elif args.get("answer") is not None:
                    ans_toks = parse_key_sequence(args.get("answer"))
                    tgt_toks = parse_tokens(target["tokens"])
                    is_correct = [t.lower() for t in ans_toks] == [t.lower() for t in tgt_toks] or " ".join(ans_toks).lower() == target["key_string"].lower()
                elif exp_quality is not None:
                    is_correct = int(exp_quality) >= 3
                else:
                    return False, {"ok": False, "error": "missing_answer"}

                quality = max(0, min(5, int(exp_quality))) if exp_quality is not None else (5 if (is_correct and (reaction_ms or 3000) < 2500) else (4 if is_correct else 1))
                card = cards.setdefault(target["id"], {
                    "repetitions": 0, "interval_days": 0.0, "ease_factor": 2.5,
                    "streak": 0, "total_correct": 0, "total_wrong": 0, "real_world_uses": 0, "mouse_misses": 0,
                })
                if quality >= 3:
                    card["total_correct"] = int(card.get("total_correct", 0)) + 1
                    card["streak"] = int(card.get("streak", 0)) + 1
                    reps = int(card.get("repetitions", 0))
                    if reps == 0:
                        interval = 1.0
                    elif reps == 1:
                        interval = 4.0
                    else:
                        interval = max(1.0, round(float(card.get("interval_days", 1.0)) * float(card.get("ease_factor", 2.5))))
                    card["interval_days"] = interval
                    card["repetitions"] = reps + 1
                else:
                    card["total_wrong"] = int(card.get("total_wrong", 0)) + 1
                    card["streak"] = 0
                    card["repetitions"] = 0
                    card["interval_days"] = 0.25

                ef = max(1.3, float(card.get("ease_factor", 2.5)) + (0.1 - (5 - quality) * (0.08 + (5 - quality) * 0.02)))
                card["ease_factor"] = round(ef, 3)
                next_dt = datetime.datetime.now(datetime.timezone.utc) + datetime.timedelta(days=float(card["interval_days"]))
                card["next_review_utc"] = next_dt.isoformat().replace("+00:00", "Z")
                record_activity_day(st)
                newly_mastered = False
                if is_correct and card["streak"] >= 3 and target["id"] not in mastered:
                    mastered.append(target["id"])
                    newly_mastered = True
                self.store.save_trainer_stats(st)
                return True, {
                    "ok": True, "action": "submit_answer", "shortcut_id": target["id"], "correct": is_correct,
                    "quality": quality, "expected_tokens": target["tokens"], "expected_key_string": target["key_string"],
                    "newly_mastered": newly_mastered, "card": card,
                }

            if action == "reset_deck":
                if not app_f and args.get("confirm") is not True:
                    return False, {"ok": False, "error": "confirmation_required",
                                   "hint": "reset_deck without 'app' clears the whole deck. Pass confirm=true to do that, or 'app' to reset one app."}
                if app_f:
                    ids = {s["id"] for s in pool}
                    for i in ids:
                        cards.pop(i, None)
                    st["mastered_ids"] = [m for m in mastered if m not in ids]
                else:
                    st["cards"] = {}
                    st["mastered_ids"] = []
                self.store.save_trainer_stats(st)
                return True, {"ok": True, "action": "reset_deck", "scope": app_f or "all", "remaining_cards": len(st["cards"]), "mastered_count": len(st["mastered_ids"])}

            return False, {"ok": False, "error": "invalid_action", "action": action}

        if name == "keysight_keychron":
            action = str(args.get("action", "status")).lower()
            cfg = self.store.load_config()
            flash_allowed = config_flag(cfg, "agent_allow_hardware_flash")
            prof = self.store.load_keychron_profiles()

            if action == "status":
                return True, {
                    "ok": True,
                    "connected": False,
                    "product_name": prof.get("product_name", "Keychron Q12 HE"),
                    "vendor_id": f"0x{int(prof.get('vendor_id', 0x3434)):04X}",
                    "product_id": f"0x{int(prof.get('product_id', 0x0BC0)):04X}",
                    "via_protocol_version": int(prof.get("via_protocol_version", 12)),
                    "layer_count": int(prof.get("layer_count", 8)),
                    "macro_count": 16,
                    "hardware_flash_enabled": flash_allowed,
                    "profiles_path": str(self.store.keychron_profiles_path),
                }

            if action == "list_layers":
                layers_out = []
                for l_obj in prof.get("layers", []):
                    bindings = l_obj.get("bindings", {}) or {}
                    remapped = []
                    for slot, raw_code in sorted(bindings.items()):
                        code = encode_qmk_keycode(raw_code) or 0
                        lbl, full = decode_qmk_keycode(code)
                        remapped.append({"key": slot, "code": f"0x{code:04X}", "label": lbl, "name": full})
                    cw_c = encode_qmk_keycode(l_obj.get("encoder_cw", "0x00A9")) or 0x00A9
                    ccw_c = encode_qmk_keycode(l_obj.get("encoder_ccw", "0x00AA")) or 0x00AA
                    layers_out.append({
                        "layer": int(l_obj.get("index", 0)),
                        "name": l_obj.get("name", f"Layer {l_obj.get('index', 0)}"),
                        "source": "saved_profile",
                        "custom_bindings_count": len(remapped),
                        "custom_bindings": remapped,
                        "encoder_cw": {"code": f"0x{cw_c:04X}", "label": decode_qmk_keycode(cw_c)[0]},
                        "encoder_ccw": {"code": f"0x{ccw_c:04X}", "label": decode_qmk_keycode(ccw_c)[0]},
                    })
                return True, {"ok": True, "connected": False, "layers": layers_out}

            if action == "set_layer_binding":
                # Default layer: the host's base layer (L0 Mac Base on macOS, L2 Win Base elsewhere), as spec/ says.
                layer = max(0, min(7, int(args.get("layer", 0 if sys.platform == "darwin" else 2))))
                # encoder_direction is "cw", "ccw" or absent; anything else is refused before anything is written
                # (the native servers did the same; it used to fall through to a key binding here).
                raw_dir = args.get("encoder_direction")
                enc_dir = raw_dir.strip().lower() if isinstance(raw_dir, str) else ("" if raw_dir is None else None)
                if enc_dir not in ("", "cw", "ccw"):
                    return False, {"ok": False, "error": "invalid_encoder_direction",
                                   "hint": "encoder_direction must be 'cw' or 'ccw'; omit it to bind a key (row/col or key)."}
                raw_kc = args.get("keycode")
                code = encode_qmk_keycode(raw_kc)
                if code is None:
                    return False, {"ok": False, "error": "invalid_or_missing_keycode", "raw": raw_kc}
                if not is_agent_safe_keycode(code):
                    return False, {
                        "ok": False,
                        "error": "keycode_not_allowed",
                        "keycode": f"0x{code:04X}",
                        "hint": "Agents may bind basic HID keys (incl. media and modifiers), modifier chords, mod-tap/layer-tap, layer switching and macros M0-M15 only. Bootloader, EEPROM, lighting, wireless and vendor keycodes must be set by the user in Keychron Studio.",
                    }
                if bool(args.get("flash_eeprom", False)) and not flash_allowed:
                    return False, {
                        "ok": False,
                        "error": "hardware_flash_disabled",
                        "hint": "USB EEPROM writes are off. Only the user can turn them on, by editing agent_allow_hardware_flash in ~/.config/keysight/config.json (this API cannot change it); each flash is then confirmed on screen. Omit flash_eeprom to save to keychron_profiles.json.",
                    }

                layers = prof.setdefault("layers", [])
                while len(layers) <= layer:
                    idx = len(layers)
                    layers.append({"index": idx, "name": LAYER_NAMES[idx] if idx < len(LAYER_NAMES) else f"Layer {idx}", "bindings": {}, "encoder_cw": "0x00A9", "encoder_ccw": "0x00AA"})

                if enc_dir in ("cw", "ccw"):
                    slot = f"encoder_{enc_dir}"
                    layers[layer][slot] = f"0x{code:04X}"
                else:
                    row = args.get("row")
                    col = args.get("col")
                    key_ref = str(args.get("key", "") or "").strip()
                    if (row is None or col is None) and key_ref:
                        m = re.match(r"^r(\d+)c(\d+)$", key_ref, re.I)
                        if m:
                            row, col = int(m.group(1)), int(m.group(2))
                        elif key_ref.lower() in Q12_PHYSICAL_KEYS:
                            row, col = Q12_PHYSICAL_KEYS[key_ref.lower()]
                    if row is None or col is None or not (0 <= int(row) <= 5 and 0 <= int(col) <= 18):
                        return False, {"ok": False, "error": "invalid_key_position", "hint": "Provide row (0..5) & col (0..18), key ('r0c1' / 'F13'), or encoder_direction ('cw'|'ccw')."}
                    slot = f"r{int(row)}c{int(col)}"
                    layers[layer].setdefault("bindings", {})[slot] = f"0x{code:04X}"

                self.store.save_keychron_profiles(prof)
                lbl, full = decode_qmk_keycode(code)
                return True, {
                    "ok": True, "layer": layer, "slot": slot, "keycode": f"0x{code:04X}",
                    "decoded_label": lbl, "decoded_name": full,
                    "saved_profile": str(self.store.keychron_profiles_path),
                    "flashed_eeprom": False,
                    "flash_pending": False,
                    "message": "Saved to keychron_profiles.json (start KeySight.app / KeySightWin.exe with USB keyboard connected to flash live EEPROM).",
                }

            if action == "export_profile":
                ensure_private_dir(self.store.keychron_backups_dir)
                # Local time, like the desktop apps' Studio backups in the same folder, so it lists by time.
                stamp = datetime.datetime.now().strftime("%Y-%m-%d_%H-%M-%S")
                export_path = self.store.keychron_backups_dir / f"keychron_profile_{stamp}.json"
                # Macro text (often typed secrets) never leaves through the agent API: the export keeps the
                # layers, encoders and macro count only. Full backups stay in Keychron Studio.
                exported = {k: v for k, v in prof.items() if k.lower() != "macros"}
                self.store._write_json(export_path, exported)
                return True, {"ok": True, "source": "saved_profile", "export_path": str(export_path), "macros_omitted": True, "profile": exported}

            return False, {"ok": False, "error": "invalid_action", "action": action}

        if name == "keysight_config":
            action = str(args.get("action", "get")).lower()
            cfg = self.store.load_config()
            if action == "get":
                return True, {"ok": True, "config": self.store.redact_config(cfg)}
            if action == "set":
                if cfg.get(CONFIG_ERROR_KEY):
                    return False, config_unreadable_error(cfg[CONFIG_ERROR_KEY])
                values = args.get("values") if isinstance(args.get("values"), dict) else args
                applied: Dict[str, Any] = {}
                rejected: List[str] = []
                for k, v in values.items():
                    if k in ("action", "values"):
                        continue
                    kl = str(k).lower()
                    if not is_agent_writable_config_key(kl):
                        # agent_* guardrails (and unknown keys) are never writable through the agent API
                        rejected.append(kl)
                        continue
                    valid, v = validate_config_value(kl, v)
                    if not valid:
                        rejected.append(kl)
                        continue
                    cfg[kl] = v
                    applied[kl] = v
                if applied:
                    try:
                        self.store.save_config(cfg)
                    except ConfigUnreadableError as e:
                        return False, config_unreadable_error(str(e))
                    self.store.emit_sse("config", {"applied": applied})
                # The native apps list keys they save but do not use live under "ignored". This server has no
                # live settings of its own (config.json is all there is), so the list is always empty here.
                res: Dict[str, Any] = {"ok": True, "applied": applied, "ignored": [], "rejected": sorted(rejected), "config": self.store.redact_config(cfg)}
                if rejected:
                    res["hint"] = "Rejected: agent_* safety keys and unknown keys (only the user can change those, by editing ~/.config/keysight/config.json), and values whose type does not match spec/config.schema.json."
                return True, res
            return False, {"ok": False, "error": "invalid_action", "action": action}

        if name == "keysight_reload":
            self.store.reload_live_parsers()
            all_sc = self.store.all_shortcuts()
            conflicts = self.store.detect_conflicts(all_sc)
            res = {
                "ok": True,
                "reloaded": True,
                "total_shortcuts": len(all_sc),
                "custom_shortcuts": len(self.store.load_custom_shortcuts()),
                "synced_sources": list(self.store._synced_sources),
                "conflicts_count": sum(1 for c in conflicts if c.get("is_conflict")),
            }
            self.store.emit_sse("reload", res)
            return True, res

        return False, {"ok": False, "error": "unknown_tool", "tool": name, "hint": "Call tools/list to inspect supported KeySight tools."}

    def read_resource(self, uri: str) -> Optional[str]:
        if uri == "keysight://status":
            return json.dumps(self.status_payload(True), indent=2)
        if uri == "keysight://shortcuts":
            return json.dumps(self.execute_tool("keysight_search_shortcuts", {"limit": 200})[1], indent=2)
        if uri == "keysight://conflicts":
            return json.dumps(self.execute_tool("keysight_audit_conflicts", {})[1], indent=2)
        if uri == "keysight://config":
            return json.dumps(self.execute_tool("keysight_config", {"action": "get"})[1], indent=2)
        return None

    def get_prompt(self, name: str, args: Dict[str, Any]) -> Optional[Dict[str, Any]]:
        if name == "audit-my-shortcuts":
            text = (
                "1. Call keysight_status to inspect synced config parsers and active layers.\n"
                "2. Call keysight_audit_conflicts(include_ergonomic_suggestions=true) to find colliding global and per-app chords.\n"
                "3. Recommend conflict-free rebinds and save custom shortcuts with keysight_custom_shortcuts."
            )
        elif name == "learn-app-shortcuts":
            app = str(args.get("app", "") or "").strip()
            text = (
                f"1. Call keysight_list_apps and keysight_trainer(action='stats'){f' for {app}' if app else ''}.\n"
                "2. Call keysight_trainer(action='next_card') and quiz the user without revealing the chord.\n"
                "3. Submit their recall answer via keysight_trainer(action='submit_answer')."
            )
        elif name == "design-ergonomic-keymap":
            wf = str(args.get("workflow", "developer") or "developer").strip()
            text = (
                "1. Call keysight_keychron(action='status') and keysight_keychron(action='list_layers').\n"
                f"2. Call keysight_audit_conflicts to ensure candidate bindings for '{wf}' do not collide.\n"
                "3. Save ergonomic layer and encoder bindings via keysight_keychron(action='set_layer_binding')."
            )
        else:
            return None
        return {
            "description": f"KeySight AI workflow: {name}",
            "messages": [{"role": "user", "content": {"type": "text", "text": text}}],
        }

    def handle_jsonrpc(self, req: Any) -> Optional[Dict[str, Any]]:
        """Answers one JSON-RPC request. Never raises: malformed input gets a JSON-RPC error."""
        if not isinstance(req, dict):
            # MCP has no JSON-RPC batches (removed in 2025-06-18); anything but one request object is invalid.
            return {"jsonrpc": "2.0", "id": None, "error": {"code": -32600, "message": "Invalid Request: expected one JSON-RPC request object"}}
        method = str(req.get("method", ""))
        if "id" not in req or method.startswith("notifications/"):
            return None
        rid = req["id"]
        params = req.get("params") if isinstance(req.get("params"), dict) else {}
        try:
            return self._dispatch_jsonrpc(rid, method, params)
        except Exception as e:
            return {"jsonrpc": "2.0", "id": rid, "error": {"code": -32603, "message": f"Internal error: {e}"}}

    def _dispatch_jsonrpc(self, rid: Any, method: str, params: Dict[str, Any]) -> Dict[str, Any]:
        if method == "initialize":
            ver = str(params.get("protocolVersion", FALLBACK_PROTOCOL))
            return {
                "jsonrpc": "2.0",
                "id": rid,
                "result": {
                    "protocolVersion": ver if ver in SUPPORTED_PROTOCOLS else FALLBACK_PROTOCOL,
                    "capabilities": {
                        "tools": {"listChanged": False},
                        "resources": {"subscribe": False, "listChanged": False},
                        "prompts": {"listChanged": False},
                    },
                    "serverInfo": {
                        "name": SERVER_SPEC["name"],
                        "title": SERVER_SPEC["title"],
                        "version": SERVER_VERSION,
                    },
                    "instructions": SERVER_SPEC["instructions"],
                },
            }
        if method == "ping":
            return {"jsonrpc": "2.0", "id": rid, "result": {}}
        if method == "tools/list":
            return {"jsonrpc": "2.0", "id": rid, "result": {"tools": TOOLS_SPEC}}
        if method == "tools/call":
            name = str(params.get("name", ""))
            args = params.get("arguments")
            if args is None:
                args = {}
            if not isinstance(args, dict):
                return {"jsonrpc": "2.0", "id": rid, "error": {"code": -32602, "message": "Invalid params: tools/call arguments must be a JSON object"}}
            try:
                ok, payload = self.execute_tool(name, args)
            except (ValueError, TypeError, OverflowError) as e:
                return {"jsonrpc": "2.0", "id": rid, "error": {"code": -32602, "message": f"Invalid arguments for {name}: {e}"}}
            return {
                "jsonrpc": "2.0",
                "id": rid,
                "result": {
                    "content": [{"type": "text", "text": json.dumps(payload, indent=2)}],
                    "structuredContent": payload,
                    "isError": not ok,
                },
            }
        if method == "resources/list":
            return {"jsonrpc": "2.0", "id": rid, "result": {"resources": RESOURCES_SPEC}}
        if method == "resources/read":
            uri = str(params.get("uri", ""))
            txt = self.read_resource(uri)
            if txt is None:
                return {"jsonrpc": "2.0", "id": rid, "error": {"code": -32602, "message": f"Unknown resource URI: {uri}"}}
            return {"jsonrpc": "2.0", "id": rid, "result": {"contents": [{"uri": uri, "mimeType": "application/json", "text": txt}]}}
        if method == "prompts/list":
            return {"jsonrpc": "2.0", "id": rid, "result": {"prompts": PROMPTS_SPEC}}
        if method == "prompts/get":
            pargs = params.get("arguments")
            if pargs is None:
                pargs = {}
            if not isinstance(pargs, dict):
                return {"jsonrpc": "2.0", "id": rid, "error": {"code": -32602, "message": "Invalid params: prompts/get arguments must be a JSON object"}}
            pr = self.get_prompt(str(params.get("name", "")), pargs)
            if pr is None:
                return {"jsonrpc": "2.0", "id": rid, "error": {"code": -32602, "message": f"Unknown prompt: {params.get('name')}"}}
            return {"jsonrpc": "2.0", "id": rid, "result": pr}
        return {"jsonrpc": "2.0", "id": rid, "error": {"code": -32601, "message": f"Method not found: {method}"}}

    def agent_manifest(self) -> Dict[str, Any]:
        cfg = self.store.load_config()
        return {
            "schema_version": "1.0",
            "name": "keysight",
            "title": "KeySight — Cross-OS Native Shortcut Overlay, Auditor, Trainer & Keychron QMK/VIA Studio",
            "version": SERVER_VERSION,
            "platform": platform.system().lower(),
            "mcp": {
                "enabled": config_flag(cfg, "agent_mcp_enabled"),
                "transport": "streamable-http",
                "url": f"http://127.0.0.1:{self.port}/mcp",
                "protocols": sorted(SUPPORTED_PROTOCOLS),
            },
            "rest": {
                "openapi": f"http://127.0.0.1:{self.port}/openapi.json",
                "status": f"http://127.0.0.1:{self.port}/api/v1/status",
                "events_sse": f"http://127.0.0.1:{self.port}/api/v1/events",
                "tool_invoke_template": f"http://127.0.0.1:{self.port}/api/v1/tool/{{tool_name}}",
            },
            # Fixed design guarantees, then live state from the bound socket and config.json.
            "security": {
                "loopback_only_default": True,
                "listening_loopback_only": self.listening_loopback_only,
                "remote_access_enabled": not self.listening_loopback_only,
                "tls": self.listening_tls,
                "hardware_flash_enabled": config_flag(cfg, "agent_allow_hardware_flash"),
                "browser_origin_csrf_rejected": True,
                "host_header_validated": True,
                "bearer_auth_supported": True,
                "bearer_auth_required": True,
                "secret_redaction": True,
                "hardware_flash_opt_in": True,
                "agent_guardrail_keys_read_only": True,
                "hardware_flash_user_confirmation": True,
                "hardware_keycode_allowlist": True,
            },
        }

    def openapi_schema(self) -> Dict[str, Any]:
        return {
            "openapi": "3.1.0",
            "info": {
                "title": "KeySight Local Agent & MCP API",
                "version": SERVER_VERSION,
                "description": "Loopback-only REST, SSE, and Streamable HTTP MCP API for KeySight. Every route requires Authorization: Bearer <token>.",
            },
            "servers": [{"url": f"http://127.0.0.1:{self.port}"}],
            "components": {"securitySchemes": {"bearerAuth": {"type": "http", "scheme": "bearer"}}},
            "security": [{"bearerAuth": []}],
            "paths": {
                "/mcp": {"post": {"summary": "Streamable HTTP MCP JSON-RPC 2.0 endpoint"}, "get": {"summary": "MCP transport metadata"}},
                "/api/v1/status": {"get": {"summary": "Unified KeySight status snapshot"}},
                "/api/v1/shortcuts": {"get": {"summary": "Search shortcuts across apps, categories, and key chords"}},
                "/api/v1/apps": {"get": {"summary": "List indexed application profiles and counts"}},
                "/api/v1/conflicts": {"get": {"summary": "Run cross-layer shortcut conflict audit"}},
                "/api/v1/config": {"get": {"summary": "Read sanitized ~/.config/keysight/config.json"}},
                "/api/v1/events": {"get": {"summary": "Real-time Server-Sent Events (SSE) state stream"}},
                "/api/v1/handshake": {"get": {"summary": "Server proof (no token): HMAC-SHA256 proofs over ?nonce= for each accepted token"}},
                "/api/v1/tool/{tool_name}": {"post": {"summary": "Invoke any of the 10 KeySight MCP tools via REST JSON"}},
            },
        }


# ---------------------------------------------------------------------------
# Streamable HTTP MCP + REST API v1 + OpenAPI 3.1 + SSE HTTP Server (--http)
# ---------------------------------------------------------------------------

def make_http_server(host: str, port: int, engine: KeySightMcpEngine,
                     tls_context: Optional["ssl.SSLContext"] = None) -> ThreadingHTTPServer:
    """Builds the --http server. A non-loopback `host` must already have passed remote_bind_problem();
    `tls_context` (required for non-loopback hosts) wraps every accepted connection in TLS."""
    backoff = AuthBackoff()

    class KeySightHTTPHandler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"
        timeout = REQUEST_DEADLINE  # per socket operation; _deadline below bounds the whole request

        def setup(self) -> None:
            super().setup()
            # Headers and body must be complete within REQUEST_DEADLINE seconds, however slowly they trickle in.
            self._deadline: Optional[threading.Timer] = threading.Timer(REQUEST_DEADLINE, self._abort_slow_request)
            self._deadline.daemon = True
            self._deadline.start()

        def _abort_slow_request(self) -> None:
            try:
                self.connection.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass

        def _request_received(self) -> None:
            """The request is fully read: from here on only the response (or an SSE stream) is left."""
            if self._deadline is not None:
                self._deadline.cancel()
                self._deadline = None

        def finish(self) -> None:
            self._request_received()
            super().finish()

        def log_message(self, format: str, *args: Any) -> None:
            return

        def _send_json(self, status: int, obj: Any, extra_headers: Optional[Dict[str, str]] = None) -> None:
            self.close_connection = True
            body = json.dumps(obj, separators=(",", ":")).encode("utf-8") if obj is not None else b""
            self.send_response(status)
            if obj is not None:
                self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Cache-Control", "no-store")
            self.send_header("X-Content-Type-Options", "nosniff")
            self.send_header("Content-Length", str(len(body)))
            for k, v in (extra_headers or {}).items():
                self.send_header(k, v)
            self.send_header("Connection", "close")
            self.end_headers()
            if body and self.command != "HEAD":
                self.wfile.write(body)

        def _check_security(self) -> bool:
            # 1. Browser Origin CSRF rejection
            if self.headers.get("Origin") is not None:
                self._send_json(403, {"ok": False, "error": "browser_origin_forbidden"})
                return False

            remote_ip = self.client_address[0] if self.client_address else ""
            is_loopback = remote_ip in ("127.0.0.1", "::1", "::ffff:127.0.0.1")

            # 2. DNS-rebinding guard: a loopback caller must address this listener by a loopback name
            if is_loopback and not is_allowed_local_host(self.headers.get("Host"), self.server.server_address[1]):
                self._send_json(403, {"ok": False, "error": "host_header_forbidden"})
                return False

            # 3. Server handshake: no token needed, it only proves this listener holds the client's token
            route, qp = self._parse_route()
            if route == HANDSHAKE_ROUTE:
                if self.command not in ("GET", "HEAD"):
                    self._send_json(405, {"ok": False, "error": "method_not_allowed"})
                elif not is_valid_handshake_nonce(qp.get("nonce")):
                    self._send_json(400, {"ok": False, "error": "invalid_nonce", "hint": "Send ?nonce=<32-128 lowercase hex characters>."})
                else:
                    port_here = self.server.server_address[1]
                    # Proofs only for loopback callers: a remote caller (authenticated by TLS instead) would get
                    # an offline guessing oracle for agent_remote_token that sidesteps the failed-token backoff.
                    tokens = engine.store.accepted_tokens(engine.store.load_config(), True) if is_loopback else []
                    self._send_json(200, {"ok": True, "server": "keysight", "version": SERVER_VERSION,
                                          "proofs": [handshake_proof(t, port_here, qp["nonce"]) for t in tokens]})
                return False

            # 3b. Bearer token on every other route (constant-time), loopback included. A non-loopback address
            #    that keeps presenting wrong tokens is locked out for exponentially longer periods.
            if not is_loopback:
                wait = backoff.retry_after(remote_ip)
                if wait > 0:
                    self._send_json(429, {"ok": False, "error": "too_many_failed_attempts"},
                                    {"Retry-After": str(max(1, int(wait + 0.999)))})
                    return False
            auth_hdr = (self.headers.get("Authorization") or "").strip()
            bearer = auth_hdr[7:].strip() if auth_hdr.lower().startswith("bearer ") else ""
            accepted = engine.store.accepted_tokens(engine.store.load_config(), is_loopback)
            if not token_matches(bearer, accepted):
                if not is_loopback:
                    backoff.failure(remote_ip)
                if is_loopback:
                    self._send_json(403, {
                        "ok": False,
                        "error": "unauthorized_bearer_token",
                        "hint": "Send 'Authorization: Bearer <token>'. Run --print-config to get a client snippet with the local token.",
                    })
                else:
                    self._send_json(403, {"ok": False, "error": "unauthorized_or_loopback_required"})
                return False
            if not is_loopback:
                backoff.success(remote_ip)

            # 4. POST bodies must be declared as JSON
            if self.command == "POST" and not is_json_content_type(self.headers.get("Content-Type")):
                self._send_json(415, {"ok": False, "error": "unsupported_media_type", "hint": "Use Content-Type: application/json."})
                return False
            return True

        def _parse_route(self) -> Tuple[str, Dict[str, str]]:
            parsed = urllib.parse.urlsplit(self.path)
            route = parsed.path.lstrip("/")
            qs = {k: v[-1] for k, v in urllib.parse.parse_qs(parsed.query).items() if v}
            return route, qs

        def do_HEAD(self) -> None:
            self.do_GET()

        def do_DELETE(self) -> None:
            self._request_received()
            if not self._check_security():
                return
            route, _ = self._parse_route()
            if route == "mcp":
                self._send_json(204, None, {"Mcp-Session-Id": engine.session_id})
                return
            self._send_json(405, {"ok": False, "error": "method_not_allowed"})

        def do_GET(self) -> None:
            self._request_received()
            if not self._check_security():
                return
            route, qp = self._parse_route()
            cfg = engine.store.load_config()

            if route == ".well-known/agent.json":
                self._send_json(200, engine.agent_manifest())
                return
            if route == "openapi.json":
                self._send_json(200, engine.openapi_schema())
                return

            if not config_flag(cfg, "agent_mcp_enabled"):
                self._send_json(503, agent_disabled_response(cfg))
                return

            if route == "mcp":
                self._send_json(200, {
                    "name": "keysight",
                    "version": SERVER_VERSION,
                    "transport": "streamable-http",
                    "endpoint": f"http://127.0.0.1:{engine.port}/mcp",
                    "events_sse": f"http://127.0.0.1:{engine.port}/api/v1/events",
                    "openapi": f"http://127.0.0.1:{engine.port}/openapi.json",
                }, {"Mcp-Session-Id": engine.session_id})
                return

            if route == "api/v1/events":
                once = qp.get("once") == "1"
                # The listener cap is checked before anything is written.
                queue_ = None if once else engine.store.add_sse_listener()
                if not once and queue_ is None:
                    self._send_json(503, {"ok": False, "error": "too_many_sse_clients"})
                    return
                self.close_connection = True
                try:
                    self.send_response(200)
                    self.send_header("Content-Type", "text/event-stream; charset=utf-8")
                    self.send_header("Cache-Control", "no-cache, no-transform")
                    self.send_header("X-Content-Type-Options", "nosniff")
                    self.send_header("Connection", "close" if once else "keep-alive")
                    self.end_headers()
                    init_frame = f"event: status\ndata: {json.dumps(engine.sse_status_payload(), separators=(',', ':'))}\n\n".encode("utf-8")
                    self.wfile.write(init_frame)
                    self.wfile.flush()
                    if queue_ is None:
                        return
                    while True:
                        # Blocks until an event arrives; a ping every 20 s detects clients that went away.
                        try:
                            chunk = queue_.get(timeout=20.0)
                        except queue.Empty:
                            chunk = b": ping\n\n"
                        self.wfile.write(chunk)
                        self.wfile.flush()
                except Exception:
                    pass
                finally:
                    if queue_ is not None:
                        engine.store.remove_sse_listener(queue_)
                return

            if route == "api/v1/status":
                self._send_json(200, engine.status_payload(True))
                return
            if route == "api/v1/config":
                self._send_json(200, {"ok": True, "config": engine.store.redact_config(cfg)})
                return
            if route == "api/v1/apps":
                _, res = engine.execute_tool("keysight_list_apps", {"running_only": qp.get("running_only", "").lower() == "true"})
                self._send_json(200, res)
                return
            if route == "api/v1/conflicts":
                _, res = engine.execute_tool("keysight_audit_conflicts", {"app": qp.get("app", ""), "conflicts_only": qp.get("conflicts_only", "").lower() == "true"})
                self._send_json(200, res)
                return
            if route == "api/v1/shortcuts":
                sargs: Dict[str, Any] = {}
                if "q" in qp or "query" in qp:
                    sargs["query"] = qp.get("q") or qp.get("query")
                for k in ("app", "category", "keys"):
                    if k in qp:
                        sargs[k] = qp[k]
                if "limit" in qp and qp["limit"].isdigit():
                    sargs["limit"] = int(qp["limit"])
                _, res = engine.execute_tool("keysight_search_shortcuts", sargs)
                self._send_json(200, res)
                return

            self._send_json(404, {"ok": False, "error": "not_found", "path": "/" + route})

        def do_POST(self) -> None:
            if not self._check_security():
                return
            route, _ = self._parse_route()
            cfg = engine.store.load_config()
            if not config_flag(cfg, "agent_mcp_enabled"):
                self._send_json(503, agent_disabled_response(cfg))
                return

            cl = int(self.headers.get("Content-Length") or "0")
            if cl < 0 or cl > 524288:
                self._send_json(400, {"ok": False, "error": "payload_too_large"})
                return
            raw_body = self.rfile.read(cl) if cl > 0 else b""
            self._request_received()

            if route == "mcp":
                extra = {"Mcp-Session-Id": engine.session_id}
                try:
                    req = json.loads(raw_body.decode("utf-8"))
                except Exception as e:
                    self._send_json(400, {"jsonrpc": "2.0", "id": None, "error": {"code": -32700, "message": str(e)}}, extra)
                    return
                if not isinstance(req, dict):
                    self._send_json(400, {"jsonrpc": "2.0", "id": None, "error": {"code": -32600, "message": "Invalid JSON-RPC request"}}, extra)
                    return
                resp = engine.handle_jsonrpc(req)
                if resp is None:
                    self._send_json(202, None, extra)
                else:
                    self._send_json(200, resp, extra)
                return

            if route.startswith("api/v1/tool/"):
                tool_name = route[len("api/v1/tool/"):]
                try:
                    args = json.loads(raw_body.decode("utf-8")) if raw_body else {}
                    if not isinstance(args, dict):
                        raise ValueError("Expected JSON object")
                except Exception as e:
                    self._send_json(400, {"ok": False, "error": "invalid_json", "detail": str(e)})
                    return
                try:
                    ok, payload = engine.execute_tool(tool_name, args)
                except (ValueError, TypeError, OverflowError) as e:
                    self._send_json(400, {"ok": False, "error": "invalid_arguments", "tool": tool_name, "detail": str(e)})
                    return
                except Exception as e:
                    self._send_json(500, {"ok": False, "error": "internal_error", "detail": str(e)})
                    return
                self._send_json(200 if ok else 400, payload)
                return

            self._send_json(404, {"ok": False, "error": "not_found", "path": "/" + route})

    class ReusableThreadingHTTPServer(ThreadingHTTPServer):
        # POSIX SO_REUSEADDR only skips TIME_WAIT; on Windows it would let another socket co-bind the port,
        # so there the listener takes the port exclusively instead.
        allow_reuse_address = os.name != "nt"
        daemon_threads = True

        def server_bind(self) -> None:
            if os.name == "nt" and hasattr(socket, "SO_EXCLUSIVEADDRUSE"):
                self.socket.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
            super().server_bind()

        # At most MAX_HTTP_CONNECTIONS connections are served at once (SSE streams included); the rest get
        # an immediate 503 instead of a thread each.
        _slots = threading.BoundedSemaphore(MAX_HTTP_CONNECTIONS)

        def process_request(self, request: Any, client_address: Any) -> None:
            if not self._slots.acquire(blocking=False):
                if not isinstance(request, ssl.SSLSocket):
                    try:
                        request.settimeout(1.0)
                        request.sendall(b"HTTP/1.1 503 Service Unavailable\r\nContent-Type: application/json; charset=utf-8\r\n"
                                        b"Content-Length: 43\r\nRetry-After: 1\r\nConnection: close\r\n\r\n"
                                        b'{"ok":false,"error":"too_many_connections"}')
                    except OSError:
                        pass
                self.shutdown_request(request)
                return
            try:
                super().process_request(request, client_address)
            except BaseException:
                self._slots.release()
                raise

        def process_request_thread(self, request: Any, client_address: Any) -> None:
            try:
                super().process_request_thread(request, client_address)
            finally:
                self._slots.release()

        def handle_error(self, request: Any, client_address: Any) -> None:
            # Failed TLS handshakes, plain HTTP sent to the HTTPS port and dropped connections are routine.
            if isinstance(sys.exc_info()[1], (ssl.SSLError, ConnectionError, socket.timeout, TimeoutError)):
                return
            super().handle_error(request, client_address)

    if ":" in host:
        ReusableThreadingHTTPServer.address_family = socket.AF_INET6
    srv = ReusableThreadingHTTPServer((host, port), KeySightHTTPHandler)
    if tls_context is not None:
        # The TLS handshake runs on the first read in the request's own thread, so a slow client
        # cannot stall the accept loop.
        srv.socket = tls_context.wrap_socket(srv.socket, server_side=True, do_handshake_on_connect=False)
    engine.port = srv.server_address[1]
    try:
        engine.listening_loopback_only = ipaddress.ip_address(str(srv.server_address[0]).split("%")[0]).is_loopback
    except ValueError:
        engine.listening_loopback_only = False
    engine.listening_tls = tls_context is not None
    return srv


# ---------------------------------------------------------------------------
# Live Desktop Proxy + Stdio Transport + CLI Config Printer + Self-Test
# ---------------------------------------------------------------------------

# Connecting to the desktop app is quick or it is not running: a short connect timeout decides
# whether the standalone engine serves the request. Once the request has been sent the call is
# never re-run locally; it waits (a flash waits for an on-screen confirmation) or fails with an error.
LIVE_CONNECT_TIMEOUT = 0.35
LIVE_CALL_TIMEOUT = 60.0


class LiveCallError(Exception):
    """The desktop app accepted the connection but the call did not complete. It may still have run."""


def live_call_timeout() -> float:
    """Seconds to wait for the desktop app's answer (KEYSIGHT_MCP_LIVE_TIMEOUT overrides the default)."""
    raw = os.environ.get("KEYSIGHT_MCP_LIVE_TIMEOUT", "").strip()
    if raw:
        try:
            return min(max(float(raw), 1.0), 3600.0)
        except ValueError:
            pass
    return LIVE_CALL_TIMEOUT


LIVE_HANDSHAKE_TIMEOUT = 2.0


def live_base_url(store: "KeySightStore") -> str:
    # One port rule everywhere: KEYSIGHT_MCP_PORT (1024-65535), else agent_mcp_port, else 18430.
    port = store.resolve_port()
    return os.environ.get("KEYSIGHT_MCP_URL", f"http://127.0.0.1:{port}").rstrip("/")


def live_url_allowed(base_url: str) -> bool:
    """Tokens never cross the network in clear text: a plain-http live URL must be loopback."""
    return is_loopback_url(base_url) or base_url.lower().startswith("https://")


def verify_live_server(base_url: str, token: str, connect_timeout: float = LIVE_CONNECT_TIMEOUT,
                       read_timeout: float = LIVE_HANDSHAKE_TIMEOUT) -> bool:
    """True only when the listener at base_url answers GET /api/v1/handshake with a proof that it holds `token`.
    False (nothing listening, a timeout, an older KeySight without the route, a foreign program) means the
    token must not be sent there."""
    if not token:
        return False
    try:
        parsed = urllib.parse.urlsplit(base_url)
        port = parsed.port or (443 if parsed.scheme == "https" else 80)
        nonce = secrets.token_hex(32)
        expected = handshake_proof(token, port, nonce)
        conn_cls = http.client.HTTPSConnection if parsed.scheme == "https" else http.client.HTTPConnection
        conn = conn_cls(parsed.hostname or "127.0.0.1", parsed.port, timeout=connect_timeout)
    except Exception:
        return False
    try:
        conn.connect()
        if conn.sock is not None:
            conn.sock.settimeout(read_timeout)
        conn.request("GET", f"{parsed.path.rstrip('/')}/{HANDSHAKE_ROUTE}?nonce={nonce}", headers={"Accept": "application/json"})
        resp = conn.getresponse()
        if resp.status != 200:
            return False
        data = json.loads(resp.read(65536).decode("utf-8"))
        proofs = data.get("proofs") if isinstance(data, dict) else None
        if not isinstance(proofs, list):
            return False
        ok = False
        for p in proofs:
            if isinstance(p, str) and hmac.compare_digest(p.encode("utf-8"), expected.encode("utf-8")):
                ok = True
        return ok
    except Exception:
        return False
    finally:
        conn.close()


def normalize_live_answer(raw_line: str, status: int, body: str) -> Optional[str]:
    """What the stdio proxy writes for an answer from the live app: the body when it is a JSON-RPC message,
    otherwise (the 503 agent_mcp_disabled JSON, or anything else) a JSON-RPC error for the request's id.
    None when nothing should be written (a notification, or an empty 2xx answer)."""
    text = body.strip()
    try:
        parsed = json.loads(text) if text else None
    except ValueError:
        parsed = None
    if isinstance(parsed, list) or (isinstance(parsed, dict) and parsed.get("jsonrpc") == "2.0"):
        return text
    if not text and 200 <= status < 300:
        return None
    try:
        req = json.loads(raw_line)
    except ValueError:
        req = None
    if isinstance(req, dict) and "id" not in req:
        return None
    detail = (parsed.get("hint") or parsed.get("error")) if isinstance(parsed, dict) else None
    msg = f"The KeySight app did not return a JSON-RPC answer: {detail or f'HTTP {status}'}"
    return json.dumps({"jsonrpc": "2.0", "id": req.get("id") if isinstance(req, dict) else None,
                       "error": {"code": -32000, "message": msg}})


def proxy_to_desktop_mcp(raw_line: str, timeout: Optional[float] = None, store: Optional["KeySightStore"] = None,
                         connect_timeout: float = LIVE_CONNECT_TIMEOUT) -> Optional[Tuple[int, str]]:
    """Forward one JSON-RPC line to the running desktop app.

    Returns None only when the request was certainly not executed there (nothing is listening, or
    the listener rejected it before running it), so the caller may serve it from the standalone
    engine. Raises LiveCallError when the request was sent but no usable answer came back.
    """
    st = store if store is not None else KeySightStore()
    read_timeout = timeout if timeout is not None else live_call_timeout()
    base_url = live_base_url(st)
    if not live_url_allowed(base_url):
        return None  # a plain-http URL that is not loopback would carry the token in clear text
    # The per-install token is only ever sent to a loopback URL.
    loopback = is_loopback_url(base_url)
    token = st.resolve_client_token(for_loopback=loopback)
    # ...and only to a loopback listener that first proves it already holds it, so a program squatting on the
    # port never receives the token (nor gets to answer with forged tool results). A remote URL is https://,
    # where certificate verification authenticates the server (remote listeners return no proofs).
    if not token or (loopback and not verify_live_server(base_url, token, connect_timeout=connect_timeout)):
        return None
    headers = {"Content-Type": "application/json", "Accept": "application/json", "Authorization": f"Bearer {token}"}
    try:
        parsed = urllib.parse.urlsplit(base_url)
        conn_cls = http.client.HTTPSConnection if parsed.scheme == "https" else http.client.HTTPConnection
        conn = conn_cls(parsed.hostname or "127.0.0.1", parsed.port, timeout=connect_timeout)
    except Exception:
        return None
    try:
        try:
            conn.connect()
        except Exception:
            return None  # refused or connect timed out: nothing was delivered
        try:
            if conn.sock is not None:
                conn.sock.settimeout(read_timeout)
            conn.request("POST", parsed.path.rstrip("/") + "/mcp", body=raw_line.encode("utf-8"), headers=headers)
            resp = conn.getresponse()
            status = resp.status
            body = resp.read().decode("utf-8", errors="replace")
        except (socket.timeout, TimeoutError) as e:
            raise LiveCallError(f"The KeySight desktop app did not answer within {read_timeout:g} s. "
                                "The request may still complete there; it was not retried.") from e
        except Exception as e:
            raise LiveCallError(f"The connection to the KeySight desktop app failed after the request was sent ({e}). "
                                "The request may have run there; it was not retried.") from e
    finally:
        conn.close()
    if 200 <= status < 300 or status in (400, 503):
        return status, body
    if status < 500:
        # 401/403/404 and the like: whatever listens there rejected the request before running it
        # (another user's instance, a different config dir, or not KeySight at all), so this
        # request is served by the standalone engine instead.
        return None
    raise LiveCallError(f"The KeySight desktop app answered HTTP {status}. The request may have run there; it was not retried.")


def live_error_response(raw_line: str, err: Exception) -> Optional[Dict[str, Any]]:
    """JSON-RPC error for a live call that failed after it was sent (None for notifications)."""
    try:
        req = json.loads(raw_line)
    except Exception:
        req = None
    if isinstance(req, dict) and "id" not in req:
        return None
    req_id = req.get("id") if isinstance(req, dict) else None
    return {"jsonrpc": "2.0", "id": req_id, "error": {"code": -32000, "message": str(err)}}


def print_client_config(client: str) -> None:
    script_path = str(Path(__file__).resolve())
    store = KeySightStore()
    port = store.resolve_port()
    url = f"http://127.0.0.1:{port}/mcp"
    c = client.lower()
    if c in ("claude", "stdio"):
        # The stdio server reads the local token itself; nothing secret goes into the client config.
        out: Dict[str, Any] = {"mcpServers": {"keysight": {"command": "python3", "args": [script_path]}}}
    else:
        token = store.resolve_client_token()
        entry: Dict[str, Any] = {"type": "http", "url": url} if c == "vscode" else {"url": url}
        if token:
            entry["headers"] = {"Authorization": f"Bearer {token}"}
            print("NOTE: this snippet contains your local KeySight API token. Treat it like a password.", file=sys.stderr)
        out = {"servers": {"keysight": entry}} if c == "vscode" else {"mcpServers": {"keysight": entry}}
    print(json.dumps(out, indent=2))


def serve_stdio(stdin: Any = None, stdout: Any = None, store: Optional["KeySightStore"] = None) -> int:
    stdin = stdin if stdin is not None else sys.stdin
    stdout = stdout if stdout is not None else sys.stdout
    store = store if store is not None else KeySightStore()
    engine = KeySightMcpEngine(store, port=store.resolve_port(), mode="standalone_stdio")
    next_live_probe = 0.0
    live_url = live_base_url(store)
    if not live_url_allowed(live_url):
        print(f"KeySight: not forwarding to {live_url}: a non-loopback KEYSIGHT_MCP_URL must use https://. "
              "Serving requests locally.", file=sys.stderr)
        next_live_probe = float("inf")
    for raw in stdin:
        line = raw.strip()
        if not line:
            continue
        proxied = None
        if time.monotonic() >= next_live_probe:
            try:
                proxied = proxy_to_desktop_mcp(line, store=store)
            except LiveCallError as e:
                # The desktop app received the request: never run it a second time locally.
                err = live_error_response(line, e)
                if err is not None:
                    stdout.write(json.dumps(err) + "\n")
                    stdout.flush()
                continue
            if proxied is None:
                # Not reachable (or not ours): use the standalone engine and re-probe in 5 s.
                next_live_probe = time.monotonic() + 5.0
        if proxied is not None:
            status, body = proxied
            answer = None if status == 202 else normalize_live_answer(line, status, body)
            if answer:
                stdout.write(answer + "\n")
                stdout.flush()
            continue

        try:
            req = json.loads(line)
        except Exception as e:
            stdout.write(json.dumps({"jsonrpc": "2.0", "id": None, "error": {"code": -32700, "message": str(e)}}) + "\n")
            stdout.flush()
            continue

        try:
            resp = engine.handle_jsonrpc(req)
        except Exception as e:  # handle_jsonrpc answers malformed input itself; this keeps the server alive regardless
            rid = req.get("id") if isinstance(req, dict) else None
            resp = {"jsonrpc": "2.0", "id": rid, "error": {"code": -32603, "message": f"Internal error: {e}"}}
        if resp is not None:
            stdout.write(json.dumps(resp) + "\n")
            stdout.flush()
    return 0


def run_self_test() -> int:
    """Runs the stdlib unittest suite in mcp/tests (each test uses its own temp config dir and a closed
    proxy port, so the real ~/.config/keysight/ and a running desktop app are never touched)."""
    import unittest

    tests_dir = Path(__file__).resolve().parent / "tests"
    if not (tests_dir / "test_engine.py").is_file():
        print(f"ERROR: the self-test suite was not found in {tests_dir}. It ships with the repository "
              "(mcp/tests); run --self-test from a checkout.", file=sys.stderr)
        return 2
    print("=== KeySight MCP Isolated Self-Test (unittest: mcp/tests) ===")
    suite = unittest.defaultTestLoader.discover(str(tests_dir), pattern="test*.py", top_level_dir=str(tests_dir))
    result = unittest.TextTestRunner(stream=sys.stdout, verbosity=2).run(suite)
    passed = result.testsRun - len(result.failures) - len(result.errors) - len(result.skipped)
    print(f"=== Summary: {passed} passed, {len(result.failures) + len(result.errors)} failed, {len(result.skipped)} skipped ===")
    return 0 if result.wasSuccessful() else 1


def main() -> None:
    parser = argparse.ArgumentParser(description="KeySight Universal Zero-Dependency MCP Server (Stdio + Streamable HTTP)")
    parser.add_argument("--http", action="store_true", help="Run Streamable HTTP MCP + REST API v1 + OpenAPI 3.1 + SSE server")
    parser.add_argument("--host", default="127.0.0.1",
                        help="Bind host for --http mode (default: 127.0.0.1 loopback-only). Any other address needs "
                             "agent_allow_remote=true, a token of 32+ characters, --tls-cert and --tls-key, and must be "
                             "one interface address (never 0.0.0.0 or ::)")
    parser.add_argument("--port", type=int, default=None, help=f"Listen port for --http mode (default: {DEFAULT_PORT} or KEYSIGHT_MCP_PORT)")
    parser.add_argument("--tls-cert", default=None, help="PEM certificate chain for HTTPS (required for a non-loopback --host)")
    parser.add_argument("--tls-key", default=None, help="PEM private key for --tls-cert")
    parser.add_argument("--print-config", choices=["http", "stdio", "claude", "cursor", "antigravity", "codex", "vscode"])
    parser.add_argument("--self-test", action="store_true", help="Run isolated self-test (zero mutation to user config)")
    args = parser.parse_args()

    if args.print_config:
        print_client_config(args.print_config)
        return
    if args.self_test:
        sys.exit(run_self_test())
    if args.http:
        store = KeySightStore()
        cfg = store.load_config()
        port = args.port or store.resolve_port(cfg)
        if bool(args.tls_cert) != bool(args.tls_key):
            print("ERROR: --tls-cert and --tls-key must be given together.", file=sys.stderr)
            sys.exit(2)
        problem = remote_bind_problem(args.host, cfg, store.resolve_token(cfg), tls=bool(args.tls_cert))
        if problem:
            print(f"ERROR: Refusing to bind {args.host}: {problem}. For remote use, prefer an SSH tunnel to "
                  "127.0.0.1 (see SECURITY.md).", file=sys.stderr)
            sys.exit(2)
        tls_context: Optional[ssl.SSLContext] = None
        if args.tls_cert:
            tls_context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
            tls_context.minimum_version = ssl.TLSVersion.TLSv1_2
            try:
                tls_context.load_cert_chain(args.tls_cert, args.tls_key)
            except (OSError, ssl.SSLError) as e:
                print(f"ERROR: cannot load the TLS certificate or key: {e}", file=sys.stderr)
                sys.exit(2)
        engine = KeySightMcpEngine(store, port=port, mode="standalone_http")
        try:
            srv = make_http_server(args.host, port, engine, tls_context=tls_context)
        except OSError as e:
            print(f"ERROR: cannot listen on {args.host}:{port} ({e.strerror or e}). Another program may already use "
                  "that port; KeySight does not fall back to a different one.", file=sys.stderr)
            sys.exit(2)
        bound = str(srv.server_address[0]).split("%")[0]
        if args.host.strip().lower() not in LOOPBACK_HOSTS and ipaddress.ip_address(bound).is_unspecified:
            # A host name that resolved to the all-interfaces address: refuse it like 0.0.0.0 itself.
            srv.server_close()
            print(f"ERROR: Refusing to bind {args.host}: it resolves to all interfaces ({bound}); give the address of "
                  "one interface.", file=sys.stderr)
            sys.exit(2)
        scheme = "https" if tls_context is not None else "http"
        print(f"KeySight MCP HTTP server listening on {scheme}://{args.host}:{engine.port}/mcp", flush=True)
        try:
            srv.serve_forever()
        except KeyboardInterrupt:
            pass
        finally:
            srv.server_close()
        return

    sys.exit(serve_stdio())


if __name__ == "__main__":
    main()
