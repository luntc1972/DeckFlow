# Release notes

DeckFlow release history.

## Release Notes

Releases are tagged with CalVer (`YYYY.MM.PATCH`); the pre-CalVer `v1.x` tags are kept for history. Newest first.

### Unreleased — Goldfish card rules and pilot decisions

- Goldfish activates lands with the standard basic-land fetch ability and puts the fetched basic onto the battlefield tapped.
- Goldfish casts Snort, Raphael’s Technique, and Will of the Jeskai when the pilot can trade their hand for more cards.
- At a Goldfish table, Toxic Deluge and Sickening Dreams use the largest amount that makes the sweep worthwhile and leaves the pilot alive after mana costs, the spell itself, and the life its modeled triggers will cost. In bracket games, the pilot only casts them at the full amount when a board wipe is worthwhile.
- Before it casts a spell, Goldfish estimates life loss from cast triggers and their draws, creature deaths from removal, drains when a rival gains life, draws from lands put into play, creatures and tokens entering (including cards the spell puts onto the battlefield from the library or graveyard), and triggers from its library searches and the discards it forces. At 1 life with Treacherous Blessing, or facing Sheoldred or Zulaport Cutthroat, it holds a spell that would kill it. It still casts a permanent whose own text costs its last life as it enters, unless a card in the game punishes drawing. It counts coin flips and dice at their worst and, apart from Belladonna Took’s own trigger, ignores life the pilot gains. It follows each trigger one step: if one reaction sets off another, such as a forced draw that makes an opponent lose life and that loss triggers a third card, the life the later steps cost is not counted. Cards revealed at random from the library, such as through discover, cannot be forecast.
- At a Goldfish table, a player pays for an opponent’s Rhystic Study or Esper Sentinel only with mana it is not holding for an answer or for the rest of a combo. Before, paying could use up that mana.
- When casting rituals in hand order cannot pay for a spell, Goldfish tries fewer rituals or another order before holding the spell.
- Goldfish chooses between Dragons and other creatures when casting Crux of Fate at a table. Bracket games recognize Crux of Fate as a sweeper.
- At a Goldfish table, Light of Hope, Flame of Anor, and Izzet Charm use one removal mode when they have a target. Flame can draw cards, and Light can gain life when the pilot is low. Flame also draws cards in games without opponents.
- At a four-deck Goldfish table, cards that react to an opponent drawing or casting a noncreature spell still work if another player's card knocks that opponent out. If a player runs out of cards partway through a draw, the cards they did draw still count. When you play a modal card as a land, abilities on its other side that react to opponents’ draws or spells no longer work.
- At a four-deck Goldfish table, abilities that watch every upkeep or creature entry now trigger for other players' upkeeps and creatures, including tokens.
- Goldfish now checks the conditions on Lasting Tarfire, Oath of Chandra, Lux Artillery, and Lord Jyscal Guado before their end-step abilities do anything. At a four-deck table, those that say "each end step" also work on other players' turns, and Smuggler's Share counts what each opponent drew and how many lands they had enter. When an end-step ability has an "if" Goldfish does not understand, it skips that part instead of always applying it, so High Score and Thickest in the Thicket no longer draw every turn.
- Goldfish uses card rules for Archivist of Oghma and Wan Shi Tong, Librarian to reward their controllers when an opponent searches their library. Wan Shi Tong's entry ability, which adds X +1/+1 counters and draws half X cards rounded down, is not simulated yet.
- Goldfish skips paid proliferate when no counters can increase and requires an active untapped-land effect to waive land-entry life payments.
- Goldfish ships JSON card rules for 39 cards. To add a card, write one JSON file for it and try it with `--ai-cards <file>`. Then copy it to `DeckFlow.Core/Goldfish/CardRules/`, add the card's Scryfall data to `DeckFlow.Core.Tests/TestData/goldfish-card-rules-cards.json`, and rebuild. The tests check each shipped line and any known gaps on the card. The simulator version changes with the rule files.
  Use `landEnters` for a land’s own entry, tapped or untapped, and `magecraft` when you cast or copy an instant or sorcery spell. In table games, use `opponentDraws` for each card an opponent draws, `opponentSecondDraw` for an opponent's second draw that turn, `opponentNoncreatureCast` for a noncreature spell an opponent casts, and `opponentSearches` when an opponent searches their library. Use exact effects on front-face Oracle lines, with at most one activated effect per line. Skip lines with “Activate only” or “Activate this ability only,” Spacecraft charge lines such as `8+ | ...`, and cards with card-specific C# rules.
- Use `--no-ai-cards` to ignore saved readings and keep shipped rules active. A user reading that applies to the same line replaces the shipped reading.
- Exact readings can model losing life, making Food, Clue, or Blood tokens, making spells cheaper, scrying, surveilling, searching the library, sacrificing the card itself as a cost, and boosts and tokens that specify a creature type.
- Saved readings for lines already played by the simulator no longer apply, so results for those decks can change. Lines the simulator plays only at four-deck tables still accept readings in one-deck runs and swap tests.
- Swap tests now use `commander-goldfish-3+rules.<hash>`. Compare results only within the same simulator version.
- Goldfish no longer hangs when a Talisman would have to pay for a ritual at 1 life or less. A one-deck turn also goes on after a payment uses up the creature or life the spell needed.
- Goldfish plays four cards correctly: Seachrome Coast enters untapped early, Will of the Jeskai is held until its hand exchange can happen, Haliya, Guided by Light draws only after 3 life gained that turn, and a board sweep with U.S.S. Enterprise-E no longer crashes.
- Goldfish reads from a land's own text whether it enters tapped, instead of from a list of names. This changes 83 more cards: 71 lands that always entered tapped, and 12 modal cards whose land face entered untapped without paying 3 life.

### Unreleased — Cut Lab card rulings

- Save, list, and remove card role corrections with `tool ruling-save`, `tool ruling-list`, and `tool ruling-remove`. Use `tool cutlab --deck-name` to apply a deck's rulings and see which took effect. Suggestions for every deck wait for the owner to promote them. The rulings folder requires a full local path, with no `..` part and not a network path.

- Supervised deckbuilding agents can list a run's deck rulings and save a correction for a card in the current decklist with `agent ruling`. Name the deck with `tool draft-run-spec --deck-name <name>` and set `DECKFLOW_RULINGS_DIR` before launch. Every-deck suggestions still wait for owner review. Cut Lab observations in a named run now apply and report the deck's saved rulings.
  Role-count goals in a named run now apply them too.

### Unreleased — Cut Lab commander minimums

- When commander floors are enabled, Cut Lab can now use a commander's own minimum for a role even if the commander falls short of the stricter test. Three quarters of that commander's decks must run at least two more cards in the role than the lowest built-in minimum (ramp 8, draw 10, targeted removal 9, engines 5, payoffs 3, win conditions 2). Cut Lab still uses the higher of the commander minimum and your deck's built-in minimum. The updated baseline covers 1,454 commanders, up from 1,408.

### 2026.12.12 — Goldfish simulator and deckbuilding agent (2026-12-27)

- **Home page headline:** The headline now rotates through the available tools. Each visit starts on the next one, and it moves on every 8 seconds while the page stays open. It has a pause button and a dot for each tool, holds while you point at it or focus it, and does not rotate on its own when reduced motion is on. On desktop it now uses the same card colours as on phones.
- **Ramp counts:** Farseek, Nature's Lore, Three Visits and other cards that put a land onto the battlefield by searching for a land type now count as ramp in the role tally and in Manabase. Decks running them show more ramp and may get a slightly lower land recommendation.
- **Deck Sync:** The swap checklist now appears after you choose printings. Before, it showed only in browsers with JavaScript turned off. A new comparison hides the old checklist.
- **Deck Sync:** Comparisons and exports now leave out Archidekt maybeboard cards, as they already did for Moxfield. This also applies to the CLI `diff` tool and the deckbuilding agent.
- **Deck Sync:** The Printing Conflicts table now shows each printing under the right deck. Before, Archidekt-to-Moxfield and same-site comparisons could show printings in the wrong column.
- **Deck Sync:** Invalid deck input now shows what needs to be fixed.
- **Deck Sync:** Same-site comparisons label each deck as source or target in the report and printing choices.
- **Deck Sync:** Long report lines wrap on narrow screens, and wide printing tables scroll within their panel.
- **Mana Base:** The downloaded analysis now uses the commander you picked when a deck has more than one candidate.
- **Cut Lab:** After a card quantity change, the lands summary now shows the same cEDH land target as the page. Conditional rituals such as Songs of the Damned, Rain of Filth and Culling the Weak previously lowered only the summary target by up to half a land each.
- **Cut Lab:** **Start over** in the results toolbar now clears the saved intake form. Previously the pasted deck came back on the fresh page.
- **Cut Lab:** Cards that deal damage to a target creature or take control of a target permanent now count as Targeted interaction when no community tag covers them. So do removal effects whose text mentions your own permanents, such as Reaper King and Ram Through. No card loses the role.
- **Cut Lab role floors:** The commander role-floor baseline was regenerated on 2026-12-27 and now covers 1,408 commanders, up from 678. Floors are now measured the way Cut Lab counts your deck: with community tags, the commander's own roles, token makers that count as ramp, pieces of complete winning combos, and the payoff rules described below. Where a commander had a floor for the same role in the 2026-12-23 baseline, most that changed went up. Since that baseline, 217 commanders gained floors and 71 lost theirs because they no longer stand out from other commanders or their measured minimum is now 0. The drift check's populous-commander threshold is now 95 decks because harvest retention keeps about 100 decks per commander.
- **Cut Lab role minimums:** These are Cut Lab's starting minimums by bracket and play experience. Targeted interaction goes up to 9, or 11 for cEDH. Protection and mass interaction go down to 1, with mass interaction at 0 for cEDH. Engines are 5, or 4 for cEDH. Payoffs are 3, or 1 for cEDH. Win condition minimums are 2 at Brackets 1 to 3, 4 at Bracket 4 and for Bracket 5 decks without cEDH, and 7 for cEDH. Cut Lab keeps any minimums you set yourself.
- **Cut Lab payoffs:** Cut Lab now counts more cards as payoffs, including cards that repeatedly damage opponents or make them lose life, one-shot finishers including big damage spells that can hit opponents (small burn does not count), and cards that give your whole team a big or growing boost, even when they also grant an ability, such as Craterhoof Behemoth. Simulator results for decks with these cards can change. Cut Lab also corrects payoff assignments for a few individual cards.
- **Deck History:** **Start over** now also appears beside **Add a new version** in the results, so you can clear a loaded history while the intake form is collapsed. It clears the saved Deck name, Label, Notes and deck text.
- **CLI goldfish:** `tool goldfish` runs one Commander deck against bracket 3, 4, or 5 pods and compares those results with the deck’s solo clock. The JSON output includes per-line reading gaps and a Markdown report you can share when asking for deck advice. The report shows coverage by nonland copies and flags win rates when coverage is below 85% or a commander has incomplete coverage. The simulator now plays common life and death triggers, draw with life loss, drains, mana-paid activations, discover, and land-name power and extra land plays. Added reveal-to-battlefield and exile-to-battlefield effects, first-charge play from exile, creature-tap costs for Spacecraft search and legendary mana, deployment from hand with land-based counters, scry followed by land or draw, and effects that make lands enter untapped. Added Cycling, Kicker and Multikicker cast unkicked, Convoke, Investigate, Proliferate, and Explore. Infinite triggers and infinite mana count when the deck has a supported payoff, and the report names skipped combos and explains why.
- **CLI swap tests:** Use `tool swap-test` to compare up to 40 sets of Commander card changes, check card-reading coverage, and review interaction gains and losses. Relevant swaps also show the chance of seeing all pieces of a combo the simulator cannot win with, with and without tutors.
- **Goldfish rival pace:** Use `--rival-delay <0-8>` to simulate one rival pace. By default the report adds matched bracket win rates with rivals delayed by 2 and 4 turns. Each bracket row shows the share of solo games won by that row's table clock.
- **Goldfish card readings:** `--ai-brief` returns a card-reading packet without running games, `--ai-cards <file>` validates and saves a reading file, and `--no-ai-cards` ignores saved readings. Reports list applied AI readings separately and show matched win rates with and without them. Spacecraft readings inherit the charge threshold of their Oracle line.
- **Goldfish deck health:** One-deck reports show mana and color trouble, turns with unspent mana and no spells or almost no cards in hand, cards seen, and supported combos. Solo and bracket results compare wins and recovery after a creature-only wipe.
- **One-deck opponent archetypes:** Each game draws aggro, midrange, combo, and control opponents from assumed bracket odds, or uses three named opponents from `--pod aggro,combo,control`. The report shows performance and losses by opponent type and estimates how a different random pod mix could affect your win rate.
- **One-deck goldfish:** Add `--learn` to practice different choices, then compare them with today’s play.
- **Goldfish combat:** Double strike, lifelink, infect, toxic, prowess, exalted, battle cry, myriad, mobilize, afterlife, and fabricate can affect simulated games. Poison victories count as combat wins.
- **Goldfish ship decks:** Targeted charge effects advance eligible Spacecraft. The simulator plays supported source-counter abilities, puts lands onto the battlefield from hand, and can play lands from the top of the library.
- **Approximate goldfish readings.** Exact readings take precedence. The accuracy check covered only the kinds of effects in one deck, and the reader refuses effect and trigger pairs that failed. An approximate card is checked only when every approximate effect on it was checked. The simulator tracks Clue (two mana to draw), Food (two mana to gain three life), Blood (one mana to discard and draw), and Treasure (spent for mana). Effects can respond to tokens being made or sacrificed. Cost reductions lower generic mana for the chosen spell types after commander tax. Opponent-cast effects use actual casts at a four-deck table and an assumed cast rate in one-deck pods. They do nothing in the solo run. Reports show approximate cards and their reasons separately from exact coverage. With approximate cards in play, the report gives low and high win-rate scenarios using the same shuffles. Four-deck scenarios use low amounts for all seats, then high amounts for all seats. The true win rate can lie outside the scenarios because more of an effect can be worse.
- **Experimental four-deck goldfish:** Run `tool goldfish --knowledge-source local --data-dir <path> --deck a.txt --deck b.txt --deck c.txt --deck d.txt` to compare win rates and card coverage at one table. The simulation uses the same simplified play rules for each seat and omits politics, defensive blocking plans, and card effects it cannot read.
- **Four-deck goldfish threats:** Use `--threats` to see which opposing cards cost each deck wins and which own cards, when drawn early, go with a smaller or larger cost from each opposing card.
- **Deckbuilding agent (CLI):** The new `agent` commands let an AI assistant build, tune, trim or analyze a Commander deck under limits you set first. See the [deckbuilding agent guide](agent-deckbuilding.md).
- **Agent CLI:** Init creates the run even when it cannot confirm cards and reports missing printings, name mismatches, and failed lookups separately. Malformed run specs, budget files, and preview change sets name the input, include the JSON path and line when available, and list missing required root fields when available.
- **Agent CLI:** Finish, model rollback, and finish reports use stored Spellbook evidence. An observed initial deck can qualify without a preview, and conflicting observations leave a package unverified unless a valid preview pin supplies evidence.
- **Agent CLI:** A Tune proposal that adds the missing cards of a required package is now accepted as progress by itself. It was previously refused with `RevisionExplorationOnly`.
- **Agent CLI:** The `bracket` observation assesses a stored deck revision and reports the Commander ruleset ID, bracket floor, target tier, constraint reasons, and ban findings. The observation is partial when combo data is unavailable.
- **CLI primer:** `tool primer` now sends the bracket's preset primer sections by default and accepts `--sections` to choose sections. Previously, its prompt listed no sections.
- **Role floor research (CLI):** `role-floor-research` now requires `--combos <path>`, a Commander Spellbook bulk variants file. `scripts/edhrec-brackets/run-role-floor-research.sh` downloads the file unless `COMBOS_FILE` points to an existing one.
- **Card identity collision repair:** The CLI previews affected live decks, re-queues eligible decks for a fresh harvest and reports the outcome for each re-queued deck. See the [repair runbook](ops/card-identity-collision-repair.md).
- **Category knowledge (SQLite):** The harvest-date backfill now picks the newest timestamp when a source's rows mix old and new timestamp formats.

