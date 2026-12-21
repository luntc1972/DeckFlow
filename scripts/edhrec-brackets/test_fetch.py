import importlib.util
import json
import tempfile
import unittest
from pathlib import Path


spec = importlib.util.spec_from_file_location("fetch", Path(__file__).with_name("fetch.py"))
fetch = importlib.util.module_from_spec(spec)
spec.loader.exec_module(fetch)


class TrimPayloadTests(unittest.TestCase):
    cell = {
        "commander": "Kinnan, Bonder Prodigy",
        "slug": "kinnan-bonder-prodigy",
        "bracket": "optimized",
        "bracket_index": 4,
    }

    def trimmed_deck(self, payload):
        return fetch.trim_payload(self.cell, payload, "new")["deck"]

    def test_grouped_deck_preserves_order_and_quantities(self):
        lands = [[f"Land {index}", 1] for index in range(1, 99)]
        deck = {
            "commander": ["Fallback Commander"],
            "commander_v2": [["Kinnan, Bonder Prodigy", 1]],
            "cards": {"Land": lands, "Creature": [["Persistent Petitioners", 2]]},
        }
        expected = ["1 Kinnan, Bonder Prodigy"]
        expected.extend(f"1 {name}" for name, _ in lands)
        expected.append("2 Persistent Petitioners")

        result = self.trimmed_deck({"deck": deck})
        self.assertEqual(len(result), 100)
        self.assertEqual(result, expected)

    def test_legacy_deck_passes_through(self):
        deck = ["1 Kinnan, Bonder Prodigy", "12 Forest"]
        self.assertIs(self.trimmed_deck({"deck": deck}), deck)

    def test_missing_or_garbage_deck(self):
        for payload in ({}, {"deck": "garbage"}, {"deck": {"cards": "garbage"}}):
            with self.subTest(payload=payload):
                self.assertEqual(self.trimmed_deck(payload), [])

    def test_commander_names_default_to_one_copy(self):
        deck = {"commander": ["Tymna the Weaver", "Thrasios, Triton Hero"]}
        self.assertEqual(
            self.trimmed_deck({"deck": deck}),
            ["1 Tymna the Weaver", "1 Thrasios, Triton Hero"],
        )

    def test_malformed_pairs_are_skipped(self):
        deck = {
            "commander_v2": [None, ["Kinnan, Bonder Prodigy", 1]],
            "cards": {
                "Invalid group": None,
                "Land": [
                    ["Incomplete"],
                    ["Too many fields", 1, 2],
                    "AB",
                    [5, 1],
                    ["", 1],
                    ["Boolean", True],
                    ["Text", "2"],
                    ["Zero", 0],
                    ["Negative", -1],
                    ["Fraction", 1.5],
                    ["Forest", 12],
                ],
            },
        }
        self.assertEqual(self.trimmed_deck({"deck": deck}), ["1 Kinnan, Bonder Prodigy", "12 Forest"])


class CacheTests(unittest.TestCase):
    def test_only_nonempty_deck_lists_are_cached(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "cell.json"
            for deck, expected in (([], False), ({}, False), ("invalid", False), (["1 Forest"], True)):
                with self.subTest(deck=deck):
                    path.write_text(json.dumps({"bracket_scale": "new", "deck": deck}), encoding="utf-8")
                    self.assertEqual(
                        fetch.is_cached_cell_for_scale(path, "new", require_provenance=False), expected
                    )
