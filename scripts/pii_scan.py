#!/usr/bin/env python3
"""Zero-PII and secret hygiene scan for the KeySight repository.

Scans every file git would commit (tracked files plus untracked files that are not
ignored, from `git ls-files`) for real-looking home paths, tailnet hostnames, private
key headers and token-shaped strings. Exits 1 when it finds any, 0 when the tree is
clean and 2 when it cannot list the files (it never passes without scanning).

Usage:  python3 scripts/pii_scan.py [--root DIR]
Tests:  python3 -m unittest discover -s scripts/tests -v

Stdlib only, Python 3.9+. CI runs it in the zero-pii job of .github/workflows/ci.yml.
"""

from __future__ import annotations

import argparse
import os
import re
import subprocess
import sys
from typing import Iterable, List, Optional

PATTERN = re.compile(
    r"(?:(?<!example\.)(?<!your-tailnet\.)(?<!tailnet\.)[a-z0-9-]+\.ts\.net)|"
    r"(?:/Users/(?!you\b|user\b|username\b|alice\b|runner\b|<)[A-Za-z0-9._-]+)|"
    r"(?:C:\\\\?Users\\\\?(?!you\b|user\b|username\b|alice\b|runner\b|Public\b|<)[A-Za-z0-9._-]+)|"
    r"(?:BEGIN (?:RSA |OPENSSH |EC )?PRIVATE KEY)|"
    r"(?:\b(?:ghp|gho|xai)_[A-Za-z0-9]{20,}\b|\bAIza[A-Za-z0-9_\-]{30,}\b)",
    re.I,
)

# Files never scanned (repo-relative, forward slashes). Empty on purpose: the pattern above does not match its own
# source, and any excluded file would be a place where a real path or token could be committed unnoticed.
EXCLUDED: frozenset = frozenset()


def default_root() -> str:
    return os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def list_files(root: str) -> List[str]:
    """Repo-relative paths git would commit: tracked plus untracked-but-not-ignored."""
    out = subprocess.run(
        ["git", "-C", root, "ls-files", "-z", "--cached", "--others", "--exclude-standard"],
        check=True,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
    ).stdout
    seen = set()
    files = []
    for raw in out.split(b"\0"):
        if not raw:
            continue
        rel = raw.decode("utf-8", errors="surrogateescape")
        if rel not in seen:
            seen.add(rel)
            files.append(rel)
    return files


def scan_text(rel: str, text: str) -> List[str]:
    hits = []
    for i, line in enumerate(text.splitlines(), 1):
        if PATTERN.search(line):
            hits.append(f"{rel}:{i}: {line.strip()[:120]}")
    return hits


def scan(root: str, files: Iterable[str]) -> List[str]:
    hits: List[str] = []
    for rel in files:
        if rel.replace("\\", "/") in EXCLUDED:
            continue
        path = os.path.join(root, rel)
        if not os.path.isfile(path):
            continue  # deleted in the working tree but still in the index
        try:
            with open(path, "r", encoding="utf-8", errors="ignore") as fh:
                text = fh.read()
        except OSError:
            continue
        hits.extend(scan_text(rel, text))
    return hits


def main(argv: Optional[List[str]] = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--root", default=default_root(), help="repository root (default: this script's repo)")
    args = parser.parse_args(argv)
    try:
        files = list_files(args.root)
    except (OSError, subprocess.CalledProcessError) as exc:
        print(f"pii_scan: cannot list files with git ls-files: {exc}", file=sys.stderr)
        return 2
    if not files:
        print("pii_scan: git ls-files returned no files; refusing to pass an empty scan", file=sys.stderr)
        return 2
    hits = scan(args.root, files)
    if hits:
        print("PII/SECRET HYGIENE ISSUES DETECTED:")
        print("\n".join(hits))
        return 1
    print(f"Zero-PII & secret hygiene audit passed (0 leaks in {len(files)} files).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
