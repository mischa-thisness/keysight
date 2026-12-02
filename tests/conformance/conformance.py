#!/usr/bin/env python3
"""KeySight MCP conformance runner (Python 3.9+ stdlib only).

Checks one KeySight MCP server against spec/*.json using the request corpus in cases.json. The same
corpus runs against all three servers, so a tool, schema, default or config key that drifts in one of
them fails here.

    # stdio server (a command line; the server must answer one JSON line per request line)
    python3 tests/conformance/conformance.py --stdio python3 mcp/keysight_mcp.py
    python3 tests/conformance/conformance.py --stdio path/to/KeySightWin.exe --mcp

    # Streamable HTTP server (token from KEYSIGHT_MCP_TOKEN, never from the command line)
    KEYSIGHT_MCP_TOKEN=... python3 tests/conformance/conformance.py --http http://127.0.0.1:18430/mcp

Point the server at a throwaway KEYSIGHT_CONFIG_DIR: the corpus calls keysight_config(action="set"),
which writes config.json (with every writable key set to its default value). A stdio server first tries
to reach a running desktop app on its port, so set KEYSIGHT_MCP_PORT to a port nothing listens on to test
the stdio server itself.
"""
from __future__ import annotations

import argparse
import copy
import json
import os
import queue
import subprocess
import sys
import threading
import urllib.error
import urllib.request
from pathlib import Path
from typing import Any, Callable, Dict, Iterator, List, Optional, Tuple

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parent.parent
SPEC_DIR = REPO_ROOT / "spec"

Send = Callable[[Dict[str, Any]], Optional[Dict[str, Any]]]


def load_spec_context(spec_dir: Path = SPEC_DIR) -> Dict[str, Any]:
    """The values that cases.json refers to (dotted refs such as 'server.version' or 'config.writableKeys')."""

    def load(name: str) -> Any:
        return json.loads((spec_dir / name).read_text(encoding="utf-8"))

    server = load("server.json")
    tools = load("mcp-tools.json")["tools"]
    resources = load("resources.json")["resources"]
    prompts = load("prompts.json")["prompts"]
    props: Dict[str, Any] = load("config.schema.json")["properties"]
    read_only = [k for k, v in props.items() if v.get("readOnly")]
    writable = [k for k, v in props.items() if not v.get("readOnly")]
    return {
        "server": server,
        "tools": tools,
        "resources": resources,
        "prompts": prompts,
        "resources.uris": [r["uri"] for r in resources],
        "prompts.names": [p["name"] for p in prompts],
        "tools.names": [t["name"] for t in tools],
        "config": {
            "keys": list(props),
            "readOnlyKeys": read_only,
            "writableKeys": writable,
            "defaults": {k: v["default"] for k, v in props.items()},
            "readOnlyDefaults": {k: props[k]["default"] for k in read_only},
            "writableDefaults": {k: props[k]["default"] for k in writable},
        },
    }


def spec_ref(ctx: Dict[str, Any], ref: str) -> Any:
    if ref in ctx:
        return ctx[ref]
    cur: Any = ctx
    for part in ref.split("."):
        if not isinstance(cur, dict) or part not in cur:
            raise KeyError(f"unknown spec ref {ref!r}")
        cur = cur[part]
    return cur


def substitute(value: Any, ctx: Dict[str, Any], item: Any) -> Any:
    """Replaces "$item" and {"$spec": ref} in a request template."""
    if value == "$item":
        return item
    if isinstance(value, dict):
        if set(value) == {"$spec"}:
            return copy.deepcopy(spec_ref(ctx, value["$spec"]))
        return {k: substitute(v, ctx, item) for k, v in value.items()}
    if isinstance(value, list):
        return [substitute(v, ctx, item) for v in value]
    return value


_MISSING = object()


def lookup(obj: Any, path: str) -> Any:
    cur = obj
    for part in path.split("."):
        if isinstance(cur, dict):
            cur = cur.get(part, _MISSING)
        elif isinstance(cur, list) and part.isdigit():
            i = int(part)
            cur = cur[i] if i < len(cur) else _MISSING
        else:
            return _MISSING
        if cur is _MISSING:
            return _MISSING
    return cur


def json_equal(a: Any, b: Any) -> bool:
    """JSON value equality: 1 == 1.0, but True != 1 and key order does not matter."""
    if isinstance(a, bool) or isinstance(b, bool):
        return isinstance(a, bool) and isinstance(b, bool) and a == b
    if isinstance(a, (int, float)) and isinstance(b, (int, float)):
        return float(a) == float(b)
    if isinstance(a, dict) and isinstance(b, dict):
        return a.keys() == b.keys() and all(json_equal(a[k], b[k]) for k in a)
    if isinstance(a, list) and isinstance(b, list):
        return len(a) == len(b) and all(json_equal(x, y) for x, y in zip(a, b))
    return type(a) is type(b) and a == b


