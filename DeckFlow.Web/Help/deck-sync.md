---
title: Moxfield–Archidekt Deck Sync
summary: Compare two decks, add missing cards to the target, or export a full list.
order: 40
requires_flag: tool.deck-sync.enabled
---

# Moxfield–Archidekt Deck Sync

The Moxfield–Archidekt Deck Sync page (`/sync`) compares two decks and generates a delta import that adds missing cards to the target. Existing target cards stay in place.

Use the full export for a list formatted for the target platform. The comparison and exports exclude sideboard cards, and maybeboard cards from Moxfield decks. Archidekt maybeboard cards are still included, so remove them first if you do not want them. Full Moxfield exports put commanders in a separate Commander section when the list includes commander entries.

Each deck must contain exactly 100 cards across the commander and mainboard.

**Match mode** is Loose by default; Strict is also available. **Category sync** uses the target's categories, the source's categories, or both. If printings differ, a **Printing Conflicts** panel lists them.

Supported sync directions:

| Direction | Description |
|---|---|
| Moxfield to Archidekt | Moxfield as source, Archidekt as target |
| Archidekt to Moxfield | Archidekt as source, Moxfield as target |
| Moxfield to Moxfield | Compare two Moxfield decks |
| Archidekt to Archidekt | Compare two Archidekt decks |

For same-system comparisons, column labels update dynamically to reflect the source and target platform.
