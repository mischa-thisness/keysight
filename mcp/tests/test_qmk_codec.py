"""Python QMK codec against the shared golden file spec/qmk_golden.json (also read by the C# and Swift tests)."""
from __future__ import annotations

import json
import unittest

from _support import REPO_ROOT, ks

GOLDEN = json.loads((REPO_ROOT / "spec" / "qmk_golden.json").read_text(encoding="utf-8"))


def chord_string(mods, key: str) -> str:
    return "+".join(list(mods) + [key])


class QmkGoldenTests(unittest.TestCase):
    def test_basic_keys_decode_to_shared_names(self) -> None:
        for case in GOLDEN["keys"]:
            with self.subTest(key=case["key"]):
                label, _ = ks.decode_qmk_keycode(int(case["hid"], 16))
                self.assertEqual(label, case["key"])

    def test_basic_keys_encode_to_hid(self) -> None:
        for case in GOLDEN["keys"]:
            if case["key"].isdigit():
                # A bare numeric string is a raw keycode in the Python agent API ("1" means 0x0001), so a
                # digit key is checked with a modifier instead.
                code = ks.encode_qmk_keycode("Ctrl+" + case["key"])
                with self.subTest(key=case["key"]):
                    self.assertEqual(code, 0x0100 | int(case["hid"], 16))
                continue
            with self.subTest(key=case["key"]):
                self.assertEqual(ks.encode_qmk_keycode(case["key"]), int(case["hid"], 16))

    def test_encode_cases(self) -> None:
        for case in GOLDEN["encode"]:
            with self.subTest(case=case):
                self.assertEqual(ks.encode_qmk_keycode(chord_string(case["mods"], case["key"])), int(case["code"], 16))

    def test_decode_cases(self) -> None:
        supported = set(GOLDEN["python_decode_kinds"])
        checked = 0
        for case in GOLDEN["decode"]:
            if case["kind"] not in supported:
                continue
            checked += 1
            with self.subTest(case=case):
                label, full = ks.decode_qmk_keycode(int(case["code"], 16))
                if "full_name" in case:
                    self.assertEqual(full, case["full_name"])
                if case["kind"] == "basic":
                    self.assertEqual(label, case["key"])
                if case["kind"] == "chord":
                    parts = label.split("+")
                    self.assertEqual(parts[-1], case["key"])
                    self.assertEqual(set(parts[:-1]), set(case["mods"]))
                if case["kind"] == "macro":
                    self.assertEqual(label, f"M{case['index']}")
        self.assertGreater(checked, 10)

    def test_agent_allowlist(self) -> None:
        for code in GOLDEN["agent_safe"]["allowed"]:
            with self.subTest(code=code):
                self.assertTrue(ks.is_agent_safe_keycode(int(code, 16)))
        for code in GOLDEN["agent_safe"]["blocked"]:
            with self.subTest(code=code):
                self.assertFalse(ks.is_agent_safe_keycode(int(code, 16)))

    def test_encode_rejects_garbage(self) -> None:
        for raw in ("", "Ctrl+NotAKey", "0x10000", "70000", "0xZZ", None):
            with self.subTest(raw=raw):
                self.assertIsNone(ks.encode_qmk_keycode(raw))


if __name__ == "__main__":
    unittest.main()
