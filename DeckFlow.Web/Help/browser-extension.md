---
title: DeckFlow Bridge Browser Extension
summary: Install the companion browser extension to import Moxfield decks directly.
order: 90
---

# DeckFlow Bridge Browser Extension

DeckFlow Bridge imports public Moxfield decks from your browser into supported DeckFlow forms.

## Why it's needed

Importing a Moxfield URL in a supported form requires DeckFlow Bridge. With the extension installed, DeckFlow can import card printings, set codes, collector numbers, tags, and sideboard or maybeboard entries from Moxfield.

## Install

1. Open `/deckflow-bridge` (linked from the Moxfield URL hints in the app).
2. Download the ZIP from that page.
3. Unzip it locally.
4. Load it unpacked via `chrome://extensions` or `edge://extensions` (enable Developer mode first).
5. Version 0.1.1 and later allow the public `deckflow.gg` site by default. Version 0.1.3 and later also allow `localhost` and `127.0.0.1` on any port over HTTP or HTTPS by default. If you run DeckFlow on another host, add its address to `content_scripts.matches` in `manifest.json`, reload the extension, then add the origin on the Options page. Saving a custom list replaces the defaults, so keep the default entries you still need.

The bridge accepts deck imports only from allowed DeckFlow origins. Use the extension wherever DeckFlow offers a Moxfield URL field.

## What it contains

- `deckflow-bridge.js` — the optional DeckFlow web-app bridge.
- `options.html` / `options.js` — the allowed-origin list manager.
- `background.js` — handles the cross-origin Moxfield API requests.
- `moxfield-deck-parser.js` — converts Moxfield deck data for DeckFlow.
- `origin-allow-list.js` — holds the default allowed origins.

On mobile, open your deck in Moxfield, tap Bulk Edit, copy the Main Deck contents, and paste them into DeckFlow’s text input.

## Paste text alternative {#full-metadata-alternative}

If you can’t install the extension, switch to Paste text and paste the Moxfield Bulk Edit export. DeckFlow can use the printings and tags included in the pasted lines. Which boards it uses depends on the tool.
