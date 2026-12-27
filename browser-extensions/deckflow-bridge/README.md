# DeckFlow Bridge

Chrome and Edge Manifest V3 extension that imports public Moxfield decks from your browser into supported DeckFlow forms.

The bridge accepts deck imports only from allowed DeckFlow origins. By default (0.1.3+) that is `deckflow.gg`, `www.deckflow.gg`, and `localhost` / `127.0.0.1` on any port over HTTP or HTTPS. Entries ending in `:*` (for example `http://localhost:*`) match any port.

## Load Unpacked

1. Open `chrome://extensions` or `edge://extensions`.
2. Enable `Developer mode`.
3. Click `Load unpacked`.
4. Select this folder:

`browser-extensions/deckflow-bridge`

## Options

1. Open the extension details page.
2. Open `Extension options`.
3. For each other DeckFlow host you trust, add its address to `content_scripts.matches` in `manifest.json`, reload the extension, then add the origin to the allowed-origins list on the Options page. Saving a custom list replaces the defaults, so keep any default entries you still need.

After that, return to DeckFlow and retry the Moxfield URL import.
