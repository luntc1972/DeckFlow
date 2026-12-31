# Getting started

DeckFlow setup, development, and deployment guidance.

## Getting Started
1. Install Node.js, then run `npm install typescript` from `DeckFlow.Web`.
2. Restore/build from the repository root: `dotnet build DeckFlow.sln`
3. Run the web app: `dotnet run --project DeckFlow.Web`
4. Use the CLI to compare or harvest decks: `dotnet run --project DeckFlow.CLI -- --help`

### Test a Commander deck swap

For a blue Commander deck in `deck.txt` that contains Negate and does not contain Counterspell, run:

```sh
dotnet run --project DeckFlow.CLI -- tool swap-test --knowledge-source local --deck deck.txt --swap "Negate > Counterspell"
```

Set `MTG_DATA_DIR` to your CLI data directory or pass `--data-dir <directory>`. Use `--deck -` for a pasted list on standard input. A semicolon joins changes you want to try together. Repeat `--swap` for alternatives. You can cut several copies of a basic land in one swap. The defaults are bracket 4 and seed 1. Use `--no-ai-cards` to ignore saved card readings.

Pass `--swaps-file swaps.json` to add alternatives and keep cards, or to correct how the report counts interaction. File alternatives follow the ones on the command line. Each top-level key is optional.

```json
{
  "swaps": ["Negate > Counterspell"],
  "keep": ["Sol Ring", "Mystical Tutor"],
  "interaction": {
    "Counterspell": { "jobs": ["StopSpell"], "hits": ["Spell"] }
  },
  "tutors": {
    "Mystical Tutor": ["Negate", "Counterspell"]
  }
}
```

Use the example file in place of the example's `--swap` argument. Include only keep cards from your deck. The job names are `StopSpell`, `RemoveOne`, `ClearBoard`, and `ProtectOwn`. Hit names are `Creature`, `Artifact`, `Enchantment`, `Planeswalker`, `Land`, and `Spell`. Use `"jobs": []` to say a card does no interaction. Use `tutors` to list which cards a tutor can find.

1. **Goal** — Decide what you want your deck to do better.
2. **Trust check** — Review skipped combos, unread text, and approximate readings before relying on the result.
3. **Checkup** — Run `tool goldfish` on your current deck to see when it wins.
4. **Pick cards** — Choose cuts and replacements, and mark cards you want to keep.
5. **Swap test** — Try each alternative. Simulated games ignore interaction, so the report counts it separately.
6. **Answer** — Read the verdict, the reason, and what the swap gives up. When a swapped card relies on an estimated reading, the notes show the estimate used.
7. **Decide** — Use the report and what you know about your table to choose which changes to make.

The goldfish simulator ships card rules as JSON. To add a card, write one JSON file for it and try it with `--ai-cards <file>`. Then copy it to `DeckFlow.Core/Goldfish/CardRules/`, add the card's Scryfall data to `DeckFlow.Core.Tests/TestData/goldfish-card-rules-cards.json`, and rebuild. The tests fail unless the simulator reads every line of the card. The simulator version changes with the rule files. Use exact effects on front-face Oracle lines, with at most one activated effect per line. Skip lines with “Activate only” or “Activate this ability only,” Spacecraft charge lines such as `8+ | ...`, and cards with card-specific C# rules.

Use `--no-ai-cards` to ignore saved readings and keep shipped rules active. A user reading that applies to the same line replaces the shipped reading. Exact readings can model losing life, making Food, Clue, or Blood tokens, making spells cheaper, scrying, surveilling, searching the library, sacrificing the card itself as a cost, and boosts and tokens that specify a creature type.

Compare swap-test results only within the same simulator version. This release uses `commander-goldfish-3+rules.<hash>`.

The “Fits your plan” line shows which commander themes each swapped card supports. The check covers only historic, legendary, Food, Clues, and Treasure, and losing support for any of them turns Change into Faster, your call or, without a clear speed gain, Your call.

For faster swaps, the reason also shows how much speed each side adds compared with cards that do nothing.

| Verdict | What it means |
| --- | --- |
| Change | The result favors the swap and the measured trade-offs support it. |
| Faster, your call | The deck wins sooner, with a trade-off for you to weigh. |
| Your call | The trade-offs matter more than a clear speed gain. If a swap loses interaction with no clear speed change, the report names what you lose. |
| No real difference | The comparison found no meaningful change. |
| Worse | The result favors keeping the current cards. |
| Can't tell | Missing or uncertain card information makes the result hard to trust. If the swap involves a combo the simulator cannot win with, the report shows the chance of seeing all its pieces, with and without tutors. |
| Not confirmed | The swap only had an initial check. When you test more than five swaps, only five get the longer test. At most two can lose interaction unless there are spots left over. Run a swap on its own to confirm it. |

