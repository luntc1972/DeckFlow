# DeckFlow

DeckFlow helps deck builders translate decks between Moxfield and Archidekt without manual editing. It provides a deterministic mana-base analyzer and a local bracket classifier; a Cut Lab workspace for trimming an oversized Commander pool down to exactly 100 cards with archetype selection, intake warnings for off-identity cards and excluded or unloaded sideboard/considering cards, and EDHREC-informed commander-staple handling, Review pool / Plan and lock / Cut / Check goals / Export steps, section navigation, sticky cut controls, Kept and Deferred lists with Undo and Lock, and lock, what-if swap, and package shortcuts; a Deck Modules compiler for building a fixed-command-zone deck out of a shared core plus 2-4 named strategy alternatives with linked mana support, each compiled configuration checked against Scryfall card data for banned or not legal cards, copy limits and command zone color identity and compared against the existing Mana Base/Bracket signals, with legality results in copied and downloaded decklists (Download refreshes the legality check and reports changes); a Deck Version Tracker (Deck History) tool for versioning a deck and generating an evolution prompt; AI prompt-building workflows for single-deck analysis, cEDH meta-gap analysis, head-to-head deck comparison, and deck-primer generation; Commander Spellbook combo lookup, Scryfall card and mechanic references, an Ask-a-Judge handoff flow, public feedback capture, a cache-backed category suggestion engine, and CLI tools that return JSON envelopes for agents.

Cut Lab also groups cards as Recursion, Stax, and Enablers; all three have no role floor and do not take part in floor checks. Enablers is available only for commanders that reward you for gaining life, including conditional rewards; lifegain is the only supported family today. Guided rounds keep complete combo pieces and, with checked themes, role-players out of Round 1; theme fit reads card types, rules text and commander-implied themes, thin theme data falls back to structural cuts, and partner decks get staples from every commander. Ramp also counts Food, Clue and artifact-token makers when the pool can turn that family into mana; every piece of a complete qualifying Commander Spellbook combo counts as a Win condition.

## User help
End-user documentation is served by the running web app at `/help` (feature guides) and `/about` (version, source, credits). This README keeps the developer-facing material (build, publish, API, CLI, deployment).

**Repository description (≤350 characters):** DeckFlow unifies Moxfield/Archidekt decks with a Commander Mana Base Analyzer, Commander Bracket Checker, Moxfield–Archidekt Deck Sync, Deck Version Tracker, Cut Lab trimmer, and MTG Decklist Converter — plus paste-ready AI prompts (analysis, primer, cEDH meta-gap), card/mechanic lookup, and Ask-a-Judge. Live at deckflow.gg.


## Documentation

- [User feedback](docs/user-feedback.md) — feedback collection, moderation, and storage guidance.
- [Features](docs/features.md) — product highlights.
- [Getting started](docs/getting-started.md) — setup, development, and deployment guidance.
- [Deck analysis](docs/deck-analysis.md) — analysis workflows, question buckets, comparisons, and cEDH meta guidance.
- [Deckbuilding agent](docs/agent-deckbuilding.md) — supervised Commander construction, tuning, trimming, and analysis.
- [Studio setup](DeckFlow.Studio/STUDIO-SETUP.md) — local-only content knowledge base and creator tools.
- [Integrations](docs/integrations.md) — integrations, APIs, command-line, and browser extension guidance.
- [Release notes](docs/release-notes.md) — release history.
- [Legacy bracket retag runbook](docs/ops/legacy-bracket-retag.md) — preview, re-distill, and republish Content KB items with legacy bracket tags.

## Form behavior conventions

These rules exist because breaking them produced silent, hard-to-report bugs. They apply to every deck tool.

- **Enter must run the current step's action.** Pressing Enter in a text field (or "Go" on a mobile keyboard) is *implicit submission*: the browser activates the first submit button in DOM order. Because the sticky "Download session (.zip)" bar renders before the workflow buttons, that used to mean Enter downloaded a session zip on Deck Analysis, Deck Comparison and cEDH Meta Gap — and ran "Load deck & detect costs" instead of "Analyze Mana Base" on Commander Mana Base Analyzer. Each step now marks its intended button with `data-default-action`, and `deck-sync.ts` routes Enter to it. The download button is demoted to `type="button"` at runtime; the markup keeps `type="submit"` so the `<noscript>` download still works natively.
- **Never hide a form control with CSS.** A `display:none` input is not submitted, so the value silently resets on post. Hiding the "Include card versions" checkbox behind `desktop-only` meant every mobile submission reset it to false and produced different prompt output with no explanation. Hide the explanatory copy instead, never the control.
- **Deck forms that use the shared per-form state store carry a `data-cache-key`.** It keys deck-sync.ts's per-form state store, while deck-input-store.ts separately carries one decklist under `deckflow.last-deck` by field-name convention. Bracket and Mana Base had the carry mechanism but lacked the per-form store.
- **Do not put working functionality inside `<noscript>` only.** The printing-conflict resolution form on Moxfield–Archidekt Deck Sync existed solely in the `<noscript>` block, so with JavaScript on (the normal case) `/resolve` was unreachable and the swap checklist could never be generated. The panel is now a real form on both paths, and the generated checklist renders once, outside `<noscript>`.
- **Client-side caps are advisory; enforce them on the server too.** For example, the Card Lookup service rejects more than 100 non-empty lines.

## Architecture
- Core logic is isolated in `DeckFlow.Core` (diff engine, export helpers, parsers, integration clients, knowledge store).
- Web and CLI layers orchestrate requests and rely on DI to resolve shared services.
- Importers for Archidekt and Moxfield implement typed interfaces (`IMoxfieldDeckImporter`, `IArchidektDeckImporter`) for easy test substitution.
- Archidekt harvest prospectively records deck-level bracket and provenance metadata on `deck_queue` without backfilling; admin URL imports also attribute the imported commander.
- Archidekt harvest legality gate: bulk and update harvests store only legal Commander decks (Commander format, at least one commander, Commander deck size); a stored deck that becomes illegal on refresh has its category rows removed and stays in deck_queue as skipped with its skip_reason (the DeckSkipReasons values); three transient failures mark a pending deck skipped with `fetch_failure`, or with `retention` if it still has an archived retention identity; requeueing clears the reason.
- Archidekt harvest discovery and counts: discovery asks Archidekt for Commander-format decks and does not queue listing rows smaller than 100 cards; skipped decks never count toward commander or total counts; the commander summary is reconciled at startup.
- Admin URL import legality and skip reasons: admin single-URL import runs the same legality gate; an illegal deck is recorded as skipped with its reason, and any rows it already had, under any URL spelling or from harvest, are removed; the /Admin/Harvest Stats card lists skipped decks by reason.
- Per-commander retention: after a successful bulk or update sweep, retention works toward keeping each commander's 100 newest decks and removes at most 500 decks total by default, subject to the free-disk floor. The CLI skips retention after a rate-limited or early-ended sweep; RET-04 overrides such as `HarvestRetention__PostHarvestMaxDecks=0` apply only to the Web host, while the CLI always uses the defaults; Render's `RENDER_API_KEY` and `RENDER_POSTGRES_ID` support its disk probe. Archived decks re-enter live category storage atomically when harvested again; removing an archived deck, including rejection by the harvest or URL-import legality gate, reverses its recorded category contributions. Archived purge candidates that have since re-entered live storage are left unchanged.
- Admin/Harvest Retention maintenance: the card previews four counts (retention excess, purge candidates, refetch candidates, and queued for refetch) and runs Purge, Drain, and Refetch one at a time in server-enforced order, each behind a confirmation box; operations pause between batches, release the harvest sweep gate between chunks, stop at the free-disk floor, and can be stopped from the card. Operators follow the [rollout runbook](docs/ops/harvest-retention-rollout.md); Marker backfill prepares legacy stored-live markers before maintenance and resumes from its cursor. The card shows live progress, persisted runs appear as Interrupted after a restart, and Stop finishes the current batch. A Drain stopped by `MaintenanceMaxDecksPerRun` shows `per-run-cap-reached` while excess decks remain. On PostgreSQL, the card also offers **Rebuild board-role summary** with its own confirmation box and a separate rebuild schedule.
- Admin/Harvest Commanders searches commander-name prefixes ignoring case and accents through `processed_commander_summary.commander_name_search_key`, computed by `CommanderSearchKey.Normalize` and added and backfilled by `CategoryCacheSchema`; it sorts by commander, decks categorized, or last processed, with deck count descending by default; expanding a row loads that commander's category breakdown inline from the same `ICommanderCategoryService` the public `/commander-categories` page uses; Export downloads the current search and sort as a four-column CSV and marks exports past the row cap in the file name.
- Admin/Harvest Run Now offers Bulk or Update (an update run is capped by the server whatever duration is posted), and a separate Update Schedule card runs update harvests every 15/30/60/120 minutes with its own pause. The page reads its run log, health and last and next scheduled runs on every load; only the deck, commander, queue, observation, database-size, and skip-reason counts are cached for about 60 seconds and refreshed in the background.
- `DeckAnalysisPacketService` fetches the ban list and builds the set packet concurrently. When needed, the Commander Spellbook lookup runs alongside the Scryfall card and mechanic lookups.
- When `analysis.commander-category-norms` is on (off by default), `DeckAnalysisPacketService` adds harvested norms to all three analysis prompts through `ICommanderCategoryNormsProvider`; it wraps `ICommanderCategoryService`, caches per commander for 30 minutes, and omits the block below 10 harvested decks or on timeout or failure.
- `DeckComparisonService` parses two decklists, resolves cards via Scryfall, queries Commander Spellbook for both decks, derives comparison context (role counts, mana curves, combo gaps), provides a side-by-side stats table, and generates structured AI prompts with a JSON output schema.
- `CommanderSpellbookService` caches results for 30 minutes and degrades gracefully on API failure.
- `CategoryKnowledgeStore` persists observations through the configured relational provider. SQLite stores `artifacts/category-knowledge.db` by default; Postgres can be selected with `DECKFLOW_DATABASE_PROVIDER=Postgres`.
- **Creator profiles:** Studio’s Creator Profile page (`/creator-profile`) crawls public Archidekt or Moxfield decks for local deck-tendencies analysis. Studio also hosts Creator Style and YouTube Export; the public site no longer hosts the content knowledge base or creator admin pages.

