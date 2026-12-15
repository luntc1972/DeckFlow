#!/usr/bin/env python3
# Report drift between the shipped Commander snapshots and Scryfall.
# Usage: python3 scripts/commander-ruleset-drift.py [--help]

import argparse
import json
import time
from pathlib import Path
from urllib.parse import urlencode
from urllib.request import Request, urlopen


ROOT = Path(__file__).resolve().parents[1]
API = "https://api.scryfall.com"
BATCH_SIZE = 75
REQUEST_INTERVAL = 0.100
HEADERS = {"User-Agent": "DeckFlow-drift-script", "Accept": "application/json"}
REQUEST_ERRORS = (OSError, ValueError)


class Scryfall:
    def __init__(self):
        self.next_request = 0.0

    def request(self, path, payload=None):
        delay = self.next_request - time.monotonic()
        if delay > 0:
            time.sleep(delay)
        headers = HEADERS.copy()
        body = None
        if payload is not None:
            headers["Content-Type"] = "application/json"
            body = json.dumps(payload).encode("utf-8")
        request = Request(API + path, data=body, headers=headers)
        self.next_request = time.monotonic() + REQUEST_INTERVAL
        with urlopen(request, timeout=15) as response:
            result = json.load(response)
        if not isinstance(result, dict) or not isinstance(result.get("data"), list):
            raise ValueError("expected a Scryfall list response")
        return result

    def collection(self, names):
        cards = {}
        missing = []
        for offset in range(0, len(names), BATCH_SIZE):
            batch = names[offset:offset + BATCH_SIZE]
            identifiers = [{"name": lookup_name(name)} for name in batch]
            try:
                result = self.request("/cards/collection", {"identifiers": identifiers})
            except REQUEST_ERRORS as error:
                print(f"Collection batch {offset // BATCH_SIZE + 1} unavailable: {error}")
                continue
            found = {lookup_name(card["name"]).casefold(): card for card in result["data"]}
            for name in batch:
                card = found.get(lookup_name(name).casefold())
                if card is None:
                    missing.append(name)
                else:
                    cards[name] = card
        return cards, missing

    def extra_names(self, query, known):
        try:
            search = urlencode({"q": query, "unique": "cards"})
            result = self.request("/cards/search?" + search)
        except REQUEST_ERRORS as error:
            return [f"Skipped: {error}"]
        if result.get("has_more"):
            return ["Skipped: results exceed one search page."]
        known_keys = {lookup_name(name).casefold() for name in known}
        return sorted({
            card["name"]
            for card in result["data"]
            if lookup_name(card["name"]).casefold() not in known_keys
        }, key=str.casefold)


def lookup_name(name):
    # Use the front face for double-faced cards in collection identifiers.
    return name.split(" // ", 1)[0]


def commander_status(card):
    return card.get("legalities", {}).get("commander", "unknown")


def section(title, entries):
    print(f"\n{title}")
    for entry in entries or ["None."]:
        print(f"  {entry}")


def report():
    ruleset = json.loads((ROOT / "DeckFlow.Core/Commander/commander-ruleset.json").read_bytes())
    bracket = json.loads((ROOT / "DeckFlow.Web/Data/bracket-data.json").read_bytes())
    named = ruleset["namedBans"]
    companions = ruleset["companionOnly"]
    overrides = [entry["name"] for entry in ruleset["unbanOverrides"]]
    game_changers = bracket["gameChangers"]
    scryfall = Scryfall()
    print(f"Commander ban snapshot {ruleset['effectiveDate']}, Game Changers {bracket['effectiveDate']}")
    names = sorted(set(named + companions + overrides + game_changers), key=str.casefold)
    cards, missing = scryfall.collection(names)

    section("Named bans Scryfall does not report banned", [
        f"{name}: {commander_status(cards[name])}"
        for name in named if name in cards and commander_status(cards[name]) != "banned"
    ])
    section("Scryfall bans outside the named list and overrides (may include category or companion bans)",
            scryfall.extra_names("banned:commander", named + overrides))

    override_status = []
    for name in overrides:
        status = commander_status(cards[name]) if name in cards else "unverified"
        note = " (confirm against the Wizards banned list)" if status == "banned" else ""
        override_status.append(f"{name}: {status}{note}")
    section("Unban overrides", override_status)
    section("Companion-only cards (Scryfall Commander status unverified)", [
        f"{name}: {commander_status(cards[name]) if name in cards else 'unknown'}"
        for name in companions
    ])

    section("Snapshot Game Changers Scryfall does not mark game_changer", [
        name for name in game_changers if name in cards and cards[name].get("game_changer") is not True
    ])
    section("Scryfall Game Changers outside the snapshot",
            scryfall.extra_names("is:gamechanger", game_changers))
    section("Names not found", missing)


def main():
    parser = argparse.ArgumentParser(description="Report Commander ruleset drift from Scryfall. Always exits zero.")
    try:
        parser.parse_args()
        report()
    except SystemExit:
        # argparse has already printed the help or argument error.
        pass
    except (Exception, KeyboardInterrupt) as error:
        print(f"Drift report incomplete: {error}")


if __name__ == "__main__":
    main()
