---
title: Card Lookup
summary: Look up one card or download a verification report for a list of cards.
order: 50
requires_flag: tool.card-lookup.enabled
---

# Card Lookup

The Card Lookup page (`/card-lookup`) has two modes:

- **Single Card** (default; the only mode visible on mobile) — type at least two characters to get live Scryfall suggestions. Picking a suggestion (or pressing Look Up) renders that card's Oracle text plus WOTC rulings inline.
- **Card List** (desktop-only) — paste up to 100 card names and download a card verification report as `.txt` or `.json`. The JSON includes formatted card text and a list of inputs that could not be matched. The inline line editor with per-row autocomplete is still available for editing before downloading.

The Single Card result panel includes an "Ask a rules question about this card →" link that deep-links into the Ask a Judge page with the card pre-selected.
