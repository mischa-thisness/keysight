"""Live VS Code / Antigravity keybindings.json items: stable ids (spec/live_keybinding_ids.json, also read by the
C# and Swift tests) and the one-time move of trainer stats off the old positional ids."""
from __future__ import annotations

import json
import unittest

from _support import REPO_ROOT, IsolatedConfigTestCase, ks

GOLDEN = json.loads((REPO_ROOT / "spec" / "live_keybinding_ids.json").read_text(encoding="utf-8"))


class LiveKeybindingIdGoldenTests(unittest.TestCase):
    def test_hash(self) -> None:
        for c in GOLDEN["hash_cases"]:
            self.assertEqual(ks.fnv1a64_hex(c["text"]), c["fnv1a64"], c["text"])

    def test_ids_match_the_shared_cases(self) -> None:
        for f in GOLDEN["files"]:
            entries = ks.keybinding_entries(f["entries"])
            got = [{"index": e[0], "id": i} for e, i in zip(entries, ks.live_keybinding_ids(f["app_slug"], entries))]
            self.assertEqual(got, f["expected"], f["name"])

    def test_app_slugs_match_the_spec(self) -> None:
        self.assertEqual(ks.LIVE_IDE_APP_SLUGS["Code"], GOLDEN["app_slugs"]["VS Code"])
        self.assertEqual(ks.LIVE_IDE_APP_SLUGS["Antigravity"], GOLDEN["app_slugs"]["Antigravity"])


class LiveKeybindingIdStabilityTests(unittest.TestCase):
    FILE = [
        {"key": "ctrl+shift+p", "command": "workbench.action.showCommands"},
        {"key": "ctrl+alt+k", "command": "my.command", "when": "editorFocus"},
        {"key": "ctrl+b", "command": "workbench.action.toggleSidebarVisibility"},
    ]

    def ids_by_command(self, arr) -> dict:
        items, _ = ks.live_ide_shortcuts(arr, "Code", "VS Code")
        return {it["title"]: it["id"] for it in items}

    def test_inserting_or_removing_other_lines_keeps_ids(self) -> None:
        before = self.ids_by_command(self.FILE)
        inserted = [{"key": "ctrl+j", "command": "workbench.action.togglePanel"}] + self.FILE
        removed = self.FILE[1:]
        after_insert = self.ids_by_command(inserted)
        after_remove = self.ids_by_command(removed)
        for cmd, sid in before.items():
            self.assertEqual(after_insert[cmd], sid, cmd)
            if cmd in after_remove:
                self.assertEqual(after_remove[cmd], sid, cmd)

    def test_rebinding_the_key_keeps_the_id(self) -> None:
        rebound = [dict(e) for e in self.FILE]
        rebound[1]["key"] = "ctrl+alt+j"
        self.assertEqual(self.ids_by_command(rebound)["my.command"], self.ids_by_command(self.FILE)["my.command"])

    def test_legacy_map_uses_the_old_positional_ids(self) -> None:
        arr = ["junk", {"key": "ctrl+b", "command": "-x"}] + self.FILE
        _, legacy = ks.live_ide_shortcuts(arr, "Code", "VS Code")
        ids = self.ids_by_command(arr)
        self.assertEqual(legacy["ide.live.code.2"], ids["workbench.action.showCommands"])
        self.assertEqual(legacy["ide.live.code.3"], ids["my.command"])
        self.assertNotIn("ide.live.code.1", legacy)


class KeySequenceTests(IsolatedConfigTestCase):
    def test_sequences_are_joined_with_then(self) -> None:
        self.assertEqual(ks.parse_key_sequence("ctrl+k ctrl+s")[2], "then")
        self.assertEqual([t.lower() for t in ks.parse_key_sequence("ctrl+k v")], ["ctrl", "k", "then", "v"])
        self.assertEqual(ks.parse_key_sequence("Ctrl + Shift + P"), ["Ctrl", "Shift", "P"])
        self.assertEqual(ks.parse_key_sequence("Ctrl K"), ["Ctrl", "K"])
        self.assertEqual(ks.parse_key_sequence(["Ctrl", "K"]), ["Ctrl", "K"])

    def test_sequence_item_does_not_conflict_with_its_last_chord(self) -> None:
        items, _ = ks.live_ide_shortcuts([
            {"key": "ctrl+k ctrl+s", "command": "workbench.action.openGlobalKeybindings"},
            {"key": "ctrl+s", "command": "workbench.action.files.save"},
        ], "Code", "VS Code")
        self.assertIn("then", items[0]["tokens"])
        self.assertEqual(self.store.detect_conflicts(items), [])

    def test_trainer_answer_accepts_the_whole_sequence_only(self) -> None:
        items, _ = ks.live_ide_shortcuts([{"key": "ctrl+k ctrl+s", "command": "my.sequence"}], "Code", "VS Code")
        target = items[0]
        tgt = [t.lower() for t in target["tokens"]]
        self.assertEqual([t.lower() for t in ks.parse_key_sequence("ctrl+k ctrl+s")], tgt)
        self.assertNotEqual([t.lower() for t in ks.parse_key_sequence("ctrl+s")], tgt)


class LegacyLiveIdMigrationTests(IsolatedConfigTestCase):
    def test_trainer_stats_move_to_stable_ids_once(self) -> None:
        legacy = {"ide.live.code.0": "ide.live.vscode.aaaaaaaaaaaaaaaa", "ide.live.code.1": "ide.live.vscode.bbbbbbbbbbbbbbbb"}
        st = {
            "cards": {"ide.live.code.0": {"streak": 2}, "ide.live.code.9": {"streak": 1}, "sys.lock_screen": {"streak": 4}},
            "mastered_ids": ["ide.live.code.1"],
            "pinned_ids": ["ide.live.code.0", "ide.live.vscode.aaaaaaaaaaaaaaaa", "sys.lock_screen"],
        }
        self.store.save_trainer_stats(st)
        self.store.migrate_legacy_live_ids(legacy)
        got = self.store.load_trainer_stats()
        self.assertEqual(got["cards"]["ide.live.vscode.aaaaaaaaaaaaaaaa"], {"streak": 2})
        self.assertNotIn("ide.live.code.0", got["cards"])
        self.assertIn("ide.live.code.9", got["cards"])  # no entry at that position any more: left as it was
        self.assertEqual(got["mastered_ids"], ["ide.live.vscode.bbbbbbbbbbbbbbbb"])
        self.assertEqual(got["pinned_ids"], ["ide.live.vscode.aaaaaaaaaaaaaaaa", "sys.lock_screen"])
        self.assertEqual(got["live_id_scheme"], ks.LIVE_ID_SCHEME)

        # A later reload against a changed file must not move anything again.
        self.store.migrate_legacy_live_ids({"ide.live.code.9": "ide.live.vscode.cccccccccccccccc"})
        self.assertIn("ide.live.code.9", self.store.load_trainer_stats()["cards"])

    def test_unreadable_stats_file_is_left_alone(self) -> None:
        self.store.trainer_stats_path.write_text("{ not json", encoding="utf-8")
        self.store.migrate_legacy_live_ids({"ide.live.code.0": "ide.live.vscode.aaaaaaaaaaaaaaaa"})
        self.assertEqual(self.store.trainer_stats_path.read_text(encoding="utf-8"), "{ not json")


if __name__ == "__main__":
    unittest.main()