### 2026.12.11 — Mana Base rituals and Category Knowledge rebuilds (2026-12-22)

- **Cut Lab:** Storm spells that drain or damage a player, such as Tendrils of Agony, count as Win conditions in Cut Lab.
- **Board-role rebuilds:** Each batch reads only its own decks, and category labels are normalized once per rebuild. Smaller batches and longer timeouts help rebuilds finish on the production database.
- **Category knowledge API:** PostgreSQL card category deck counts now read from the last completed board-role rebuild when published counts are available. Cached category suggestions on the website use these same counts. PostgreSQL card deck totals also use the published summary when it contains rows for the card.
- **Admin Harvest:** PostgreSQL operators can turn nightly board-role summary rebuilds on or off and choose the UTC hour. The saved schedule applies without a restart, and the card shows the last successful rebuild, the next scheduled run, and any error from the latest rebuild.
- **Category suggestions:** Scryfall Tagger mode now looks up community tags in a bundled index built from Scryfall bulk data.
- **Category Suggestions:** Removed the EDHREC card-category fallback because EDHREC no longer supplies card category tags.
- **Scryfall:** A 429 response without a usable `Retry-After` header now fails immediately. Scryfall blocks the client for 30 seconds after a 429, so the old 2-second retry could not succeed. A 429 with a `Retry-After` of 30 seconds or less still triggers up to two retries.
- **EDHREC bracket script:** The bracket script (`scripts/edhrec-brackets/fetch.py`) reads EDHREC's new grouped average-deck JSON, where cards are grouped by type and the commander is listed separately. Cached cells with an empty deck from the old format are refetched.
- **cEDH mana base:** The enabled hybrid land target now subtracts 5.5 lands from the singleton curve. In the December 2026 calibration on 3,768 tournament decks, 22.6% fell below the hybrid target, or 10.6% with ritual credit.
- **Mana base rituals:** `analysis.manabase.ritual-burst-mana` (default OFF) now also covers Focused mode and rituals with a condition. Creature-sacrifice rituals such as Culling the Weak need a creature you have drawn and could already have cast. Songs of the Damned counts half of those creatures. Rain of Filth counts your lands, but only to cast a finisher that is not your commander. Creatures with X in their cost count at X = 1. Storm spells that drain or damage a player count as finishers here.
- **Ritual land-target credit:** Only rituals without a condition lower the cEDH land target.
- **Card draw:** Recruit counts as draw in Cut Lab and in the Mana Base Analyzer draw band. The land target still uses literal draw only.
- **Studio Review:** Published and published-hidden entries are hidden by default. Clear **Hide published** to see them.
- **Studio:** When the port is already in use, the startup log now tells you to set `Kestrel__Endpoints__Http__Url`. It previously suggested `ASPNETCORE_URLS`, which the packaged Studio endpoint overrides.

### 2026.12.10 — December 2026 Commander brackets (2026-12-18)

- **Cut Lab:** Pasted flavor names resolve to their Oracle card names so metrics and cut proposals work while exports retain the original printings. The opening-hand simulation counts instant-speed interaction, including qualifying channel lands.
- **Commander ruleset:** Griselbrand and Sylvan Primordial are legal through unban overrides following the 2026-12-14 announcement. Lutri, the Spellchaser is banned as companion only. The Game Changer list now has 59 cards, with 10 additions and 4 removals. The embedded ruleset replaces the Wizards banned-list scrape.
- **Commander brackets:** Bracket Check and the CLI `tool bracket` use the December 14, 2026 scale: Exhibition, Battlecruiser, Clash, High-Power, and Unlimited. Both check declared multi-extra-turn plans as well as Game Changers, two-card combos, and mass land denial. If combo lookup is unavailable, both warn when a complete two-card combo could raise the reported floor.
- **Commander prompts and baselines:** Analysis, Comparison, and Primer packets record the ruleset ID. Regenerate restored Comparison and Primer prompts with a missing or different ruleset ID before copying them. Primer’s cEDH sections require Unlimited and cEDH intent. Manabase and Cut Lab identify approximate old-scale baseline rows.
- **Content KB:** Operators can preview and re-distill legacy bracket-tagged content with `retag-legacy-bracket-content`. Follow the [legacy bracket retag runbook](ops/legacy-bracket-retag.md) before republishing.
- **Deck Analysis:** The combo prompt lists Spellbook template requirements and marks those combos as conditional until the required pieces are confirmed.
- **Commander Bracket Checker and Deck Analysis:** Two-card combo detection checks all included Spellbook matches and excludes combos that require additional template pieces from the two-card bracket floor. Combo reference lists still show up to 20 included matches.
- **Creator profiles:** Run Crawl + Measure retries automatically when a timed-out attempt saved card tags, up to four attempts, and reports how many were saved if the run still times out.
- **Creator profiles:** Crawl + Measure caches non-empty Scryfall Tagger results for 30 days so a rerun after a timeout can resume from saved results.
- **Creator profiles:** Decks with fewer than 90 cards are excluded from measurement by default, with an owner override. Removing an account clears the pending deck changes notice when the profile is re-measured. Open a profile from Deck Builders and use **Add account** to link another builder account. In the profile, add decks by URL, manage inclusion per deck, and review Health and Combos metrics when available.
- **Studio navigation:** The content pipeline groups Harvest Creators, Harvest, Review, and Publish. The Harvest Creators page remains at `/creators`.
- **Studio Published:** View and copy prompts, unpublish artifacts, and restore unpublished artifacts.
- **Mana Base:** Fixed on-curve castability estimates for spells with two or more pips of the same color. The simulator now prioritizes lands that help pay repeated pips and can play a tapped land earlier to have another needed color ready in time. Some decks may see higher castability percentages, lower required source counts, or a better health verdict. Land choice also no longer counts a dual land toward both of its colors at once when a spell needs one pip of each.
  - Spells whose costs scale down with the board, such as Blasphemous Act, are excluded from on-curve scoring until you enter a cost override. Their colored pips still count toward source requirements. Source warnings use "this deck" when one of these unscored spells drives the requirement.
- Archidekt harvests and URL imports omit tokens, emblems, and art-series cards from category statistics on every board. Imported deck lists still include those cards.
- **Category fact maintenance:** The CLI can generate non-deck card lists and purge eligible stored facts from SQLite or Postgres. Apply requires a reviewed dry-run report. In Admin → Harvest, use **Source timestamp backfill** to fill missing harvest timestamps. Restart the action after an interruption to fill remaining timestamps. See the [purge runbook](ops/non-deck-card-fact-purge.md).
- **Studio published artifacts:** The selected artifact's details stay visible while scrolling the list on wide screens and scroll into view when needed on narrow screens.
- **Studio distill failures:** A clip that quotes more than 25 words is now dropped instead of failing the whole video. If fewer than three clips are left, distill retries once and then fails with a stated reason. Failed videos show a red **Failed** badge in the pending-distill list instead of **Harvested**. The failure message, or the classifier's reason for filtering a video, is saved and shown under the video title.
- **Studio Harvest:** Skip or block videos from the pending-distill list, see how many videos are selected to distill, and keep Harvest rows, selections, and results when navigating within Studio.
- **Studio Harvest refresh:** After a harvest or distill job finishes, returning to Harvest also refreshes the browsed videos' skip and block badges. Un-skipping or unblocking a video on any Studio page refreshes Harvest's lists the next time it opens.
- **Studio Harvest skip/block:** Skipping or blocking a video on Harvest now also refreshes Harvest's lists the next time it opens, so a skip made while badges were refreshing is not lost. Badge lookups after a browse or a finished job now run up to four at a time instead of one by one.
- **Studio Harvest skip race:** Skipping or un-skipping a video while Harvest is still refreshing its badges on open no longer gets undone when that refresh finishes.
- **Deck Modules downloads:** Download compiled text is disabled, with the reason shown, when the compiled configuration has structural problems such as a card count other than 100. Copy compiled text remains available. Legality-only findings, such as a banned card, do not block Download.
- **Mana Base:** The "Biggest fix" headline no longer names a cheap spell as demanding when the analysis classified every late-casting card as a structural miss.
- **Mana Base:** Structural turn-1 misses no longer select the weakest color on their own. Under-supported card counts now show surviving demanding cards separately from structural misses in the analysis summary and color details.
- **CLI card discovery:** `discover --role <key>` with `--commander <name>` (up to two) or `--deck <input>` returns ranked Commander-legal cards within the deck's color identity, with role and category evidence. Narrow results with `--min-mana-value`, `--max-mana-value`, `--type`, `--oracle-text`, `--exclude` and `--play-experience`, and cap them with `--limit` (1-50, default 10). Warnings note when no harvested category evidence exists for the commander or when the search stopped before scanning every match.
- **Scryfall tagger lookups:** Every tagger page and GraphQL request is now paced through the shared Scryfall throttle. A rate-limited (HTTP 429) tagger request is retried only by its own resilience policy instead of also by the throttle, so retries no longer stack.
- **Deploy startup:** PostgreSQL startup migrations retry lock timeouts and deadlocks for about a minute, giving a running harvest time to release the table lock. Creating a missing required index also waits and retries when a harvest holds the table. Startup skips index creation for indexes that already exist, avoiding those table locks. If the retry budget expires, startup fails. Retries are logged.

### 2026.12.9 — Deck Modules legality hardening and agent CLI tools (2026-12-10)

- **Deck Modules lookup limits:** Compile and Download requests now have a per-client lookup quota. Excess requests receive HTTP 429 with a Retry-After header and a readable JSON message. Cross-origin requests are rejected without using the quota. IPv6 addresses in the same /64 share a quota, and IPv4-mapped IPv6 addresses count as IPv4.
- **Scryfall availability:** When a card lookup runs out of time after starting upstream work, Deck Modules temporarily backs off further lookups. Time spent waiting for the shared lookup gate does not trigger that back-off, and ordinary request errors no longer count as upstream outages.
- **Legality report:** Findings and notices appear in separate groups with distinct status rails. An all-clear panel appears only when legality has been verified without findings or notices. Long lists of cards that could not be verified have a keyboard-accessible expandable section for the remaining cards. Screen readers announce finding and notice counts, and recompiling shows progress without hiding the current report.
- **Legality in downloads and copies:** Downloaded and copied compiled lists include applicable legality findings and notices, including cards that could not be verified, or indicate whether the configuration was verified legal or legality was not checked. Downloads check legality again before generating the file.
- **Feedback form:** Cross-origin submissions are rejected without using the sender’s submission quota.
- **Agent CLI:** Run `dotnet run --project DeckFlow.CLI -- tool <name> [options]` to call DeckFlow services from an agent. Each tool run emits one JSON envelope on stdout with schema version, tool name, success status, knowledge source, enabled feature flags, structured data, optional prompt packet, warnings and error details. Choose `--knowledge-source prod|local` and supply a local data directory via `--data-dir` or `MTG_DATA_DIR`; use `--pretty` for indented JSON. Runner exit codes are 0 for success, 3 for unavailable category knowledge or a missing `DECKFLOW_AGENT_API_KEY` or invalid `DECKFLOW_AGENT_API_URL` in prod mode, and 4 for input, execution or serialization failures. Command usage errors leave stdout empty and go to stderr.
- **CLI Cut Lab:** `cutlab --deck <input>` returns card role assignments, floors and initial cut proposals. Supply `--primary-plan`, `--secondary-plan`, `--bracket` or `--play-experience` to guide analysis, and `--include-sideboard` or `--include-maybeboard` to expand the cut pool.
- **CLI deck sync:** `diff --moxfield <input> --archidekt <input>` returns deck differences and import text, with `--direction`, `--mode` and `--category-sync-mode` options.
- **CLI mana-base mode:** `tool manabase --deck <input>` reports the actual mode in `data.effectiveMode`. If `--mode focused` is requested but Focused is disabled, Casual runs instead and the envelope includes a warning.
- **CLI prompt packets:** `compare` builds a deck-comparison prompt from `--deck-a`, `--deck-b`, `--bracket-a` and `--bracket-b`; `analysis` builds an analysis prompt from `--deck`, `--bracket` and `--question`; `primer` builds a primer prompt from `--deck` and `--bracket`. For an Unlimited cEDH primer, pass `--cedh-intent` with tier 5. All three accept `--ai-platform chatgpt|claude`.
- **CLI category tools:** `commander-categories --commander <name>` returns commander category knowledge; `category-suggest --card <name>` suggests categories with `--mode cached|reference|tagger|all`. Reference mode requires `--reference-deck <input>`.
- **CLI production preflight:** Tools that do not need category knowledge (`compare` and `diff`) skip the production knowledge preflight but still return exit 3 in prod mode if `DECKFLOW_AGENT_API_KEY` is missing or `DECKFLOW_AGENT_API_URL` is invalid.

### 2026.12.8 — Cut Lab, Mana Base and Deck Comparison fixes (2026-12-09)

- **Unmarked commander:** A pool of up to 150 cards with no Commander section now goes to the commander picker instead of being rejected as over 150 cards.
- **Oversized pools:** The rejection message suggests deselecting the sideboard or considering list only when doing so would bring the pool within 150 cards.
- **Moxfield URL import errors:** Import failures now show inline under the URL field instead of in a browser alert.
- **DeckFlow Bridge 0.1.4:** When a DeckFlow origin is not allowed, the error offers a button that opens the extension's Options page, plus toolbar steps for older extension versions. Reload the extension from your browser's extensions page after updating.
- **CLI Moxfield export:** `export-moxfield` now writes the commander section so the file round-trips through Cut Lab's paste import.
- **Cut Lab — guided cuts:** Complete combo pieces otherwise eligible for Round 1 move to Round 3. With checked themes, off-theme non-infrastructure tutors, protection, targeted and mass interaction, and draw move to Round 3; floor-held interaction ranks after other Round 3 cards, with complete combo pieces last.
- **Cut Lab — theme evidence and staples:** Theme fit uses card type and rules text as well as EDHREC lists, including historic, legends, artifacts, food, clues, treasure and tokens. Commander text can imply historic, food, clues and treasure themes. Checked EDHREC themes with fewer than 20 decks trigger structural cuts and a thin-data note. Partner decks use staples from every commander. Enable `analysis.cut-lab.oracle-tag-roles` to supplement card roles with the bundled Oracle Tag index.
- **Cut Lab — Ramp:** Food, Clue/investigate and other noncreature artifact-token makers gain Ramp when the pool contains a matching token-to-mana enabler; existing Ramp classifications remain. Creature-only mana grants and token-creation trigger conditions do not establish token ramp.
- **Cut Lab — Win conditions:** Each piece of a complete qualifying Commander Spellbook combo counts as a Win condition, rather than treating all combos as finishers.
- **Cut Lab — interaction:** Counterspells count as targeted removal in every play experience.
- **Cut Lab — proposal metrics:** Screw mirrors Keepable and is no longer counted as a separate moved deck number. Expensive cards have less influence on mulligan numbers, and broader literal draw recognition can increase draw/engines counts.
- **Mana Base — keepable hands:** Four- and five-land keeps phase in gradually between average mana values 2.75 and 3.25 instead of jumping at 3.0. Cards costing 7+ count as 7 for mulligan purposes.
- **Mana Base — draw band:** Counts literal card draw (including that-many/additional wording), Clue/investigate, connive and own-library impulse draw, including abilities on commanders and lands.
- **Mana Base — land target:** More two-mana draw cards, such as Sylvan Library, can earn land-target credit.
- **Mana Base — biggest fix:** When demanding cards are the issue, the headline names the worst demanding card.
- **Deck Comparison — Deck Stats:** A side-by-side table shows counts and mana curve with Deck A as baseline and Δ (B − A), plus a Mana Base tool link where available. The text summary and prompts remain unchanged.
- **Deck Comparison — commander matching:** Partner order no longer matters; both decks must have the same commander set. A partner deck versus a single-commander deck is rejected.
- **Import — refused pools:** Cut Lab shows intake warnings even when an import is refused.
- **Import — excluded boards:** Under-101 refusals name excluded sideboard/considering cards; when Moxfield blocks selected boards, a warning explains the block and suggests pasting export text or using DeckFlow Bridge.
- **Import — color identity:** Cut Lab warns about off-identity cards without blocking intake.
- **Import — export validation:** Unknown identity for any commander makes the color-identity check unverifiable instead of flagging cards as illegal.
- **Import — reliability:** Moxfield API requests use named Polly resilience pipelines.
- **Studio — publish root:** Publish refuses to run when `DECKFLOW_KB_ROOT` resolves to Studio's own data directory, and names the folder so you can point it at a separate one and restart Studio.