_TYPES = {
    "object": lambda v: isinstance(v, dict),
    "array": lambda v: isinstance(v, list),
    "string": lambda v: isinstance(v, str),
    "boolean": lambda v: isinstance(v, bool),
    "number": lambda v: isinstance(v, (int, float)) and not isinstance(v, bool),
}


def check(actual: Any, matcher: Any, ctx: Dict[str, Any], item: Any) -> Optional[str]:
    """None when actual satisfies matcher, else a short reason."""
    if actual is _MISSING:
        return "missing"
    if matcher == "$item":
        matcher = item
    if isinstance(matcher, dict) and len(matcher) >= 1 and all(k.startswith("$") or k == "key" for k in matcher):
        if "$spec" in matcher:
            want = spec_ref(ctx, matcher["$spec"])
            return None if json_equal(actual, want) else f"expected {json.dumps(want)[:200]}, got {json.dumps(actual)[:200]}"
        if "$spec_set" in matcher:
            want = spec_ref(ctx, matcher["$spec_set"])
            key = matcher.get("key", "name")
            if not isinstance(actual, list):
                return f"expected a list, got {type(actual).__name__}"
            got_by = {str(x.get(key)) if isinstance(x, dict) else repr(x): x for x in actual}
            want_by = {str(x[key]): x for x in want}
            problems = []
            for k in sorted(set(want_by) - set(got_by)):
                problems.append(f"missing {key}={k}")
            for k in sorted(set(got_by) - set(want_by)):
                problems.append(f"unexpected {key}={k}")
            if len(actual) != len(got_by):
                problems.append(f"duplicate {key} values")
            for k in sorted(set(want_by) & set(got_by)):
                if not json_equal(got_by[k], want_by[k]):
                    problems.append(f"{key}={k} differs from spec: got {json.dumps(got_by[k], sort_keys=True)[:400]}")
            return "; ".join(problems) or None
        if "$type" in matcher:
            t = matcher["$type"]
            return None if _TYPES[t](actual) else f"expected {t}, got {type(actual).__name__}"
        if "$has_keys" in matcher:
            if not isinstance(actual, dict):
                return f"expected an object, got {type(actual).__name__}"
            missing = [k for k in spec_ref(ctx, matcher["$has_keys"]) if k not in actual]
            return f"missing keys {missing}" if missing else None
        if "$lacks_keys" in matcher:
            if not isinstance(actual, dict):
                return f"expected an object, got {type(actual).__name__}"
            present = [k for k in spec_ref(ctx, matcher["$lacks_keys"]) if k in actual]
            return f"unexpected keys {present}" if present else None
        if "$contains_all" in matcher:
            if not isinstance(actual, list):
                return f"expected a list, got {type(actual).__name__}"
            missing = [k for k in spec_ref(ctx, matcher["$contains_all"]) if k not in actual]
            return f"missing items {missing}" if missing else None
        raise ValueError(f"unknown matcher {matcher}")
    return None if json_equal(actual, matcher) else f"expected {json.dumps(matcher)[:200]}, got {json.dumps(actual)[:200]}"


def load_cases(path: Path = HERE / "cases.json") -> List[Dict[str, Any]]:
    return json.loads(path.read_text(encoding="utf-8"))["cases"]


def expand_cases(cases: List[Dict[str, Any]], ctx: Dict[str, Any]) -> Iterator[Tuple[str, Dict[str, Any], Dict[str, Any], Any]]:
    """(label, request, expect, item) for every case, one per item for for_each cases."""
    for case in cases:
        items = spec_ref(ctx, case["for_each"]) if "for_each" in case else [None]
        for item in items:
            label = case["name"] + (f" [{item}]" if item is not None else "")
            yield label, substitute(case["request"], ctx, item), case["expect"], item


