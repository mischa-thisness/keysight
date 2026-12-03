"""Unit tests for scripts/pii_scan.py (stdlib unittest; needs git on PATH).

Leak-shaped strings are assembled at run time so this file never matches the scan itself.
"""

import os
import shutil
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
import pii_scan  # noqa: E402

HOME_MAC = "/" + "Users/" + "jdoe/projects"
HOME_WIN = "C:" + "\\" + "Users" + "\\" + "jdoe\\AppData"
TAILNET = "box." + "corp-1234" + ".ts" + ".net"
KEY_HEADER = "-----BEGIN " + "OPENSSH PRIVATE" + " KEY-----"
GH_TOKEN = "gh" + "p_" + "A1b2C3d4E5f6G7h8I9j0K1l2"


class ScanTextTests(unittest.TestCase):
    def test_flags_each_leak_kind(self):
        for leak in (HOME_MAC, HOME_WIN, TAILNET, KEY_HEADER, GH_TOKEN):
            with self.subTest(leak=leak):
                self.assertEqual(len(pii_scan.scan_text("f.txt", "ok\nsee " + leak + "\n")), 1)

    def test_reports_path_and_line_number(self):
        hits = pii_scan.scan_text("docs/a.md", "line one\n" + HOME_MAC)
        self.assertTrue(hits[0].startswith("docs/a.md:2: "))

    def test_allows_documented_placeholders(self):
        clean = "\n".join([
            "/" + "Users/you/.config/keysight",
            "/" + "Users/<name>/Library",
            "C:" + "\\" + "Users" + "\\" + "Public\\Documents",
            "C:" + "\\" + "Users" + "\\" + "user\\.config",
            "ghp_short",
        ])
        self.assertEqual(pii_scan.scan_text("f.txt", clean), [])


class RepoScanTests(unittest.TestCase):
    def setUp(self):
        if shutil.which("git") is None:
            self.skipTest("git is not on PATH")
        self.root = tempfile.mkdtemp(prefix="pii-scan-test-")
        self.addCleanup(shutil.rmtree, self.root, ignore_errors=True)
        subprocess.run(["git", "init", "-q", self.root], check=True)

    def write(self, rel, text):
        path = os.path.join(self.root, *rel.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(text)

    def test_scans_bin_directories_and_untracked_files(self):
        # The old inline scan skipped every directory named "bin", which hid windows/bin/*.
        self.write("windows/bin/keysight.ps1", "$p = '" + HOME_WIN + "'\n")
        self.write("README.md", "clean\n")
        hits = pii_scan.scan(self.root, pii_scan.list_files(self.root))
        self.assertEqual(len(hits), 1)
        self.assertTrue(hits[0].startswith("windows/bin/keysight.ps1:1: "))

    def test_skips_ignored_files(self):
        self.write(".gitignore", "*.log\n")
        self.write("debug.log", HOME_MAC + "\n")
        self.assertEqual(pii_scan.scan(self.root, pii_scan.list_files(self.root)), [])

    def test_scans_the_workflow_and_the_scanner_itself(self):
        # No file is exempt: a leak in ci.yml or in this scanner must be caught like any other.
        self.write("scripts/pii_scan.py", HOME_MAC + "\n")
        self.write(".github/workflows/ci.yml", HOME_MAC + "\n")
        self.assertEqual(len(pii_scan.scan(self.root, pii_scan.list_files(self.root))), 2)

    def test_scanner_source_does_not_match_itself(self):
        with open(pii_scan.__file__, "r", encoding="utf-8") as fh:
            self.assertEqual(pii_scan.scan_text("scripts/pii_scan.py", fh.read()), [])

    def test_main_exit_codes(self):
        self.write("a.txt", "clean\n")
        self.assertEqual(pii_scan.main(["--root", self.root]), 0)
        self.write("b.txt", TAILNET + "\n")
        self.assertEqual(pii_scan.main(["--root", self.root]), 1)

    def test_main_fails_closed_outside_a_repository(self):
        not_repo = tempfile.mkdtemp(prefix="pii-scan-norepo-")
        self.addCleanup(shutil.rmtree, not_repo, ignore_errors=True)
        env_ceiling = os.environ.get("GIT_CEILING_DIRECTORIES")
        os.environ["GIT_CEILING_DIRECTORIES"] = os.path.dirname(not_repo)
        try:
            self.assertEqual(pii_scan.main(["--root", not_repo]), 2)
        finally:
            if env_ceiling is None:
                os.environ.pop("GIT_CEILING_DIRECTORIES", None)
            else:
                os.environ["GIT_CEILING_DIRECTORIES"] = env_ceiling


if __name__ == "__main__":
    unittest.main()