### 2026.12.7 — Seed-free Studio publish and CLI agent API (2026-12-09)

- **Studio publish:** Publish no longer writes the content-index seed file (`index-seed.json`). It copies approved content bodies into the private root and records the export stamp only after the copy succeeds. This replaces the 2026.12.5 behavior, which also required a successful seed export.
- **Studio startup:** Studio no longer backfills seed ownership at startup. On first start, existing local databases drop the unused `seed_managed` column; no content rows are changed.
- **CLI:** The `content-index-export` command is removed.
- **Agent API:** The site serves read-only category knowledge at `/api/category-knowledge` to callers presenting the agent API key (`DECKFLOW_AGENT_API_KEY`). Requests without a valid key, or with the wrong HTTP method, get 404.
- **CLI remote knowledge:** With `DECKFLOW_AGENT_API_URL` and `DECKFLOW_AGENT_API_KEY` set, CLI tools read production category knowledge over that API instead of a database connection. These runs never write to the site, and after one API failure every later read in the run fails too.
- **CLI manabase:** The manabase command runs the same analysis pipeline as the Manabase page, including the community baseline block. `--bracket <2-5>` overrides the bracket.
- **Commander categories:** Commander category lookups load their rows once instead of twice.

### 2026.12.6 — Cut Lab lock controls (2026-12-08)

- **Lock controls:** Lock changes affecting the proposal or Kept and Deferred lists refresh them from the server. While that refresh or any decision, Re-run all rounds, what-if, adjustment, plan, or role-override request is pending, lock controls and Delete package are disabled; other Cut Lab requests cannot start while a lock refresh is pending. If the refresh fails, the lock change is undone and "Couldn't apply lock — try again." appears next to the control you used. This replaces the 2026.12.3 behavior where the local lock was retained after a refresh failure, and the 2026.12.4 behavior where lock changes during a pending request were accepted and then reverted.

### 2026.12.5 — Local-only Knowledge Base and creator tools (2026-12-08)

- **Local-only corpus:** The public site no longer serves the content knowledge base or creator admin pages. Creator Style, Creator Profile and YouTube Export now run in Studio.
- **Studio:** Production sync and coverage pages are removed. The Creators page (`/creators`) supports local Suppress and Unsuppress actions; Harvest and Review honor them without purging content. Unsuppress removes only the creator’s own entry, and entries belonging to another creator are identified separately. Harvest matches current Creators display names.
- **Private-root publish:** Home no longer shows a production connection indicator. Home and Review report Never published, Published-hidden, Published and Local-newer. Publish records the export stamp only after successful seed export and artifact copy; if recording fails, the exported files remain and Studio warns the operator. Export never deletes files in the private root.

### 2026.12.4 — Cut Lab lock and lookup fixes (2026-12-08)

- **Locks during pending requests:** A lock change made while a what-if, adjustment, plan, or role-override request is still pending is ignored, and lock checkboxes return to their saved state. Previously the change could be silently lost when the request finished. Deleting a package is also ignored until the request completes.
- **Card-name lookups:** Card text, combo badges, and soft-keep round labels no longer read built-in JavaScript object properties when a card name matches one, so those labels and badges stay correct.

### 2026.12.3 — Cut Lab kept and deferred lists (2026-12-07)

- **Kept and Deferred lists:** Reject keeps a card permanently in the session's deck unless you undo or explicitly reconsider the decision. Defer sets a card aside for later review. The lists show unlocked cards whose latest decision is Reject or Defer, with Undo to remove that decision and Lock to protect the card.
- **Proposal locking:** Locking the current proposal moves to the next eligible card without recording a decision.
- **Lock refresh:** Lock changes affecting the proposal or decision lists refresh them from the server. If refresh fails, the local lock is retained, the lists are rebuilt locally, and an error explains the failure so you can retry the lock change. Lock controls are disabled while a decision or Re-run all rounds request is pending.
- **Import guidance:** Paste instructions now appear in the import form.

### 2026.12.2 — Cut Lab navigation and workflow (2026-12-07)

- **Step navigation:** Cut Lab opens on Review pool after import. The five steps are Review pool, Plan and lock, Cut, Check goals, and Export. Sticky tabs show your progress and remaining cuts, with section links on wider screens and a Sections dialog on smaller screens. Collapsible sections remember their state, and Back to top returns you to the page heading.
- **Cut workflow:** The current proposal and decision controls stay within reach while you review evidence. Lands right now shows the current land count and target, with shortcuts to the role floors, structural findings, constraints, and quantity tuning. Re-run all rounds to reconsider earlier decisions without losing accepted cuts.
- **Plan and goals:** Plan profile and Lock your pool open one at a time; strategy and theme changes apply in place, and more commander themes can be expanded on demand. Check goals includes scenarios and what-if swaps, with a shortcut from accepted cuts. Recalculating goals returns you to the goals table.
- **Portable sessions:** Download session is available just below the step tabs, as well as in Scenarios, with filenames based on the deck name when available, so you can save your work at any stage and resume on another device.
- **Land handling:** Modal double-faced cards with land back faces are now excluded from the nonland mana curve, matching how they already count toward your land total and the Lands role. Transforming cards with land back faces are not counted as lands solely because of that back face.
- **Moxfield full-list exports:** Commanders stay in a separate Commander section from the main Deck section, and board names are handled consistently regardless of capitalization.

### 2026.12.1 — Deck Modules legality checking (2026-12-06)

- **Compile checks:** Scryfall card data identifies cards that are banned or not legal in Commander, cards exceeding their copy limits, and cards outside the command zone's combined color identity.
- **Unverifiable cards:** Names are listed separately, with up to ten inline and the rest in a collapsed list. Unverifiable cards are never treated as legality findings.
- **Verified status:** The verified line means only that all three checks passed for every card.
- **Lookup outages:** Compile still returns when Scryfall lookup fails. Download, Copy and Export remain available.
- **Lookup switch:** Set `DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP` to `false` to disable card lookup, which is enabled by default.
- **Compile behavior:** Compile now looks cards up through Scryfall, superseding earlier entries describing compile as offline.

### 2026.12.1 — Deck Modules fixes (2026-12-03)

- **Swap pool:** Imports keep sideboard and maybeboard cards in Unassigned. Origin badges show which board each card came from.
- **Import progress:** The Import deck button is disabled while an import is in progress and is available again when the request ends.
- **Import summary and chip totals:** The import summary shows card counts and setup guidance. Each alternative chip shows its total out of 100 and how far under or over it is.
- **Move label contrast:** Desktop Move and Return labels use the theme’s high-contrast text color.
- **Feedback placement:** Messages appear beside the controls that triggered them. The Moxfield fallback notice stays visible in the import area.
- **Guards and confirmations:** Moves into an alternative require an active alternative. Restart and re-import ask for confirmation before discarding a draft with changes.
- **Missing commander warning:** Imports without a commander show a warning so you can correct the deck list and import again.
- **Alternatives:** The profile control refreshes after Add. Chips select alternatives, and dedicated controls let you edit details or remove an alternative. The controls also report duplicate alternatives and when you reach the limit.
- **Phone Move bar and select-all:** Each panel has a select-all checkbox for the filtered cards. Move bars stay pinned on phones so bulk moves remain within reach.
- **Compile report note:** The compile report uses one fixed sentence for the unverified card-facts note in place of the card list.

### 2026.12.1 — Harvest error handling (2026-12-01)

- **Harvest errors:** When an Archidekt deck returns "not found" and DeckFlow hits an unexpected error while retiring it, the harvest now skips that deck as a fetch failure and tries it again on a later run. Before, it marked the deck as permanently not found.

### 2026.12.1 — Recursion counts (2026-11-30)

- **Recursion counts:** Cut Lab's Recursion role, deck stats and the interaction audit now count cards that choose graveyard cards first and return them later (Victimize, Meren of Clan Nel Toth, Colossal Grave-Reaver), and cards that return themselves together with another card (Slimefoot and Squee).
- **Bounce spells:** A bounce spell that mentions your graveyard only in an "unless" condition or a "where X is" count no longer counts as recursion.

### 2026.12.1 — DeckFlow Bridge 0.1.3 (2026-11-30)

- DeckFlow Bridge now allows local DeckFlow instances at `localhost` and `127.0.0.1` on any port by default. Reload the extension from your browser's extensions page after updating. If you saved a custom allow list, the extension continues to use it.

### 2026.12.1 — Cut Lab EDHREC theme pages (2026-11-30)

- **Missing theme pages:** When EDHREC has no page for a commander's theme, Cut Lab now remembers that for a few minutes instead of asking EDHREC again on every run. A failed EDHREC request is still retried next time.

### 2026.11.2 — Cut Lab and deck stats tutors (2026-11-25)

- **Land tutors:** Fetch lands such as Polluted Delta and Krosan Verge no longer count as tutors in Cut Lab or deck stats. Deck stats now count Urza's Saga, Inventors' Fair and Tolaria West as tutors, matching Cut Lab. All of them still count as lands.
- **Double-faced tutors:** A card counts as a tutor when either face tutors, for example Kellan, the Fae-Blooded // Birthright Boon.
- **Tutor text:** Islandcycling cards such as Lórien Revealed, and cards that "search your library and/or graveyard" such as Finale of Devastation, now count as tutors.
- **Spell-front MDFCs:** In deck stats, a spell-front modal double-faced card such as Fell the Profane // Fell Mire still counts as a land. Its front face now also adds the spell counts it earns, such as interaction or draw.
- **Board wipes:** Cards that "destroy all nonland permanents" now count as board wipes.

### 2026.11.2 — Harvest refetch convergence (2026-11-25)

- "Deck not found" decks are archived instead of returning as refetch candidates.
- A "Deck not found" deck whose archive step fails is still marked not found and is not requeued by Refetch.
- A deck retention pruned earlier that hits the same failure is also marked not found, not retention, so Refetch does not requeue it.
- Preview shows queued for refetch.
- Retention-archived decks keep their retention reason when a fetch fails.
- A request the browser abandons, such as reloading Admin/Harvest while its status call is in flight, is logged as 499 instead of a 500 error.

### Unreleased — Archidekt paste fixes (2026-11-23)

- **`1x` quantities:** Pasted Archidekt lists that write quantities as `1x Card Name` now parse. Previously Convert rejected them, and other tools that accept a pasted list (and Card Lookup) silently kept `1x` as part of the card name.
- **`Main:` header:** A `Main:` section header in a pasted deck list is now read as the mainboard, instead of being treated as a card.
- **Category tags:** Pasted Archidekt lines such as `1x Sol Ring (cmr) 123 [Ramp]` now keep the clean card name, set code, foil finish, and `[Commander]` placement when a tool detects the paste format itself, or when Archidekt is chosen as the source. Choosing Moxfield as the source still keeps the tag in the card name. Trailing Archidekt tags like `^Have,#37d67a^` are ignored.
- **Convert errors:** When a pasted list can't be parsed, the Convert page shows the parse error instead of a generic error page.

### Unreleased — Admin Harvest processing stats

- The **Decks processed in last 30 days** metric now uses the latest processing time. Decks queued earlier count once processed within the window. Skipped decks, decks waiting to be processed again, and decks without a recorded processing time are excluded.

### Unreleased — Cut Lab roles (2026-11-13)

- **New role groups:** Recursion, Stax, and Enablers help explain each card's job. All three have no role floor and are excluded from minimum checks.
- **Lifegain enablers:** Enablers appears only for commanders that reward you for gaining life, including conditional rewards. Lifegain is the only supported family; the group and Add a role option are hidden otherwise, and saved Enablers edits have no effect in those decks.
- **Stax findings:** Stax cards now appear in their role group; stax tags no longer produce stranded-subtheme findings.
- **Deck analysis:** The "Stax or taxation" bucket now also lists non-catalog stax cards detected from their continuing restrictions or taxes.

### Unreleased — Commander Spellbook double-faced card names (2026-11-16)

- **Front-face names:** Cards entered by their front-face name only (for example, `Valki, God of Lies`) are now looked up under their full name too, so their combos are no longer silently missing.
- **Combo lookup:** Meta Gap, deck comparison and every other combo lookup now send double-faced, split and adventure cards to Commander Spellbook under their full `A // B` name, so combos that need one of those cards are no longer silently missing. Prompt decklists keep their front-face display.
- **Near-combos:** a card you own under its front-face or `A / B` spelling is no longer reported as the missing piece of a near-combo.
- **Lookup performance:** Commander Spellbook lookups reuse each card's resolved name for 30 minutes, so decks that differ by a few cards do not re-resolve the rest.

### DeckFlow Bridge 0.1.2 — Moxfield v3 imports (2026-11-16)

- **Moxfield imports:** DeckFlow Bridge now imports Moxfield v3 deck payloads, preserving card printings, author tags, and supported deck zones.

### 2026.11.1 — Cut Lab discoverability (2026-11-10)

- **Step order:** Process, Plan, Decide, Goals, Export is the new order, with Lock your pool and Packages at the end of Plan.
- **Lock your pool:** Decide shows a callout with a Lock your pool link while no non-commander card is locked.
- **What-if swaps:** accepted cuts in Decide get What if I swap this?, which opens What-if in Goals with the card preselected.
- **Manage packages:** the Constraints packages count gets a Manage packages link that switches to Plan and opens Packages inside Lock your pool.
- **Role locks:** Role floors gains Lock all / Unlock all, synced with the How your pool competes role controls, and lock wording is unified.
- **Double-faced names:** card names display with ' / '; identity stays ' // '.
- **Mobile fixes:** filtered pool rows stay hidden, and the Re-run rounds 1 & 2 button fits its card at 390px.

### Unreleased — Cut Lab role editing in the card window (2026-10-28)

- **Roles:** a card's roles are edited from its card window; the separate role editor and Edit roles links are gone.
- **Categories:** the By category view and category editing are removed; imported categories still export as imported.
- **Fewer Scryfall lookups:** re-caching a pool no longer forgets cards already known to be missing, so they are not looked up again.
- **Interaction audit:** the deck-analysis "Stax or taxation" bucket now also lists cards with continuing restriction or tax wording, not only named staples.

### Unreleased — Deck Tendencies profile crawls (2026-10-27)

- **The fix:** Moxfield profiles now crawl Moxfield instead of being looked up on Archidekt.
- **The bounds:** listing and imports share one 500 ms spacing gate; listing stops at 10 pages of 50 decks; a failed, oversized, malformed or unexpectedly shaped page, or a deck fetch Moxfield blocks, keeps the cached decks and the previous crawl time.
- **Unsupported platform values:** skip the crawl with a logged warning.
- **Main-deck size:** Moxfield decks are measured on their commander and mainboard cards only, so maybeboard and sideboard cards no longer push a 100-card deck past the 105-card limit, and a deck the listing already reports above 105 main-deck cards is skipped without being fetched.
- **Main-deck imports, cached decks, and Deck Tendencies exemplars:** Archidekt imports now measure, hash, and cache only commander and mainboard cards, so maybeboard and sideboard changes do not discard valid decks or replace unchanged cached rows; imported main decks above 105 cards are skipped. Already-cached Archidekt and Moxfield decks are also measured on commander and mainboard cards without a refresh or a stored-row rewrite. Deck Tendencies exemplars are ranked by main-deck size and list only commander and mainboard cards, so maybeboard and sideboard cards no longer reach the prompt.

### Unreleased — Legal-Commander harvest and per-commander retention

