---
title: Moxfield–Archidekt Deck Sync
summary: Compare two decks, add missing cards to the target, or export a full list.
order: 40
requires_flag: tool.deck-sync.enabled
---

# Moxfield–Archidekt Deck Sync

The Moxfield–Archidekt Deck Sync page (`/sync`) compares two decks and generates a delta import that adds missing cards to the target. Existing target cards stay in place.

Use the full export for a list formatted for the target platform. The comparison and exports exclude sideboard and maybeboard cards. Full Moxfield exports put commanders in a separate Commander section when the list includes commander entries.

Supported sync directions:

| Direction | Description |
|---|---|
| MoxfieldToArchidekt | Moxfield as source, Archidekt as target |
| ArchidektToMoxfield | Archidekt as source, Moxfield as target |
| MoxfieldToMoxfield | Compare two Moxfield decks |
| ArchidektToArchidekt | Compare two Archidekt decks |

For same-system comparisons, column labels update dynamically to reflect the source and target platform.
