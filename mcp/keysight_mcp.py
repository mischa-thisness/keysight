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
import hmac
import http.client
import io
import json
import os
import platform
import re
import secrets
import socket
import stat
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any, Dict, List, Optional, Tuple

SERVER_VERSION = "1.2.0"
DEFAULT_PORT = 18430
SUPPORTED_PROTOCOLS = {
    "2024-11-05",
    "2025-03-26",
    "2025-06-18",
    "2025-11-25",
    "2026-01-26",
}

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

# Per-install local API token file (inside the KeySight config directory, owner-only permissions).
LOCAL_TOKEN_FILENAME = "agent_token"
LOCAL_TOKEN_MIN_LENGTH = 32


def is_well_formed_local_token(tok: str) -> bool:
    return len(tok) >= LOCAL_TOKEN_MIN_LENGTH and tok.isascii() and tok.isalnum()


# Config keys that guard the agent API itself (kill switch, port, remote access, tokens, hardware
# flash opt-in). They are never writable through keysight_config(action="set"): only the user can
# change them, by editing config.json by hand.
AGENT_GUARDED_CONFIG_PREFIX = "agent_"


def is_agent_writable_config_key(key: str) -> bool:
    k = str(key).lower()
    return k in DEFAULT_CONFIG and not k.startswith(AGENT_GUARDED_CONFIG_PREFIX)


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


DEFAULT_CONFIG: Dict[str, Any] = {
    "hotkey_toggle_hud": "Ctrl+Alt+Win+/",
    "hotkey_toggle_hud_macos": "Ctrl+Opt+Cmd+/",
    "theme": "obsidian",
    "overlay_opacity": 0.94,
    "default_scope": "ActivePlus",
    "hold_left_ctrl_peek_enabled": True,
    "hold_left_ctrl_delay": 0.55,
    "hold_left_alt_peek_enabled": True,
    "hold_left_alt_delay": 0.65,
    "hold_left_cmd_peek_enabled": True,
    "hold_left_cmd_delay": 0.55,
    "hold_left_opt_peek_enabled": True,
    "hold_left_opt_delay": 0.65,
    "live_modifier_ribbon_enabled": True,
    "mouse_to_shortcut_coach_enabled": True,
    "keystroke_echo_enabled": True,
    "keystroke_echo_only_known_shortcuts": True,
    "hide_mastered_in_hud": False,
    "only_essentials_in_peek": False,
    "auto_master_after_uses": 5,
    "agent_mcp_enabled": True,
    "agent_mcp_port": DEFAULT_PORT,
    "agent_allow_remote": False,
    "agent_remote_token": "",
    "agent_allow_hardware_flash": False,
}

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