- **Maintenance feedback:** the Admin/Harvest card shows live progress and stop, refusal, and disk-probe retry feedback; persisted runs appear as Interrupted after a restart, and Stop finishes the current batch.
- **Marker backfill:** Admin/Harvest prepares legacy stored-live markers in confirmed, disk-gated 500-deck batches before maintenance counts and operations become available; stopped runs resume from the saved cursor.
- **Legal-Commander harvest:** bulk, update, and admin URL harvests keep only legal Commander decks, record skip reasons, and use Commander-only discovery filters.
- **Per-commander retention:** each completed harvest retains the newest decks per commander up to the configured cap. A pruned deck returns only after its commander or main deck changes; sideboard or maybeboard edits leave it pruned.
- **Retention maintenance:** Admin/Harvest previews the rollout counts and enforces Purge, Drain, then Refetch, with confirmations, stoppable paced batches, and a free-disk floor.
- **Operator notes:** boot-time compaction removes the per-deck surrogate keys before maintenance. Review the `HarvestRetention__` settings and follow `docs/ops/harvest-retention-rollout.md`. The Postgres disk probe requires `RENDER_API_KEY` and `RENDER_POSTGRES_ID` to be set on the Web service in the Render dashboard.

### Unreleased — cEDH Meta Gap results readability (2026-10-15)

- **Aligned readable results:** this page now uses one 1360px-wide shell on large screens, keeping header, steps, results, and footer aligned while retaining the bounded stat-label column. Section jump links and a visible Deck vs. field heading make long reports easier to scan.
- **Grouped recommended edits:** Recommended Edits is split into Add & cut swaps, Recommended cuts, Add staple, and Potential cut groups. Evidence groups are open disclosure sections with counts; cards show rank, metadata, and rationale clearly, remain readable on phones, and print in one column.

### 2026.10.3 — Creator suppression consolidation (2026-10-14)

- Creator suppression is consolidated into one filter and now covers lookalike Unicode spellings more widely; admin suppress/purge behaviour is unchanged.
- Suppressing a creator whose alias differs from its slug only by letter case no longer breaks later suppression writes.

### 2026.10.2 — Admin harvest redesign (2026-10-11)

- **Admin Harvest:** the page now separates operational health, run history, and imports into an Overview tab, with a lazily loaded Commanders tab for searching, sorting, drilling into, and exporting commander category data.
- **Harvest updates and scheduling:** known decks refresh from Archidekt listings only when they changed; operators can run Bulk or Update jobs, schedule each kind independently, pause schedules, and control the Archidekt throttle. Run state, schedules, and the run log are live on each page load; only deck-count totals are cached.
- **Admin findability and visual polish:** Admin Tools and Flags have clearer search and filtering, and the admin surface has a consistent visual redesign across its cards, tables, controls, and responsive layouts.
- **Operator note:** boot schema creates partial index `ix_deck_queue_refresh_pending` on `deck_queue` with plain `CREATE INDEX`; this can briefly take a write lock during startup.
- **Commander-category norms in analysis prompts:** `analysis.commander-category-norms` is OFF by default and, when enabled, adds harvested category norms to all three analysis prompts. The block needs at least 10 decks, reports LOW/MEDIUM/HIGH confidence tiers, times out after 2.5 seconds, and remains byte-identical when the flag is off.

### 2026.10.1 — Cut Lab deck archetypes and commander staples (2026-10-06)

- **Deck archetypes:** Cut Lab now includes a Step 3 deck archetype picker that suggests an archetype with a reason, applies its preset strategies and default goal turns, and re-runs the round queue; the user's choice wins, while selecting None keeps the previous behavior.
- **Commander staples:** Commander-specific staples from bundled EDHREC data now join lands and ramp in the Mana base & staples infrastructure round, so they are proposed only after the other first-pass rounds. Commander staple data is provided by EDHREC.

### Unreleased — Private Content KB corpus transition (2026-09-25)

- Content KB artifacts now resolve from a private root for Studio (`DECKFLOW_KB_ROOT`, with `ContentKb:PrivateRoot` fallback); Web local development can use `ContentKb__ContentBase` pointed at the private artifacts directory.
- The public Content KB flag remains OFF. Before a deploy removes the image copy, operators must bulk-backfill `/data/content-kb/` and use Studio's read-only Data Coverage audit to confirm zero missing and zero mismatched visible, approved rows.

### 2026.09.10 — Creator Content Compliance (2026-09-24)

Prepares the Content Knowledge Base for public launch. The pages stay dark: `tool.knowledge-base.enabled` is still OFF in production and is turned on separately from this release.
- **Creator notice:** every Content KB index and detail page opens with a notice saying the summaries are independent and AI-assisted, and that the creators named did not write, review, or endorse them.
- **Removal requests:** a **Request removal** link in the notice opens `/feedback` with a new Creator removal type and the page path already filled in. The Help page commits to acting on requests within **7 days**. Admin feedback views show the type's display name.
- **Quote cap:** quoted text in each clip excerpt is limited to **25 words**. Distillation prompts ask for the cap, distilled clips over it are rejected, and existing clips over the cap were shortened or paraphrased.
- **Creator suppression:** `/Admin/ContentKb` adds **Suppress**, which hides a creator's pages, style profile, and prompt material by display name and folder slug. It also adds **Purge**, which deletes the creator from all seven content stores after you type the exact canonical slug, and then lists the artifact folders to delete by hand.
- **Suppression everywhere:** public reads, seed loaders, CLI and Studio harvest, review, publish, DirectPush, export, copy, distill, and the creator-style consumers all skip suppressed creators. Studio pulls production's suppression list before Harvest, Publish, and DirectPush, and blocks the run if production can't be read.
- **Fail-closed flag seed:** `tool.knowledge-base.enabled` now seeds OFF in SQLite and Postgres, and existing flag rows are left alone. The Deck Analysis Knowledge Base note shows only while the flag is on, so it never links to a disabled page.
- **Content fix:** 39 creator summaries that had garbled punctuation (for example `ΓÇö` in place of `—`) have been repaired, and a new test fails the build if that damage returns. It was left over from a distill encoding bug that was fixed in July.

### 2026.09.9 — Harvest Backlog Backpressure Hotfix (2026-09-24)

Stops a failing harvest from growing the deck queue, after the 2026-09-18 to 09-23 PostgreSQL failures added roughly 300k decks and brought the queue to about 710k waiting:
- **Discovery backpressure:** when more than 5,000 decks are waiting in the queue, a harvest run fetches only the first page of recent Archidekt decks and skips deeper discovery, leaving the crawl cursor where it was. Deep discovery resumes once the backlog is at or below the threshold.
- **Failure breaker:** a run now aborts after 3 consecutive unexpected per-deck failures instead of marking every deck skipped and recording success. The count resets only after a deck is processed successfully, so expected skips (deleted or private decks, upstream errors) in between no longer hide a systemic failure. Database errors abort the run immediately, as they did before this cycle.
- **Scheduler backoff:** after failed bulk runs, the next scheduled run waits 15 minutes, doubling per consecutive failure and capped at the schedule interval, instead of retrying every tick. A successful run clears the backoff.
- **Schedule state:** the scheduler reads the failure streak and last success in one query, and single-URL import failures no longer count toward the streak.
- **Deploy startup:** the startup database check now runs `SELECT 1` against the feedback and category-knowledge databases instead of counting the deck queue, so a slow count on the large queue can no longer time out and fail a deploy.
- **Tests:** new unit tests cover the backpressure gate, the breaker and its reset, and the scheduler backoff; a new PostgreSQL integration test covers the queue probe.
- **Scope:** no schema, data, or feature-flag changes. The existing backlog is not cleared by this release; it drains through normal runs.

### 2026.09.8 — Admin Harvest Load-Time Hotfix (2026-09-23)

Fixes `/Admin/Harvest` taking 4–19 seconds to load, sometimes timing out:
- **Overview stats:** the page now shows the last computed harvest stats immediately and refreshes them in the background, one refresh at a time, instead of waiting on the deck-queue counts on nearly every visit. Only the first load after a restart waits for a build.
- **Refresh safety:** a browser giving up no longer cancels the stats refresh, and a failed refresh keeps the last good stats. A harvest-run state change marks the stats stale instead of discarding them.
- **30-day deck count:** on PostgreSQL the query compares `inserted_utc` as text, so the existing `(processed, inserted_utc)` index is used instead of scanning every processed deck.
- **Tests:** new unit tests cover the stale-while-refresh cache, and a new PostgreSQL integration test covers both stored timestamp formats.
- **Scope:** no schema, data, or feature-flag changes.

### 2026.09.7 — Harvest PostgreSQL Hotfix (2026-09-23)

Fixes scheduled harvest runs failing on PostgreSQL since 2026-09-18:
- **Harvest runs:** marking a deck processed no longer fails with `42601: syntax error at or near "$1"` when refreshing the processed-commander summary; every harvest run on the live database had been failing at that step.
- **Card category lookup:** the batch category lookup by card name had the same PostgreSQL defect and is fixed the same way.
- **Cause:** Dapper binds a list parameter as a single array on PostgreSQL rather than expanding `IN @list`, so those queries now use `= ANY(@list)` on PostgreSQL and keep `IN` on SQLite.
- **Tests:** new PostgreSQL integration tests cover both paths.
- **Scope:** no schema, data, or feature-flag changes.

### 2026.09.6 — Admin Harvest Overview & Tab Split (2026-09-22)

Admin-only redesign of the `/Admin/Harvest` page (Cycle 23, Phase 1 of 6):
- **Tab split:** Overview and Commanders now separate tabs; the commander grid loads only on first activation instead of on every page load.
- **Health strip:** processed-deck count, provider-agnostic database size, and cached distinct-commander count.
- **Backlog signal:** a visually flagged badge when the queue exceeds the configured floor or grows across consecutive runs, plus a zero-discovery streak indicator.
- **Run log:** the run table always shows all columns including a truncatable, in-place-expandable error column, replacing two silently-swapping table variants.
- **Single URL import:** moved behind a collapsed panel on Overview.
- **Scope:** admin-only (HTTP basic auth), no public route or feature flag involved.

### 2026.09.5 — Mobile UI Redesign (2026-09-20)

Every tool page now has paired desktop and mobile layouts:
- **Tool directory:** Home, Help, and Feedback received redesigned desktop and mobile treatments.
- **Deck workflows:** Card Lookup, Convert Deck, Deck Sync, and Primer received responsive workspace layouts.
- **Analysis tools:** Manabase, Cut Lab, Bracket, cEDH Meta Gap, and Deck Analysis received responsive redesigns; Deck Analysis adds a step progress rail on narrow screens.
- **Responsive policy:** workspace desktop layout starts at **1024px**; shared mobile chrome applies through **900px**, with **≤600px** small-phone tuning and page-local breakpoints retained where content requires them.
- **Touch and overflow:** interactive targets are at least **44px**, and 12 key routes fit at **320px** without horizontal scrolling.
- **Interaction details:** focus returns after the intake panel collapses, and motion honors `prefers-reduced-motion`.
- **Accessibility:** decorative chevrons are hidden from assistive technology.
- **Scope:** no feature flags or data changes.

### 2026.09.4 — Real Seeded Creator Style Profile (2026-09-13)

`/Admin/CreatorStyle` renders a real critique for the first time, replacing the empty-seed-store
state shipped in 2026.09.3:
- **Operator run:** a five-step local pipeline — crawl a creator's decks at `/Admin/CreatorProfile`,
  `creator-style-import-stated` to load the ten hand-authored stated rules, `fuse-profile` to join
  them against the measured profile and print a conflict ledger, `creator-style-index-export` to
  write the two seed files, then commit. Documented in `docs/content-knowledge-base.md`.
- **First real seeded profile:** the reference creator's 21-deck measured profile and 43-deck cache are
  now committed to `content-kb/seed/creator-style-profiles.json` and
  `content-kb/seed/creator-deck-cache.json`, replacing the three-byte `[]` placeholders shipped at
  Phase 112. Land count fuses to an **agree** verdict (measured ~36.3 vs. a stated 37-42 band).
- **Known limitation, accepted for this milestone:** the six category-based stated rules (ramp,
  removal, draw, counter, board-wipe, tutor) currently read `insufficient-measured` or `conflict`
  rather than a scored verdict, because the measured category metrics are keyed by a large granular
  tagger vocabulary that doesn't share exact names with the stated rules' small category set. A
  follow-up phase will add the category-aggregation layer needed to close this gap; land count and
  the philosophy-only metrics are unaffected and already resolve correctly.
- **2026-09-19 update:** the three creator-style seed files described above
  (`creator-deck-cache.json`, `creator-stated-rules.json`, `creator-style-profiles.json`) are no
  longer tracked in this public repo. Canonical copies are kept in a private location outside this
  repository; the seed loaders log and skip a missing file, and only ever upsert, so existing
  database rows are unaffected — a deploy simply no longer refreshes creator-style data until the
  next manual export/load. See `docs/content-knowledge-base.md`.

### 2026.09.3 — Personal Tools: Admin-Only Creator Style and Deck Tendencies (2026-09-09)

New admin-only tools, both reachable only through the existing `/Admin` BasicAuth branch (no public
route, no feature flag, no tool tile):
- **Creator Style (`/Admin/CreatorStyle`)**: an operator picks a seeded creator and pastes or links a
  deck; the tool builds a style critique against that creator's profile. With the profile seed store
  currently empty, the page still renders its full picker and deck-input form and shows an
  operator-facing "no profiles seeded" message where the critique would go — this is expected, not a
  bug, until a future phase populates real seed data.
- **Deck Tendencies (`/Admin/CreatorProfile`)**: an operator submits a creator's slug, platform
  username, and platform; DeckFlow crawls their public decks, measures a style profile, and renders a
  deck-tendencies report (per-deck rows, repeated non-commander and commander-board cards, and
  quantity-weighted category tendencies) on the same page. Re-submitting the same identity preserves
  the prior crawl timestamp; changing the username, platform, or setting force-refresh re-crawls.
- The `/Admin` landing page's Personal Tools section links both.

Retired: the `tool.creator-style.enabled` public feature flag, its `ToolRegistry` entry, its sitemap
and SEO-path entries, and its public help topic — these predate this milestone's 2026-07-19 legal
review, which turned public creator-crawl off as a feature. Nothing named above was ever reachable in
production; this release removes the dead plumbing and the dead tests that pinned it, rather than
carrying either forward.

### 2026.09.2 — Scryfall Batching, Proven-Equivalence Evidence, Protection Vocabulary (2026-09-07)

Card classification, affecting Mana Base and Deck Analysis:
- **Protection detection no longer depends on how a card happens to word the effect.** The card
  classifier previously matched only four specific oracle-text phrasings, and those four needles
  disagreed with each other on singular-vs-plural wording. The vocabulary is now derived from the
  card corpus rather than guessed, with matching verb agreement across every recognized effect —
  hexproof, indestructible, protection-from, phase-out, shroud, regeneration, and Ward. Because
  the same predicate feeds Mana Base's plan-presence read and the Deck Analysis interaction audit,
  both now recognize equipment-status protection (Swiftfoot Boots, Lightning Greaves, Whispersilk
  Cloak), shroud grants, regeneration, and Ward. On the nine reference decks this added 9 cards to
  Mana Base's interaction read and 10 to the interaction audit's protection bucket; no card was
  removed.

