---
title: Commander Deck Tag Suggestions
summary: Suggest functional categories for a card using multiple data sources.
order: 80
requires_flag: tool.categories.enabled
---

# Commander Deck Tag Suggestions

The Commander Deck Tag Suggestions (Category Suggestions) page supports multiple lookup modes:

- `CachedData`
- `ReferenceDeck`
- `ScryfallTagger`
- `All`

Current behavior:

- `ReferenceDeck` reads categories from a supplied Archidekt deck URL or pasted Archidekt text. It treats commas as separators, even inside an individual label.
- `CachedData` checks the local category store first. If it finds no categories there, it checks EDHREC and saves any results for future cached lookups.
- `ScryfallTagger` returns oracle-tag style suggestions from Scryfall Tagger.
- `All` combines the cached-store path and tagger path, with EDHREC as a fallback when no other source returns anything.

Above the copy box, the suggested categories are shown in a weighted table:

- **Decks / %** — how often the category appears in your crawled decks for that card (the category's deck count over the card's total decks). Shown only for categories found in the cached store; categories that come only from Scryfall Tagger or EDHREC show `—`.
- **Sources** — an `N/M` agreement figure: `N` of the `M` sources that returned anything picked this category. Rows are ranked by agreement first, then by popularity.

The **Copy** button still copies plain category names only — the weights stay on screen so the pasted list stays clean for ChatGPT.

Cached Archidekt suggestions use the latest completed harvest stored locally. Administrators can start and monitor harvests under **Admin → Harvest**.

Cache suggestions omit basic card types when more specific categories are available. If only generic categories pass the label checks, they can still appear.