---

## Agent CLI

The [deckbuilding agent guide](docs/agent-deckbuilding.md) documents the
`agent` command group for supervised Commander deck work. Build starts from
sealed commander slots and an incomplete draft, using only an approved pool.
Apply batches that increase the draft count and meet hard constraints. The
final preview and finish both require a legal 100-card deck that meets the
sealed packages and goal targets and has a `Favorable` assessment for every
strategic goal.
Preview checks sealed packages that require Spellbook evidence and stores usable
evidence for apply.
`agent init` returns `UnsupportedGoal` for Build RoleCount, Castability, or
Bracket goals with an `Increase` or `Decrease` direction and neither a floor
nor a ceiling.
A blocked or exhausted run reports its current draft. Build discovery returns only cards in
the approved pool. A truncated search can miss approved cards. Cards outside
the approved pool can never be added.

Use `agent status <runId> --context` at startup and after compaction to read
the sealed objective and revision-specific pool quantities. Plain status keeps
its current response. Reuse the seal between revisions and recompute pool
quantities from the current decklist or fetch fresh context before planning
additions. Match context quantities and decklist by revision. Refresh if
`status.currentRevisionId` differs from `data.context.revisionId`.

Pool entries cover main-deck limits. `AllLegal` has null entries except in
removals-only runs, which list the original main deck. Additions require a
non-removals-only seal and a positive add batch limit. Pool headroom does not
grant permission. See the [context contract](docs/agent-run-context.md) for the
full field and pool rules.