Cut Lab, still behind the `tool.cut-lab.enabled` flag:
- **Proven-equivalence evidence (dark behind `analysis.cut-lab.proven-equivalence`).** A new
  disclosure-only finding flags pairs of distinct cards whose full Oracle profile — text (with the
  card's own name redacted first), mana cost, type line, power/toughness, keywords, color identity,
  and layout — is identical, such as Llanowar Elves, Elvish Mystic, and Fyndhorn Elves. It never
  picks a preferred member and never feeds the cut engine's tally or proposal queue; it fails
  closed on multi-face cards, X-cost or alternative-cost wording, and any pair that would need to
  share an Oracle ID. Evaluated at precision 1.0 with zero false positives against a 25-case
  labeled corpus. Defaults OFF; enabled and disabled runs are byte-identical everywhere else.
- **The floor-feasibility warning renders now.** The commander-aware role-floors panel could
  compute a feasibility warning that never reached the page. It now renders, independently of the
  commander-floors flag.
- **The enabler-starved help note survives a re-render.** A combo-package note explaining that a
  combo line is missing its partner used to vanish after the next AJAX update instead of staying
  attached to the card.

Scryfall reliability and throughput (internal, no user-visible change):
- **One endpoint's traffic no longer waits behind another's.** The shared 500ms pacing floor used
  to serialize every Scryfall call process-wide. It is now gated per endpoint (collection lookup,
  search, named lookup, rulings, sets), so a search request no longer waits behind an unrelated
  collection fetch.
- **A miss-heavy import costs one request instead of one per miss.** The exact-name fallback that
  runs when a card isn't found by collection lookup now batches up to 60 misses into a single
  `cards/search` OR-query, with a per-name retry only for the rare card that comes back
  unattributed. Wired through Cut Lab, Deck Comparison, and Meta-Gap.

### 2026.09.1 — Deck Modules (Modular Deck Compiler)

New tool (behind `tool.deck-modules.enabled`, seeded OFF):
- **Deck Modules** (`/deck-modules`): import one baseline Commander deck, keep its legal command
  zone fixed, and manually assign the rest of the pool to a shared Core plus 2-4 named strategy
  alternatives with linked mana support. Selecting one alternative compiles it into a single
  100-card configuration with legality diagnostics (card facts are looked up through Scryfall;
  see 2026.12.1) and an exact IN/OUT/reset swap checklist.
- **Per-configuration analysis**: mana-base and interaction/signal deltas against the existing Mana
  Base and Bracket/Game Changer math, a two-up comparison table between compiled configurations, and
  a short-lived handoff link that opens the full Mana Base report already populated with the
  compiled decklist.
- Session-only by design: no saved project, share link, or collaboration surface anywhere in the
  stack.

### 2026.08.1 — UI & SEO Polish, Scryfall Cache Consolidation (2026-08-28)

Scryfall reliability (internal, dark behind `service.scryfall-collection-cache.enabled`):
- **One cache, one protocol.** The call sites that ask Scryfall's `cards/collection` endpoint for card data — deck-analysis packets, Mana Base, and the CLI's offline research tools — previously each built and cached the request differently. They now share one typed protocol and one cache, so a card resolved for one workflow warms the cache for the others instead of re-fetching.
- **Double-faced commanders get a correct color identity.** A commander named in its combined `A // B` form always missed Scryfall's single-face lookup and silently returned an empty color identity, dropping the color filter from generated set packets. All three affected call sites now submit the single face Scryfall expects.
- **The CLI honors the cache flag.** The offline research command-runners (`edhrec-role-grid`, `role-floor-research`) previously ignored the flag and always hit the network directly.
- **Cache activity is now observable at runtime**, via a periodic structured log line — groundwork for confirming the flag's effect in production without guessing.

Dependencies and security:
- **A known vulnerability in the deploy tooling is closed.** DeckFlow Studio's SSH library carried advisory GHSA-q939-rpr3-3284; it has been updated, and all seven projects now report no vulnerable packages, direct or transitive.
- **Twenty-one other packages moved to current versions**, including the logging, database, HTTP-resilience and Markdown libraries, plus the whole test toolchain. Nothing about how the site behaves changes: the Markdown renderer was checked page by page and every help topic renders byte-for-byte the same HTML as before, and the full test suite is unchanged at 4,925 passing.
- **The developer API documentation page works again.** `/swagger` had been returning a server error because the branded error page's route declared no HTTP method, which the documentation generator rejects. That page is only ever served in local development, so no deployed environment was affected. A test now fails the build if another route is added in the same shape.

Deck History:
- **A new version no longer looks like it replaced your history.** Deck History keeps no server-side state — your versions live only in the `.json` file you download. If you came back later and imported your deck without re-uploading that file, the page silently started a brand-new history at version 1 and reported it with the same success message as a genuine first save, so prior versions appeared to have been wiped. The page now says plainly, before you submit, that no history is loaded, and the result banner calls out when a fresh file was started instead of an existing one extended. Your deck fields still restore from the previous session; only the misleading silence about history is gone.

Link colors, affecting ten themes:
- **Plain links inside page text are readable again.** Eight of the twenty-five theme stylesheets never set a color for ordinary links, so those links fell back to the browser's built-in 1996 blue instead of the theme's own accent. On the dark themes that was close to invisible — the "Related tools" links on the set-upgrade page measured 1.5:1 against the Nyx panel, where 4.5:1 is the readable minimum. Every affected theme now colors links with its own accent, and all of them clear 4.5:1 against both the panel and the page background. Nyx and Jund needed hand-picked shades; Orzhov, whose accent is deliberately near-black, uses its guild gold so a link is still recognizable as a link. The seventeen themes that already styled their links are unchanged.
- **Two more themes' links now clear the readability bar.** Jeskai and Simic already colored their links, but both landed just under the 4.5:1 minimum against the page background — 4.30:1 and 4.34:1 — so they are each a shade darker now. An automated check added alongside this measures every selectable theme's link color against both its panel and its page background, and fails the build below 4.5:1, so a future theme cannot ship an unreadable link.

Site-wide UI fixes (batch A of the 2026-08-02 UI audit), affecting every page:
- **Branded 404 and 403 pages:** a mistyped URL or a flag-gated route now renders the DeckFlow error page with "Page not found" copy and a link back to the tool list, instead of the bare framework error page. `/api/*` responses are unchanged — they still return an empty body so JSON callers do not receive HTML.
- **Landing-page tiles show their real icons:** Deck History, Ask a Judge, and Category Suggestions were rendering a generic "?" glyph. The landing page also gains the `<h1>` it never had.
- **Workflow step tabs are usable on phones:** each step tab now carries its own accessible name (the visible label is hidden below 600px), and steps you have not reached yet stay keyboard-reachable instead of dropping out of arrow-key traversal.
- **Feedback form validates before submitting:** the required message, 10-character minimum, and email format are now checked in the browser rather than costing a server round trip.
- **Deck Primer "Start Over" works:** it previously cleared the carried deck without resetting the form or navigating. The primer also remembers its form state across reloads now.
- **Mobile touch targets:** copy, share, feedback, AI-selector, and step-tab controls are all at least 44px, and the feedback fields no longer trigger iOS Safari's zoom-on-focus.
- **cEDH Meta Gap:** the reference table scrolls horizontally instead of overflowing, and potential cuts with no reference-deck matches no longer print "found in 0 reference deck(s)".

Clear and reset controls, affecting every tool that remembers your form:
- **The "Restored from cache" Reset button works:** it previously did nothing you could see — on a page rendered from a submission it restored each field to the value you were trying to clear, and left the results below untouched. Reset now clears the page the same way **Start over** does.
- **"Clear" works on Commander Categories, Deck Sync, Mechanic Lookup, and Category Suggestions:** these four had the same dead-button problem after a submission.
- **"Start over" no longer brings your deck back:** the deck name, label, and decklist were being re-saved on the way out and restored on the fresh page.

Cut Lab UAT follow-ups (post-2026.07.9), still behind the `tool.cut-lab.enabled` flag:
- **Card popup:** clicking any card — a role pill, a findings chip, a pool-row name, or a cut proposal — opens a card popup showing that card's oracle text plus **Lock / Unlock** and **Close**. Card text is served from an in-page JSON island, so opening a card costs no extra request. Double-faced cards show the full front // back oracle text.
- **Portable session transfer:** download the current Cut Lab session as a `.json` file, and load a session file to resume the same run on another device, reusing the scenario-restore path. Sessions stay on your machine; nothing is retained server-side.
- **Locked cards stay cut-proof:** fixed a bug where a card locked mid-session could still be surfaced as a cut proposal. Each decision now submits the current lock state, so a lock (or unlock) made through a card, package, floor, or the popup is always honored on the next proposal.
- **Pool grouping and subtype search:** a **By type** view buckets every pool card into one primary card-type group, and a **By subtype** search answers "how many Allies / Lessons / Legendary cards do I have?" straight from the rendered pool.
- **Sharper role counts:** the ramp role now recognizes mana-symbol producers (Sol Ring, Talismans, mana dorks), the engines role is limited to repeatable permanent card-advantage (one-shot "draw two" spells no longer read as engines), and the draw role uses a you-anchored literal-draw signal (catches "draw three", ignores opponent draws) plus clue/connive. These affect Cut Lab and the analysis-prompt role tallies only — the Mana Base land math is deliberately unchanged (see `docs/decisions/0003-ramp-classifier-divergence.md`).
- **Commander-aware role floors:** the Cut Lab role-floors table now renders six columns — `Role | In pool | Bracket | Commander | Floor | Source`. The new `Commander` column shows that commander's own 25th-percentile role floor from the shipped corpus snapshot and can only raise the effective default, never lower it. `n/a` means the role is structurally out of scope for commander data (`lands`, `interaction-mass`, `protection`); an em dash (`—`) means the role is in scope but this commander has no shipped commander-floor data for that role.

SEO fixes:
- **The sitemap no longer advertises pages that 404:** indexable paths are now filtered against each tool's feature flag at request time, so a flag-gated route (`/cut-lab` today) is omitted while its flag is off and reappears the moment it is turned on — without needing a flag flip to stop advertising a dead URL. `/content-kb` is dropped from the indexable set entirely, since its browse pages are admin-curated and gated behind `tool.knowledge-base.enabled`.
- **Bracket Check, Deck History, and Cut Lab have their own titles and descriptions:** all three previously inherited the site-wide default description, so search results showed identical copy for three unrelated tools.
- **Canonical URLs are normalized:** routes are generated lowercase and the canonical/`og:url` tags strip casing and trailing-slash variants, so `/Manabase`, `/manabase/` and `/manabase` no longer read as three competing pages.
- **The DeckFlow Bridge has a real page:** `/deckflow-bridge` replaces the static `/extension-install.html`, which now 301s to it. The extension was previously discoverable only from an in-tool hint, so searches for it landed on nothing.
- **New landing page — Set Upgrade Analysis:** `/set-upgrade-analysis` explains what the set-upgrade step (steps 4-5 of Deck Analysis) evaluates, what it returns, and how it differs from a generic set review. It duplicates no application logic and links into the existing workflow. Gated on `tool.deck-analysis.enabled`, so it disappears from both the site and the sitemap whenever that workflow is dark.
- **Help topic pages honour the help kill-switch:** `/help/{slug}` previously stayed live when `tool.help.enabled` was off, because only the help index carried the gate.
- **Seven tiles carry new SEO-facing titles:** Mana Base → Commander Mana Base Analyzer, Bracket Check → Commander Bracket Checker, Deck History → Deck Version Tracker, Deck Sync → Moxfield–Archidekt Deck Sync, Convert Deck → MTG Decklist Converter, Category Suggestions → Commander Deck Tag Suggestions, and Category Reference → Commander Category Reference. Nav labels are unchanged — only the tile heading and page copy read the new name.
- **The two SEO landing pages now emit real page structured data:** `/set-upgrade-analysis` and `/deckflow-bridge` were the only indexable pages falling back to the bare site-wide `WebSite` node, so the two pages added specifically to rank were the two emitting the weakest schema and no breadcrumbs. Both now emit `WebPage` + `BreadcrumbList` like every other page of their own kind.
- **Set Upgrade Analysis gains the share bar; the Bridge page deliberately does not.** A page's structured-data shape and whether it carries a share bar used to be driven by one shared "is this a tool" flag, so the model could not express "should rank richly but should not be shared" — which is exactly what an extension-install page is. The two behaviors are now driven by a page *kind* instead, and `/deckflow-bridge` gets breadcrumbs without a share bar it never wanted.

### 2026.07.9 — Cut Lab Upgrade (2026-07-24)
Cycle 19 upgrades **Cut Lab** (phases 108-111) without changing its operator stance: the tool remains behind the `tool.cut-lab.enabled` flag and ships **OFF** until an admin exposes `/cut-lab`.
- **Combo intelligence:** cards that are part of a known Commander Spellbook combo now surface a **Combo piece** badge plus disclosure context naming the combo and what it does, so you do not cut one half unknowingly. This is advisory only; it does not auto-lock the card or alter the cut engine's proposals.
- **Exact-100 quantity tuning:** inline `+/-` steppers and add-basics controls now tighten the last-mile count workflow so decks can be tuned cleanly to exactly 100 in place.
- **What-if preview consolidation:** experimental keep/cut previews are consolidated into a cleaner what-if flow so comparison work stays in one place instead of scattering across the workspace.
- **All-theme readability/accessibility hardening:** WCAG AA contrast and visible focus rings were regression-verified across all 24 guild themes, and several theme-specific focus-ring / contrast defects were fixed.

### 2026.07.8 — Cut Lab (2026-07-23)
The **Cut Lab** tool ships (Cycle 18, seven phases). Cut Lab takes an over-100 Commander decklist and helps you get back to exactly 100 by proposing the weakest cards to cut, backed by category, curve, and interaction metrics — then produces a builder-ready trimmed list. Feature is gated behind the `tool.cut-lab.enabled` flag, which ships **OFF**; flip it in `/Admin/Flags` to expose the `/cut-lab` route.
- **Metric-backed cut proposals:** each candidate cut is scored against the deck's category coverage, mana curve, and interaction/ramp/draw counts so the suggested trims explain *why* they are weakest, not just *that* they are.
- **Inline partial-quantity tuner + add-basics control:** adjust individual card quantities in place and add basic lands to hit exactly 100, with the count gate and export kept in sync as you tune.
- **Builder-compatible export:** the trimmed list exports in Moxfield/Archidekt format that pastes straight back into your builder, with quantity adjustments carried through faithfully (no cut-overshoot or half-applied what-if states).
- **What-if scenarios and mobile layout:** try keep/cut swaps before committing, on a page whose auxiliary sections (Packages, Scenarios, What-if) collapse on mobile to keep the core cut list front and center.

### 2026.07.7 — Manabase Community Baseline & Deck History Oracle Text (2026-07-18)
- **Manabase community land baseline (brackets 2–5):** `/manabase` can show a community land-count baseline beside the Karsten target, with a bracket selector (B2–B5) and a per-commander EDHREC blend for brackets 2–3, sourced from a bundled EDHREC averages dump and labeled with its attribution. Auto-classifies the deck's bracket with an override. Flag-gated (`analysis.manabase.baseline`) and mirrored into the `.txt` download.
- **Deck History promoted to a Build flagship tile** on the home page, with release-tag annotations on the tool tiles.
- **Evolution prompt embeds Scryfall oracle text:** the Deck History evolution prompt now includes Scryfall oracle text for every card seen across the saved history, so AI models recognize newer cards when reasoning about how the list changed.
- **Gemini paste-artifact copy is honest:** UI copy mentions Gemini only where the platform selector actually offers that variant.

### 2026.07.6 — Deck History, Per-Page Structured Data & Share Bar (2026-07-17)
- **New tool — Deck History:** version a Commander deck into a JSON file you own, append labeled snapshots with notes, diff any two saved versions, and generate an AI prompt (ChatGPT / Claude / Gemini variants) about how the list evolved. The evolution prompt is gated behind having at least two versions; the file format tolerates hand edits. Registered with the Moxfield Bridge extension.
- **Per-page structured data (JSON-LD):** each page emits page-appropriate schema — `WebPage` + `BreadcrumbList` for tool pages, `TechArticle` + `BreadcrumbList` for help detail pages, with a website fallback and a home-page graph — from a single `StructuredDataBuilder`. `SeoPaths` is now the shared source of truth, and manabase + bracket were added to the sitemap.
- **Share bar** renders above the footer on tool and home pages, with reddit / X / Bluesky intent links plus native Web Share and copy-link buttons.
- **About page shows the real version again:** the version is now kept in sync by the release script, correcting a stale value.
- **Deck tools prefer the deck name over the commander** in page titles and download filenames.

### 2026.07.5 — Manabase Tier-3, Focused Tier, Categories & Prompt Hardening (2026-07-16)
A manabase gap-closure batch (tier-3 minors plus a new mid-power analysis tier), a category-suggestion rework, deck-import UI standardization, and a round of ChatGPT prompt hardening. New dark flags ship seeded **OFF**; flag-off manabase/prompt output stays byte-identical.
- **New Focused (mid-power) manabase tier:** `/manabase` adds a third analysis tier between Casual and cEDH, targeting an ~85% castability bar for mid-power decks. Flag-gated, seeded OFF.
- **Manabase tier-3 accuracy minors:** commander-legal conditional Moxen are modeled; true colorless `{C}` and snow `{S}` become first-class source categories (`analysis.manabase.colorless-snow`); qualifying cheap `scry N` spells add a small any-color source credit to the Karsten requirement lane (`analysis.manabase.scry-credit`); flag-gated mana-source and tapped-source disclosures were added. cEDH keep-shapes (`analysis.manabase.keep-shapes`) surface turn-capped, shape-labeled openers in the view and paste artifact, seeded OFF.
- **Category suggestions rework:** a harder junk filter, a variant canonicalizer, source-authority ranking, a merged card list with commander percentage and a threshold, and a documented **% of decks** column computed from the distinct-deck union.
- **Deck-import UI standardized on Meta Gap & Comparison:** both tools gain the import-method dropdown, and the URL box shows both Moxfield and Archidekt placeholders.
- **Set-upgrade prompt drops the duplicate notes file:** the Step 4 set-upgrade prompt used to ask the AI for a second fenced ```` ```text ```` block named `discussion_summary.txt` alongside the `set_upgrade_report` JSON. That standalone notes document duplicated the readable per-set analysis and was never parsed by the app, so it is gone from all three platform variants (ChatGPT, Claude, Gemini). The AI now returns the readable per-set analysis followed by the JSON report only; step 4/5 help copy updated to match.
- **Arena-format paste hardening:** pasted MTG Arena exports and Arena-shaped variants from MTGGoldfish / ManaBox / legacy `.dec` sideboard prefixes now route through the shared paste parser instead of failing or mis-parsing, and deck-tool help text now lists MTG Arena among the accepted export formats.
- **ChatGPT prompts now execute in one paste, even when ChatGPT files them:** every ChatGPT prompt artifact (Deck Analysis, Comparison, Primer, Meta Gap, Bracket, Follow-Up, Set Upgrade) now opens with an `EXECUTE NOW` directive. ChatGPT's web UI silently converts large pastes into an attached `.txt` and then asks "which task do you want me to run?" instead of running it; the leading directive makes the packet execute immediately either way. A new invariant test suite guarantees every current and future ChatGPT variant carries the header. Claude/Gemini prompts are unchanged.
- **ChatGPT analysis and meta-gap prompts validate DeckFlow heuristics before analyzing:** a new `HEURISTIC VALIDATION` section instructs the AI to verify every proposed combo, interaction/tutor/fast-mana count, and power/speed score against the actual card data — and to use the validated results downstream — instead of anchoring on a wrong heuristic first pass. In Deck Analysis the section appears only when the packet actually carries heuristic content (score block, interaction audit, win-con map, or combo references).
- **ChatGPT analysis prompt no longer accepts "output too long" refusals:** the OUTPUT FORMAT contract now mirrors the meta-gap anti-refusal clause — ChatGPT must deliver the full analysis (answers, Top Adds/Cuts, complete `deck_profile` JSON) in one reply, and if output genuinely nears its limit it must shorten answers symmetrically in prose and JSON (and cap adds/cuts at 5) rather than refuse, split, or restructure.

### 2026.07.4 — Manabase Gap-Closure & Result-Page Polish (2026-07-13)
A research-driven gap-closure pass on the `/manabase` analyzer (diffed against the full manabase research corpus) plus a round of Studio publish/pipeline hardening. Two new dark flags ship seeded **OFF**; everything else is on by default. Flag-off manabase output stays byte-identical.
- **Six untapped-land cycles are now resolved per trial in the simulation:** the analyzer detects all six conditional untapped-land cycles (fast lands, slow lands, check lands, Snarls, bond lands, and Castle/ELD-style lands) and scores each **tapped or untapped at the moment it is played**, based on the turn and board state, rather than the earlier "fast/slow are always tapped" approximation the 2026.07.3 notes described. This per-trial resolution lives under the `analysis.manabase.accuracy` bundle (default **ON**); detection is by oracle template so future printings are covered automatically.
- **Composition-gated restricted lands with explicit disclosure (new flag, seed OFF):** behind `analysis.manabase.restricted-lands`, `/manabase` applies a composition-gated approximation for **Cavern of Souls**, **Unclaimed Territory**, **Ancient Ziggurat**, and **Nykthos, Shrine to Nyx** (including the MSH true-Basic-census cycle). When enabled, affected land/source rows are marked with a `†`, a matching footnote is shown, and an unsupported-interactions panel entry names the approximated lands so the discount is disclosed, never hidden. Flag-off stays byte-identical.
- **cEDH ritual land-target credit (new flag, seed OFF):** behind `analysis.manabase.ritual-land-credit`, cEDH analyses can subtract a capped `0.5` land per net-positive ritual from the hybrid cEDH land target before the safety clamp — a strategic deck-building heuristic, kept separate from the tactical `analysis.manabase.ritual-burst-mana` sim credit (a ritual can count in both). On the 3281-deck calibration harness this moved the cEDH under-target rate `21.8% → 11.1%`. Flag-off stays byte-identical.
- **Cheap scry any-color source credit (new flag, seed ON):** behind `analysis.manabase.scry-credit`, each qualifying cheap non-land `scry N` spell adds `0.2` any-color effective sources per copy to the Karsten per-color requirement lane only — never as a `ManaSource`, never in castability, never in the land target. Reminder-text-only matches are excluded, lands are excluded, and draw+scry stacking with the existing `≤2 MV` ramp/draw land-target credit is intentional. Flag-off stays byte-identical.
- **True colorless/snow requirement categories (new flag, seed ON):** behind `analysis.manabase.colorless-snow`, `/manabase` treats true `{C}` and snow `{S}` as first-class source categories without changing the historic `ManaColor` fold. When enabled, the sim requires real colorless producers for `{C}` and snow permanents for `{S}`, and the analyzer surfaces dedicated Colorless / Snow requirement rows. Flag-off stays byte-identical, and the production row still flips only by operator action.
- **Result-page UX polish:** the results panel keeps the verdict narrative together near the top, shows a persistent **Casual analysis / cEDH analysis** mode chip, adds an **On this page** anchor list, and caps the Casual castability table to the hardest rows with a no-JS *Show all N* expander; long castability card names wrap on mobile instead of hard-clipping. Casual-mobile result height dropped ~53%. Verdict wording is drawn from one shared helper and is identical across the page, the `.txt` download, and the swap prompt.
- **Studio Publish is honest about what it does:** Publish now commits a **git seed only** — it no longer stamps a false "pushed to prod" timestamp — with copy that reflects the git-seed model, and the Publish commit message is editable. Content-KB seed-loaded rows now land **approved** so the git serve path actually surfaces them.
- **Studio harvest/distill hardening:** the Harvest job keeps running when you switch pages; **filtered** videos can be re-distilled from the pending list; the distill classifier was broadened to keep gameplay/strategy/philosophy content (not just card-name-bearing videos), badging dropped videos **Filtered**; and the summary/clips/tags distill was merged into a **single LLM call**. New per-page **help panels** and a **Workflow Guide** were added to Studio.
- **Deck-tool mobile fixes:** Deck Analysis, Deck Primer, and Deck Comparison no longer overflow horizontally on mobile; each generated-artifact box gained an **Expand** toggle. Deck Analysis's set picker is now a flat date-descending list instead of grouped.

### 2026.07.3 — Content-KB Sync Hardening + Manabase Deep-Eval (2026-07-06)
- **Content-KB Prod ↔ Git ↔ Studio sync hardening (Cycle 16):** the three content stores are reconciled so the git-committed `.md` bodies, the production `content_site_index`, and the Studio publish flow agree; a dry-run reconcile report surfaces drift, and the autodeploy seed path serves committed bodies without manual prod writes.
- **cEDH mana base now names your commander and shows a real-deck land range:** `/manabase` results display the commander by name in a persistent header in **both Casual and cEDH** modes (previously cEDH never named it — the command-zone castability line that carried the name is Casual-only). When a commander has enough committed cEDH tournament data (behind `analysis.manabase.cedh-land-target`, sample **N ≥ 10**), the land recommendation now also shows the **baseline range** the target was blended from — e.g. `cEDH meta range ~26–29 lands (33 cEDH tournament decks, 2026-07 sample; mean 27.5 ±1.6)` — so the number's provenance is visible instead of a bare point. The stale "competitive ~28–32 band, floored at 28" wording in the cEDH help paragraph and the *How the analysis works* explainer was corrected to reflect the flag-on behavior: curve target − 3.5, a **22-land safety floor**, then a **50% nudge toward the commander's cEDH tournament land mean**. Display-only — the land-target math and flag-off output are unchanged.
- **Meta-Gap no longer recommends cutting your own combo pieces:** the cEDH Meta Gap prompt keyed cut suggestions purely on reference-deck overlap, so a card unique to your list was flagged as a potential cut even when it is a combo piece or a deterministic win outlet (e.g. Sunscorched Desert paying off a Preston/Felidar infinite-blink loop, or Ghostly Flicker's Naru Meha combo being "replaced" by a non-combo blink). The prompt now instructs the AI to treat every infinite/near-infinite combo result as an active win engine, protect any card that appears in a combo line or pays one off, and never place such a card in `potential_cuts`, `top_10_cuts`, or the `replaces` field of an add. The same protection extends to **combo tutors** — including tutor abilities the decklist can't show, like cycling/typecycling (e.g. Step Through's wizardcycling fetching Naru Meha) — so the analysis no longer suggests cutting or replacing a card that fetches one of your combo pieces. Applied byte-identically across the ChatGPT, Claude, and Gemini prompt variants; the byte-identity goldens were rebased.
- **Back-to-top arrow visible in the Azorius theme:** the floating "back to top" button rendered as a blank white circle in Azorius — the theme flipped the button to a near-white background but left the chevron stroke white (white-on-white). The chevron now paints in the theme accent. A per-theme computed-style regression test asserts the chevron stroke clears a ≥3:1 contrast against its button background so this class of regression is caught automatically.
- **Response-split recovery tip on every prompt tool:** large packets can push an AI past its single-response output limit, so it splits the answer into parts. Deck Analysis, Deck Comparison, and cEDH Meta Gap now show an on-page note beside each generated prompt telling the user they can reply "Output only the `<object>` JSON in a single response" (`deck_profile`, `set_upgrade_report`, `deck_comparison`, or `meta_gap` as appropriate) — the JSON is the only part you paste back and it fits in one response on its own. This is an on-page note only; it does not change the generated prompt text (the separate Meta-Gap prompt hardening below does).
- **Meta-Gap prompt now tells the AI not to refuse or split:** on a full four-deck comparison ChatGPT would sometimes pre-emptively refuse — claiming the `meta_gap` JSON was "too long for one response" and offering to split it — even though a fully-populated object is only a few kilobytes. The cEDH Meta Gap OUTPUT CONTRACT now instructs the AI to return the complete JSON in a single response and not to refuse, split, ask to continue, or shrink the schema, with an explicit fallback (shorten justifications / cap each list to its top entries) instead of refusing. Added byte-identically across the ChatGPT, Claude, and Gemini variants; goldens rebased. The Help pages for all three prompt tools gained an "If your AI splits the answer or says it's too long" recovery section.
- **Mana base now models shocklands and MDFC land-backs correctly:** two accuracy fixes to the `/manabase` analyzer. **Shocklands and other "you may pay N life" lands** (Steam Vents, Godless Shrine, and pay-life MDFC backs) are now counted as entering **untapped** — the way they actually play — so they help turn-one casts instead of being scored like plain taplands. The detection is anchored to the "you may pay" wording so always-tapped lands with a life-payment *activated* ability (Boseiju Who Shelters All, Hall of the Bandit Lord, Untaidake) correctly stay tapped. **Modal double-faced cards with a land back** (Agadeem's Awakening, Shatterskull Smashing, and the rest of the Zendikar spell-side MDFC lands) now count as **real lands** toward the land total and the castability simulation, with their tapped/untapped state read from the land face; the previous partial-source land-target credit is dropped when they count as real lands, so there is no double-benefit. Both live under the existing `analysis.manabase.accuracy` bundle (default **ON**). As part of this, the six always-on manabase sim-accuracy flags (`source-mana-quantity`, `ramp-credit-v2`, `color-aware-mulligan`, `land-ramp-sim`, `health-band-headline-floor`, plus the new pay-life/MDFC knobs) were **consolidated into the single `analysis.manabase.accuracy` flag** — one toggle instead of six for the settled accuracy behavior. The UI/verdict flags (`commander-castability`, `tap-analyzer`, `mulligan-eval`, `plan-presence`, `plain-language-verdict`, `health-band-castability`) remain separate toggles.
- **Ritual burst mana is wired behind a dark flag:** `/manabase` can now thread the existing Core ritual-burst sim credit through the Web layer behind `analysis.manabase.ritual-burst-mana` (**default OFF**). When an admin enables it, **cEDH only** analyses may credit one-shot rituals such as Dark Ritual as temporary burst mana in early-turn castability; land count and color-source counts stay unchanged, and flag-OFF output remains byte-identical.
- **cEDH early interaction ships ON by default:** behind `analysis.manabase.cedh-interaction-lens` (**default ON**), **cEDH only** `/manabase` analyses add an **Early interaction** lens header, expose the full cEDH Castability table, and add the interaction blocks to both prompt artifacts. This is informational v1 only: it does **not** change land count, color counts, or the health verdict. Flag-OFF output is byte-identical (kill switch).
- **All manabase display/verdict reads now default ON:** the six per-block manabase flags — `commander-castability` (command-zone callout), `tap-analyzer` (untapped-sources block), `mulligan-eval` (opening-hand block), `plan-presence` ("with a plan" line), `plain-language-verdict` (plain-language verdict + ramp/draw budget), and `health-band-castability` (cast-rate can tip Solid→Workable) — now ship **ON by default**, so a fresh `/manabase` result shows the full read out of the box. An admin can still hide any one from `/Admin/Flags`. As part of this the opening-hand flag was renamed from `analysis.mulligan-eval` to `analysis.manabase.mulligan-eval` for namespace consistency; the store's idempotent rename migration carries any existing operator toggle state forward. Flipping the seed default does not retroactively change an existing database's stored rows — the live site's rows are flipped by an operator in `/Admin/Flags` (the rename aside, which preserves state).
- **Mana base now models conditional-untapped lands:** several lands that enter tapped *unless* a condition is met were being scored as always-tapped, under-rating well-built two-color manabases. Under the `analysis.manabase.accuracy` bundle (default **ON**), **bond lands** (Sea of Clouds, Training Center — "unless you have two or more opponents") are now counted **untapped** unconditionally, since a Commander game is always multiplayer; and **check lands** (Glacial Fortress cycle) plus **Snarls** (Frostboil Snarl cycle) are counted untapped when the deck runs at least six lands bearing a matching basic type (enough that the trigger is reliably available). Detection is by oracle template, so future printings of these cycles are covered automatically. **Fast lands and slow lands are deliberately left tapped** — in a long Commander game a fast land is usually tapped and a slow land only untaps late, so always-tapped is the fair approximation. Flag-off output is byte-identical.
- **Mana base reliably finds the commander from pasted exports:** `/manabase` now keeps the real command zone when a pasted Archidekt/Moxfield list encodes the commander outside the main deck, including Moxfield **Copy for MTGO** / **Copy Plain Text** exports that leave the commander as a lone trailing line after `SIDEBOARD` (previously it was dropped to the sideboard and a wrong mainboard card was guessed). After Scryfall resolution each inferred commander is eligibility-validated (Legendary Creature, Legendary Vehicle, a qualifying "can be your commander" planeswalker, or a Legendary Enchantment — Background), and partner/background pairs are preserved.
- **Commander picker instead of a silent wrong guess:** when import still can't identify a valid commander, `/manabase` stops guessing and shows a picker — a dropdown of the deck's own commander-eligible cards plus a name-search backstop — then re-runs the same analysis with the user's validated pick, preserving the pasted deck text and current options.

### 2026.07.2 — Cleanup, Refactor & Visual Polish (2026-07-05)
A behavior-neutral cleanup cycle — no new user-facing features, and paste artifacts stay byte-identical. Most of it is invisible internal work: a packet-service single-responsibility split, a theme semantic-token migration, an AI-agnostic `chatgpt-*` → `prompt-*` identifier rename (byte-identical render), and Studio creator-source model hardening. The one user-visible change is a round of **theme visual polish**, fixing pre-existing bugs the UI audit surfaced:
- **Readable active step-tab across all 24 themes:** the current workflow step (Deck Analysis / Comparison / Meta-Gap) is now a filled accent pill with contrast-checked text (WCAG ≥4.5:1), replacing the old low-contrast outline that was hard to read on several dark themes.
- **Per-theme accent, not a fixed blue:** the layout picker, layout-mode buttons, and clear-cache hover now use each theme's own accent color instead of a hardcoded blue that leaked into every theme.
- **Perceptible Layout picker:** on Deck Analysis, **Full / Compact / Advanced** now produce a visible layout change — Full gets a positive accent treatment, Advanced collapses the instructions panel.
- **Cleaner question-bucket toggles:** the expand/collapse control is now a labelled chevron (with an accessible name) instead of a stray bordered grey pill.
- **Studio pending-distill list fix:** the Harvest page's pending-distill list no longer shows videos that have already been distilled/approved/published. The query now excludes videos whose per-video `content_distill_status` is `distilled` (the sanctioned idempotency marker), while `failed` and `skipped_over_cap` stay listed because they are retriable.
- **Classifier keeps strategy/philosophy content + Filtered badge:** the distill classifier (`DistillationSchemas.ClassificationSystemPrompt`) now KEEPS substantial gameplay/strategy/philosophy content a Commander/cEDH player can apply — mulligan decisions, threat assessment, play-pattern and sequencing advice, table politics, meta/game-theory reasoning, and stated principles/heuristics — even when no specific card names are present (it still drops trivia, spoiler/news-only, promo/housekeeping, and guidance-free budget-pool reveals). Previously such videos were classified `filtered` and produced no summary. Relatedly, videos the classifier dropped (`content_distill_status = 'filtered'`) are no longer mislabelled "Harvested" in the pending-distill list: the loader surfaces the row's distill status and the Harvest page renders a distinct **Filtered** badge, so a rejected video is visibly distinct from a genuinely pending one. `filtered` rows stay listed (re-running distill re-classifies them under the current prompt); only `distilled` is excluded.

The 6-pillar UI audit re-scored 18 → 21/24. New per-theme visual-regression and interaction e2e tests were added so these render-level regressions are caught automatically.

### 2026.07.1 — Deeper Deck Evaluation (2026-07-03)
Three deeper deck-evaluation reads layered on the existing analysis engines with zero new dependencies. All three are flag-gated and ship **OFF** by default, so existing pages and paste artifacts stay byte-identical until an admin enables them.
- **Interaction & answers audit (Deck Analysis, Phase 79, flag `analysis.interaction-audit`):** `/deck-analysis` adds a card-backed count of the deck's interaction by bucket — targeted removal, board wipes, counterspells, protection/recursion, and stax/taxation — plus coverage-gap advisories for the buckets a deck runs thin on. Surfaced in the Step-3 results and the paste artifact; awareness-only — deck text is untouched, and with the flag off the artifact is byte-identical.
- **Win-condition & combo map (Deck Analysis, Phase 80, flag `analysis.wincon-map`):** `/deck-analysis` maps the deck's Commander Spellbook combos — both complete and one-card-away ("almost included") — into coarse early/mid/late assembly bands, ranked by the combos' own popularity and mana cost. Discloses "combo data unavailable" as distinct from "no win conditions," and reuses the single already-cached Spellbook lookup with no extra round-trip.
- **Opening-hand / mulligan evaluator (Mana Base, Phase 81, flag `analysis.mulligan-eval`):** the `/manabase` report and its paste artifact add an opening-hand read off the existing London-mulligan castability simulation — no second Monte-Carlo pass, so cast% stays byte-identical. It surfaces the keepable-hand band, the keep-size process (kept 7 / to 6 / to 5), colors/curve, and up to three representative openers that each name a tracked early play and whether it is castable on curve. A first-pass consistency signal, never a keep/mulligan recommendation.
- **Plan-presence "payoff on curve" (Mana Base, flag `analysis.manabase.plan-presence`, default OFF):** the opening-hand block and paste artifact gain a **"payoff on curve"** line — led by the share of keepable openers holding a **payoff** that is **castable on curve** (with its own high/medium/low band), followed by the composite "any win-directed card" percentage and a per-role breakdown (payoff / engine / tutor-combo / interaction). The payoff share leads because the composite saturates high on real decks (77–92%) and does not discriminate, whereas payoff coverage spreads cleanly (payoff-driven decks read high, combo/control read low — a correct profile signal, since a combo deck's closer is its tutor-combo line, shown in the breakdown). This is *role coverage*, a different axis from keepable-% (resources) and on-curve castability (velocity): a hand full of ramp and removal with no payoff is keepable but planless. Roles are classified in the Web layer (your Category Knowledge Store → Commander Spellbook combo pieces → an oracle-text heuristic, first-hit-wins; ramp / lands / filler draw never qualify) and passed as pure data into a dedicated deck-level Monte-Carlo pass that keeps Core I/O-free. **Permanent payoffs & interaction:** a **payoff** (a board threat) and **interaction** (removal / counters) count only when they are **permanents** castable on curve — a one-shot burn or extra-turn finisher, or a one-shot removal/counter, leaves nothing on the board to advance the win, so it earns no plan role (judged on the front face: an Adventure creature such as `Creature — Giant // Instant — Adventure` scores on its permanent creature front and still qualifies, whereas a spell/land MDFC such as `Instant // Land` scores on its instant front and does not). **Tutors and card draw still count even as instants/sorceries** — a sorcery tutor (Demonic Tutor) points at the permanent win, and card advantage furthers the plan — so those roles survive the gate on any card type. A pure counterspell, being a non-permanent, therefore no longer makes a hand "have a plan" on its own in either mode. The on-curve gate is load-bearing — a plan card drawn late or uncastable in color does not count. It reports the role components rather than one blended score, and stays a heuristic consistency signal, never keep/mulligan advice. When on, the opening-hand block's representative openers also prefer, at each mulligan depth (7 / 6 / 5), a hand that holds a castable-on-curve permanent plan card and name it — so you can see what a hand *with a plan* looks like, down to a mulligan to five. Turning the flag on adds a per-analysis category lookup and one Commander Spellbook fetch (both fail-open); OFF = byte-identical output and no extra calls.

### 2026.06.10 — Deck Evaluation & Creator Output (2026-06-10)
Four deck-evaluation and creator-output features. All four are flag-gated and ship **OFF** by default, so existing pages and paste artifacts stay byte-identical until an admin enables them. Each is detailed in its tool section above.
- **Bracket Check (`/bracket`, Phase 76, flag `tool.bracket.enabled`):** auto-classify a Commander deck into its official 1–5 bracket from Game Changers, two-card combos, and mass land denial — computed locally, no AI needed for the number — with an optional balancer prompt to hit a target bracket. See [Bracket classifier and balancer](features.md#bracket-classifier-and-balancer).
- **Tap analyzer (Mana Base, Phase 75, flag `analysis.manabase.tap-analyzer`):** the `/manabase` report and its paste artifact surface untapped-source quality — overall untapped frequency, turn-1 untapped availability, and a per-color untapped breakdown for multi-color decks. Informational only; never changes the land count or verdict.
- **Multi-axis deck score (Deck Analysis, Phase 77, flag `analysis.multi-axis-score`):** `/deck-analysis` adds a four-axis **Power / Speed / Control / Consistency** 0–5 score to the Step-3 results and all three paste artifacts, with a bracket cross-check. Deterministic heuristic bands computed in `DeckFlow.Core` — no AI round-trip for the numbers.
- **Auto-refreshing Deck Primer staleness banner (Phase 78, flag `tool.primer.stale-flag`):** the Deck Primer flags on Step 3 when the deck in Step 1 differs from the deck a resumed primer was generated against ("Deck changed since this primer was generated — N cards differ") with a **Regenerate primer** button. Resume renders the saved primer verbatim — no auto-rebuild, no upstream re-fetch; regeneration is the explicit button press.

### 2026.06.9 — Manabase Accuracy, Command-Zone Awareness & Cross-Tool Persistence (2026-06-27)
- **Plain-language manabase verdict (Phase 71):** the Mana Base analyzer now leads with a plain-language advisory and metric glosses, so the headline reads in words ("functions, average on-curve cast rate is good") rather than only numbers — the underlying Karsten/simulation surfaces are unchanged. Flag-gated (`manabase.plain-language-verdict`).
- **Manabase command-zone + commander castability (Phase 72):** the analyzer is command-zone aware — it threads the full command zone (partners, commander+Background, companion) through deck loading and adds a commander-castability lens in the UI. Flag-gated (`manabase.commander-castability`).
- **Deck-analysis command-zone awareness (Phase 73):** the `/deck-analysis` prompt artifact now names the full command zone and an optional **companion** so your AI sees who sits in the command zone. A flag-gated Step-1 **Companion (optional)** field lets you name the companion for Archidekt/pasted decks (auto-detected from Moxfield). Awareness-only — deck text is untouched; with the flag off the prompt is byte-identical. Flag-gated (`analysis.command-zone-awareness`).
- **Cross-tool deck-input persistence (Phase 74):** paste a deck once and the single-deck tools carry it for you (sessionStorage, silent fill-if-empty), with a "Restored your last deck" notice and a **Start Over** that clears the carried deck.
- **Deck Primer output-style toggle:** the Deck Primer gains a style toggle — **Moxfield-rich** formatting and a **Full cEDH** competitive-depth style (visible at the cEDH bracket).
- **Feature-flag key namespacing:** operator feature-flag keys are namespaced (`tool.*` / `service.*` / `analysis.*` / `manabase.*`), existing rows are migrated with their toggle state preserved, and the Admin → Flags page adds an instant client-side key-prefix filter and per-`tool.*` descriptions.

#### Mana base accuracy — mana quantity, ramp credit & color-aware mulligan (Phase 70)
Four accuracy fixes are now **on by default** after a baseline across 8 real decks:
- **Per-source mana quantity:** burst sources now pay their real output (Sol Ring / Ancient Tomb = 2, Gilded Lotus = 3 of one color) on the affordability side, so expensive payoffs read correctly. The Karsten color counts are untouched.
- **Tighter ramp credit:** the land-target reduction for cheap ramp/draw is narrowed to **repeatable** ramp and true card draw — one-shot rituals and Treasure-makers no longer soften the land target.
- **Color-aware mulligan:** the castability simulation's London mulligan now ships hands that are land-count-fine but color-screwed (a 2+ color deck wants 2 colors in its opening lands), lifting cast% toward what real play achieves. Mono-color decks are unchanged.
- **Land-ramp in the simulation:** repeatable land-ramp (Cultivate, Rampant Growth) now puts its fetched land into the simulation as persistent colorless mana, so expensive payoffs in ramp decks read correctly instead of being under-rated. This is the only fix that can improve the overall verdict (never worsen it).

These are toggleable feature flags (`analysis.manabase.source-mana-quantity`, `analysis.manabase.ramp-credit-v2`, `analysis.manabase.color-aware-mulligan`, `analysis.manabase.land-ramp-sim`) for safe rollback.

Follow-up accuracy fixes (always on):

- **Board-scaling self cost reducers modeled:** cards that read *"costs {X} less to cast, where X is the greatest power among creatures you control"* (e.g. **The Skullspore Nexus**) are now resolved against the deck's greatest fixed creature power and **auto-applied** to the analysis, so a big-creature deck casts them at their real reduced cost instead of full price. The reduced cost also pre-fills the editable cost-override box, so you can dial in a different on-board assumption.
- **Actionable weakest color:** the flagged "weakest color" is now the color a new source would actually help (the one with the broadest color-limited shortfall), not whichever color happens to own a single expensive late-casting bomb. A curve-limited card no longer makes an over-supported color look like the problem.
- **Honest land advice:** when the deck is below the Karsten land count but the simulation shows every spell still casts fine (a ramp-saturated deck), the header now reads *"~N under the Karsten count, but ramp covers it"* and the "biggest fix" stops recommending lands you don't need.

#### Mana base accuracy — four-tier scale, curve-aware verdict & cast delay
- **Mulligan-aware source requirements:** the per-color "sources needed" figure now comes from the simulation itself (binary search for the smallest on-color count whose simulated cast % clears the bar) instead of the mulligan-blind hypergeometric. It models **Commander's free first mulligan**, so a tight turn-two `{W}{W}` no longer reads against an inflated requirement (e.g. a real Brago list dropped from a phantom "needs 30 white" to a sane "needs ~21"). The figure is **clamped to Karsten's published table** as a ceiling, so the simulation can only *lower* a requirement, never inflate a double-pip past what the math allows.
- **Four-tier health scale:** the verdict reads on a graded **Excellent / Solid / Workable / Needs work** scale that combines Karsten source checks with the simulated avg-on-curve headline. A high-mana-value bomb that casts late because it is expensive (a curve problem the base can't fix) no longer drags the verdict down. If the simulation says the deck functions, with a good average on-curve cast rate, no catastrophic color, no color short by more than about two Karsten sources, and no broad color-access shortfall, a land-count shortfall plus one soft color issue stays *Workable* instead of being forced to *Needs work*. Severe or broad color shortages, two-plus color issues, and land shortages the simulation corroborates still read as *Needs work*. Demanding cards are still surfaced by name.
- **Coherent "Biggest fix" callout:** the single most actionable fix is chosen so it never contradicts the land/health line — it points at the color that is genuinely short, else at the land count, else at trimming the top end, and never recommends a negative or "remove" source count.
- **Average cast delay:** the castability table adds an **Avg delay** column — the mean number of turns late each spell first becomes castable (*on curve* when it lands on time, else *+N.N turns*), capped at the grace horizon when it never resolves — as supporting context next to the on-curve %.
- **Deck-load review step:** a **Load deck & detect costs** action resolves the deck and surfaces the auto-detected reduced/alternative-cost suggestions for review/edit *before* you run the analysis.
- **Unsupported-interaction disclosure:** cards the analysis can't fully model — **X / variable costs** (skipped from the castability simulation) and **flexible split pips** (hybrid / Phyrexian / twobrid — no hard color requirement, per Karsten) — are listed by name in a collapsible note so a clean verdict never silently hides them.

### 2026.06.7 — Mana Base Modes & Castability (2026-06-21)
- **Casual / cEDH modes + commander importance:** the Mana Base analyzer now has a **Deck type** selector — *Casual* (Karsten's full land target) or *cEDH* (the competitive ~28–32 land band) — plus a **commander-importance** selector (*Central / Standard / Low*) that controls how hard it holds the commander's colors to threshold (without moving the land target). Both persist across the postback.
- **Per-card castability (Casual):** a worst-first table of each spell's estimated chance to be cast on its on-curve turn, from a Monte-Carlo simulation (London mulligan, joint mana+color, in-sim ramp, fetchlands credited to the colors they can fetch). The commander is pinned; rocks/dorks are counted but not listed. Cross-checked against the reference creator's calculator (mean ~3 pts).
- **Aggregate color findings:** each color reflects every card needing it (mean castability + under-supported count) while a single uncastable bomb still surfaces; the weakest color leads. A color is only flagged as *color-starved* (and only then does the verdict advise adding sources of it) when it is genuinely short of sources — so a color running a source **surplus** never reads "needs work" or "add lands" just because a cheap spell misses its turn-one colour window (a structural single-land-drop limit no extra sources would fix). Such a card is also dropped from the "hardest to cast" list (that list is meant to expose weak *support*, which it isn't), though it still counts in the honest under-supported tally — so nothing contradicts a color table that shows the colour over-supplied. Mana-limited curve bombs and genuinely source-short cards still surface there.
- **Opening-hand keep band:** the London-mulligan keep is the *sweet spot* — **3 lands** (2 only with a ramp piece), mulliganing **4–5 land floods**; a high-mana-curve deck keeps its wider band (up to 5). This drives the keepable-hand share and the representative openers.
- **"Show the work" formula panels:** two expandable panels — the methodology, and the Karsten regression evaluated term-by-term for your deck — so any verdict is auditable.

### 2026.06.6 — Studio Automation, Sync & Polish (2026-06-21)
- **One-click Harvest + Auto-distill in Studio (Phase 59, AUTO-01/AUTO-02):** the Studio Harvest page now has a default **"Harvest + Auto-distill"** action beside the original "Harvest Selected" button. On a **subscription ($0) provider** (`DECKFLOW_LLM_PROVIDER=claude`) one click harvests the selected videos, then distills exactly the *harvest-ready* ones (the videos that actually transcribed — skipped/no-caption/already-distilled picks are excluded) in the same action, with no separate Distill click. A per-video **outcome card** then reports harvested / distilled / auto-approved / left-in-review / dropped / failed (with failed ids) in one place. A small **Auto-approve panel** (on/off toggle + clip cutoff, **default ON at 5 clips**, persisted across Studio restarts) controls whether high-clip distills skip the review queue: a distill with clips ≥ cutoff is auto-flipped to `approval_status='approved'` (it only sets approval status — publishing to prod stays a separate operator-confirmed gate), while below-cutoff distills stay in the review queue. With auto-approve **off**, every distill enters the review queue. On a **metered provider** the one-click action does **not** live-distill (Core refuses unmetered classification on a metered provider) — it harvests, shows a "live distill requires a subscription provider" message, and points you to the manual **Distill** section, whose dry-run spend preview stays available. The original manual harvest/distill flow is kept intact as a fallback (and a completing subscription distill there auto-approves through the same shared step).
- **Pull from Prod — read-only prod→local reconcile in Studio (Phase 60, SYNC-01/02/03; live progress panel Phase 62, SUI-03):** a new **Pull from Prod** page in DeckFlow.Studio that is the read mirror of Direct Push and is **strictly read-only toward production**. Stage 1 reads the live prod `content_site_index` through a dedicated read-only reader (a plain `SELECT` only — no schema-ensure DDL, and the reader exposes no write method at all) and SCP-downloads the prod artifacts into an isolated `pull-staging/` directory (never the live `content-kb/`). A **live Pull Log panel** streams each stage transition (prepare staging → read production content_site_index → download artifacts → classify) and a per-artifact result line ("downloaded …" or "not downloaded: …") as the pull runs, so you can see progress without waiting for the final diff table. All progress copy is sanitized — no connection string, SSH target, absolute path, or raw exception ever appears. It then classifies each entry against your local store into one of four kinds — **prod-newer, missing-locally, local-only, diverged** — omitting anything already in sync. Stage 2 lets you resolve each differing entry **locally**: *adopt-prod* updates the local row's content columns and mirrors prod's `approval_status`, promoting the downloaded artifact into `content-kb/` (a partial pull whose artifact failed to download still updates the row, skipping only the file move); *keep-local* writes nothing. Production is never modified — adopting never auto-publishes, and the prod side has no write path. The prod connection string and SSH target live in user-secrets only and never enter the repo, logs, or any error message. *(Superseded in Cycle 16 / Phase 92 — see "Pull from Prod — field-authoritative prod→local reconcile" in the Content-KB sync section above: Pull now resolves bodies from the local git tree instead of SFTP-downloading them, preserves operator DB fields rather than mirroring prod, and surfaces body-vs-index divergence for per-entry opt-in.)*
- **Curated creators + harvest dropdown in Studio (Phase 61, SRC-01/SRC-02):** a new **Creators** page (`/creators`) lets the operator maintain a persisted list of curated creators/channels (add display name + channel URL/handle/ID, view, remove) stored in `content-kb.db` and surviving Studio restarts. The Harvest page's browse section then shows a **creator dropdown** populated from that list — pick a saved creator to fill the browse target instead of pasting a channel URL each time; the paste-URL/handle input remains as the one-off fallback when no creator is selected.
- **Unharvested-only browse + Skip in Studio (Phase 61, HSEL-01/HSEL-02/HSEL-03):** the Harvest browse list now **defaults to showing only not-yet-harvested videos**, with a **"Show all"** toggle to reveal harvested/distilled/approved/published rows. Each candidate also has a **Skip** action (lighter than Block) that hides it from selection without deleting any artifact or writing a harvest blocklist entry; skipped videos are excluded from selection in both views. A single canonical visible projection drives the rendered rows, Select-All, and the harvested set, so a row hidden by the filter or by skip can never be harvested. A **Skipped** page (`/skipped`) lists skipped videos and lets you **un-skip** one to bring it back (the parity partner to Block/Unblock).
- **Consistent status badges + Studio About link (Phase 62, SUI-01/SUI-06):** pipeline status (Not harvested / Harvested / Filtered / Distilled / Approved / Published / Blocked / Already in DB) now renders from a single shared `Shared/StatusBadge.razor` component on both the Harvest and Review pages — the inline `RenderBadge` switch in `Harvest.razor` is gone and Review's per-row status derives from the same `VideoStatusResolver.FromContentRow(approvalStatus, pushedToProdUtc, isVisible)` pure mapper that `ResolveStatusAsync` now routes through, so the Published/Approved/Distilled rule lives in exactly one place. The leftover Blazor-scaffold "About" link in the Studio layout now points to `https://www.deckflow.gg`.
- **Creator filter on Harvest browse and Review queue (Phase 62, SUI-05):** both the Harvest browse list and the Review queue now show a **"Filter by creator"** dropdown (default "All creators") whenever the current view contains rows from more than one creator. On the Harvest page the creator is derived from each video's `ChannelTitle`; on the Review page it is parsed from the stored `ArtifactPath` (`content-kb/<creator-slug>/…`). The filter composes with all existing filters — Harvest's unharvested-only default and skip exclusion still apply inside the filtered view, and the canonical visible projection (`GetVisibleChannelVideos`) enforces that a row hidden by the creator filter can never be harvested or selected even if it was checked before the filter changed. Publish is out of scope (no per-row list).
- **Tightened harvest→review→publish flow and grouped navigation (Phase 62, SUI-02/SUI-04):** the **Review queue** now shows a **"Go to Publish"** link/button (with an approved-entry count) whenever at least one entry has been approved, so you can jump straight from reviewing to publishing without navigating the sidebar. The Studio **sidebar navigation** is now grouped into a **Pipeline** section (Home → Harvest → Creators → Review → Publish → Direct Push → Pull from Prod) and a **Support** section (Skipped, Blocked) — every existing destination is preserved, and section headers make the flow direction obvious at a glance. The Harvest Select-All was already scoped to the visible/filtered rows (Phase 61 invariant) and is unchanged; per-row checkboxes remain the multi-select mechanism.
- **Studio help panels + Workflow Guide:** DeckFlow.Studio now adds a collapsible, default-collapsed **Help** panel to each major page so operators can see what the page is for, where it fits in the pipeline, and the main gotchas without changing any workflow behavior. A dedicated **Workflow Guide** page at `/guide` also walks the full path from dashboard and creator curation through harvest, distill, review, either publish path, and the follow-up maintenance pages.
- **Self-contained Studio executable (Phase 63, DIST-01):** `DeckFlow.Studio` can now be published as a single-file, self-contained **win-x64** executable (~116 MB) that the operator runs on a clean Windows box **with no .NET install**. A re-runnable publish script (`scripts/publish-studio.ps1` / `.sh`) produces `artifacts/studio-release/` + a dated zip; the executable pins its Kestrel port, writes a crash log, and auto-opens the browser on launch. See [DeckFlow.Studio/STUDIO-SETUP.md](../DeckFlow.Studio/STUDIO-SETUP.md) for build/run/secrets steps.

### v1.7 — Local Harvest & Publish Studio + Visual Refresh (2026-06-17)
- **Visual refresh — 6-pillar UI audit remediation (Phase 48):** the deployed site was audited against six visual-design pillars and remediated from 16/24 to **20/24** — hub cards and section headers gained inline-SVG iconography and resting elevation, surfaces now lift off the page background, the smallest helper text was raised above the legibility floor, headings/labels got a real type hierarchy, and short tool pages (Card Lookup, Ask a Judge) close with an example panel instead of dead space. All changes are theme-token-scoped, so every guild theme (light, dark, and the Commander Table fork) inherits them; verified at mobile + desktop.
- **DeckFlow.Studio — local operator console (Phases 41/45/46/47):** a new standalone Blazor Server app (`DeckFlow.Studio`, run locally by the operator) to browse/paste YouTube videos → harvest captions → distill to Content-KB entries via an LLM (with a spend dry-run gate) → review/approve in a queue → publish to production two ways: a git commit-publish of the LF-normalized seed (→ Render deploy), or a direct prod push (SSH.NET SCP of artifacts to the Render disk + a safe content-columns-only Postgres upsert that preserves admin fields, then a git-durability **Stage 4** that commits **only** the pushed bodies — never the seed — and pushes the current branch with `[skip render]` so production is not redeployed; the push refuses if any commit ahead of origin is not one of its own durability commits, and fails closed if the branch's remote state can't be verified). The prod connection string lives in user-secrets only and never enters the repo or logs.
- **Under the hood:** harvest/distill/export logic moved out of the CLI into `DeckFlow.Core` as `IContentKbOrchestrator` (Phase 42); data access in the dual-provider stores moved to Dapper behind the existing dialect abstraction with Sqlite+Postgres parity preserved (Phase 49); `/Admin/Harvest` got AJAX lazy paging + a `LOWER(commander_name)` index (Phase 44); and a changed-lines `.editorconfig` format gate now runs as a pre-commit hook + CI job (Phase 50).

### v1.6 — Content KB Browse-Only Pivot (2026-06-12)
- **Content KB retrieval fix + value re-validation gate (Phases 34/35):** fixed the retriever (per-video clip-diversity cap, topical-fit scoring over tag breadth, prompt-injection sanitizer + Spike-001 regression test), then ran a **blind, multi-deck A/B value gate** on the AI answers. Verdict: **MARGINAL** — the KB clip-injection did not earn its place in the prompt.
- **Retire clip-injection; KB becomes browse-only (Phase 37):** per the recorded gate pivot, whole-channel clip-injection into deck-analysis prompts (the `## Expert Context` block, expert-selection widget, "What Experts Say" panel, retriever services) was **removed**. The Content KB is kept as an un-darked **browse-only reference** at `/content-kb`, and the deck-analysis page points users there for copyable prompts.
- **Rebuild KB corpus + admin block/hard-delete (Phases 37.5/37.6):** corpus reset + high-signal re-harvest under a quality-classifier filter (and a fix so clips carry real mid-video timestamps, not `[00:00]`); admins can block a YouTube video by id so the harvester never re-ingests it and hard-delete its rows.
- **Controller / CLI SRP split (Phase 38):** the `DeckController` god-class was decomposed into 8 focused feature controllers and `DeckFlow.CLI/CommandRunners` into deck-domain vs content-KB runners — **all routes and CLI commands preserved unchanged** (mechanically proven route-parity + a live render smoke).
- **Architecture-review refactor (Phase 39):** duplicated deck-loading + Scryfall card-resolution were extracted out of the four prompt-packet services into a shared `IDeckEntryLoader.LoadFromSourceAsync` + `IScryfallCardResolver` — behavior byte-identical, guarded by the existing packet-service test suites.

### v1.5 — Deck Primer + Content KB Integration (2026-06-10)
- **Deck Primer Generator (Phase 31):** a fourth paste-ready workflow at `/deck-primer` — paste/import a deck and DeckFlow builds a structured "explain this deck" prompt artifact (game plan, key interactions, mulligan/sequencing guidance) with the same download/upload artifact flow as the other generators. An output-style toggle offers a clean Standard primer or a Moxfield-style rich primer (table of contents, callout boxes, collapsible combo lines, tables, ASCII/markdown visuals); at the cEDH bracket a Full cEDH option adds full-section competitive depth.
- **Content KB integration (Phases 30/32/33):** distilled creator knowledge could be wired into the deck-analysis prompt (expert pin/follow/evergreen selection + a "What Experts Say" panel), shipped **dark** behind `tool.knowledge-base.enabled`. *(Note: this prompt-injection path was retired in v1.6 — see above; the KB is now a browse-only reference.)*
- **CLI `--video-ids`:** `harvest` and `distill` accept a comma-separated list of YouTube video ids (plus `--source-id` to disambiguate) to process exactly those videos instead of the most-recent walk.
- **Admin YouTube Export:** `/Admin/YoutubeExport` downloads a channel's upload list (title, view count, upload date, URL) as text or CSV, walking the uploads playlist up to 500 videos.
- **JS test runner + CI:** Vitest + jsdom for the browser TypeScript modules, plus the first GitHub Actions CI (build + xUnit + Vitest).

### v1.4 — Content Knowledge Base
- **Content Knowledge Base (Phases 19-22):** a local CLI pipeline harvests YouTube captions (Whisper fallback with monthly spend caps), distills each video into a markdown prompt artifact (≤200-word summary, 3-8 timestamped clips, controlled-vocabulary tags) via OpenAI **or** the `claude` CLI ($0 subscription path), and publishes a slim index to the site. The public `/content-kb` browse/detail pages are gated behind the `tool.knowledge-base.enabled` feature flag; admins curate which entries are visible per entry or per source. See the Content Knowledge Base section below.
- **Category cache rebuild (Phases 24/26/27):** integer-keyed star schema (hot commander aggregate went from a 69s timeout to 0.66ms), read-time `CategoryFilter` fix so colorless staples like Sol Ring always return categories, and content-hash dedup with a 5-day refresh on deck writes.
- **Admin mobile + tooling (Phases 16/18/25):** the admin shell is mobile-responsive (≥320px, ≥44px touch targets), the harvested-decks view is a server-side paged commander grid, and destructive admin actions use a native focus-trapped `<dialog>` confirm modal.
- **Doc-warning gate (Phases 17/23):** every public type and member in `DeckFlow.Web` carries XML doc-comments; the `NoWarn 1591;1573;1587` suppression was removed and the warning gate is live, scoped to `DeckFlow.Web/**`.
- **Removed:** the user-triggered "Run 5-Minute Archidekt Harvest" button on Category Suggestions — harvesting is driven by the background hosted service.

### v1.3 — AI-Agnostic Workflow & Hardening
- **AI-agnostic workflow URLs (Phase 12):** `/chatgpt-deck-analysis`, `/chatgpt-deck-comparison`, and `/chatgpt-cedh-meta-gap` now 301-redirect to `/deck-analysis`, `/deck-comparison`, and `/cedh-meta-gap`; page H1s, nav labels, hub labels, and artifact zip filenames use AI-agnostic wording.
- **Claude JSON wrapper cleanup (Phase 999.2):** Claude prompt variants no longer ask Claude to wrap JSON in `<result>...</result>` tags; ChatGPT and Gemini variants are unchanged, and legacy zips still parse through the backward-compatible `<result>` branch.
- **Packet download caching (Phase 999.3):** Deck Analysis, Deck Comparison, and cEDH Meta-Gap download endpoints reuse the Scryfall pipeline result built during preview, so a large Commander deck's download click completes in under 2 seconds instead of 2+ minutes. Cache is in-memory only (process-local, 5-minute TTL, 10MB cap); cache miss falls through silently to the full pipeline.
- **Truncated AI response inline errors (Phase 999.4):** Truncated JSON pasted into the response textarea on Deck Analysis, Deck Comparison, or cEDH Meta-Gap now renders the inline workflow message "The pasted response appears truncated — wait for the AI to finish generating before copying, then re-submit." instead of a generic error page with a raw stack trace.
- **Test hardening and semantic guards (Phase 999.5):** Four pre-existing test failures were fixed, `DeckComparisonService.ParseComparisonResponse` and `MetaGapService.ParseResponse` now reject valid JSON with no meaningful Deck Comparison or Meta-Gap content, and redundant ChatGPT `<result>` prompt directives were removed from five ChatGPT prompt variants.
- **Harvest job lookup fix (Phase 999.6):** `IHarvestRunStore.GetByIdAsync(Guid id, CancellationToken ct = default)` lets `ArchidektCacheJobService.GetJob(jobId)` return completed and terminal harvest job states using provider-specific Guid binding for SQLite and Postgres.

