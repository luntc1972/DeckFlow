# Integrations

DeckFlow integrations, card data, APIs, command-line, and browser extension guidance.

## Moxfield–Archidekt Deck Sync

The Moxfield–Archidekt Deck Sync page (`/sync`) compares two decks and generates the delta import needed to bring the target deck in line with the source.

Supported sync directions:

| Direction | Description |
|---|---|
| MoxfieldToArchidekt | Moxfield as source, Archidekt as target |
| ArchidektToMoxfield | Archidekt as source, Moxfield as target |
| MoxfieldToMoxfield | Compare two Moxfield decks |
| ArchidektToArchidekt | Compare two Archidekt decks |

For same-system comparisons, column labels update dynamically to reflect the source and target platform.

---

## Card Lookup

The Card Lookup page (`/card-lookup`) has two modes:

- **Single Card** (default; the only mode visible on mobile) — type a card name, get live Scryfall suggestions once you've entered 2+ characters, and picking a suggestion (or pressing Look Up) renders that card's Oracle text plus WOTC rulings inline via `GET /card-lookup/single`.
- **Card List** (desktop-only) — paste up to 100 card names and download the full Scryfall output as `.txt` (`POST /card-lookup/download`) or structured `.json` (`POST /card-lookup/download-json`). The inline line editor with per-row autocomplete is still available for editing before downloading.

Under the hood all modes use the same `ICardLookupService`: the card collection is fetched via `POST /cards/collection` in batches of 75, and rulings are fetched per-card via `GET /cards/{id}/rulings`.

The Single Card result panel also detects keyword mechanics and ability words on the resolved card, looks up the current official WOTC rules text for each detected term, and renders those entries in a separate **Keyword Rules** panel below the card text. This is intentionally limited to Single Card mode so large list downloads do not fan out into extra mechanic-rule lookups.

The Single Card result panel includes an "Ask a rules question about this card →" link that deep-links into `/judge-questions?card=<name>`.

---

## Mechanic Rules

The Mechanic Rules page (`/mechanic-lookup`) looks up the current official Wizards Comprehensive Rules text for a keyword mechanic or rules term.

Behavior:

- Exact rules sections such as `Prowess` return the matching numbered section and summary.
- Glossary terms such as `Battle` resolve through the glossary and, when the glossary points to a major rules section like `310`, the page now returns the full referenced section body rather than only the glossary sentence or section header.
- The Clear button clears the saved input, summary block, and rendered rules text together.
- The rules text renders as an auto-growing block sized to its content — the same `pre.oracle-text` treatment Card Lookup uses — so the page scrolls rather than a short inner scrollbox. It was previously a fixed-height `textarea`, which on mobile left roughly a five-line window onto the full section.

The service caches the parsed Wizards rules document in memory for 6 hours so repeated lookups do not keep re-downloading the full rules text file.

---

## Ask a Judge