def _s(sid: str, app_id: str, app_name: str, cat: str, title: str, desc: str, tokens: List[str],
       source: str = "Curated", essential: bool = False, is_global: bool = False, keywords: Optional[List[str]] = None) -> Dict[str, Any]:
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
        with self._lock:
            path.parent.mkdir(parents=True, exist_ok=True)
            tmp = path.with_suffix(path.suffix + ".tmp")
            tmp.write_text(json.dumps(data, indent=2, sort_keys=True) + "\n", encoding="utf-8")
            os.replace(tmp, path)

    def load_config(self) -> Dict[str, Any]:
        cfg = copy.deepcopy(DEFAULT_CONFIG)
        raw = self._read_json(self.config_path)
        if isinstance(raw, dict):
            cfg.update(raw)
        return cfg

    def save_config(self, cfg: Dict[str, Any]) -> None:
        self._write_json(self.config_path, cfg)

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
                    path.parent.mkdir(parents=True, exist_ok=True)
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
        non-loopback callers must present agent_remote_token."""
        env_t = os.environ.get("KEYSIGHT_MCP_TOKEN", "").strip()
        if env_t:
            return [env_t]
        c = cfg if cfg is not None else self.load_config()
        out: List[str] = []
        remote = str(c.get("agent_remote_token", "") or "").strip()
        if remote:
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
            title = str(it.get("title", "")).strip()
            if not title or not toks:
                continue
            app_id = str(it.get("app_id", "layer.custom")).strip() or "layer.custom"
            app_name = str(it.get("app_name", app_id)).strip() or app_id
            out.append({
                "id": str(it.get("id") or f"custom.{uuid.uuid4().hex[:8]}"),
                "app_id": app_id,
                "app_name": app_name,
                "category": str(it.get("category", "Custom")),
                "title": title,
                "description": str(it.get("description", "Custom user shortcut.")),
                "tokens": toks,
                "key_string": " ".join(toks),
                "source": "Custom",
                "essential": bool(it.get("essential", False)),
                "is_global": bool(it.get("is_global", app_id.startswith("layer."))),
                "is_custom": True,
                "is_overridden": False,
                "is_disabled": False,
                "keywords": list(it.get("keywords") or [title.lower(), app_name.lower(), "custom"]),
            })
        return out

    def save_custom_shortcuts(self, items: List[Dict[str, Any]]) -> None:
        self._write_json(self.custom_shortcuts_path, {
            "schema_version": 1,
            "updated_utc": utc_now_iso(),
            "shortcuts": items,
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
            return raw
        return {
            "cards": {},
            "mastered_ids": [],
            "pinned_ids": ["ks.toggle_hud", "agy.search_conversations", "sys.lock_screen"],
            "total_shortcuts_used_live": 0,
            "total_mouse_misses_caught": 0,
            "daily_streak_days": 1,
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
                    for idx, e in enumerate(arr):
                        if not isinstance(e, dict):
                            continue
                        k = str(e.get("key", "")).strip()
                        cmd = str(e.get("command", "")).strip()
                        if not k or not cmd or cmd.startswith("-"):
                            continue
                        toks = parse_tokens(k)
                        if toks:
                            extras.append(_s(f"ide.live.{app_id.lower()}.{idx}", app_id, app_name, "Live User Keybindings", cmd,
                                             f"Live custom binding from {app_name} keybindings.json.", toks, "LiveConfig", False, False, [cmd.lower(), app_name.lower()]))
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
            sig = "+".join(t.lower() for t in toks)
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
                sig = "+".join(t.lower() for t in toks)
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
            dead = []
            for q in self._sse_listeners:
                try:
                    q.append(line)
                except Exception:
                    dead.append(q)
            for d in dead:
                self._sse_listeners.remove(d)

    def try_named_pipe_overlay(self, verb: str, query: str = "") -> Optional[Dict[str, Any]]:
        """Optional fast path on Windows to forward overlay actions to KeySightWin Named Pipe if running."""
        if platform.system() != "Windows":
            return None
        cmd = f"{verb} {query}".strip() if query else verb
        try:
            with open(r"\\.\pipe\KeySightWin_IPC_v1", "r+b", buffering=0) as pipe:
                pipe.write((cmd + "\n").encode("utf-8"))
                raw = pipe.read(4096)
                if raw:
                    return json.loads(raw.decode("utf-8", errors="replace").strip())
        except Exception:
            return None
        return None


# ---------------------------------------------------------------------------
# MCP Tools / Resources / Prompts Spec (Exact 1:1 Parity with C# & Swift)
# ---------------------------------------------------------------------------

def _tool(name: str, title: str, desc: str, props: Dict[str, Any], required: Optional[List[str]] = None,
          read_only: bool = False, idempotent: bool = True) -> Dict[str, Any]:
    schema: Dict[str, Any] = {"type": "object", "properties": props}
    if required:
        schema["required"] = required
    return {
        "name": name,
        "title": title,
        "description": desc,
        "inputSchema": schema,
        "annotations": {
            "title": title,
            "readOnlyHint": read_only,
            "destructiveHint": False,
            "idempotentHint": idempotent,
            "openWorldHint": False,
        },
    }


TOOLS_SPEC: List[Dict[str, Any]] = [
    _tool("keysight_status", "Get KeySight Live Status",
          "Inspect active app/window, overlay visibility, catalog stats, live parsers, SM-2 trainer summary, Keychron status, and MCP state.",
          {"include_sources": {"type": "boolean"}}, read_only=True),
    _tool("keysight_search_shortcuts", "Search Keyboard Shortcuts",
          "Search shortcuts across apps, categories, chord/key combos, or natural-language action queries.",
          {
              "query": {"type": "string"},
              "app": {"type": "string"},
              "category": {"type": "string"},
              "keys": {"type": "string"},
              "global_only": {"type": "boolean"},
              "essential_only": {"type": "boolean"},
              "include_disabled": {"type": "boolean"},
              "limit": {"type": "integer", "minimum": 1, "maximum": 200},
          }, read_only=True),
    _tool("keysight_list_apps", "List Indexed Applications & Layers",
          "List all indexed application profiles, global layers, running state, and shortcut counts.",
          {"include_global_layers": {"type": "boolean"}, "running_only": {"type": "boolean"}}, read_only=True),
    _tool("keysight_audit_conflicts", "Audit Shortcut Conflicts & Occupancy",
          "Detect duplicate/conflicting global & per-app bindings, shadowed combos, and missing ergonomic defaults.",
          {"app": {"type": "string"}, "conflicts_only": {"type": "boolean"}, "include_ergonomic_suggestions": {"type": "boolean"}}, read_only=True),
    _tool("keysight_overlay", "Control Live HUD Overlay",
          "Show, hide, toggle, or filter the live KeySight HUD overlay, Spatial X-Ray badges, or Pinned Practice Strip.",
          {
              "action": {"type": "string", "enum": ["show", "hide", "toggle", "filter", "xray", "strip"]},
              "app": {"type": "string"},
              "query": {"type": "string"},
              "scope": {"type": "string", "enum": ["active_app", "active_plus", "global_only", "live_menus", "all_apps", "practicing", "missed", "audit_conflicts"]},
          }, required=["action"], idempotent=False),
    _tool("keysight_custom_shortcuts", "Manage Custom User Shortcuts",
          "List, upsert, delete, import, or export custom user shortcuts in ~/.config/keysight/custom_shortcuts.json.",
          {
              "action": {"type": "string", "enum": ["list", "upsert", "delete", "import", "export"]},
              "id": {"type": "string"},
              "app_id": {"type": "string"},
              "app_name": {"type": "string"},
              "category": {"type": "string"},
              "title": {"type": "string"},
              "description": {"type": "string"},
              "tokens": {"type": "array", "items": {"type": "string"}},
              "keys": {"type": "string"},
              "is_global": {"type": "boolean"},
              "keywords": {"type": "array", "items": {"type": "string"}},
              "shortcuts": {"type": "array"},
              "merge": {"type": "boolean"},
          }, required=["action"], idempotent=False),
    _tool("keysight_trainer", "Interactive SM-2 Spaced-Repetition Trainer",
          "Inspect mastery stats, draw highest-priority due card, submit recall answers, or reset SM-2 deck progress.",
          {
              "action": {"type": "string", "enum": ["stats", "next_card", "submit_answer", "reset_deck"]},
              "app": {"type": "string"},
              "shortcut_id": {"type": "string"},
              "answer": {"type": "string"},
              "correct": {"type": "boolean"},
              "quality": {"type": "integer", "minimum": 0, "maximum": 5},
              "reaction_ms": {"type": "number"},
          }, required=["action"], idempotent=False),
    _tool("keysight_keychron", "Keychron Q12 HE / QMK/VIA Layer Studio",
          "Inspect live/saved Keychron QMK/VIA layers, update layer or rotary encoder bindings (allowlisted keycodes only; EEPROM flashing needs the user-set agent_allow_hardware_flash opt-in plus an on-screen confirmation for every flash), and export cross-OS JSON profiles.",
          {
              "action": {"type": "string", "enum": ["status", "list_layers", "set_layer_binding", "export_profile"]},
              "layer": {"type": "integer", "minimum": 0, "maximum": 7},
              "row": {"type": "integer", "minimum": 0, "maximum": 5},
              "col": {"type": "integer", "minimum": 0, "maximum": 18},
              "key": {"type": "string"},
              "keycode": {"type": "string"},
              "encoder_direction": {"type": "string", "enum": ["cw", "ccw"]},
              "flash_eeprom": {"type": "boolean"},
          }, required=["action"], idempotent=False),
    _tool("keysight_config", "Get or Update KeySight Configuration",
          "Read ~/.config/keysight/config.json (secrets redacted) or update display preferences (hotkey, theme, overlay_opacity, peek/echo toggles). The agent_* safety keys are read-only here; only the user can change them, by editing config.json.",
          {"action": {"type": "string", "enum": ["get", "set"]}, "values": {"type": "object"}}, required=["action"]),
    _tool("keysight_reload", "Reload Live Config Parsers & Custom Shortcuts",
          "Immediately reload live config parsers and custom shortcuts.",
          {"include_keychron": {"type": "boolean"}, "include_live_menus": {"type": "boolean"}}),
]

RESOURCES_SPEC: List[Dict[str, Any]] = [
    {"uri": "keysight://status", "name": "KeySight Live Status", "mimeType": "application/json"},
    {"uri": "keysight://shortcuts", "name": "Indexed Shortcuts Catalog", "mimeType": "application/json"},
    {"uri": "keysight://conflicts", "name": "Shortcut Conflict Audit", "mimeType": "application/json"},
    {"uri": "keysight://config", "name": "Sanitized KeySight Configuration", "mimeType": "application/json"},
]

PROMPTS_SPEC: List[Dict[str, Any]] = [
    {"name": "audit-my-shortcuts", "description": "Audit live shortcut conflicts and propose zero-conflict ergonomic fixes."},
    {"name": "learn-app-shortcuts", "description": "Run an interactive SM-2 spaced-repetition shortcut drill session.", "arguments": [{"name": "app", "required": False}]},
    {"name": "design-ergonomic-keymap", "description": "Design a conflict-free Keychron Q12 HE / QMK/VIA layer layout.", "arguments": [{"name": "workflow", "required": False}]},
]


class KeySightMcpEngine:
    def __init__(self, store: KeySightStore, port: int = DEFAULT_PORT, mode: str = "standalone_python") -> None:
        self.store = store
        self.port = port
        self.mode = mode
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
            "overlay": copy.deepcopy(self.store._overlay_state),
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
                "live_uses": int(tr.get("total_shortcuts_used_live", 0)),
                "mouse_misses": int(tr.get("total_mouse_misses_caught", 0)),
                "daily_streak_days": int(tr.get("daily_streak_days", 1)),
            },
            "keychron": {
                "connected": False,
                "product": kc.get("product_name", "Keychron Q12 HE"),
                "via_version": int(kc.get("via_protocol_version", 12)),
                "layers": int(kc.get("layer_count", 8)),
                "hardware_flash_enabled": bool(cfg.get("agent_allow_hardware_flash", False)),
            },
            "mcp": {
                "enabled": bool(cfg.get("agent_mcp_enabled", True)),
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

    def execute_tool(self, name: str, args: Dict[str, Any]) -> Tuple[bool, Dict[str, Any]]:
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
                self.store.save_custom_shortcuts(new_items)
                self.store.emit_sse("custom_shortcuts", {"action": "delete", "id": sid, "count": len(new_items)})
                return True, {"ok": True, "deleted": sid, "remaining_custom": len(new_items)}
            if action == "import":
                arr = args.get("shortcuts")
                if not isinstance(arr, list):
                    return False, {"ok": False, "error": "missing_shortcuts_array"}
                merge = bool(args.get("merge", True))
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
                self.store.save_custom_shortcuts(base)
                return True, {"ok": True, "imported": imported, "total_custom": len(base), "merge": merge}
            return False, {"ok": False, "error": "invalid_action", "action": action}

        if name == "keysight_trainer":
            action = str(args.get("action", "stats")).lower()
            app_f = str(args.get("app", "")).strip()
            all_sc = [s for s in self.store.all_shortcuts() if not s.get("is_disabled") and s.get("tokens")]
            pool = [s for s in all_sc if app_f.lower() in s["app_id"].lower() or app_f.lower() in s["app_name"].lower()] if app_f else all_sc
            if not pool:
                pool = all_sc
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
                    ans_toks = parse_tokens(args.get("answer"))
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
            flash_allowed = bool(cfg.get("agent_allow_hardware_flash", False))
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
                layer = max(0, min(7, int(args.get("layer", 2))))
                enc_dir = str(args.get("encoder_direction", "") or "").lower()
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
                    "message": "Saved to keychron_profiles.json (start KeySight.app / KeySightWin.exe with USB keyboard connected to flash live EEPROM).",
                }

            if action == "export_profile":
                self.store.keychron_backups_dir.mkdir(parents=True, exist_ok=True)
                stamp = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%d_%H-%M-%S")
                export_path = self.store.keychron_backups_dir / f"keychron_profile_{stamp}.json"
                self.store._write_json(export_path, prof)
                return True, {"ok": True, "source": "saved_profile", "export_path": str(export_path), "profile": prof}

            return False, {"ok": False, "error": "invalid_action", "action": action}

        if name == "keysight_config":
            action = str(args.get("action", "get")).lower()
            cfg = self.store.load_config()
            if action == "get":
                return True, {"ok": True, "config": self.store.redact_config(cfg)}
            if action == "set":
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
                    try:
                        if kl == "overlay_opacity":
                            v = max(0.4, min(1.0, float(v)))
                        elif kl == "auto_master_after_uses":
                            v = max(1, min(50, int(v)))
                    except (TypeError, ValueError):
                        rejected.append(kl)
                        continue
                    cfg[kl] = v
                    applied[kl] = v
                if applied:
                    self.store.save_config(cfg)
                    self.store.emit_sse("config", {"applied": applied})
                res: Dict[str, Any] = {"ok": True, "applied": applied, "rejected": sorted(rejected), "config": self.store.redact_config(cfg)}
                if rejected:
                    res["hint"] = "agent_* safety keys and unknown keys cannot be changed through this API; the user must edit ~/.config/keysight/config.json by hand."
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

    def handle_jsonrpc(self, req: Dict[str, Any]) -> Optional[Dict[str, Any]]:
        method = str(req.get("method", ""))
        if "id" not in req or method.startswith("notifications/"):
            return None
        rid = req["id"]
        params = req.get("params") if isinstance(req.get("params"), dict) else {}

        if method == "initialize":
            ver = str(params.get("protocolVersion", "2025-11-25"))
            return {
                "jsonrpc": "2.0",
                "id": rid,
                "result": {
                    "protocolVersion": ver if ver in SUPPORTED_PROTOCOLS else "2025-11-25",
                    "capabilities": {
                        "tools": {"listChanged": False},
                        "resources": {"subscribe": False, "listChanged": False},
                        "prompts": {"listChanged": False},
                    },
                    "serverInfo": {
                        "name": "keysight",
                        "title": "KeySight — Shortcut Overlay, Auditor, Trainer & Keychron QMK/VIA Studio",
                        "version": SERVER_VERSION,
                    },
                    "instructions": (
                        "Controls KeySight shortcut overlay, searches curated + live + custom shortcuts, "
                        "audits conflicts, runs SM-2 spaced-repetition drills, and configures Keychron Q12 HE QMK/VIA layers."
                    ),
                },
            }
        if method == "ping":
            return {"jsonrpc": "2.0", "id": rid, "result": {}}
        if method == "tools/list":
            return {"jsonrpc": "2.0", "id": rid, "result": {"tools": TOOLS_SPEC}}
        if method == "tools/call":
            ok, payload = self.execute_tool(str(params.get("name", "")), params.get("arguments") or {})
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
            pr = self.get_prompt(str(params.get("name", "")), params.get("arguments") or {})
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
                "enabled": bool(cfg.get("agent_mcp_enabled", True)),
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
            "security": {
                "loopback_only_default": True,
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
                "/api/v1/tool/{tool_name}": {"post": {"summary": "Invoke any of the 10 KeySight MCP tools via REST JSON"}},
            },
        }


# ---------------------------------------------------------------------------
# Streamable HTTP MCP + REST API v1 + OpenAPI 3.1 + SSE HTTP Server (--http)
# ---------------------------------------------------------------------------

def make_http_server(host: str, port: int, engine: KeySightMcpEngine) -> ThreadingHTTPServer:
    class KeySightHTTPHandler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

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

            # 3. Bearer token on every route (constant-time), loopback included
            auth_hdr = (self.headers.get("Authorization") or "").strip()
            bearer = auth_hdr[7:].strip() if auth_hdr.lower().startswith("bearer ") else ""
            accepted = engine.store.accepted_tokens(engine.store.load_config(), is_loopback)
            if not token_matches(bearer, accepted):
                if is_loopback:
                    self._send_json(403, {
                        "ok": False,
                        "error": "unauthorized_bearer_token",
                        "hint": "Send 'Authorization: Bearer <token>'. Run --print-config to get a client snippet with the local token.",
                    })
                else:
                    self._send_json(403, {"ok": False, "error": "unauthorized_or_loopback_required"})
                return False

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
            if not self._check_security():
                return
            route, _ = self._parse_route()
            if route == "mcp":
                self._send_json(204, None, {"Mcp-Session-Id": engine.session_id})
                return
            self._send_json(405, {"ok": False, "error": "method_not_allowed"})

        def do_GET(self) -> None:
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

            if not bool(cfg.get("agent_mcp_enabled", True)):
                self._send_json(503, {"ok": False, "error": "agent_mcp_disabled", "hint": "Set agent_mcp_enabled=true in ~/.config/keysight/config.json."})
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
                self.close_connection = True
                self.send_response(200)
                self.send_header("Content-Type", "text/event-stream; charset=utf-8")
                self.send_header("Cache-Control", "no-cache, no-transform")
                self.send_header("X-Content-Type-Options", "nosniff")
                self.send_header("Connection", "close" if once else "keep-alive")
                self.end_headers()
                init_frame = f"event: status\ndata: {json.dumps(engine.status_payload(True), separators=(',', ':'))}\n\n".encode("utf-8")
                try:
                    self.wfile.write(init_frame)
                    self.wfile.flush()
                except Exception:
                    return
                if once:
                    return
                queue: List[bytes] = []
                with engine.store._sse_lock:
                    engine.store._sse_listeners.append(queue)
                last_ping = time.monotonic()
                try:
                    while True:
                        if queue:
                            chunk = queue.pop(0)
                            self.wfile.write(chunk)
                            self.wfile.flush()
                        elif time.monotonic() - last_ping >= 20.0:
                            last_ping = time.monotonic()
                            self.wfile.write(b": ping\n\n")
                            self.wfile.flush()
                        else:
                            time.sleep(0.15)
                except Exception:
                    pass
                finally:
                    with engine.store._sse_lock:
                        if queue in engine.store._sse_listeners:
                            engine.store._sse_listeners.remove(queue)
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
            if not bool(cfg.get("agent_mcp_enabled", True)):
                self._send_json(503, {"ok": False, "error": "agent_mcp_disabled"})
                return

            cl = int(self.headers.get("Content-Length") or "0")
            if cl < 0 or cl > 524288:
                self._send_json(400, {"ok": False, "error": "payload_too_large"})
                return
            raw_body = self.rfile.read(cl) if cl > 0 else b""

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
                ok, payload = engine.execute_tool(tool_name, args)
                self._send_json(200 if ok else 400, payload)
                return

            self._send_json(404, {"ok": False, "error": "not_found", "path": "/" + route})

    class ReusableThreadingHTTPServer(ThreadingHTTPServer):
        allow_reuse_address = True
        daemon_threads = True

    srv = ReusableThreadingHTTPServer((host, port), KeySightHTTPHandler)
    engine.port = srv.server_address[1]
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


def proxy_to_desktop_mcp(raw_line: str, timeout: Optional[float] = None, store: Optional["KeySightStore"] = None,
                         connect_timeout: float = LIVE_CONNECT_TIMEOUT) -> Optional[Tuple[int, str]]:
    """Forward one JSON-RPC line to the running desktop app.

    Returns None only when the request was certainly not executed there (nothing is listening, or
    the listener rejected it before running it), so the caller may serve it from the standalone
    engine. Raises LiveCallError when the request was sent but no usable answer came back.
    """
    st = store if store is not None else KeySightStore()
    read_timeout = timeout if timeout is not None else live_call_timeout()
    env_port = os.environ.get("KEYSIGHT_MCP_PORT", "").strip()
    port = env_port or str(st.resolve_port())
    base_url = os.environ.get("KEYSIGHT_MCP_URL", f"http://127.0.0.1:{port}").rstrip("/")
    # The per-install token is only ever sent to a loopback URL.
    token = st.resolve_client_token(for_loopback=is_loopback_url(base_url))
    headers = {"Content-Type": "application/json", "Accept": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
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
    env_port = os.environ.get("KEYSIGHT_MCP_PORT", "").strip()
    port = env_port or str(store.resolve_port())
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
            if status == 202 or not body.strip():
                continue
            stdout.write(body.strip() + "\n")
            stdout.flush()
            continue

        try:
            req = json.loads(line)
        except Exception as e:
            stdout.write(json.dumps({"jsonrpc": "2.0", "id": None, "error": {"code": -32700, "message": str(e)}}) + "\n")
            stdout.flush()
            continue

        resp = engine.handle_jsonrpc(req)
        if resp is not None:
            stdout.write(json.dumps(resp) + "\n")
            stdout.flush()
    return 0


def run_self_test() -> int:
    """Comprehensive isolated self-test (zero mutation to user's real ~/.config/keysight/)."""
    passed = 0
    failed = 0

    def check(label: str, cond: bool, detail: str = "") -> None:
        nonlocal passed, failed
        if cond:
            passed += 1
            print(f"  [PASS] {label}" + (f" — {detail}" if detail else ""))
        else:
            failed += 1
            print(f"  [FAIL] {label}" + (f" — {detail}" if detail else ""))

    print("=== KeySight MCP Isolated Self-Test ===")
    old_env_dir = os.environ.get("KEYSIGHT_CONFIG_DIR")
    old_env_tok = os.environ.get("KEYSIGHT_MCP_TOKEN")

    with tempfile.TemporaryDirectory(prefix="keysight-mcp-test-") as tmpdir:
        os.environ["KEYSIGHT_CONFIG_DIR"] = tmpdir
        os.environ.pop("KEYSIGHT_MCP_TOKEN", None)

        store = KeySightStore(Path(tmpdir))
        engine = KeySightMcpEngine(store, port=0, mode="self_test")

        # 1. Protocol handshake & discovery
        init = engine.handle_jsonrpc({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2026-01-26"}})
        check("MCP initialize (2026-01-26)", bool(init and init["result"]["protocolVersion"] == "2026-01-26"))
        notif = engine.handle_jsonrpc({"jsonrpc": "2.0", "method": "notifications/initialized"})
        check("MCP notifications/initialized -> None", notif is None)
        ping = engine.handle_jsonrpc({"jsonrpc": "2.0", "id": 2, "method": "ping"})
        check("MCP ping", bool(ping and ping.get("result") == {}))

        tools_res = engine.handle_jsonrpc({"jsonrpc": "2.0", "id": 3, "method": "tools/list"})
        tools = tools_res["result"]["tools"] if tools_res else []
        check("MCP tools/list (10 tools w/ annotations)", len(tools) == 10 and all("annotations" in t for t in tools), f"{len(tools)} tools")

        res_list = engine.handle_jsonrpc({"jsonrpc": "2.0", "id": 4, "method": "resources/list"})
        res_uris = [r["uri"] for r in (res_list["result"]["resources"] if res_list else [])]
        check("MCP resources/list (4 resources)", len(res_uris) == 4, ", ".join(res_uris))
        for idx, uri in enumerate(res_uris, 10):
            rr = engine.handle_jsonrpc({"jsonrpc": "2.0", "id": idx, "method": "resources/read", "params": {"uri": uri}})
            check(f"MCP resources/read {uri}", bool(rr and rr["result"]["contents"][0]["text"]))

        pr_list = engine.handle_jsonrpc({"jsonrpc": "2.0", "id": 20, "method": "prompts/list"})
        prompts = [p["name"] for p in (pr_list["result"]["prompts"] if pr_list else [])]
        check("MCP prompts/list (3 prompts)", len(prompts) == 3, ", ".join(prompts))
        for idx, pname in enumerate(prompts, 21):
            pg = engine.handle_jsonrpc({"jsonrpc": "2.0", "id": idx, "method": "prompts/get", "params": {"name": pname, "arguments": {"app": "VS Code", "workflow": "coding"}}})
            check(f"MCP prompts/get {pname}", bool(pg and pg["result"]["messages"]))

        # 2. All 10 tools read & write verification
        ok_st, st_out = engine.execute_tool("keysight_status", {})
        check("Tool keysight_status", ok_st and st_out["catalog"]["total_shortcuts"] > 10, f"{st_out['catalog']['total_shortcuts']} shortcuts")

        ok_sr, sr_out = engine.execute_tool("keysight_search_shortcuts", {"query": "command palette"})
        check("Tool keysight_search_shortcuts", ok_sr and sr_out["returned"] >= 1, f"{sr_out['returned']} matches")

        ok_la, la_out = engine.execute_tool("keysight_list_apps", {})
        check("Tool keysight_list_apps", ok_la and la_out["count"] >= 5, f"{la_out['count']} apps")

        ok_ov, ov_out = engine.execute_tool("keysight_overlay", {"action": "filter", "app": "VS Code", "query": "terminal"})
        check("Tool keysight_overlay", ok_ov and ov_out["hud_visible"] is True and ov_out["search_query"] == "terminal")

        # Custom shortcuts upsert + conflict detection + export + delete
        ok_up, up_out = engine.execute_tool("keysight_custom_shortcuts", {
            "action": "upsert", "id": "custom.test1", "app_id": "layer.custom", "app_name": "Custom",
            "title": "Test Colliding Global", "tokens": ["Ctrl", "Alt", "Win", "/"], "is_global": True,
        })
        check("Tool keysight_custom_shortcuts(upsert)", ok_up and up_out["created"] is True)
        ok_au, au_out = engine.execute_tool("keysight_audit_conflicts", {"conflicts_only": True})
        check("Tool keysight_audit_conflicts (detects collision)", ok_au and au_out["conflicts_count"] >= 1, f"{au_out['conflicts_count']} conflict(s)")
        ok_ex, ex_out = engine.execute_tool("keysight_custom_shortcuts", {"action": "export"})
        check("Tool keysight_custom_shortcuts(export)", ok_ex and ex_out["count"] == 1)
        ok_dl, dl_out = engine.execute_tool("keysight_custom_shortcuts", {"action": "delete", "id": "custom.test1"})
        check("Tool keysight_custom_shortcuts(delete)", ok_dl and dl_out["remaining_custom"] == 0)

        # Trainer SM-2 loop
        ok_nc, nc_out = engine.execute_tool("keysight_trainer", {"action": "next_card"})
        sid = nc_out["card"]["shortcut_id"] if ok_nc else ""
        check("Tool keysight_trainer(next_card)", ok_nc and bool(sid), sid)
        ok_sa, sa_out = engine.execute_tool("keysight_trainer", {"action": "submit_answer", "shortcut_id": sid, "correct": True, "reaction_ms": 1100})
        check("Tool keysight_trainer(submit_answer)", ok_sa and sa_out["correct"] is True and sa_out["card"]["repetitions"] == 1)
        ok_ts, ts_out = engine.execute_tool("keysight_trainer", {"action": "stats"})
        check("Tool keysight_trainer(stats)", ok_ts and ts_out["total_correct"] == 1)
        ok_rs, rs_out = engine.execute_tool("keysight_trainer", {"action": "reset_deck"})
        check("Tool keysight_trainer(reset_deck)", ok_rs and rs_out["remaining_cards"] == 0)

        # Keychron studio + opt-in hardware flash guardrail
        ok_kc1, kc1 = engine.execute_tool("keysight_keychron", {"action": "set_layer_binding", "layer": 2, "key": "F13", "keycode": "0x0D38"})
        check("Tool keysight_keychron(set_layer_binding profile)", ok_kc1 and kc1["slot"] == "r0c1" and kc1["keycode"] == "0x0D38")
        ok_kc_guard, kc_guard = engine.execute_tool("keysight_keychron", {"action": "set_layer_binding", "layer": 2, "key": "F13", "keycode": "0x0D38", "flash_eeprom": True})
        check("Keychron opt-in EEPROM flash guard blocks by default", (not ok_kc_guard) and kc_guard.get("error") == "hardware_flash_disabled")
        # Keycode allowlist: firmware/bootloader/EEPROM/vendor keycodes can never be bound through the agent API
        blocked_codes = ["0x7C00", "0x7C01", "0x7C03", "0x7000", "0x7820", "0x7E0E", "0x52E0", "0x5300", "0xFFFF", "0x00E8", "0x01FF", "0x7710", "0x771F", 31744]
        allowed_codes = ["0x0000", "0x0001", "0x0004", "0x00A8", "0x00E7", "0x0D38", "0x2F29", "0x4129", "0x5021", "0x5223", "0x5264", "0x52A2", "0x7700", "0x770F", "Ctrl+Alt+K"]
        blocked_res = [engine.execute_tool("keysight_keychron", {"action": "set_layer_binding", "layer": 4, "key": "F14", "keycode": c}) for c in blocked_codes]
        allowed_res = [engine.execute_tool("keysight_keychron", {"action": "set_layer_binding", "layer": 4, "key": "F14", "keycode": c}) for c in allowed_codes]
        check("Keychron keycode allowlist rejects quantum/boot/EEPROM/vendor codes",
              all((not ok) and out.get("error") == "keycode_not_allowed" for ok, out in blocked_res),
              ", ".join(str(out.get("error")) for _, out in blocked_res if out.get("error") != "keycode_not_allowed"))
        check("Keychron keycode allowlist accepts basic/modifier/layer/macro codes", all(ok for ok, _ in allowed_res),
              ", ".join(str(c) for c, (ok, _) in zip(allowed_codes, allowed_res) if not ok))
        saved_f14 = store.load_keychron_profiles()["layers"][4]["bindings"].get("r0c2")
        check("Keychron rejected keycodes never reach keychron_profiles.json", saved_f14 == f"0x{encode_qmk_keycode('Ctrl+Alt+K'):04X}", str(saved_f14))

        ok_kc_exp, kc_exp = engine.execute_tool("keysight_keychron", {"action": "export_profile"})
        check("Tool keysight_keychron(export_profile)", ok_kc_exp and Path(kc_exp["export_path"]).exists())

        # Config update + secret redaction + reload
        cfg_raw = store.load_config()
        cfg_raw["agent_remote_token"] = "test-secret-token-value"
        store.save_config(cfg_raw)
        ok_cg, cg_out = engine.execute_tool("keysight_config", {"action": "get"})
        check("Tool keysight_config(get) redacts secret", ok_cg and cg_out["config"]["agent_remote_token"] == "***REDACTED***")
        ok_cs, cs_out = engine.execute_tool("keysight_config", {"action": "set", "values": {"theme": "midnight", "overlay_opacity": 0.88}})
        check("Tool keysight_config(set)", ok_cs and cs_out["config"]["theme"] == "midnight" and cs_out["config"]["overlay_opacity"] == 0.88)
        # Guardrail keys can never be changed through the agent API (regression: agents enabling their own opt-ins)
        guard_values = {"agent_allow_hardware_flash": True, "agent_mcp_enabled": False, "agent_mcp_port": 20000,
                        "agent_allow_remote": True, "agent_remote_token": "agent-chosen", "AGENT_ALLOW_HARDWARE_FLASH": True}
        before_cfg = store.load_config()
        ok_g1, g1 = engine.execute_tool("keysight_config", {"action": "set", "values": dict(guard_values, theme="aurora")})
        ok_g2, g2 = engine.execute_tool("keysight_config", dict(guard_values, action="set"))  # flat-args form
        after_cfg = store.load_config()
        check("Guardrail: keysight_config(set) rejects every agent_* key",
              ok_g1 and ok_g2 and g1["applied"] == {"theme": "aurora"} and g2["applied"] == {}
              and set(g1["rejected"]) == {k.lower() for k in guard_values}
              and all(after_cfg[k] == before_cfg[k] for k in DEFAULT_CONFIG if k.startswith("agent_")),
              ", ".join(g1.get("rejected", [])))
        check("Guardrail: no agent_* key is agent-writable",
              not any(is_agent_writable_config_key(k) for k in DEFAULT_CONFIG if k.startswith("agent_"))
              and is_agent_writable_config_key("theme") and not is_agent_writable_config_key("not_a_real_key"))
        ok_g3, g3 = engine.execute_tool("keysight_keychron", {"action": "set_layer_binding", "layer": 2, "key": "F13", "keycode": "0x0D38", "flash_eeprom": True})
        check("Guardrail: flash stays disabled after the agent tried to enable it", (not ok_g3) and g3.get("error") == "hardware_flash_disabled")

        ok_rl, rl_out = engine.execute_tool("keysight_reload", {})
        check("Tool keysight_reload", ok_rl and rl_out["reloaded"] is True)

        # 3. Live ephemeral HTTP MCP / REST / OpenAPI / SSE / CSRF / Auth / Kill-Switch verification
        srv = make_http_server("127.0.0.1", 0, engine)
        t = threading.Thread(target=srv.serve_forever, daemon=True)
        t.start()
        base = f"http://127.0.0.1:{engine.port}"
        try:
            local_tok = store.load_or_create_local_token()
            check("Security: per-install token created (64 hex chars)", len(local_tok) == 64 and store.local_token_path.exists())
            if os.name == "posix":
                check("Security: token file is owner-only (0600)", stat.S_IMODE(os.stat(store.local_token_path).st_mode) == 0o600)
            check("Security: token is stable across reads", store.load_or_create_local_token() == local_tok)

            def http_req(method: str, path: str, body: Optional[dict] = None, headers: Optional[dict] = None, auth: bool = True) -> Tuple[int, Dict[str, str], str]:
                hdrs = dict(headers or {})
                if auth and "Authorization" not in hdrs:
                    hdrs["Authorization"] = f"Bearer {local_tok}"
                data = None
                if body is not None:
                    data = json.dumps(body).encode("utf-8")
                    hdrs["Content-Type"] = "application/json"
                r = urllib.request.Request(base + path, data=data, headers=hdrs, method=method)
                try:
                    with urllib.request.urlopen(r, timeout=5.0) as resp:
                        return resp.status, {k.lower(): v for k, v in resp.headers.items()}, resp.read().decode("utf-8")
                except urllib.error.HTTPError as e:
                    return e.code, {k.lower(): v for k, v in e.headers.items()}, e.read().decode("utf-8", errors="replace")

            st_code, st_hdrs, st_txt = http_req("GET", "/.well-known/agent.json")
            check("HTTP GET /.well-known/agent.json + Cache-Control: no-store", st_code == 200 and st_hdrs.get("cache-control") == "no-store")
            oa_code, _, oa_txt = http_req("GET", "/openapi.json")
            check("HTTP GET /openapi.json (3.1.0)", oa_code == 200 and json.loads(oa_txt).get("openapi") == "3.1.0")
            s_code, _, s_txt = http_req("GET", "/api/v1/status")
            check("HTTP GET /api/v1/status", s_code == 200 and json.loads(s_txt).get("ok") is True)
            m_code, m_hdrs, m_txt = http_req("POST", "/mcp", {"jsonrpc": "2.0", "id": 99, "method": "tools/list"})
            check("HTTP POST /mcp + Mcp-Session-Id", m_code == 200 and "mcp-session-id" in m_hdrs and len(json.loads(m_txt)["result"]["tools"]) == 10)
            t_code, _, t_txt = http_req("POST", "/api/v1/tool/keysight_search_shortcuts", {"query": "lock"})
            check("HTTP POST /api/v1/tool/keysight_search_shortcuts", t_code == 200 and json.loads(t_txt).get("ok") is True)
            sse_code, sse_hdrs, sse_txt = http_req("GET", "/api/v1/events?once=1")
            check("HTTP GET /api/v1/events (SSE)", sse_code == 200 and "text/event-stream" in sse_hdrs.get("content-type", "") and "event: status" in sse_txt)

            # Security checks: Origin CSRF rejection
            o_code, _, o_txt = http_req("POST", "/mcp", {"jsonrpc": "2.0", "id": 100, "method": "ping"}, {"Origin": "https://evil.example"})
            check("Security: browser Origin: header rejected (403)", o_code == 403 and "browser_origin_forbidden" in o_txt)

            # Security checks: Host header must be this listener's loopback authority (DNS-rebinding guard)
            rb_get, _, rb_txt = http_req("GET", "/api/v1/status", headers={"Host": f"rebind.attacker.example:{engine.port}"})
            rb_sse, _, _ = http_req("GET", "/api/v1/events?once=1", headers={"Host": f"rebind.attacker.example:{engine.port}"})
            rb_port, _, _ = http_req("GET", "/api/v1/status", headers={"Host": "127.0.0.1:1"})
            rb_bare, _, _ = http_req("GET", "/api/v1/shortcuts?limit=5", headers={"Host": "127.0.0.1"})
            lh_code, _, _ = http_req("GET", "/api/v1/status", headers={"Host": f"LocalHost:{engine.port}"})
            check("Security: foreign Host header rejected on GET and SSE (403)",
                  rb_get == 403 and "host_header_forbidden" in rb_txt and rb_sse == 403 and rb_port == 403 and rb_bare == 403, f"{rb_get}/{rb_sse}/{rb_port}/{rb_bare}")
            check("Security: localhost:<port> Host accepted", lh_code == 200)
            check("Security: Host allowlist logic",
                  is_allowed_local_host("127.0.0.1:18430", 18430) and is_allowed_local_host("[::1]:18430", 18430)
                  and not is_allowed_local_host(None, 18430) and not is_allowed_local_host("", 18430)
                  and not is_allowed_local_host("127.0.0.1:18430.attacker.example", 18430)
                  and not is_allowed_local_host("attacker.example", 18430))

            # Security checks: POST must declare a JSON body
            def raw_post(ctype: str) -> int:
                hdrs = {"Authorization": f"Bearer {local_tok}", "Content-Type": ctype}
                r = urllib.request.Request(base + "/api/v1/tool/keysight_status", data=b"{}", headers=hdrs, method="POST")
                try:
                    with urllib.request.urlopen(r, timeout=5.0) as resp:
                        return resp.status
                except urllib.error.HTTPError as e:
                    return e.code
            ct_codes = [raw_post("text/plain"), raw_post("application/x-www-form-urlencoded"), raw_post("application/json; charset=utf-8")]
            check("Security: POST without Content-Type: application/json rejected (415)", ct_codes == [415, 415, 200], str(ct_codes))

            # Security checks: every route needs the Bearer token, loopback included
            anon = [
                http_req("GET", "/api/v1/status", auth=False)[0],
                http_req("GET", "/api/v1/shortcuts?limit=5", auth=False)[0],
                http_req("GET", "/api/v1/events?once=1", auth=False)[0],
                http_req("GET", "/.well-known/agent.json", auth=False)[0],
                http_req("GET", "/openapi.json", auth=False)[0],
                http_req("POST", "/mcp", {"jsonrpc": "2.0", "id": 102, "method": "ping"}, auth=False)[0],
                http_req("POST", "/api/v1/tool/keysight_reload", {}, auth=False)[0],
                http_req("DELETE", "/mcp", auth=False)[0],
            ]
            check("Security: loopback requests without a token are rejected on every route (403)", all(c == 403 for c in anon), str(anon))
            wrong_code, _, wrong_txt = http_req("GET", "/api/v1/status", headers={"Authorization": "Bearer wrong"})
            check("Security: wrong Bearer token rejected (403)", wrong_code == 403 and "unauthorized_bearer_token" in wrong_txt)

            # agent_remote_token (configured in step 2) is also accepted on loopback
            rt_code, _, _ = http_req("GET", "/api/v1/status", headers={"Authorization": "Bearer test-secret-token-value"})
            check("Security: configured agent_remote_token accepted", rt_code == 200)

            # KEYSIGHT_MCP_TOKEN, when set, is the only accepted token
            os.environ["KEYSIGHT_MCP_TOKEN"] = "unit-test-bearer-42"
            bad_code, _, _ = http_req("GET", "/api/v1/status", headers={"Authorization": "Bearer wrong"})
            good_code, _, _ = http_req("GET", "/api/v1/status", headers={"Authorization": "Bearer unit-test-bearer-42"})
            shadowed_code, _, _ = http_req("GET", "/api/v1/status")
            check("Security: constant-time Bearer token auth (KEYSIGHT_MCP_TOKEN override)", bad_code == 403 and good_code == 200 and shadowed_code == 403)
            os.environ.pop("KEYSIGHT_MCP_TOKEN", None)

            # Client helpers pick the token up automatically
            check("Client: resolve_client_token never offers the local token to non-loopback URLs",
                  store.resolve_client_token({"agent_remote_token": ""}, for_loopback=False) == ""
                  and store.resolve_client_token({"agent_remote_token": ""}) == local_tok
                  and is_loopback_url("http://127.0.0.1:18430") and is_loopback_url("http://[::1]:18430")
                  and not is_loopback_url("http://192.0.2.10:18430") and not is_loopback_url("http://127.0.0.1.example.com"))
            old_port = os.environ.get("KEYSIGHT_MCP_PORT")
            os.environ["KEYSIGHT_MCP_PORT"] = str(engine.port)
            try:
                prox = proxy_to_desktop_mcp(json.dumps({"jsonrpc": "2.0", "id": 103, "method": "ping"}), timeout=5.0, store=store)
                check("Client: stdio proxy authenticates with the local token", bool(prox and prox[0] == 200 and json.loads(prox[1]).get("result") == {}))
                other = KeySightStore(Path(tmpdir) / "other-user")  # separate config dir -> different token
                prox_bad = proxy_to_desktop_mcp(json.dumps({"jsonrpc": "2.0", "id": 104, "method": "ping"}), timeout=5.0, store=other)
                check("Client: stdio proxy falls back to standalone when its token is not accepted", prox_bad is None)

                # A listener that accepts the request but never answers: the call must fail with an
                # error and must NOT be re-run by the standalone engine.
                stall = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
                stall.bind(("127.0.0.1", 0))
                stall.listen(4)
                os.environ["KEYSIGHT_MCP_PORT"] = str(stall.getsockname()[1])
                os.environ["KEYSIGHT_MCP_LIVE_TIMEOUT"] = "1"
                try:
                    timed_out = False
                    try:
                        proxy_to_desktop_mcp(json.dumps({"jsonrpc": "2.0", "id": 105, "method": "ping"}), timeout=0.4, store=store)
                    except LiveCallError:
                        timed_out = True
                    check("Client: stdio proxy raises (no fallback) when a sent request gets no answer", timed_out)
                    stall_store = KeySightStore(Path(tmpdir) / "stall-user")
                    write_call = {"jsonrpc": "2.0", "id": 106, "method": "tools/call", "params": {
                        "name": "keysight_custom_shortcuts", "arguments": {
                            "action": "upsert", "id": "stall.probe", "title": "Stall Probe", "tokens": ["Ctrl", "Alt", "9"]}}}
                    out = io.StringIO()
                    serve_stdio(io.StringIO(json.dumps(write_call) + "\n" + json.dumps({"jsonrpc": "2.0", "method": "notifications/initialized"}) + "\n"),
                                out, stall_store)
                    lines = [json.loads(x) for x in out.getvalue().splitlines() if x.strip()]
                    check("Client: stdio answers a timed-out live call with a JSON-RPC error and does not re-run it locally",
                          len(lines) == 1 and lines[0].get("id") == 106 and lines[0].get("error", {}).get("code") == -32000
                          and not stall_store.custom_shortcuts_path.exists(),
                          f"lines={len(lines)}")
                finally:
                    os.environ.pop("KEYSIGHT_MCP_LIVE_TIMEOUT", None)
                    stall.close()

                # Nothing listening: connect fails fast and the standalone engine serves the request.
                free = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
                free.bind(("127.0.0.1", 0))
                free_port = free.getsockname()[1]
                free.close()
                os.environ["KEYSIGHT_MCP_PORT"] = str(free_port)
                t0 = time.monotonic()
                prox_down = proxy_to_desktop_mcp(json.dumps({"jsonrpc": "2.0", "id": 107, "method": "ping"}), store=store)
                out = io.StringIO()
                serve_stdio(io.StringIO(json.dumps({"jsonrpc": "2.0", "id": 108, "method": "ping"}) + "\n"), out, KeySightStore(Path(tmpdir) / "stall-user"))
                check("Client: stdio falls back to the standalone engine only when the connect fails",
                      prox_down is None and json.loads(out.getvalue()).get("result") == {} and time.monotonic() - t0 < 5.0)
            finally:
                if old_port is None:
                    os.environ.pop("KEYSIGHT_MCP_PORT", None)
                else:
                    os.environ["KEYSIGHT_MCP_PORT"] = old_port

            # Security checks: master kill switch agent_mcp_enabled=false
            # (set directly in config.json: the kill switch is not writable through the agent API)
            ks_cfg = store.load_config()
            ks_cfg["agent_mcp_enabled"] = False
            store.save_config(ks_cfg)
            ks_mcp, _, _ = http_req("POST", "/mcp", {"jsonrpc": "2.0", "id": 101, "method": "ping"})
            ks_man, _, _ = http_req("GET", "/.well-known/agent.json")
            check("Security: agent_mcp_enabled=false returns 503 on /mcp (manifest 200)", ks_mcp == 503 and ks_man == 200)
        finally:
            srv.shutdown()
            srv.server_close()

    if old_env_dir is None:
        os.environ.pop("KEYSIGHT_CONFIG_DIR", None)
    else:
        os.environ["KEYSIGHT_CONFIG_DIR"] = old_env_dir
    if old_env_tok is not None:
        os.environ["KEYSIGHT_MCP_TOKEN"] = old_env_tok

    print(f"=== Summary: {passed} passed, {failed} failed ===")
    return 0 if failed == 0 else 1


def main() -> None:
    parser = argparse.ArgumentParser(description="KeySight Universal Zero-Dependency MCP Server (Stdio + Streamable HTTP)")
    parser.add_argument("--http", action="store_true", help="Run Streamable HTTP MCP + REST API v1 + OpenAPI 3.1 + SSE server")
    parser.add_argument("--host", default="127.0.0.1", help="Bind host for --http mode (default: 127.0.0.1 loopback-only)")
    parser.add_argument("--port", type=int, default=None, help=f"Listen port for --http mode (default: {DEFAULT_PORT} or KEYSIGHT_MCP_PORT)")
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
        if args.host not in ("127.0.0.1", "localhost", "::1") and not store.resolve_token(cfg):
            print("ERROR: Refusing non-loopback bind without KEYSIGHT_MCP_TOKEN or agent_remote_token configured.", file=sys.stderr)
            sys.exit(2)
        engine = KeySightMcpEngine(store, port=port, mode="standalone_http")
        srv = make_http_server(args.host, port, engine)
        print(f"KeySight MCP HTTP server listening on http://{args.host}:{engine.port}/mcp", flush=True)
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