def run_conformance(send: Send, ctx: Optional[Dict[str, Any]] = None, cases: Optional[List[Dict[str, Any]]] = None) -> List[Tuple[str, Optional[str]]]:
    """Runs the corpus through send(request) -> response; returns (label, failure or None) per case."""
    ctx = ctx or load_spec_context()
    results: List[Tuple[str, Optional[str]]] = []
    for rid, (label, req, expect, item) in enumerate(expand_cases(cases or load_cases(), ctx), start=1):
        full = {"jsonrpc": "2.0", "id": rid}
        full.update(req)
        try:
            resp = send(full)
        except Exception as e:  # transport failure: record it and keep going
            results.append((label, f"transport error: {e}"))
            continue
        if not isinstance(resp, dict):
            results.append((label, f"no JSON-RPC response object (got {resp!r:.200})"))
            continue
        problems = []
        if resp.get("id") != rid:
            problems.append(f"id: expected {rid}, got {resp.get('id')!r}")
        for path, matcher in expect.items():
            why = check(lookup(resp, path), matcher, ctx, item)
            if why:
                problems.append(f"{path}: {why}")
        results.append((label, "; ".join(problems) or None))
    return results


class StdioTarget:
    """One long-lived stdio server process; one JSON line out, one JSON line back."""

    def __init__(self, argv: List[str], timeout: float = 60.0) -> None:
        self.timeout = timeout
        self.proc = subprocess.Popen(argv, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=sys.stderr,
                                     text=True, encoding="utf-8", bufsize=1)
        # A reader thread, so a server that never answers fails the case instead of hanging the run.
        self._lines: "queue.Queue[str]" = queue.Queue()
        threading.Thread(target=self._read, daemon=True).start()

    def _read(self) -> None:
        assert self.proc.stdout is not None
        try:
            for line in self.proc.stdout:
                self._lines.put(line)
        except (OSError, ValueError):
            pass
        self._lines.put("")

    def send(self, req: Dict[str, Any]) -> Optional[Dict[str, Any]]:
        assert self.proc.stdin is not None
        self.proc.stdin.write(json.dumps(req) + "\n")
        self.proc.stdin.flush()
        try:
            line = self._lines.get(timeout=self.timeout)
        except queue.Empty:
            raise RuntimeError(f"no answer within {self.timeout:.0f} s") from None
        if not line:
            raise RuntimeError(f"server closed stdout (exit code {self.proc.poll()})")
        return json.loads(line)

    def close(self) -> None:
        try:
            if self.proc.stdin:
                self.proc.stdin.close()
            self.proc.wait(timeout=10)
        except Exception:
            self.proc.kill()
            self.proc.wait()
        finally:
            if self.proc.stdout:
                self.proc.stdout.close()


def http_sender(url: str, token: str, timeout: float = 60.0) -> Send:
    def send(req: Dict[str, Any]) -> Optional[Dict[str, Any]]:
        headers = {"Content-Type": "application/json", "Accept": "application/json, text/event-stream"}
        if token:
            headers["Authorization"] = f"Bearer {token}"
        r = urllib.request.Request(url, data=json.dumps(req).encode("utf-8"), headers=headers, method="POST")
        try:
            with urllib.request.urlopen(r, timeout=timeout) as resp:
                body = resp.read().decode("utf-8")
        except urllib.error.HTTPError as e:
            body = e.read().decode("utf-8", errors="replace")
            if e.code != 400:
                raise RuntimeError(f"HTTP {e.code}: {body[:200]}")
        return json.loads(body) if body.strip() else None

    return send


def report(results: List[Tuple[str, Optional[str]]], target: str) -> int:
    failed = [(label, why) for label, why in results if why]
    for label, why in results:
        print(f"{'FAIL' if why else 'ok  '} {label}" + (f"\n       {why}" if why else ""))
    print(f"=== {target}: {len(results) - len(failed)} passed, {len(failed)} failed ===")
    return 1 if failed else 0


def main(argv: Optional[List[str]] = None) -> int:
    ap = argparse.ArgumentParser(description="Check a KeySight MCP server against spec/ with the conformance corpus.")
    g = ap.add_mutually_exclusive_group(required=True)
    g.add_argument("--stdio", nargs=argparse.REMAINDER, metavar="CMD", help="command line of a stdio MCP server (must be last)")
    g.add_argument("--http", metavar="URL", help="Streamable HTTP MCP endpoint, e.g. http://127.0.0.1:18430/mcp")
    args = ap.parse_args(argv)
    if args.http:
        return report(run_conformance(http_sender(args.http, os.environ.get("KEYSIGHT_MCP_TOKEN", "").strip())), args.http)
    if not args.stdio:
        ap.error("--stdio needs a command")
    target = StdioTarget(args.stdio)
    try:
        return report(run_conformance(target.send), "stdio: " + " ".join(args.stdio))
    finally:
        target.close()


if __name__ == "__main__":
    sys.exit(main())