On Linux or WSL, see [how to publish the native Linux CLI](docs/agent-deckbuilding.md#publish-the-linux-cli)
and the [Linux run storage rules](docs/agent-deckbuilding.md#native-linux-run-storage).

Run `dotnet run --project DeckFlow.CLI -- tool <name> [options]` to call a site
service and print one JSON envelope. Run one tool command at a time.
Use `dotnet run --project DeckFlow.CLI -- tool <name> --help` for command help.

The Windows CLI accepts WSL mount paths such as `/mnt/c/decks/spec.json` as
`C:\decks\spec.json`. See the [path rules](docs/agent-deckbuilding.md#set-up-a-run)
for supported environment variables and the `agent reject` exception.

Commander tiers under the December 14, 2026 ruleset are 1 Exhibition, 2 Battlecruiser, 3 Clash, 4 High-Power, and 5 Unlimited. Pass a tier number or current name to `tool analysis`, `tool compare`, or `tool primer`. For example, replace the legacy label `Optimized` with `4` or `High-Power`. Manabase takes numeric overrides from 2 to 5. Cut Lab and `tool bracket --target` also take numeric tiers.

Use `tool primer --bracket 5 --cedh-intent` with your deck input for a competitive primer. `tool bracket` runs the same assessment as the web checker, including the optional `--declared-extra-turn-plan`. If unavailable combo lookup could raise the floor, `data.isProvisional` is `true` and the output warns that the floor may be higher. Bracket, Cut Lab, and Manabase output show the ruleset date. Analysis, Comparison, and Primer packets identify the ruleset by ID.

For supervised runs, an unset bracket means tier 3 for analysis, comparison, and bracket observations. The Game Changer cap is one owner-set number independent of per-tier Game Changer limits. Tier 5 does not imply cEDH intent, which comes only from play experience. EDHREC candidate pages still use the pre-December bracket names.

Re-initialise any run with a missing or different `commanderRulesetId`. Until then, `analysis`, `compare`, `cutlab`, `manabase`, `bracket`, and `candidates` with a sealed bracket refuse to run, even with cached evidence. See the [Commander ruleset for supervised runs](docs/agent-deckbuilding.md#commander-ruleset).

The tool commands share these options. `draft-run-spec` does not accept `--knowledge-source` or require category knowledge.

| Option | Meaning |
| --- | --- |
| `--knowledge-source prod\|local` | **Required where accepted.** Read category knowledge from the live API (`prod`) or local `category-knowledge.db` (`local`). |
| `--data-dir <path>` | Existing local data directory; overrides `MTG_DATA_DIR`. Required through this option or the environment in **both** knowledge modes. Local mode also requires `category-knowledge.db` in this directory, except for `bracket`, `compare`, `diff`, `goldfish` and `draft-run-spec`. |
| `--content-root <path>` | Root containing shipped content and baselines; defaults to the CLI application's base directory (`AppContext.BaseDirectory`). |
| `--pretty` | Indent the JSON envelope; otherwise output is compact. |

Command-specific options follow. Required options are listed separately; all others
are optional. Deck inputs (`--deck`, `--deck-a`, `--deck-b`, `--reference-deck`,
`--moxfield`, `--archidekt`) accept a public deck URL, a text-file path, or `-` for stdin.

| Command | Required options | Optional options |
| --- | --- | --- |
| `draft-run-spec` | `--deck <url\|file\|->`, `--output <path>` | `--include-spec` (adds the run spec to the JSON reply). Writes a new run spec before `agent init`. See [draft a run spec](docs/agent-deckbuilding.md#draft-a-run-spec). |
| `commander-categories` | `--commander <name>` | None. Returns category knowledge for a commander. |
| `category-suggest` | `--card <name>` | `--mode cached\|reference\|tagger\|all` (default `all`); `--reference-deck <input>` (required with `--mode reference`; reference mode only). Suggests categories for a card. The `tagger` mode reads the bundled oracle-tag index. |
| `primer` | `--deck <input>`, `--bracket <bracket>` | `--ai-platform chatgpt\|claude` (default `claude`), `--format <format>` (default `Commander`), `--deck-name <name>`, `--cedh-intent` (tier 5 only), `--sections <id[,id...]>` (default: the bracket's preset). IDs unavailable for the bracket are rejected. Builds a primer prompt packet. |
| `analysis` | `--deck <input>`, `--bracket <bracket>`, `--question <identifier>` | `--card <name>`, `--budget <amount>`, `--export-format <format>`, `--strategy-notes <text>`, `--meta-notes <text>`, `--ai-platform chatgpt\|claude` (default `claude`). `--question` and `--card` accept multiple values via repeated options. Builds an analysis prompt packet. |
| `compare` | `--deck-a <input>`, `--deck-b <input>`, `--bracket-a <bracket>`, `--bracket-b <bracket>` | `--deck-a-name <name>`, `--deck-b-name <name>`, `--ai-platform chatgpt\|claude` (default `claude`). Builds a deck-comparison prompt packet. |
| `bracket` | `--deck <input>` | `--target <1-5>`, `--declared-extra-turn-plan`, `--ai-platform chatgpt\|claude` (default `claude`), `--deck-name <name>`. Classifies a Commander deck and builds a bracket prompt. |
| `goldfish` | `--deck <input>` (one or four) | `--bracket <3-5>` (repeatable, defaults to all three), `--games <100-20000>` (default 2000 per bracket or table), `--seed <integer>` (default 1), `--commander <name>`, `--pod <type,type,type>` (one deck; choose from `aggro`, `midrange`, `combo`, `control`), `--rival-delay <0-8>` (omit to compare delays 0, 2 and 4), `--ai-brief`, `--ai-cards <file>` or `--no-ai-cards` (use only one), `--learn` (one deck), `--threats` (four decks). Simulates one Commander deck against three opponents and returns a Markdown report in `packet`. Models supported life and death triggers, mana-paid activations, and discover. `--ai-brief` prints a prompt for the card lines the simulator cannot read; `--ai-cards` checks, plays and saves the reply. |
| `manabase` | `--deck <input>` | `--mode casual\|focused\|cedh` (default `casual`), `--bracket <2-5>` (otherwise auto-classified when enabled), `--commander <name>` (when selection is required), `--deck-name <name>`, `--commander-by-turn <positive turn>`, `--hold-answer <instant name>`. Analyzes the manabase. |
| `diff` | `--moxfield <input>`, `--archidekt <input>` | `--direction MoxfieldToArchidekt\|ArchidektToMoxfield\|MoxfieldToMoxfield\|ArchidektToArchidekt` (default `MoxfieldToArchidekt`), `--mode Loose\|Strict` (default `Loose`), `--category-sync-mode TargetCategories\|SourceTags\|Combined` (default `TargetCategories`). Produces deck-sync differences and import text. |
| `cutlab` | `--deck <input>` | `--primary-plan <text>`, `--secondary-plan <text>`, `--bracket <1-5>`, `--play-experience <text>`, `--commander <name>` (when selection is required), `--include-sideboard`, `--include-maybeboard`. Recommends cuts; board flags include those cards in the cut pool. |
| `discover` | `--role <key>` and either `--commander <name>` (repeatable, max 2) or `--deck <input>` | `--min-mana-value <number>`, `--max-mana-value <number>`, `--type <type>`, `--oracle-text <phrase>`, `--exclude <name>` (repeatable), `--play-experience casual\|focused\|cedh`, `--limit <1-50>` (default `10`). Finds ranked Commander-legal cards within the deck color identity, with role and category evidence. |

To build the oracle-tag index from Scryfall bulk data, run `dotnet run --project DeckFlow.CLI -- scryfall-oracle-tags`. It accepts `--output <directory>`, `--cache-dir <directory>`, `--refresh` and `--offline`.

The one-deck report includes Deck health. It shows how often you run short of mana or the right colors, have mana but no spells left, or end a turn with at most one card. It also shows cards seen, how often supported combos come together, and how often you recover from a creature wipe. The mana, hand, and combo numbers come from games against opponents who do nothing.

For an experimental four-deck table, run `tool goldfish --knowledge-source local --data-dir <path> --deck a.txt --deck b.txt --deck c.txt --deck d.txt`. Mark the commanders in each list if they cannot be inferred, and use `--games` for games per table; `--bracket`, `--commander`, `--pod`, and `--rival-delay` apply only to single-deck runs. The table uses simple play rules and omits politics, defensive blocking plans, and card effects the simulator cannot read.
Flyers can be blocked by creatures with flying or reach. A spell cast directly off Commander Spock's reveal ability does not fire draw triggers.
Sarah Jane Smith investigates once per turn when her controller casts a historic spell while she is on the battlefield.
The Fourth Doctor lets its pilot play one historic card from the library each turn and makes a Food token for that play.
Table pilots can use instant removal before an eligible commander with an attack trigger attacks. When targeted removal threatens a commander or modeled combo piece, the defending pilot can answer with an affordable counterspell or a protection spell such as [Heroic Intervention](DeckFlow.Core/Goldfish/CardRules/heroic-intervention.json). Only permanents the player controls when the protection spell resolves gain hexproof and indestructible. In the stack pilot, Walking Ballista can respond with lethal damage to a threatened creature before protection resolves.
The table report counts this deck's combo attempts stopped by opponents under per-game interaction.
It also lists modeled win-plan cards, combo lines from the loaded decks, and recognized answers with their table support. Solo and swap reports mark loops that require multiplayer as skipped, even when the deck contains the payoff.
The table simulator plays River's Rebuke-style bounce against one opponent. It returns that player's nonland cards to hand, removes tokens, and moves commanders to their command zone. The table counts the effect as a sweeper.

Rosie Cotton of South Lane creates a Food on entry and can put a +1/+1 counter on another creature for each token you create, including creature and pooled artifact tokens. The table pilot can pay for Walking Ballista's X with spare mana and prioritizes it for Rosie's counters. It can spend spare mana after combat to add more counters at four mana each. When Ballista has enough counters to eliminate every surviving opponent, the pilot spends the required counters after the modeled removal window. Opposing effects that can interfere outside that window can suppress the finish. The table report gives the number of wins closed by Ballista damage within the existing win totals. If a modeled loop supplies the lethal counters, the win counts as a combo. Combo milling earns win credit when the decisive opponent fails to draw from the library that loop emptied.

The table models Dovin's Veto as uncounterable, gives the countered spell's controller the Swan Song Bird, and can sacrifice a nontoken blue creature when Flare of Denial cannot be paid in mana.

[Sheoldred, the Apocalypse](DeckFlow.Core/Goldfish/CardRules/sheoldred-the-apocalypse.json) makes each opponent lose two life per card they draw. The stack pilot queues a separate trigger for each card, even when one spell draws several cards. The trigger affects that opponent without targeting them. [Smothering Tithe](DeckFlow.Core/Goldfish/CardRules/smothering-tithe.json) gives that same player a separate chance to pay two mana per draw and creates one Treasure for each unpaid trigger.

[Niv-Mizzet, Ghost Counsel](DeckFlow.Core/Goldfish/CardRules/niv-mizzet-ghost-counsel.json) can tap to drain each opponent for one and gain one life when eligible to activate. Its controller can spend a life-gain event on that many cards when the resulting life total stays positive and the library has enough cards.

Ral, Monsoon Mage and Archmage of Runes reduce the generic cost of each instant and sorcery by one while they are on the battlefield. Archmage also draws a card for each instant or sorcery you cast, including a cast that is countered. Planeswalkers with known printed loyalty enter with that many loyalty counters, and proliferate adds one to existing loyalty. Ral flips on actual instant and sorcery casts during his turn. On a win, the pilot returns him as Ral, Leyline Prodigy with two loyalty plus the number of eligible spells already cast that turn. His loyalty activations remain unread.

The Third Doctor counts your current noncreature tokens for its power and toughness, including tapped tokens. Tokens animated as creatures stop contributing while animated. Its pilot chooses Treasure on entry by default, Food when low on life with mana available, or a Clue when out of cards in hand with mana available.

Astrid Peth creates Food on entry and attack and explores when her controller sacrifices a Clue or Food. The pilot keeps revealed nonlands on top. Belladonna Took rewards the first three token entries each turn with life, a draw, and a +1/+1 counter on each controlled creature, in that order.

[Feast of Sanity](DeckFlow.Core/Goldfish/CardRules/feast-of-sanity.json) and [Confessor](DeckFlow.Core/Goldfish/CardRules/confessor.json) trigger for each actual discarded card. At the table, Feast targets a legal opponent if possible, then its controller. An illegal target on resolution prevents both damage and life gain. In solo play, multiple triggers aimed at the same rival stay aimed there even if the first eliminates that rival. [Tinybones, Pocket Nuisance](DeckFlow.Core/Goldfish/CardRules/tinybones-pocket-nuisance.json) deals damage once per player who discards one or more cards together. Tinybones also makes each opponent with cards in hand discard one when it enters. Cycling, Blood, and cleanup discards feed these abilities. Milling and London mulligan bottoming do not. During cleanup a player already at the hand limit declines optional life payments to draw. This breaks the discard and redraw cycle with Confessor, Niv-Mizzet and a graveyard shuffle. Other players still make their own draw choices.

The Goldfisher can model [one printed instruction](docs/goldfish-card-rules.md#individual-instructions) in JSON while keeping the other effects on the same line. It models [equipment](docs/goldfish-card-rules.md#equipment) in JSON, including equip costs, haste, shroud and hexproof.

[Urza’s Saga](docs/goldfish-card-rules.md#land-sagas) gains mana and Construct abilities as its chapters resolve. The stack pilot can use the Construct ability while the final chapter is pending. The search checks printed mana costs, so an artifact with no mana cost or a cost of `{X}` does not qualify.

Lands that become creatures keep their land abilities and lose temporary creature traits at cleanup. The Goldfisher reads [activated land abilities](docs/goldfish-card-rules.md#activated-land-abilities), [fetch land abilities](docs/goldfish-card-rules.md#fetch-lands) and [channel abilities](docs/goldfish-card-rules.md#channel-from-hand) from JSON. The pilot pays for channel and discards the land before opponents can respond. Sacrifice costs are paid before opponents can respond, and the pilot can spend leftover mana on Treasure after combat. Land searches use land subtypes, and only a land’s own mana abilities can pay for spells. The stack pilot allows responses after activation costs are paid, including for proliferate. It checks permanent and graveyard targets again on resolution.

The Goldfisher reads [printed permanent abilities](docs/goldfish-card-rules.md#printed-permanent-abilities) from JSON, including counter triggers, Food costs and token replacements. The Took and Vending Machine combo shortcut checks for active abilities and the correct payment and draw amounts. Counter targeting considers the source’s colors and types when checking protection. Pending explore abilities still reveal a card after the source leaves the battlefield. It uses [spell resolution rules](docs/goldfish-card-rules.md#operation-reference) to select cards for Silundi Vision, Experimental Augury and Expressive Iteration. It uses [JSON for conditional rituals](docs/goldfish-card-rules.md#rituals-and-additional-casting-costs), including threshold, graveyard counts and sacrifice costs. It records payment colors for [Sunburst](docs/goldfish-card-rules.md#charge-counters-for-mana) before responses. It reads [all ten Talismans](docs/goldfish-card-rules.md#mana-with-a-damage-cost) from JSON and accounts for colored mana damage when planning rituals. It also reads [12 land entry triggers](docs/goldfish-card-rules.md#land-entry-triggers) for gaining life, scrying and surveilling. In a one-deck game, a refused payment that leaves the game unchanged ends that casting attempt so the turn can continue.

Both table schedulers can cast [counterspells](docs/goldfish-card-rules.md#counterspells) for free with a commander in play when the printed rule allows it. An Offer You Can’t Refuse gives the targeted spell’s controller two Treasures on resolution.

At the beginning of combat, the table stack pilot can respond to a commander with an attack trigger before attackers are declared. The defending spell can be answered, and the pilot checks which creatures can still attack after the stack clears.

The table stack pilot considers countering overloaded bounce when it would return a commander or combo piece. The overload cost does not change the spell’s mana value.

The table stack pilot collects attack effects and searches from all declared attackers before resolving them. A spell cast by an attack trigger can resolve before the next trigger. A creature that enters during that sequence misses the attack declaration.

The internal solo stack pilot schedules spells, entry and attack triggers, and responses. A free spell cast during a trigger waits for that trigger to finish. New listeners miss earlier entries and attacks. The pilot treats a rival counter attempt as an instant with unknown mana value. The attempt spends the rival’s modeled answer without creating a card or firing cast triggers. A real protection spell must resolve to stop it.

For combo attempts, the solo stack pilot checks affordability up front and pays separately as it casts each spell. It stops when an essential piece is lost. Rivals get at most one modeled answer to the line. A counter requires a counterable spell. Removal requires a permanent already in play. The pilot rechecks the recipient before a hexproof grant resolves. Solo combo defense supports simple temporary grants and modeled team protection. It skips unsupported conditional or compound protection spells.

The solo pilot places simultaneous triggers in the pilot’s chosen order. A trigger created during resolution goes above the remaining triggers. Solo play still counts each event once, including events with no listeners. Games that exceed the stack safety limits are marked incomplete and excluded from outcome totals. The public simulator keeps its existing scheduler.

The [shared stack experiment](docs/goldfish-stack-evaluation.md#s4-priority-and-imported-readings) can run profiled decks internally. The pilot checks lethal poison after an effect finishes resolving, alongside other player losses. It also reconsiders legal land and spell plays when combat changes the hand. The public Goldfisher still uses the existing scheduler. Both engines now distinguish mana-only and already-resolved land abilities from potential combo responses on several common lands. Both can start the Lonis and Extruder loop with a Clue, Blood, Food or Treasure token. Both can also repeat Rosie Cotton’s counter ability with Lonis before choosing a different legal creature. A mandatory loop with no exit counts as a draw. The pilot can activate Walking Ballista in response to a supported player hexproof spell. [The Cabbage Merchant](docs/goldfish-card-rules.md#opponent-casts-and-native-abilities) creates Food, sacrifices it when creatures hit you and can tap two Foods for mana. Springleaf Drum now accounts for both tap costs when planning rituals. JSON also defines all five Medallions’ color discounts and [entry conditions for 41 lands](docs/goldfish-card-rules.md#land-entry-conditions). Both engines read embedded JSON for spell discounts, Food creation and [bonuses for specific creature types](docs/goldfish-card-rules.md#embedded-creature-bonuses). Doctor Doom’s alternate win now accounts for the last draw and life loss. With one life and more than one card left, the pilot declines the activation.

Table simulations recognize three-color mana choices when checking whether an opposing land can interfere with a finish. Catalog attempt tracking includes specialized artifact and token combos once the player commits, even if an opponent interrupts them.

[Haliya](DeckFlow.Core/Goldfish/CardRules/haliya-guided-by-light.json) counts life gained this turn when the end-step draw resolves. [Lotho](DeckFlow.Core/Goldfish/CardRules/lotho-corrupt-shirriff.json) tracks each player’s second spell separately. [Zuran Orb](DeckFlow.Core/Goldfish/CardRules/zuran-orb.json) sacrifices the land before opponents can respond. [Enduring Tenacity](DeckFlow.Core/Goldfish/CardRules/enduring-tenacity.json) returns as a noncreature enchantment only if the same card is still in the graveyard when the trigger resolves.

[Spell modes and creature targets](docs/goldfish-card-rules.md#spell-modes-and-creature-targets) cover Flame of Anor, Light of Hope, Izzet Charm, Stealth Mission, Temur Battle Rage and Chandra’s Ignition. A removal mode consumes the spell’s choice, including on copies. The stack pilot resolves double strike in separate combat damage steps. The default table simulation estimates both hits in one step.

The simulator handles Will of the Jeskai’s hand exchange once and checks other lands for fast lands. Evolving Wilds and Terramorphic Expanse can fetch a tapped basic. Creature sweeps skip creatures already removed during the sweep.

The Goldfisher recognizes Transmute on all 14 cards in the tested card set from the printed ability alone. It spends spare main-phase mana to discard the source, find a card with the same mana value and shuffle. See [supported costs and selection order](docs/goldfish-card-rules.md#transmute).

Use `--card-rules <folder>` with `tool goldfish` or `tool swap-test` to load [local card rules](docs/goldfish-card-rules.md) without rebuilding. Bundled rules cover The Seriema, Rutherford, Upgraded Ensign, Genesis Device, Soul’s Attendant, Authority of the Consuls, Rhystic Study, Esper Sentinel, Urza, Lord High Artificer, Thousand Moons Smithy, Archmage Emeritus, Storm-Kiln Artist, Kambal, Consul of Allocation, The Queen of Dale, Uthros Research Craft, Lieutenant Commander Data and Ral, Crackling Wit. [Opponent searches and draws](docs/goldfish-card-rules.md#opponent-searches-and-draws) cover Archivist of Oghma and Gleaming Splendor. Archivist now triggers when a rival searches in any phase, including a failed find. Shuffling alone does not trigger it. [Constructs and Gnome Soldiers](docs/goldfish-card-rules.md#scaling-tokens) update their power and toughness as the board changes. [Opponent payments](docs/goldfish-card-rules.md#opponent-payments) use the actual caster’s spare mana in table games. [Creature-entry rules](docs/goldfish-card-rules.md#creature-entry) can draw cards or gain life when another creature enters under any player’s control. Searches accept printed subtypes such as Goblin. Entry actions also run on attacking creature copies and repeat for eligible entries with [Gandalf the White](DeckFlow.Core/Goldfish/CardRules/gandalf-the-white.json). The pilot can use Gandalf or [High Fae Trickster](DeckFlow.Core/Goldfish/CardRules/high-fae-trickster.json) to cast one eligible permanent in response per turn. [Chimil](DeckFlow.Core/Goldfish/CardRules/chimil-the-inner-sun.json) protects spells in solo and table games while it remains on the battlefield. The stack pilot checks that protection again when a counterspell resolves. See [spell triggers](docs/goldfish-card-rules.md#spell-triggers) for cast and copy events, opponent reactions and artifact-based power. [Activated draw and search](docs/goldfish-card-rules.md#activated-draw-and-search) covers Captain Sisay, Mind Stone and Lieutenant Commander Data. Data can remove different kinds of counters across multiple creatures. Use [source counter rules](docs/goldfish-card-rules.md#source-counters) for spell-triggered power, charge or loyalty counters. Omit the option to return to the bundled selection.

Goldfish also applies card-specific behavior outside the generic Oracle parser. A card's simulation note describes the supported action or choice. The [mana rules](docs/goldfish-card-rules.md#mana-with-a-damage-cost) can report full coverage when the entire front face matches a reviewed rule. Rain of Filth grants its ability only to lands controlled when it resolves. Coverage can remain partial when a specialized handler plays only part of an ability. The pilots select modes and targets heuristically. They do not simulate every legal line or response window.

Urza, Lord High Artificer creates a Construct each time he enters the battlefield. Its power and toughness follow the current artifact count, including the Construct itself. The bundled token description also validates the Construct ability on Urza’s Saga, even if a local file disables Urza himself. His [artifact mana rule](DeckFlow.Core/Goldfish/CardRules/urza-lord-high-artificer.json) lets the pilot choose between a granted blue mana ability and an artifact’s own output. Both use the same physical tap. His five-mana ability shuffles and exiles the top card on resolution. The pilot can play that card separately this turn, subject to cast timing and available land plays. Other supported interactions include graveyard recursion, land entry and channel decisions, magecraft, storm, counter placement, and defensive phasing.

[Starving Revenant](DeckFlow.Core/Goldfish/CardRules/starving-revenant.json) checks descend eight when a card is drawn and again when its drain resolves. It counts permanent cards from modeled discards, mill, surveil, sacrifices, destruction and countered spells, including lands. Mulligan bottoming, tokens, bounce and exile do not count. When surveilling, Revenant keeps a graveyard reshuffler if drawing it leaves the pilot alive. Otherwise it tries to reach the threshold and draw one card. With Niv-Mizzet, Ghost Counsel, each drain needs a real draw and a living target. The pilot can discard spare permanents through [Skirge Familiar](DeckFlow.Core/Goldfish/CardRules/skirge-familiar.json) or ready, affordable outlets such as [Bog Witch](DeckFlow.Core/Goldfish/CardRules/bog-witch.json) to reach eight before Niv’s tap ability resolves. The pilot avoids discarding a graveyard reshuffler to meet that threshold. [Combo policy](docs/goldfish-card-rules.md#combos-that-resolve-one-effect-at-a-time) keeps finite combinations in search priorities while requiring their actual effects to win.

[Ulamog, the Infinite Gyre](DeckFlow.Core/Goldfish/CardRules/ulamog-the-infinite-gyre.json) shuffles the cards still in its owner’s graveyard into their library when the trigger resolves. Ordinary Altar of the Brood triggers can mill a card with this ability. The combo shortcut still declines to assume that library will stay empty. Annihilator makes the defending player sacrifice four permanents if available. The cast trigger that destroys a permanent remains unmodeled.

With Skirge Familiar in play, the pilot can discard a spare card for black mana before casting when enough legal discards would fund an available spell or combo. The pilot keeps the intended spell, reserved answers, and known combo pieces in hand. Each activation resolves its discard triggers before the pilot checks the plan again. If the spell is already affordable, the pilot saves the discard. Bog Witch uses a real black mana source, taps while ready, and discards a spare card before adding three black mana. The payment forecast removes the seed source before checking the spell or combo. The pilot tries shorter sequences first, exploring up to 128 payments before checking longer runs from a single repeatable ability. It preserves mana held for answers when preparing descend eight.

Martha Jones investigates on entry. Her [Clue sacrifice rule](DeckFlow.Core/Goldfish/CardRules/martha-jones.json) lets the pilot spend a Clue before combat to make Martha and up to one other creature unblockable that turn. If the chosen target becomes illegal, the entire trigger fails.

With a Clue in play and a live Extruder, a matched Lonis, Genetics Expert and Extruder line can replenish that Clue and add counters to an existing Walking Ballista. With Altar of the Brood, the line mills opponents through their remaining libraries. They lose when they try to draw from their empty libraries. The mill is skipped when remaining cards such as Ulamog, the Infinite Gyre have unresolved reshuffle effects.
With Bristly Bill, Spine Sower, the table pilot can pay {3}{G}{G} to start a matched Lonis line if Lonis already has at least five +1/+1 counters. Academy Manufactor or Jaheira funds each repeat. The pilot uses the bounded line when an existing Walking Ballista with a counter can deal lethal damage or an existing Altar of the Brood can mill the opponents through their remaining libraries. Opponents can respond with eligible removal. The pilot skips the shortcut when unresolved effects could change the result.
In ordinary play, Lonis evolves when another friendly creature enters with greater power or toughness. A batch of +1/+1 counters investigates that many times, with a separate token-entry event for each investigation. Sacrificing a Clue gives a counter to another eligible friendly creature when one is available. Bristly Bill can add a counter to a friendly creature on landfall and pay {3}{G}{G} to double the counters already on friendly creatures. Extruder pays its {4} echo cost or is sacrificed at the next upkeep. Its ordinary activation can sacrifice an expendable artifact to add a counter to an eligible creature. In table games, Altar of the Brood also mills for ordinary land, card, and token entries. This milling stops at an unresolved graveyard replacement or reshuffle effect in the target library. Jaheira lets untapped tokens pay green mana when their tap ability is available. The pilot tries a payment that preserves Treasures before using their sacrifice ability for flexible colors.
After combat, the table pilot saves surplus Food once it has recovered its starting life, unless gaining life or sacrificing Food triggers a modeled ability. Unspent resources remain available for other plays such as growing Walking Ballista.
[Milling on entry](docs/goldfish-card-rules.md#milling-on-entry) uses the same JSON ability for normal play and combo eligibility. Disabling Altar of the Brood removes it as a mill payoff.

[Counter damage](docs/goldfish-card-rules.md#damage-from-counters) uses the printed X cost and activation costs. In the stack pilot, opponents can respond to a paid counter increase. Walking Ballista can fire in response to a hexproof spell until protection resolves.

[Counterspell rules](docs/goldfish-card-rules.md#counterspells) distinguish countering a spell from returning it to hand. The stack pilot checks live protection at resolution and can counter other counterspells.

[Removal rules](docs/goldfish-card-rules.md#removal-effects) describe what happens after a target is shuffled, destroyed, returned or exiled. Rapid Hybridization still creates a token when an indestructible creature survives.

[Phasing and combat responses](docs/goldfish-card-rules.md#phasing-and-combat-responses) cover Slip Out the Back, U.S.S. Defiant, Mirror Migrant, Aetherize and Teferi’s Protection. Phasing in preserves counters without repeating entry triggers.

[Creatures entering attacking](docs/goldfish-card-rules.md#creatures-entering-attacking) covers Winota and U.S.S. Stargazer. Their triggers resolve before blocks and the new attackers join combat without triggering another attack.

[Token replacement rules](docs/goldfish-card-rules.md#token-replacements-and-choices) choose how to replace a batch of tokens or each matching token. The Third Doctor now uses the same noncreature token bonus for combat and for individual power and toughness checks.

[Investigation loops](docs/goldfish-card-rules.md#investigation-loops) use configurable stopping goals. When legal, the pilot ends the repeat by putting a counter on another creature. A forced loop with no exit draws the game.

[Bounded combo loops](docs/goldfish-card-rules.md#bounded-combo-loops) register five combinations by role. The table checks live abilities, payments and a payoff before repeating a loop. Lonis and Extruder alone can no longer win on the catalog label.

[Loyalty abilities](docs/goldfish-card-rules.md#loyalty-abilities) for Ral, Crackling Wit and two Chandra cards now come from ordered JSON choices. The pilot pays loyalty before opponents respond.

[Loyalty targets and related triggers](docs/goldfish-card-rules.md#loyalty-targets-and-related-triggers) cover both Jace cards, Ral, Storm Conduit and Tezzeret, Cruel Captain. Triggering an ability and paying for a loyalty action are independent.

[Repeatable untap finishes](docs/goldfish-card-rules.md#repeatable-untap-finishes) use JSON abilities for the land untapper, creature reset, damage source and scaling mana. The pilot checks for positive net mana and a surviving board after responses.

[Token mana grants](docs/goldfish-card-rules.md#token-mana-grants) let ready tokens tap for the printed mana type. A Treasure with multiple tap abilities pays only once.

[End-step conditions](docs/goldfish-card-rules.md#end-step-conditions) check counters for Lux Artillery and Lasting Tarfire, planeswalker entries for Oath of Chandra, and each opponent's draws and land entries for Smuggler's Share.

[Wan Shi Tong, Librarian](DeckFlow.Core/Goldfish/CardRules/wan-shi-tong-librarian.json) gains a +1/+1 counter and draws once per opposing library search, including failed finds. Its X entry ability remains unmodeled.

[Removal selection](docs/goldfish-card-rules.md#removal-and-death-triggers) avoids lethal death triggers such as Zulaport Cutthroat's drain and keeps looking for another playable spell.

[Creature subtype sweeps](docs/goldfish-card-rules.md#creature-subtype-sweeps) choose a group on cast. Crux of Fate can destroy Dragons or non-Dragons, and copies keep that choice.

[Variable sweep costs](docs/goldfish-card-rules.md#variable-sweep-costs) keep X and its payment with each Sickening Dreams or Toxic Deluge cast. Automatic play checks which creatures would die at each X and reserves life and cards for the payment. Table reports list both as supported board clears when their rules are enabled and match. Threat discovery and confirmation use the same repeatable untap setting as the main simulation.

[Spell resolution rules](docs/goldfish-card-rules.md#copies-and-hand-replacement) configure delayed copies and bottoming spare lands to draw replacements.

[Reanimation and Aura attachments](docs/goldfish-card-rules.md#reanimation-and-aura-attachments) track the chosen creature for Reanimate and Animate Dead through responses and zone changes.

[Hand exchanges](docs/goldfish-card-rules.md#optional-hand-exchange) let each player choose independently whether to discard and draw. The pilot considers the size of each hand and library. Snort can be cast with flashback and damages accepting opponents after the draws. Raphael’s Technique offers seven cards for its regular cost.

[Opponent cast triggers and player hexproof](docs/goldfish-card-rules.md#opponent-cast-triggers-and-player-hexproof) use shared wording rules. A pending hexproof spell still gives opposing players a chance to respond.

[Storm](docs/goldfish-card-rules.md#storm-copies) counts previous casts from every player. The stack pilot handles each copy separately and rechecks its targets.

[Modal and overloaded removal](docs/goldfish-card-rules.md#modal-and-overloaded-removal) covers Cyclonic Rift and the artifact destruction mode of Untimely Malfunction.

[Equipment rules](docs/goldfish-card-rules.md#equipment) support different costs for equipping planeswalkers and creatures. Luxior tracks counter changes and the equipped permanent’s current types.

[Graveyard play](docs/goldfish-card-rules.md#playing-cards-from-the-graveyard) tracks the actual card milled by Tablet of Discovery and the per-turn permission from Lurrus. The pilot can cast Galvanic Iteration from the graveyard for its flashback cost and exiles it even if countered.

[Spacecraft triggers](docs/goldfish-card-rules.md#spacecraft-triggers) configure attacks, entry and death triggers, and combat damage for Dawnsire, Defiant, Enterprise-C, Enterprise-E and Prometheus. Simultaneous deaths across the table finish before a death trigger resolves.

[Shared combat and timing keywords](docs/goldfish-card-rules.md#shared-combat-and-timing-keywords) support combined strike keywords in the stack pilot and variable printed instant and sorcery discounts.

When deciding whether to pay life for cards, the pilot accounts for pending draws, direct life losses and opposing draw triggers. A second-card trigger counts only if the planned draws cross the second draw of the turn.

[Ritual planning](docs/goldfish-card-rules.md#rituals-and-additional-casting-costs) reserves separate creatures for Culling the Weak and Diabolic Intent. A creature token created by the first sacrifice can pay the second. The pilot leaves Songs of the Damned in hand when the graveyard has no creatures.

[Additional costs and split spells](docs/goldfish-card-rules.md#additional-costs-and-split-spells) cover Diabolic Intent, Beseech the Mirror without bargain, March of Wretched Sorrow without exiling cards and the Revenge half of Revival // Revenge.

[Token and first-main rewards](docs/goldfish-card-rules.md#token-and-first-main-rewards) distinguish Belladonna Took's individual resolutions from Mister Fantastic's batch draw. JSON also controls Blind Obedience's tapped entries and extort, and the Treasure and draw choices for Black Market Connections.

[Historic plays and library choices](docs/goldfish-card-rules.md#historic-plays-library-choices-and-token-effects) use JSON for The Fourth Doctor's Food trigger, Teshar's graveyard targets, creature searches with X, and choices for Sensei's Divining Top and Sylvan Library. Top ranks all three cards. Library considers every card drawn this turn that has stayed in hand.

[Artifact combat and casting permissions](docs/goldfish-card-rules.md#artifact-combat-and-casting-permissions) cover Antagonist Incorporator's Borg, Jefferies Tube's evasion ability, Federation Resupply from the graveyard and Zefram Cochrane's top-card casts.

[Counter-based transformation](docs/goldfish-card-rules.md#transforming-after-a-mana-payment) checks actual mana spent for The Emperor of Palamecia and resolves the back face's attack trigger using the current graveyard.

[Class levels and counters](docs/goldfish-card-rules.md#class-levels-and-counters) cover hand size, paid level changes, counter transfers, vanishing and additional triggers from Harmonic Prodigy and Veyran.

[Transforming and copying spells](docs/goldfish-card-rules.md#transforming-and-copying-spells) covers Ral’s coin flips and loyalty, Casal’s combat transformation, Stella Lee’s spell copies and Vivi’s mana ability.

[Malakir Rebirth](docs/goldfish-card-rules.md#temporary-death-triggers) checks its creature target before the life loss and grants a death trigger until end of turn. The card returns tapped only if it stayed in the graveyard.

[Responses that affect players](docs/goldfish-card-rules.md#responses-that-affect-players) cover targeted discard, promised gifts and restrictions on casting spells after Silence resolves.

[Life payments and optional costs](docs/goldfish-card-rules.md#life-payments-and-optional-costs) cover K’rrik, offspring, Doctor Doom and harnessing the Mind and Soul Stones.

The experimental table stack keeps mana through responses within one step and clears unspent mana when that step ends. Cleanup checks for deaths and waiting triggers after damage and temporary effects expire. If players receive priority, cleanup repeats.

The [JSON card guide](docs/goldfish-card-rules.md) shows how to add a rule for an existing mechanic. The [Goblin Matron example](DeckFlow.Core.Tests/Goldfish/Fixtures/LocalAuthor/goblin-matron.json) runs from a local folder under both schedulers. The simulator no longer reserves card names in C#. Shared parsing still owns individual abilities such as transmute.

Goldfish recognizes the [printed Food and Treasure reminders](docs/goldfish-card-rules.md#which-lines-qualify) in Oracle text and both singular and plural owner wording for Aetherize. It also recognizes the storm emblem reminder on Ral, Crackling Wit. Combat forecasts respect defender and blocking restrictions. A modal land can use its life payment only when the cost matches the printed back face.

[Draw activations](docs/goldfish-card-rules.md#life-payments-and-optional-costs) can include life loss and an empty-library victory check. Infinite mana alone cannot supply creature counters, life or sacrifices for repeated draws.

[Attack transformations](docs/goldfish-card-rules.md#transforming-and-copying-spells) specify payment, recipients, temporary bonuses and whether the permanent turns back at upkeep.

[Transform rules](docs/goldfish-card-rules.md#transforming-after-a-mana-payment) can specify a back-face attack ability. [Coin flips](docs/goldfish-card-rules.md#transforming-and-copying-spells) define their cast condition, both outcomes and the loyalty bonus in JSON.

[Scaling tokens](docs/goldfish-card-rules.md#scaling-tokens) use a shared JSON catalog for colors, subtypes and size. Bounce decisions account for the size each surviving token would have after all targets leave.

[Targeted stack spells](docs/goldfish-card-rules.md#targeted-stack-spells) define how many targets a bounce or blink spell needs. Each target is checked again on resolution. River’s Rebuke checks the targeted player for hexproof and protection.

Spacecraft check their current charge counters. [The Eternity Elevator](DeckFlow.Core/Goldfish/CardRules/the-eternity-elevator.json) can produce one color per tap at 20 or more charge counters. [Exploration Broodship](DeckFlow.Core/Goldfish/CardRules/exploration-broodship.json) can cast a permanent from the graveyard at eight or more charge counters, sacrificing a land as an additional cost. [K’Vort-Class Raider](DeckFlow.Core/Goldfish/CardRules/k-vort-class-raider.json) protects itself and your creatures during your turn.

[Table casting restrictions](docs/goldfish-card-rules.md#casting-restrictions) apply from live sources. The pilot checks planned ritual and combo casts before paying. Eidolon of Rhetoric limits every player to one spell per turn. Deafening Silence and Ethersworn Canonist limit their specified spell categories. Drannith Magistrate restricts opposing casts to cards in hand, and Voice of Victory and Grand Abolisher stop opposing spells during their controller’s turn. Grand Abolisher’s activated-ability restriction remains unmodeled.
Winota looks at six cards for each declared non-Human attacker. An eligible Human can enter tapped and attacking the chosen defender with indestructible through the end of the turn. The other cards go to the bottom in random order.
Prologue to Phyresis seeds poison on every living opponent before its draw. Proliferate adds poison only to opponents who already have it. Tekuthal doubles those proliferate actions. Radstorm's base proliferate is modeled, while its Storm copies require separate stack handling.

In ordinary play, Peregrin Took adds one Food to each token creation event and can sacrifice three Food to draw a card. When Academy Manufactor is also in play, the pilot applies Took's replacement first. Peregrin Took and Nuka-Cola Vending Machine can spend three Food on a draw and create three tapped Treasures plus three tapped replacement Food. With Rosie and a surviving Walking Ballista, those tokens can build a lethal counter pile. With Altar of the Brood they mill six cards from each opponent per draw. The table pilot requires the remaining draws for the full line and checks supported removal before the first activation. Altar milling uses the same reshuffle guard.

The Nuka-Cola Vending Machine, Academy Manufactor, and Extruder line uses one live Food, including a tapped Food. Each paid activation returns tapped Food, Clue, and Treasure and puts a counter on a live creature. A live Walking Ballista can spend its counters on lethal damage. Altar of the Brood mills three cards per opponent per confirmed iteration and uses the same reshuffle guard.
The proof uses the normal table removal response window. It can use Extruder on the turn it enters or after its echo cost has been paid.

[Ominous Seas](DeckFlow.Core/Goldfish/CardRules/ominous-seas.json) gains foreshadow counters from draws and proliferate. The pilot removes eight counters before opponents can respond. The ability creates an 8/8 blue Kraken on resolution even if the enchantment has left play. Cycling uses the existing leftover-mana policy.
Lotus Cobra adds one mana of any color on landfall. The pilot chooses Treasure for Tireless Provisioner's landfall trigger.

Code that calls the table simulator can set `TableOptions.EnableRepeatableUntapFinish` for controlled experiments. It checks whether Argothian Elder and Staff of Domination can use two lands already in play to fund repeated Goblin Sharpshooter pings. The check uses the table’s existing removal window and skips unresolved attachment, land, targeting, and response cases. The option defaults to off.

In both goldfish modes, unspent mana expires between modeled phases and steps, and spell counts reset at the start of each player’s turn.
Paired swap tests break simulation ties by card slot so renaming a card alone does not reorder tied choices.
Swap confirmation always measures opponent win rate at normal pace. Delayed opponents are reported as sensitivity scenarios.
Confirmed solo and normal-pace estimates use matched game outcomes and report paired confidence bounds.
The primary verdict checks the full solo interval against a one-percentage-point tolerance.
For matched replacement slots, solo confirmation also reports how many pairs accessed a swapped card by the tested turn.

In an Analyze run or a Tune run with an incoming card pool, use
`agent observe <run-id> <revision-id> swap-test --input swaps.json` to compare swaps against a saved revision.
Put the file directly in `DECKFLOW_AGENT_INPUT_DIR` using the schema below. Each file can include up to 20 variants.

```json
{"variants":[{"swaps":[{"out":"Arcane Signet","in":"Esper Sentinel"}]}]}
```

The comparison uses the revision's commander and the run's protected cards and bracket. `--seed` defaults to 1.
A full split-card name preserves both faces during lookup.
The run must allow card names to Scryfall and Commander Spellbook. Each completed comparison is stored as
evidence with the standalone swap-test measurements and verdict. Repeating a request resolves the current
card and combo facts again and charges one observation.
Exposure includes opening hands and cards reached through draws, explicit reveals, selected searches, or play from the top.
The paired interval includes every confirmed game.
In table goldfish, Swords to Plowshares gives the exiled creature’s controller life equal to its power at resolution.
Cyclonic Rift can return one opposing nonland permanent for `{1}{U}`. During its
own main phase, the table pilot can pay `{6}{U}` to return every opposing nonland
permanent without targeting when overload offers a stronger bounce. The model uses
its existing ownership and command-zone choices.
Casal can pay `{1}{G}` on attack to transform in place, boost other legendary
creatures for the turn, and return to its front face at upkeep. In table combat,
trample assigns lethal damage to the modeled single blocker and can carry
excess damage to the defending player.
Positive deathtouch damage destroys a creature unless it is indestructible.
A trampler with deathtouch can assign one damage to its blocker and the
remainder to the defending player.

Cyberdrive Awakener turns existing noncreature artifacts into 4/4 creatures through end of turn and grants flying to your other artifact creatures while it stays in play.
Decks with this animation track modeled Clue, Food, Blood, and Treasure tokens individually through combat, untapping, and sacrifice.
Nuka-Cola Vending Machine makes Food and creates tapped Treasure when you sacrifice Food. Academy Manufactor preserves the creation event’s tap state when replacing a Clue, Food, or Treasure with one of each.
A sacrifice cost that requires no tap can use tapped artifact tokens, including Constructs.
The [conditional mana rules](docs/goldfish-card-rules.md#conditional-mana) use the current battlefield. Mox Amber uses the printed mana colors of controlled legendary creatures and planeswalkers. Mox Opal counts actual artifact cards and tokens. Reserving mana accounts for artifacts spent to pay the current cost. Alternate color indicators still require source color metadata.
Delighted Halfling makes unrestricted colorless mana or colored mana for a legendary spell. Only a spell paid for with its colored-mana ability gains counter protection.
Ritual forecasts preserve the source of each untapped mana ability when reserving an answer. Tapping a multi-mana artifact leaves only the mana it produced in the pool. Tablet of Discovery can tap for one red or for two red restricted to instant and sorcery spells. Urza, Lord High Artificer can tap an untapped artifact for blue mana, including a newly controlled artifact creature. The planner considers ordinary Treasure spending and combinations of alternative artifact mana abilities. It checks up to 64 combinations for each number of artifacts switching modes.
Smothering Tithe triggers on real opponent draws in a four-deck table. The drawing seat pays two when it can preserve its reserved mana. Otherwise the Tithe controller creates a Treasure.
Reki, the History of Kamigawa draws on legendary casts, including casts that are countered. Mister Fantastic, Reed Richards can draw once for each token-entry batch and declines the draw when the library is empty.
Bilbo, Fellow Conspirator adds one Treasure for each Food in the same creation batch and preserves the batch tap state. Samwise Gamgee creates Food when another nontoken creature enters under your control. His [recovery ability](DeckFlow.Core/Goldfish/CardRules/samwise-gamgee.json) targets a historic card in your graveyard and costs three Foods. In the stack pilot, sacrifice triggers resolve before the card returns to your hand.

Goldfish describes the once-per-turn historic spell trigger in both exact readings and estimates. The goldfish reading brief supports approximate readings for effects it cannot express exactly. Exact readings take precedence. The accuracy check covered only the kinds of effects in one deck, and the reader refuses effect and trigger pairs that failed. An approximate card is checked only when every approximate effect on it was checked.

The simulator tracks Clue (two mana to draw), Food (two mana to gain three life), Blood (one mana to discard and draw), and Treasure (spent for mana). Effects can respond to tokens being made or sacrificed. Cost reductions lower generic mana for the chosen spell types after commander tax. Opponent-cast effects use actual casts at a four-deck table and an assumed cast rate in one-deck pods. They do nothing in the solo run.

Reports show approximate cards and their reasons separately from exact coverage. With approximate cards in play, the report gives low and high win-rate scenarios using the same shuffles. Four-deck scenarios use low amounts for all seats, then high amounts for all seats. The true win rate can lie outside the scenarios because more of an effect can be worse.

Add `--learn` with one deck to practice new choices and compare them with today’s play on fresh games. This can take several minutes.

With four decks, add `--threats` to see which opposing cards cost each deck wins and which own cards, when drawn early, go with a smaller or larger cost from each opposing card. It plays about a million additional games and can take several minutes.

The `bracket`, `manabase` and `cutlab` JSON responses include the Commander ruleset ID and effective date.

Discovery roles: `ramp`, `draw`, `interaction-targeted`, `interaction-mass`,
`protection`, `engines`, `payoffs`, `wincons`, `tutor`, `recursion`, and `stax`.
`--type` matches either face; land exclusion uses the front face (transform/MDFC spells with land backs are kept).
Lands are assigned only the `lands` Cut Lab role, so `--type Land --role ramp` returns no plain lands.
Discovery uses bounded Scryfall search and category knowledge; results include scanned
and excluded counts, truncation diagnostics, and ranking evidence. An empty successful
search returns zero candidates; input, provider, and knowledge failures return error
envelopes, not empty successes. The envelope's `packet` is null.

```bash
dotnet run --project DeckFlow.CLI -- tool discover --commander "Kinnan, Bonder Prodigy" --role ramp --type Artifact --knowledge-source local --limit 5
```

The `manabase` response includes `data.effectiveMode` (`casual`, `focused`, or `cedh`), reflecting the mode actually run. When focused mode is disabled, `--mode focused` runs Casual and adds the envelope warning "Focused mode is disabled; Casual mode ran instead."

Environment variables:

- `MTG_DATA_DIR`: fallback existing data directory when `--data-dir` is omitted.
- `DECKFLOW_AGENT_API_URL`: prod API base URL; defaults to `https://www.deckflow.gg`
  when unset or blank. Must be an absolute HTTPS URL that does not redirect (plain HTTP only for a loopback address); surrounding whitespace is trimmed.
- `DECKFLOW_AGENT_API_KEY_FILE`: path to a private UTF-8 file of at most 4096 bytes
  containing the site's configured key. For supervised runs, place it at
  `<private-dir>/agent-api.key` with mode `0600` and use the launcher. On WSL, keep
  this private directory on a WSL-native filesystem (e.g. under `$HOME`) or a DrvFs
  mount with `metadata` enabled. Runs without a key file can still use
  private directories under `/mnt/<drive>/`.
- `DECKFLOW_AGENT_API_KEY`: direct CLI key override when nonblank. The supervised
  launcher refuses this variable even when empty. The CLI trims the effective key.
  Local mode does not require an API URL or key.

For example, with `MTG_DATA_DIR` pointing to an existing directory containing local knowledge:

```bash
dotnet run --project DeckFlow.CLI -- tool commander-categories --commander "Kinnan, Bonder Prodigy" --knowledge-source local --pretty
```

The envelope uses camelCase names and includes null fields. Shape (illustrative data):

```json
{
  "schemaVersion": 1,
  "tool": "commander-categories",
  "ok": true,
  "knowledgeSource": "local",
  "enabledFlags": [],
  "data": {},
  "packet": null,
  "warnings": [],
  "error": null
}
```

`enabledFlags` lists enabled feature flag names in ordinal order. `data` contains
tool-specific structured output; `packet` contains an optional prompt packet.
Failures set `ok` to `false` and `error` to `{ "code": "...", "message": "..." }`.
Error codes include `input`, `knowledge-unavailable`, `tool-error`, and `serialization`.
For `tool draft-run-spec`, `invalid-deck` indicates a wrong commander count.
The `unresolved-cards` code includes the names in the optional `error.unresolvedCards` field.

The shared tool runner returns these process exit codes:

| Exit code | Meaning |
| --- | --- |
| `0` | Tool completed successfully. |
| `3` | Category knowledge unavailable, including prod preflight/health failures, an unavailable API key or invalid `DECKFLOW_AGENT_API_URL` in prod mode (even for `compare` and `diff`), or a missing local knowledge database. |
| `4` | Input, tool execution, or envelope serialization error. |

These codes describe invocations handled by the runner; CLI argument parsing and
help are handled before tool execution.

`tool manabase --commander-by-turn <turn>` adds `data.report.commanderDeadlines`
and a readable summary to the packet. The goal estimates the first cast on or before
the requested turn under Manabase's mana development and mulligan policy. It scores
each commander independently from the command zone, excluding all commanders from the
library and using the supported printed or overridden cost without commander tax or
assumed cost reducers. Board-scaled costs that Manabase cannot score are omitted.
Rituals are included when the Manabase ritual model is enabled for the selected mode.

The natural draw percentage uses a seven-card opener and one draw per turn with no
mulligans. It measures the chance of seeing any modeled land or recurring ramp card
that supplies at least one required pip, or any recurring source for a generic-only
cost. Timing and activation affect the playable estimate. Failure counts describe
the final attempt in each unsuccessful simulation.

Add `--hold-answer "<instant name>"` to estimate keeping that instant available
after the first modeled commander cast. The card must be in hand on that turn.
Mana for the answer must come from separate untapped sources that can be used
after the commander's cast phase. The result appears as `answerHold` under each
commander deadline. It reports both verified holds and a playable range using
every trial in the denominator. Ritual-dependent payments, recognized spending
restrictions, conditional mana grants and conditional Mox estimates can leave
trials unscored. The payment proof uses a 4,096-node search budget per applicable
trial, and trials that exhaust it also remain unscored. Read the result as mana
availability and hand presence under the current Manabase rules.

### Paired Manabase goal comparison

`CastabilitySimulator.CompareCommanderGoal` accepts an ordered list of physical
library slots and one proposal that reuses the slot ID being replaced. Give
copies of the same card distinct IDs. The neutral variant fills that same slot
with an inert, zero-mana-value nonland. It occupies a draw, contributes zero to
the nonland mana-value average, and follows the ordinary nonland bottoming rule.
Each variant uses its own land, ramp, color, and curve information to make a
London keep decision. The curve caps each nonland slot's value at seven. It uses
the supplied printed spell value when available, then the supplied effective
spell value, ritual cost, or ramp deploy cost. Untyped filler contributes zero.
Candidate permutations and random rolls come from the shared trial and slot
schedule.

Supply explicit physical source, spell, and fixed ritual traits. The comparison
supports pure filler and one-card modeled sources and rejects synthesized
conditional sources and ambiguous slot identity. A physical source can carry a
separate activation probability. Activation uncertainty, known unsupported
payments, and answer search limits can widen the paired bounds. Each contrast
keeps all paired trials in its denominator.

In the controlled 99-slot fixture, changing one of 18 Forests into a blue
fast-mana source lowered double-green commander casts by turn 2 from
12,484 to 11,570 of 20,000 paired trials. The neutral slot had 11,646 casts.
The proposal held the named blue answer in 93 trials, compared with zero for
both other variants. This fixture measures a color and protection tradeoff
under the supplied Manabase traits.

Run the fixture and smaller payment and pairing checks with the Core test runner.

```bash
dotnet test DeckFlow.Core.Tests/DeckFlow.Core.Tests.csproj --filter FullyQualifiedName~CommanderGoalComparisonTests --logger 'console;verbosity=detailed'
```

## Agent CLI: prod category knowledge

CLI tools can read the live site's category knowledge (category counts per card and per commander)
through a private, read-only JSON API instead of a local database. Nothing is written back.

- **Site:** set `DECKFLOW_AGENT_API_KEY` on the web service. While it is unset the API stays dark.
- **CLI:** use the same key through `DECKFLOW_AGENT_API_KEY_FILE` or the direct CLI
  override above. `DECKFLOW_AGENT_API_URL` defaults to `https://www.deckflow.gg`.
  The CLI resolves the key through `CategoryKnowledgeApiEnvironment`, then passes it to
  `CategoryKnowledgeApiClientOptions.FromResolvedKey` to configure `AddRemoteCategoryKnowledge`.
- **404 means "not for you":** a wrong or missing key, an unset site key, or a rate-limited caller all get a
  plain 404, so the routes stay invisible. Unknown cards or commanders return 200 with empty results.
- **Fail loud:** the `tool` runner runs `CategoryKnowledgePreflight` for prod knowledge tools (up to 90 s
  for a Render cold start) and checks `ICategoryKnowledgeHealth.HasFailed` after tool execution, returning
  exit 3 on failure, including a timeout a caller swallows. Custom hosts must run the preflight
  and check `HasFailed` themselves.

## Offline CLI: Scryfall oracle-tag role index

These two commands measure Scryfall's community oracle tags against Cut Lab's hand-written role rules.
Cut Lab uses the generated index when `analysis.cut-lab.oracle-tag-roles` is enabled. The flag defaults off.

```bash
# Download oracle_tags and, for filtered maps, oracle_cards, then write DeckFlow.Hosting/Data/oracle-tag-role-index/latest.json
dotnet run --project DeckFlow.CLI -- oracle-tag-index --generated 2026-12-10

# Compare tag roles with CutLabRoleAssigner roles (cEDH mode) over the oracle_cards bulk file
dotnet run --project DeckFlow.CLI -- oracle-tag-shadow-report
```

- **Map:** `DeckFlow.Hosting/Data/oracle-tag-role-index/tag-role-map.json` maps Scryfall tag **ids** (not
  slugs, which can change) to Cut Lab role keys. Changing the map means bumping its `version`
  and regenerating the index. An entry's optional `excludeTagIds` prunes branches for that entry.
  Global `denyTagIds` suppresses direct taggings while preserving descendant traversal. Optional
  `roleFilters` remove roles using card keywords and oracle text after tag mapping. Optional
  `roleOverrides` then apply per-card `add` and `remove` lists.
- **Data:** bulk files and their `updated_at` sidecars cache under `artifacts/scryfall-bulk/`. Pass
  `--offline` to either command to use cached files without contacting Scryfall. Filtered maps
  require both `oracle_tags` and `oracle_cards` with their sidecars cached for offline runs. Pass `--refresh`
  to force a download in online mode. Only the derived `oracle_id → roles` index is committed.
  The Web project includes the index JSON files in publish output.
- **Report:** `artifacts/oracle-tag-shadow/<date>/report.md` records both bulk timestamps and counts
  agreements and tag-only disagreements by source. For filtered maps, it also records roles removed
  by each filter across all cards and Commander-legal cards, plus the count of filter-eligible cards
  missing facts. `--examples` limits the Markdown examples.
  `disagreements.csv` contains every disagreement with semicolon-separated `tag_sources`.
  `label-sample.csv` contains the highest-ranked cEDH staple examples per role (40 tag-only,
  20 hand-only and 10 both), card text and blank label fields. Keep that file under `artifacts/`.
  Each CSV guards cells that could be interpreted as formulas.
- **Rebuilding:** the report recomputes attribution from the cached `oracle_tags` payload and map.
  Rebuild the index when the tag timestamp, map revision or recomputed card roles differ.
  The commands exit 1 on bad arguments and 2 on missing required cache files or unusable input files, including a missing, corrupt,
  incompatible or stale report index.

## CLI winner calibration

Score completed four-player Commander replays against reviewed winners and frozen deck files.

```bash
dotnet run --project DeckFlow.CLI -- score-commander-winners \
  --manifest reviewed-games.json --forecast calibration-forecast.json
```

Each manifest entry in `games` supplies `videoId`, `winner`, `winnerReviewed: true`, and four `players`.
Each player supplies `player`, `currentExport`, `currentExportSha256`, and `countedCards: 100`.
Export paths are relative to the manifest. Each snapshot must contain one or two commander cards
and 100 counted cards across the commander and mainboard sections.

The forecast supplies `seed`, `engineSha256`, `gamesPerEpisode`, and `episodes`.
Each episode matches the manifest by video ID and names its observed winner. The `deckInputs`
list supplies each player and snapshot hash. The `deckForecasts` list supplies each player and win count.
The episode declares simulated games, decisive games, and games without a winner.

The command verifies the inputs and prints JSON with per-game and mean multiclass Brier scores for the simulator, uniform 25% probabilities, and a fixed 50/50 blend. Lower Brier scores are better. The simulator probabilities condition on decisive trials. The command runs offline and accepts winner-only evidence from edited games.

## CLI: Content KB distill

Use `distill --video-ids <ids> --redistill` to overwrite existing local notes and reset approval to pending. Studio Harvest also supports re-distilling approved and published videos after both confirmations.
A failed re-distill keeps the previous notes, and the command exits non-zero when a requested ID is skipped because it cannot be re-distilled.

## CLI: Legacy bracket retagging

Generate a preview JSON report with `retag-legacy-bracket-content --db <path-to-content-kb.db> --report preview.json`.
Review the selected items and projected spend. To re-distill the reviewed items, run the command
with the same `--db` and `--apply --expect-report preview.json`.

## UI Notes
- The floating back-to-top control uses inline SVG in the shared layout, not the old `chevron-up.png` bitmap.
- The back-to-top button stays hidden while the page is already near the top and appears only after the user scrolls down.

### Visual themes
A persistent theme picker in the shared layout lets users switch between visual themes. The selection is stored in `localStorage` and applied on page load. The shared layout now enhances that native select with an ARIA combobox button/listbox while preserving the original form control for form posts and keyboard fallback. Available themes:
- **Classic** — the base site stylesheet
- **Azorius (WU)**, **Dimir (UB)**, **Rakdos (BR)**, **Gruul (RG)**, **Selesnya (GW)**, **Orzhov (WB)**, **Izzet (UR)**, **Golgari (BG)**, **Boros (RW)**, **Simic (GU)** — the ten two-color guild palettes
- **Bant (GWU)**, **Abzan (WBG)**, **Sultai (BGU)**, **Mardu (RWB)**, **Temur (GUR)**, **Esper (WUB)**, **Grixis (UBR)**, **Jund (BRG)**, **Naya (RGW)**, **Jeskai (URW)** — the ten three-color shard/wedge palettes
- **Nyx** — enchantment-themed dark palette
- **Planeswalker Dark** — dark-mode palette
- **Commander Table** — warm tabletop-inspired palette

---

## License

DeckFlow is licensed under the [Apache License 2.0](LICENSE). Copyright 2026 Chris Lunt.

### Code vs. brand

The Apache 2.0 license covers the **source code only**. You are free to use,
modify, and self-host it — including commercially — provided you keep the
license and copyright notices and reproduce the [`NOTICE`](NOTICE) file in any
redistribution.

The license does **not** grant any right to the DeckFlow name, logo, or brand.
Under Apache 2.0 §6, trademarks are excluded from the grant. If you fork or
self-host, you must:

- not name your instance or derivative "DeckFlow";
- not use the DeckFlow logo or branding;
- not represent your deployment as the official DeckFlow, as originating from
  `deckflow.gg`, or as endorsed by or affiliated with DeckFlow.

"DeckFlow" is a trademark of Chris Lunt.