The Ask a Judge page (`/judge-questions`) leads with a prominent link to the live community judge chat at [`chat.magicjudges.org/mtgrules`](https://chat.magicjudges.org/mtgrules/) — a 24/7 IRC channel (`#magicjudges-rules` on Libera.Chat) staffed by certified judges and rules experts. This is the authoritative path. When the page is opened with a `?card=<name>` query parameter (e.g. from Card Lookup), it pre-formats a `!CardName — ` opening message ready to copy into the chat.

A clearly labeled **secondary** ChatGPT prompt generator is provided below for casual play and quick second opinions. It carries a prominent disclaimer ("ChatGPT can be confidently wrong about MTG rules") and, if a reference card is supplied, fetches that card's Oracle text and rulings via `GET /card-lookup/single` and embeds them in the generated prompt. The prompt itself starts with the same warning so ChatGPT cannot bury it.

---

## Commander Category Reference

The Commander Category Reference page shows the Archidekt tags that appear most often on decks where a given card is listed as the commander. It reports what observers assigned, not what the app infers.

The `% of decks` column is the share of that commander's harvested decks that run at least one card in the category — each deck is counted once, no matter how many of its cards carry the tag.

---

## Commander Deck Tag Suggestions

The Commander Deck Tag Suggestions (Category Suggestions) page supports multiple lookup modes:

- `CachedData`
- `ReferenceDeck`
- `ScryfallTagger`
- `All`

Current behavior:

- `ReferenceDeck` reads exact categories from a supplied Archidekt deck URL or pasted Archidekt text.
- `CachedData` reads category hits from the existing local Archidekt-backed store.
- `ScryfallTagger` returns community-curated tags from the bundled Scryfall `oracle_tags` index.
- `All` combines cached categories and oracle tags.

Run `dotnet run --project DeckFlow.CLI -- scryfall-oracle-tags` from the repository root to rebuild `DeckFlow.Web/Data/oracle-tags/latest.json` from Scryfall bulk data. Category lookups read the bundled index locally.

---

## Archidekt category cache
- Run `dotnet run --project DeckFlow.CLI -- archidekt-cache --minutes 5` to keep the local cache fed with the latest public decks.
- The CLI runs a dedicated cache session, records skips for noisy decks, and persists card/category observations to `artifacts/category-knowledge.db`.
- The background hosted service reuses the same session logic to keep the cache fresh (the user-triggered harvest button was removed in v1.4).
- The cache session now stays alive for the requested harvest window even when the queue runs dry, and it retries transient recent-page fetch failures instead of ending the whole job early. A tripped rate limiter is the exception and ends the session at once.
- A deck whose import fails with a transient error is tried at most once per run and stays queued for a later run; it is skipped after its third transient failure. The run keeps draining the decks queued behind it, so a failing deck never holds up the rest of the queue. Three transient failures in a row still end the run early. When only decks already tried in this run are left, a bulk run idles until its window ends, as it does when the queue runs dry, and an update run ends at once.
- Basic card type categories (Creature, Instant, Sorcery, Enchantment, Artifact, Planeswalker, Battle) are filtered out of cache suggestions. New category observations exclude Archidekt entries identified as tokens, emblems, or other non-deck cards.

**Request pacing (HARV-12)**

- Every Archidekt request the web app sends goes through one process-wide limiter: harvest runs, admin deck URL submissions, and user-facing deck imports such as deck sync. Retry attempts are paced too. Interactive requests get no exemption and can wait behind harvest traffic.
- The Archidekt rate control on `/Admin/Harvest` sets the shared rate to 5, 10, or 20 requests per minute. At the maximum rate, request starts are at least 3 seconds apart.
- A `Retry-After` of up to 60 seconds on HTTP 429 is honoured before the next request. A longer `Retry-After`, or three consecutive HTTP 429 responses, trips the limiter.
- A trip ends the harvest run at once and records it as failed. The deck being imported stays queued rather than being marked skipped, and the rest of the batch stays pending. A rate-limit trip pauses both harvest schedules. Use **Resume schedules** on `/Admin/Harvest` to clear the rate-limit pause so scheduled processing can resume. Manual pauses stay in effect.
- On an interactive page, a trip shows the usual upstream error message, `Archidekt returned HTTP 429. Try again shortly.`, not a server error.
- Requests identify DeckFlow with `User-Agent: DeckFlow/<version> (+https://www.deckflow.gg)` and send no `Referer`. CLI cache requests own limiter; owner lookups and deck sync use the shared limiter.

---

## Web API
Swagger UI is available at `/swagger` when running in Development mode.

### Category suggestion
```
POST /api/suggestions/card
Content-Type: application/json

{
  "mode": "CachedData",
  "archidektInputSource": "PublicUrl",
  "archidektUrl": "",
  "archidektText": "",
  "cardName": "Guardian Project"
}
```

### Commander category lookup
```
POST /api/suggestions/commander
Content-Type: application/json

{
  "commanderName": "Bello, Bard of the Brambles"
}
```

### Category knowledge API

The read-only `/api/category-knowledge` API requires the configured agent key in the `X-DeckFlow-Agent-Key` header.

- For card data, send `GET` to `/api/category-knowledge/card-categories`, `/api/category-knowledge/card-category-deck-counts`, or `/api/category-knowledge/card-deck-totals` with the `card` query parameter.
  On PostgreSQL, published card category deck counts and card deck totals come from the last completed board-role rebuild.
- For commander data, send `GET` to `/api/category-knowledge/commander-rows`, `/api/category-knowledge/commander-category-deck-counts`, or `/api/category-knowledge/commander-deck-count` with the `commander` query parameter.

### Archidekt cache background jobs
Harvest jobs have no public API. Manual starts, cancellation, and monitoring happen only from the admin Harvest page at `/Admin/Harvest`, behind HTTP Basic Auth; its POST actions require an antiforgery token. Scheduled starts are separate: the in-process `HarvestScheduleService` enqueues them on its own timer through `IArchidektCacheJobService.EnqueueAsync`, with no HTTP request. Admin Harvest also provides a **Source timestamp backfill** maintenance action. Tick its confirmation box before starting it.

The admin page actions are:

- `POST /Admin/Harvest/run` starts a job.
- `POST /Admin/Harvest/cancel/{jobId}` cancels a job.
- `GET /Admin/Harvest/status` provides status polling used by the page.

These are admin page actions, not an API for scripts. The former unauthenticated `/api/archidekt-cache-jobs` endpoints (start, poll by id, active job) were removed in Phase 6 (HARV-12, D-14); requests to them now return 404.

### cURL examples
```bash
curl -X POST http://localhost:5173/api/suggestions/card \
  -H "Content-Type: application/json" \
  -d '{"mode":"CachedData","archidektInputSource":"PublicUrl","cardName":"Guardian Project"}'

curl -X POST http://localhost:5173/api/suggestions/commander \
  -H "Content-Type: application/json" \
  -d '{"commanderName":"Bello, Bard of the Brambles"}'
```

---

## Scryfall usage
- Scryfall is used for card-name autocomplete, commander autocomplete, the Card Lookup page, card reference resolution in the Deck Analysis workflow, and async set catalog loading.
- All Scryfall clients send a real `User-Agent`, an explicit `Accept` header, and use `https`.
- Card lookup uses `POST /cards/collection` in batches of 75 identifiers.
- The Card Lookup page is capped at 100 non-empty input lines per submission (at most two `cards/collection` requests plus one `cards/{id}/rulings` request per unique resolved card, all throttled). The cap is enforced **server-side** in `DeckLookupController`, not only in `card-lookup.ts`, so a direct POST cannot bypass it; both sides count non-empty lines the same way.
- The AI workflow uses the same batch endpoint to resolve authoritative Oracle text for all deck cards.
- The set catalog is fetched via `GET /sets` and cached in memory for 6 hours; the web UI loads it asynchronously via `/api/set-options`.

### Rate limiting
- Scryfall enforces a soft cap of 10 requests per second at the Cloudflare edge (no proactive `X-RateLimit-*` headers on 200 responses; only `Retry-After` on 429).
- The shared Scryfall throttle spaces request starts at least 500 ms apart within each endpoint bucket. The buckets are paced independently.
- On HTTP 429 the throttle retries up to twice. It uses `Retry-After` when available and waits 2 seconds if the header is missing or unparseable. A `Retry-After` delay above 30 seconds stops retries.
- The CLI ships a diagnostic `scryfall-probe` command that calls Scryfall and dumps status, headers, and body — useful for reproducing rate-limit responses. Example: `dotnet run --project DeckFlow.CLI -- scryfall-probe --endpoint random --repeat 25` (intentionally triggers 429).

---

## Commander ruleset snapshot

The application serves Commander named bans, companion-only restrictions, and Game Changers from its embedded ruleset. The snapshot is available offline. The shipped Game Changer list is effective 2026-12-14.

Run `python3 scripts/commander-ruleset-drift.py` from the repository root to compare the ruleset snapshot with Scryfall. The command always exits zero and reports unban overrides separately. Confirm each override that Scryfall still marks banned against the Wizards banned list.

## CLI usage examples
```bash
dotnet run --project DeckFlow.CLI -- compare \
  --moxfield my.deck --archidekt other.deck --out diff.txt

dotnet run --project DeckFlow.CLI -- archidekt-cache --minutes 10

dotnet run --project DeckFlow.CLI -- category-find \
  --card "Guardian Project" --cache-seconds 20

dotnet run --project DeckFlow.CLI -- tool commander-categories \
  --commander "Bello, Bard of the Brambles"

dotnet run --project DeckFlow.CLI -- tool category-suggest \
  --card "Guardian Project"
```

Local Content KB distillation selects its LLM backend with `DECKFLOW_LLM_PROVIDER` (`openai` by default, `claude` for the local CLI subscription backend). See [Studio setup](../DeckFlow.Studio/STUDIO-SETUP.md#local-knowledge-base-operations) for configuration.

Studio resolves the private artifact root from `DECKFLOW_KB_ROOT` first and `ContentKb:PrivateRoot` second. Artifacts remain local; the public Web app no longer serves the corpus, and Studio does not sync it to production.

---

## Browser Extension

The **DeckFlow Bridge** Chrome/Edge extension fetches public Moxfield decks directly from your browser when direct server-side requests fail.

See [`browser-extensions/deckflow-bridge/README.md`](../browser-extensions/deckflow-bridge/README.md) for load-unpacked installation instructions, or open `/deckflow-bridge` in the running app to download the current ZIP package.

Every page that shows the Bridge hint routes Moxfield deck URLs through the extension: Deck Sync, Deck Convert, Deck Analysis, Deck History, Deck Comparison, cEDH Meta Gap, Cut Lab, Bracket Check, Mana Base, Deck Primer, and Deck Modules. Archidekt URLs are unaffected and still resolve server-side. `MoxfieldBridgeCoverageTests` fails in the CI test step if a page renders the hint without a matching dispatch entry in `moxfield-extension-bridge.ts`, because an unrecognised form returns no import task silently — the hint would keep promising interception that never happens.

---