### Helper scripts
- `scripts/run-web.sh` — bash wrapper that rebuilds `DeckFlow.Web` and launches it on `http://localhost:5173` with no browser auto-launch.
- `scripts/run-web.ps1` — PowerShell equivalent for Windows terminals.
- `scripts/publish-studio.ps1` — publishes `DeckFlow.Studio` as a self-contained win-x64 single-file executable (no .NET install required on the target machine). Run from Windows PowerShell; produces `artifacts/studio-release/` and `artifacts/DeckFlowStudio-<date>.zip`. See [DeckFlow.Studio/STUDIO-SETUP.md](../DeckFlow.Studio/STUDIO-SETUP.md) for setup, launch, secrets, and runtime configuration of the private KB root (`DECKFLOW_KB_ROOT`).
- For local creator tools and the private corpus, see [Studio setup](../DeckFlow.Studio/STUDIO-SETUP.md). Studio shares Web’s local category database; the content knowledge base is no longer served by Web.
- `scripts/publish-studio.sh` — WSL bash wrapper that does the same publish via the Windows `dotnet.exe`.
- `DECKFLOW_E2E_TEMP_DIR` — optional WSL E2E temp-directory override when Windows `%TEMP%` lookup is unavailable.

### Releasing (version + tag)
- `scripts/release.sh 2026.07.6` or `.\scripts\release.ps1 2026.07.6` updates `DeckFlow.Web/DeckFlow.Web.csproj`, commits `chore(release): 2026.07.6`, and creates the matching annotated git tag.
- The scripts require a clean tracked working tree, reject invalid CalVer values (`YYYY.MM` or `YYYY.MM.N`), and refuse to reuse an existing tag.
- They do not push. After the script succeeds, run `git push --follow-tags`. The About page will show the new version after the next deploy because production reads the tracked csproj version, not git metadata.

### Monthly cEDH land baseline

DeckFlow commits a monthly cEDH land-baseline snapshot under `DeckFlow.Hosting/Data/cedh-land-baseline/` — the per-commander land-count sample the `analysis.manabase.cedh-land-target` hybrid target reads (see the mana-base analyzer notes). The pipeline is:

1. Refresh `_calib` from [TopDeck.gg](https://topdeck.gg/) v2 + Scryfall. Set `TOPDECK_API_KEY` through the broker: `python3 ~/.claude/skills/exe-secrets/scripts/secret.py exec TOPDECK_API_KEY --store deckflow_openai --as TOPDECK_API_KEY -- python3 scripts/cedh-baseline/fetch.py --outdir _calib`. Defaults to a **6-month** tier window and a **12-month** supplement scan for `SUPPLEMENT_COMMANDERS`; `--since` / `--supplement-since` override. Weekly enumeration and cached per-tournament standings supply final placements; supplements reuse standings and are deduped automatically. **Attribution:** visible TopDeck credit and a link to https://topdeck.gg/ are required wherever these data are shown. Mana Base Analyzer credits and links TopDeck.gg beside the cEDH land range.
2. Generate the monthly report + JSON snapshot with `dotnet run --project DeckFlow.CLI -- cedh-land-baseline --data _calib --month YYYY-MM`. If `latest.json` exists, the CLI checks for drift before writing. The allowed sample drop depends on the prior sample size. Resolve any blocking drift findings before committing a new snapshot.
3. Commit the new dated `YYYY-MM.md` / `YYYY-MM.json` files plus the refreshed `latest.json`

The CLI reclassifies each cached deck through `DeckFlow.Core/Manabase/` (the app's own classifier), applies the cEDH gate (avgMV ≤ 2.7, 95–101 cards), and emits the web-app JSON contract (`generated`, `sampleSize`, `overallMeanLands`, per-commander `n`/`landsMean`/`landsSd` for `n ≥ 3`) plus a human-readable monthly markdown report. The bundled December 2026 snapshot contains 3,768 gated decks. Re-run the calibration harness after each refresh before flipping the flag on. See `scripts/cedh-baseline/README.md` for the operator runbook and how to add a commander to the supplement list.

### Commander role-floor baseline

DeckFlow commits a shipped commander-aware role-floor snapshot at `DeckFlow.Hosting/Data/role-floor-baseline/latest.json`. Obtain the Phase 2 research findings JSON, then run `dotnet run --project DeckFlow.CLI -- role-floor-baseline --findings <path> --generated YYYY-MM-DD` to write the minified web-app snapshot under `DeckFlow.Hosting/Data/role-floor-baseline/`.

Options: `--out` defaults to `DeckFlow.Hosting/Data/role-floor-baseline`; `--generated` is required and must be `YYYY-MM-DD`; `--thresholds` defaults to `scripts/role-floor-baseline/drift-thresholds.json`. The command refuses to write when the drift check fails or when any adopted role row uses a non-`postgres` source. See the [role-floor baseline README](../scripts/role-floor-baseline/README.md) for drift thresholds.

### Oracle-tag role index

Refresh the shipped Cut Lab oracle-tag role index for each Scryfall set release. From the repository root, run the following commands with the snapshot date in `YYYY-MM-DD` format.

```bash
dotnet run --project DeckFlow.CLI -- oracle-tag-index --generated YYYY-MM-DD --refresh
dotnet run --project DeckFlow.CLI -- oracle-tag-shadow-report
```

Review the shadow report, then commit `DeckFlow.Hosting/Data/oracle-tag-role-index/latest.json`. The feature flag `analysis.cut-lab.oracle-tag-roles` is seeded OFF.

### Code formatting gate

DeckFlow's enforced formatting source of truth is the committed `.editorconfig`. Existing files are not mass-reflowed; the format gate checks changed C# lines only.

Install the versioned pre-commit hook once per clone:

WSL / Linux shell:
```bash
git config core.hooksPath .githooks
```

Windows Git-Bash:
```bash
git config core.hooksPath .githooks
```

After that opt-in, `.githooks/pre-commit` runs `bash scripts/format-check-changed.sh staged` on staged C# changes. A bad added line is blocked with a `file:line` failure; a clean staged change succeeds; a one-line edit in a legacy file passes when the violation is off-hunk.

CI is the authoritative enforcer. The `format-gate` job runs `bash scripts/format-check-changed.sh ci`, selects the PR/push diff base, and fails only when formatter-reported violations intersect added or modified C# lines. That means a PR with a mis-formatted added line fails, while a PR that makes a clean one-line edit in a legacy file with unrelated pre-existing quirks still passes the format gate.

### Local development TypeScript toolchain

Browser-side scripts under `DeckFlow.Web/wwwroot/ts/` compile to
`DeckFlow.Web/wwwroot/js/` via the `CompileTypeScriptAssets` MSBuild target
(BeforeTargets="Build") in `DeckFlow.Web.csproj`. The compiled `.js` files
are NOT tracked in git — `dotnet build` regenerates them every time.

The [setup step above](#getting-started-1) populates `DeckFlow.Web/node_modules/typescript/` so the MSBuild target
can invoke `node ./node_modules/typescript/bin/tsc -p tsconfig.json`. The
Render production build does the equivalent in its Docker stage
(`RUN npm install typescript`), so deployments are unaffected.

If `dotnet build DeckFlow.Web` reports a missing `tsc`, run the
TypeScript setup step and rebuild.

### UI styling
- `DeckFlow.Web/wwwroot/css/site-common.css` contains shared shell and view-level styles that apply regardless of the selected color theme.
- `DeckFlow.Web/wwwroot/css/site*.css` files remain responsible for theme palettes and component styling.
- `DeckFlow.Web/wwwroot/css/site-mobile.css` loads after the active theme stylesheet to apply mobile-breakpoint overrides for selectors that themes redefine (e.g., `.back-to-top-button`, `.page-shell`, `.sync-column`); cascade-safe mobile rules continue to live in `site-common.css`.
- Tool pages plus the home page render a **Share DeckFlow** bar above the footer with Copy link, native device share (when supported), and Reddit / X / Bluesky actions.
- The shared footer on every page carries the Wizards of the Coast **Fan Content Policy** disclaimer (linked to the official policy), satisfying the policy's mandatory-notice condition for free fan tools.
- The theme picker now includes all ten two-color guild themes in addition to the existing wedges, shards, and specialty themes.
- Keep long-lived CSS out of Razor views; prefer shared stylesheets so caching and theme behavior stay predictable.

### Browser/API hardening
- Browser-facing JSON POST APIs now enforce same-origin `Origin`/`Referer` checks before processing deck sync, suggestion, mechanic lookup, and Archidekt cache-harvest requests.
- The old sessionStorage page-snapshot restore path was removed. DeckFlow no longer writes `main.content-shell.innerHTML` into storage or rehydrates raw HTML from storage on load.
- These checks are meant to reduce cross-site request abuse and avoid re-inserting stale or storage-poisoned markup into the DOM.

### Development-only endpoints
- `POST /api/analysis-prompt` builds the deck-analysis prompt headlessly (same `BuildAsync` pipeline as the `/deck-analysis` page) so prompts can be generated for A/B testing and automation without driving the Razor UI. It accepts a JSON body (`deckUrl` or `deckText`, plus optional `format`, `deckName`, `targetCommanderBracket`, `targetAiPlatform`, `selectedAnalysisQuestions`) and returns the generated prompt text and supporting artifacts.
- The endpoint is gated to the Development environment — it returns `404` in Production — and is same-origin guarded like the other JSON APIs.

### IIS publish
- Publish the web app with `dotnet publish DeckFlow.Web/DeckFlow.Web.csproj /p:PublishProfile=IIS-LocalFolder`
- The publish output goes to `DeckFlow.Web/bin/Release/net10.0/publish/iis-local/`
- The .NET SDK generates `web.config` during publish; there is no checked-in `web.config`
- In IIS, create an application such as `/deckflow` that points at that publish folder
- Install the ASP.NET Core Hosting Bundle on the IIS machine
- The checked-in views and scripts are path-base safe, so links and API calls stay under the IIS application path instead of jumping to `/`

### Deploying to cloud hosts (Render)
- A `Dockerfile` and `render.yaml` ship at the repo root for one-command builds on Render (the live production host).
- For durable feedback and category cache storage without a persistent disk, configure Postgres with `DECKFLOW_DATABASE_PROVIDER=Postgres` and `DECKFLOW_DATABASE_CONNECTION_STRING=<Postgres connection string>`.
- If you keep the default SQLite provider in a cloud host, set `MTG_DATA_DIR=/data` and mount a persistent volume there so `feedback.db` and `category-knowledge.db` survive deploys/restarts.
- AI session artifact folders are still filesystem-backed. Set `MTG_DATA_DIR=/data` and mount a persistent volume if saved AI sessions need to survive deploys/restarts.
- The Dockerfile's entrypoint resolves `$PORT` at container start so platforms that inject a dynamic port (Render) work without changes.
- **Moxfield URL caveat.** Moxfield's Cloudflare edge can block requests from datacenter IP ranges. When the Moxfield deck request returns HTTP 401, 403, 429, 451, or 5xx, DeckFlow automatically falls back to Commander Spellbook's public `card-list-from-url` endpoint (which accepts the same Moxfield URL) and loads the deck from there instead. The UI surfaces a warning banner noting that card printings, set codes, collector numbers, author tags/categories, and sideboard/maybeboard entries are not available through the fallback. For full metadata, users should copy the Moxfield deck export text and paste it into the deck input directly — that path continues to work from anywhere.
- **Archidekt excluded-category caveat.** Archidekt lets a deck-builder park cards in categories that are switched off for the deck — scratch lists such as `Upgrade`, `To Buy` or `_Swap In`, which the site marks `includedInDeck: false`. DeckFlow honours that: a card in any switched-off category is imported to the maybeboard and is excluded from mana base, bracket and packet analysis, exactly as Archidekt's own card count excludes it. The built-in `Commander` category still wins over an excluded category, so a commander is never demoted. When pasting Archidekt text rather than submitting a URL, export **with categories included** — Archidekt writes the exclusion as a `{noDeck}` marker inside the `[...]` category list, and an export that omits categories carries no marker for DeckFlow to read.
- **Optional browser-extension path.** The web UI detects Moxfield deck URLs before submit on the [supported tools](integrations.md#browser-extension). A Cut Lab bridge import also auto-enables the "Include sideboard" intake so the sideboard overflow lands in the trimming pool. If the optional DeckFlow Bridge extension is installed and the current DeckFlow origin is allowed, the browser fetches the Moxfield deck directly and submits it through the existing form flow. If the extension is not installed, DeckFlow prompts the user with the included install page (`/deckflow-bridge`), which serves a downloadable ZIP from `/extensions/deckflow-bridge.zip`. Browsers do not allow the site to silently install the extension. Mobile browsers are left on the normal server/fallback path and are not prompted for the extension.
  The Moxfield URL fields in the web UI also include a collapsible in-app hint that links to the install page and explains the (now mostly automatic) allowed-origin setup.

### Browser extension install
- Extension folder: `browser-extensions/deckflow-bridge`
- Download/install page: `/deckflow-bridge` serves `/extensions/deckflow-bridge.zip` (the legacy `/extension-install.html` URL 301s here)
- Current install mode: download ZIP, unzip it locally, then load unpacked via `chrome://extensions` or `edge://extensions`
- Security default: the default allow list includes HTTPS `deckflow.gg` and `www.deckflow.gg`, plus HTTP and HTTPS `localhost` and `127.0.0.1`. Extension options authorize origins within the manifest’s scope, which covers HTTPS `deckflow.gg` and its subdomains and HTTP or HTTPS `localhost` and `127.0.0.1` only.
- The extension contains:
  - `deckflow-bridge.js` for the optional DeckFlow web-app bridge
  - `options.html` / `options.js` for managing the allowed DeckFlow origin list
  - `background.js` for cross-origin Moxfield API requests

---
