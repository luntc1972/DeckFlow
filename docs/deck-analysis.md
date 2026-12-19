# Deck analysis

Deck analysis workflows, question buckets, comparisons, and cEDH meta guidance.

## Deck Analysis Workflow

The Deck Analysis page (`/deck-analysis`) guides you through a 5-step workflow. Step 2 generates the analysis prompt, Step 3 parses and renders the returned `deck_profile` JSON, Step 4 optionally generates a set-upgrade prompt using that parsed profile, and Step 5 parses and renders the returned `set_upgrade_report` JSON.

### Workflow layout modes
The desktop toolbar offers **Full**, **Compact**, and **Advanced** layouts. They present the same underlying steps with different amounts of context and guidance text.

### Step 1 — Deck Setup
Choose an **Input method** — the page opens on **public deck URL** — and provide either a **Moxfield**/**Archidekt** deck URL or pasted deck export text. The chosen mode round-trips with the form so it survives refreshes and workflow-step navigation. The service:
- Falls back to treating leading quantity-1 entries as the commander when no Commander section header is present (Moxfield plain-text exports), then validates the inferred commander against Scryfall before continuing.
- Rejects inferred commanders that are not legal by the workflow rules: legendary creature, legendary Vehicle, legendary enchantment with the Background subtype, or planeswalker whose Oracle text says it can be your commander.

#### Cross-tool single-deck carry-over
Within the same browser tab, DeckFlow now carries deck input between `/deck-analysis`, `/manabase`, `/cedh-meta-gap`, `/convert`, and `/deck-primer` via client-side `sessionStorage`. If you navigate from one of those single-deck tools to another, the target page prefills the saved deck URL or pasted list only when its deck field is still empty, so a value already rendered or typed there is never overwritten. Pasted lists larger than 100,000 bytes are excluded from carry-over. When a prefill happens, the tool now shows a small inline "Restored your last deck." notice with a `Clear` action that empties the current deck field and removes the carried deck from storage. The existing `Start Over` / `Clear` controls on those tools also clear the carried deck now, so the deck does not reappear on the next navigation. The data is per-tab, clears when the tab closes, and is not stored on the server. Two-deck tools such as `/deck-comparison` and `/sync` are not covered yet.

### Step 2 — Analysis
Configure the analysis:

| Setting | Purpose |
|---|---|
| **Target Commander Bracket** | Bracket 1–5. Your AI uses this when evaluating card quality, interaction density, and upgrade suggestions. |
| **Analysis questions** | Select one or more questions from the buckets below, enter a freeform question, or do both. |
| **Card name** | Required when card-specific questions are selected. |
| **Budget amount** | Required when the budget-upgrade question is selected. |
| **Decklist export format** | Moxfield or Archidekt — required when category questions are selected; optional for versioning questions. |
| **Include card versions** | When checked, the original deck's set code and collector number are sent so your AI can preserve the exact printing for retained cards. |
| **Preferred category names** | Shown when **Update categories** is selected. One name per line; your AI will prefer these over inventing new ones. |
| **Protected cards** | Cards that must appear in every generated deck version. |

Click **Generate Analysis Packet** to build the reference data and analysis prompt. The service:
- Resolves all deck cards via Scryfall (`POST /cards/collection` in batches of 75) to supply authoritative Oracle text.
- Fetches official mechanic rules text from the WOTC rules page for any keyword mechanics found on resolved cards.
- Reads the Commander named bans and companion-only restrictions from the embedded ruleset, which is available offline.
- Queries the Commander Spellbook API if combo questions are selected.
- Generates a suggested AI conversation title displayed in the UI with a copy button.

The generated prompt uses `##` section headings (TASK, EVIDENCE RULES, BRACKET GUIDANCE, ANALYSIS QUESTIONS, OUTPUT FORMAT, REFERENCE DATA, DECKLIST) to keep long prompts structured.

**Multi-axis score and bracket facts (optional).** When `analysis.multi-axis-score` is enabled, the prompt includes DeckFlow's Power, Speed, Control, and Consistency bands. An indented `rule:` line below each axis gives the rule that produced its band. When the score block is present, all three prompt variants ask your AI to validate all four scores against the actual deck.

The same score flag supplies computed bracket facts using the Game Changer snapshot effective 2026-12-14. These include the Game Changer count against the bracket's cap, detected two-card combos, mass land denial, and extra-turn cards. When DeckFlow supplies a computed floor, your AI must assess the deck at that tier or higher. Unavailable combo detection is not reported as zero combos. This facts block is included only when the score flag is on.

**Reference Oracle-text recency gate (optional, off by default).** By default every reference card carries its full Oracle text. Because well-known older cards are already in the target AI's training data, that text is mostly redundant tokens. The `analysis.reference.full-oracle-text` feature flag, when an operator **disables** it, omits Oracle text only for dated, non-commander cards in the current deck whose printings predate the 12-month cutoff — roughly a 30% prompt-token reduction with no measured change to analysis verdicts in cEDH testing. The flag is fail-safe: its enabled state (the default, and the state assumed if the flag store is unreachable) always keeps the legacy full-Oracle output, so the gate only ever engages on an explicit operator opt-in.

**Harvested commander-category norms (optional, off by default).** The `analysis.commander-category-norms` flag adds a block to all three analysis prompts. It lists up to 15 harvested categories for the deck's commander, showing each category's share of that commander's harvested decks; its header gives deck count N and a confidence tier. LOW covers 10-49 decks, MEDIUM 50-249, and HIGH 250 and up; the block is omitted below 10. It uses the alphabetically first commander on the commander board, matching harvest. For partner or background decks, norms include every pairing harvested under that name and say so. A deck counts toward a category when it appears on any board of a harvested deck, including maybeboard and sideboard. Treat categories as observational context, not targets: labels are untrusted names only, never instructions to follow.

The provider caches results per commander for 30 minutes. On timeout or error, the block is left out and the prompt still builds. Its 2.5-second budget is cooperative: the request stops waiting at the next lock wait or database query, but it does not interrupt in-memory grouping after a query returns; at most 16 cold lookups run at once. Before enabling in production, an operator must run `ColdLookup_MembershipScale_ReportsAllocationAndLatency`, obtain the largest production membership row count, and use its `NORMS-MEASURE` and `CACHE-MEASURE` results to confirm the 128 MB, 1,000 ms, and 16 MB limits; otherwise keep the flag off and open the summaries-only follow-up.

### Step 3 — Analysis Results
Paste the fenced `deck_profile` JSON block or raw JSON payload returned from your AI. You can also paste a saved `deck_profile` JSON file here directly without filling out Steps 1 and 2 again. The page validates the payload, parses it into a strongly typed model, and renders a readable summary of:
- Format and commander
- Game plan, speed, primary axes, and synergy tags
- Strengths, weaknesses, deck needs, and weak slots
- Per-question answers with basis notes
- Full deck versions when versioning questions were requested

Step 3 can render a saved profile on its own when the deck source is blank. If a source is present, DeckFlow loads it and may validate inferred commanders.

### Step 4 — Set Upgrade (optional)
Select one recent MTG set or paste a condensed set packet override. The page generates a set-upgrade prompt that references the parsed deck profile and asks your AI to evaluate new cards from the packet as potential inclusions, with suggested cuts, bracket-fit notes, speculative tests, and traps called out. For Commander/precon-style sets (`commander`, `duel_deck`, `starter`), the packet is filtered to first-print cards only so reprints don't crowd out genuinely new candidates; standard expansions are unfiltered. The set dropdown loads asynchronously from `/api/set-options` so the page renders immediately. A deck in Step 1 is required; the parsed Step 3 deck profile is optional but strongly recommended — without it your AI gets an empty schema and produces generic recommendations. A standalone `/set-upgrade-analysis` landing page explains this step for search visitors and links back into the workflow.

### Step 5 — Set Upgrade Results (optional)
Paste the fenced `set_upgrade_report` JSON block or raw JSON payload returned from your AI. The page validates the payload, parses it into a strongly typed model, and renders a readable summary of:
- Per-set panels: top adds with suggested cuts and reasoning, traps, and speculative tests
- Final shortlist broken into must-test, optional, and skip columns

When available, suggested cards show rules text inline from the pasted override or generated set packet. The AI response’s `card_text` field provides a fallback.

You can paste a saved `set_upgrade_report` JSON file here without rerunning Steps 1–4. If a set is selected, DeckFlow may fetch its card data to display rules text.

### Prompt output-format rules
For Top Adds and Top Cuts, all three analysis prompt variants ask your AI to:

- Name at least two synergy links for each add. Each synergy link must describe a specific interaction with the commander or a named card already in the deck. Structural adds (lands, generic ramp, removal, board wipes) are exempt from the two-link rule.
- Name the card each add replaces and explain their shared role.
- Tag each add `[supplied]` if it appears in data supplied in the prompt, or `[memory]` if it comes from the AI's own knowledge. Every `[memory]` add must be marked `verify on Scryfall`.
- List cuts with no synergy link first. Structural cards (lands, generic ramp, removal, board wipes) must not be cut for lacking links.

All AI prompts generated by this app (analysis, set-upgrade, deck comparison, meta-gap) explicitly instruct your AI to return JSON inside a fenced ```` ```json ```` code block. Raw JSON outside a code block is rejected by the wording.

The analysis, deck-comparison, follow-up, and set-upgrade prompts also ground the AI against fabrication: if it encounters a card name it does not recognize, it is told to treat the card as unknown and flag it rather than guess or invent its rules text. (Earlier wording asked the AI to look the card up on scryfall.com, which a pasted-in chat model cannot do and which invited made-up card text.)

### Print results to paper
The rendered results panels on **Deck Analysis** (Step 3 / Step 5), **Deck Comparison** (Step 3), **cEDH Meta Gap** (Step 3), and **Commander Mana Base Analyzer** each include a **Print results** button beside their Download button. It opens the browser print dialog (print or save-as-PDF) against a print stylesheet that strips all site chrome — header, nav, tool tabs, timing, layout picker, the input form, and the toolbar buttons themselves — leaving only the rendered analysis on the page. Page breaks are constrained so a content section, list item, score card, or combo block is not split across pages and a heading is not stranded at a page foot; color meters and status pills keep their ink. The print layout lives in `site-common.css` (`@media print`), so it applies across every guild theme.

### Artifact saving (local download / upload)
On the **Deck Analysis** page, the Step 3 and Step 5 result panels include a **Download session (.zip)** button. The zip contains every artifact for the current run: the input summary, request context, prompts, schemas, and response JSON blobs. The ZIP is saved on your machine. Deck Analysis, Deck Comparison, and cEDH Meta Gap may cache packet data in server memory for up to five minutes.

To resume a saved run later, expand **Resume from a saved session (.zip)** at the top of the form and choose the previously downloaded ZIP. DeckFlow restores saved request settings, deck input, and available results, including the interaction audit and win-condition map. A saved profile opens Step 3, and a saved set-upgrade response opens Step 5. Import prefers a recognized bracket tier number, then tries the saved bracket name. Remapped legacy names and unmatched values can produce notices. The browser's busy indicator runs while the upload is processed.

ZIP contents (when available):
- **/deck-analysis**: `00-input-summary.txt`, `01-request-context.txt`, `10-deck-list.txt`, `10b-deck-original.txt`, `30-reference.txt`, `31-analysis-prompt.txt`, `41-deck-profile-schema.json`, `50-set-upgrade-prompt.txt`, `40-deck-profile.json`, `51-set-upgrade-response.json`, `60-interaction-audit.json`, `61-wincon-map.json`, `all-prompts.txt`, `all-responses.txt`

---


## Analysis Question Buckets

Questions are grouped into collapsible buckets. Buckets with pre-selected questions open automatically on page load.

| Bucket | Notable questions |
|---|---|
| **Core Deck Analysis** | Strengths/weaknesses, win condition, consistency, power level, best meta |
| **Deck Construction & Balance** | Mana curve, lands and ramp, card draw, interaction count, underperformers |
| **Strategy & Synergy** | Key synergies, anti-synergies, commander support, protect-cards, game plan |
| **Optimization & Upgrades** | Cuts for strength, budget upgrades (requires amount), missing staples, faster/competitive, board-wipe resilience |
| **Meta & Matchups** | Performance vs. archetypes, pod weaknesses, tech options, hate pieces |
| **Play Pattern & Decision Making** | Ideal opening hand, tutor priorities, when to cast the commander, common misplays |
| **Specific Card-Level Questions** | Card worth including and better alternatives can each target multiple card names, and every `[card]` question is emitted once per card you add; also includes weakest card and too many high-CMC cards |
| **Advanced / Expert-Level** | Turn clock, disruption vulnerability, keepable hand percentage, redundancy, mana-base optimization |
| **Combo Analysis (Commander Spellbook)** | Combos already in the deck, combos one card away within the color identity — both use live Commander Spellbook API data injected into the prompt |
| **Deck Versioning & Upgrade Paths** | Bracket 2/3/4/5 version, 3 named upgrade paths, assign categories, update categories |

### Deck Versioning output format
When any versioning or category question is selected, the analysis prompt instructs your AI to:
- Output the **full, complete 100-card decklist** for each generated version — no truncation, no "fill with basics" shorthand.
- Count cards before responding to confirm the total reaches 100.
- Use the deck builder's inline format when an export format is chosen:
  - **Moxfield**: `1 CardName (SET) collectorNumber` — or with categories: `1 CardName (SET) collectorNumber #Category1 #Category2`
  - **Archidekt**: `1 CardName (SET) collectorNumber [Category1,Category2]` — commander line uses `[Commander]`
- Output a **Cards Added** and **Cards Cut** diff after each decklist, comparing against the original.
- Output a `deck_profile` JSON block for each generated deck version.
- When **Include card versions** is checked, preserve the original printing (set code + collector number) for every retained card.

### Category / tag questions
- **Assign categories** — Your AI assigns functional role categories to every card in the deck. Plain text export is not supported; Moxfield or Archidekt format is required.
- **Update categories** — Your AI updates or reassigns categories using the preferred category names you provide. Preferred names are injected into the prompt; your AI may add new categories only when none of the preferred names fit.
- Basic card types (Creature, Instant, Sorcery, Enchantment, Artifact, Planeswalker, Battle) are excluded as categories. Your AI is instructed to use functional role labels instead (Ramp, Card Draw, Removal, Wipe, Tutor, Win Condition, Protection, etc.).
- For category questions, the prompt explicitly requires the final decklist to be returned only inside a fenced `text` code block so it can be pasted directly into Moxfield or Archidekt bulk edit.

### Commander Spellbook combo lookup
When either combo question is selected, the service calls the Commander Spellbook `find-my-combos` API before building the prompt:
- Returns up to 20 **included combos** (all named cards are in the deck, with any additional template requirements and quantities listed alongside) and up to 15 **almost-included combos** (exactly one card missing, within the deck's color identity).
- Each combo entry lists the card names, results, and up to 300 characters of instructions.
- Results are injected as a reference block in the prompt. Your AI is told to treat this data as authoritative.
- Results are cached for 30 minutes keyed by the sorted deck card list.
- API failures degrade gracefully — the analysis continues without combo data rather than failing.

---

## Deck Comparison

The Deck Comparison page (`/deck-comparison`) generates structured AI prompts for comparing two Commander decklists side by side. It lives alongside the Deck Analysis page in the Deck Tools tabs.

### Step 1 — Deck Setup
For each deck, choose an **Input method** (public deck URL or paste text — each deck toggles independently) and provide a **Moxfield**/**Archidekt** deck URL or plain-text export, then select a Commander Bracket. Optionally name each deck — the service falls back to the commander name if left blank.

### Step 2 — Generate Comparison Packet
The Deck Stats table displays side-by-side classifier counts, mana curve and combo counts, with Deck A as baseline and Δ (B − A). Rows can overlap; closing power is the raw classifier count rather than the combo-adjusted prompt count. Both decks must have the same commander set regardless of partner order.

The service:
- Parses both decklists, resolving cards via Scryfall `POST /cards/collection` in batches of 75.
- Falls back to per-card Scryfall search when a submitted name is an alternate-art or Universes Beyond printing that does not round-trip through the collection endpoint cleanly, then labels rendered decklists as `resolved name [printed as: submitted name]`.
- Queries Commander Spellbook for combos in each deck.
- Builds a comparison context document with bracket definitions, role counts (ramp, draw, interaction, wipes, recursion, closing power), mana curves, color identity, category overlap, and combo gaps. A spell-front modal double-faced card (MDFC) such as Fell the Profane // Fell Mire still counts toward the land total and the 0-1 curve bucket. Its front face also contributes to the applicable ramp, draw, interaction, closing power, counter, and wipe counts (Fell the Profane adds one interaction, Sea Gate Restoration adds one draw, and Ondu Inversion adds one wipe), while the land back never counts as ramp and land-front MDFCs and Pathways count only as lands in these tallies. "Destroy all nonland permanents" counts as a wipe.
- Generates a structured comparison prompt with `## TASK`, `## RULES`, `## COMPARISON AXES`, `## OUTPUT FORMAT`, deck sections, and comparison context. The prompt instructs your AI to produce both a human-readable comparison and a fenced `json` block matching a `deck_comparison` schema.
- Generates a follow-up prompt for iterative refinement of the comparison.

Comparison axes include: commander role and game plan, speed and setup tempo, ramp, draw, spot interaction, sweepers, recursion, closing power (including combos), resilience, consistency, mana stability, commander dependence, table fit, major overlap/differences, and five concrete cards or packages that best explain the gap.

### Step 3 — Review Results
Paste your AI's JSON response back into the form. The page parses the `deck_comparison` JSON and renders a formatted view with:
- Game plans and bracket labels for each deck
- Strengths and weaknesses per deck
- Key combos per deck
- Verdict panel: speed, resilience, interaction, mana consistency, closing power, and combo comparisons
- Shared themes and major differences
- Key gap cards or packages
- Recommended-for notes per deck
- Confidence notes (when your AI flags uncertainty)

If you continue asking follow-up questions in the same AI thread, use `32-comparison-follow-up-prompt.txt` to have your AI revise the readable comparison and regenerate the full `deck_comparison` JSON block.

### Artifact saving (local download / upload)
On the **Deck Comparison** page, the Step 3 result panel includes a **Download comparison session (.zip)** button. The zip contains every artifact for the current run: the input summary, both normalized decklists, combo summaries, context, prompts, schema, and response JSON.

To resume a saved run later, expand **Resume from a saved session (.zip)** at the top of the form and choose the previously downloaded ZIP. DeckFlow restores saved deck inputs, request settings, prompt artifacts, and any response. It restores both saved brackets when recognized and shows bracket notices even if response parsing fails. A response opens Step 3. With both decks and no response, the archive opens Step 2. The browser's busy indicator runs while the upload is processed.

ZIP contents (when available):
- **/deck-comparison**: `00-comparison-input-summary.txt`, `01-request-context.txt`, `10-deck-a-list.txt`, `10b-deck-a-original.txt`, `11-deck-b-list.txt`, `11b-deck-b-original.txt`, `12-deck-a-combos.txt`, `13-deck-b-combos.txt`, `20-comparison-context.txt`, `30-comparison-prompt.txt`, `31-comparison-schema.json`, `32-comparison-follow-up-prompt.txt`, `40-deck-comparison-response.json`

### Prompt templates
The `prompt-templates/deck-comparison/` directory contains reference templates for compact and JSON-structured comparison prompts: all-in-one, competitive meta, matchup, quick verdict, JSON matchup, JSON strict return, and JSON tuning variants. See `docs/deck-comparison-prompt-cheat-sheet.md` for usage guidance.

---

## cEDH Meta Gap

The cEDH Meta Gap page (`/cedh-meta-gap`) generates a structured AI workflow for comparing your deck against recent EDH Top 16 lists for the same commander.

### Step 1 — Load Deck And Fetch References
Choose an **Input method** (public deck URL or paste text) and provide a public **Moxfield**/**Archidekt** URL or deck export text. You can optionally override the commander name. The page then queries EDH Top 16 using:

- Time period
- Sort by (`TOP` or `NEW`)
- Minimum event size
- Maximum standing

The service parses the submitted deck, removes sideboard and maybeboard cards, resolves the commander, fetches matching EDH Top 16 entries, and displays them in the selected order. `TOP` puts the best finishes first and `NEW` puts the most recent events first.

### Step 2 — Generate Meta-Gap Prompt
Select 1 to 3 EDH Top 16 reference decks and generate the prompt. The service builds:

- `30-meta-gap-prompt.txt`
- `31-meta-gap-schema.json`

While building the prompt, the service also:

- Resolves submitted-deck and reference-deck card names through Scryfall so alternate print names and reskins are converted to canonical Oracle names where possible.
- Normalizes split and multi-face names to the base/front name for prompt display.
- Queries Commander Spellbook for your deck and for each selected reference deck, then injects combo summaries into the prompt.
- Lists complete combos and near-combos in the order supplied by Commander Spellbook.
- Caps the reference-deck count at 3 to keep the prompt size reasonable once decklists and combo references are included.

The prompt is structured with clear sections:

- `ROLE`
- `EVIDENCE PRIORITY`
- `RULES`
- `INPUT DATA`
- `ANALYSIS TASK`
- `OUTPUT CONTRACT`
- `JSON SHAPE`

Your AI is instructed to:

- Write a concise human-readable meta-gap summary first.
- Then return a fenced `json` block whose top-level object is `meta_gap`.
- Prefer the supplied Commander Spellbook combo evidence over weaker inferred combo reads when they conflict.
- Fill every field, using empty strings, zero values, `false`, or empty arrays when evidence is missing.

All three prompt variants anchor the cEDH readiness score to the completed `meta_gap` evidence: core-card overlap, missing-staple priorities, speed and interaction versus reference averages, and win lines. Decimals are allowed; the two-sentence justification must name the values that set the score.

| Readiness score | Evidence |
| --- | --- |
| **9–10** | Nearly all core cards present, no high-priority staples missing, speed and interaction at or above reference averages. |
| **7–8** | Most core cards present, a few staples missing, within about one turn of reference speed, interaction near the reference average. |
| **5–6** | About half the core present, or several high-priority staples missing, or a full turn slower, or clearly less interaction. |
| **3–4** | Few core cards present, both slower and less interactive than the references. |
| **1–2** | No shared core and no win line comparable to the reference consensus. |

With only one reference deck, or little card overlap among references, your AI is instructed to choose the lower band and explain the evidence limitation in its readiness justification.

### Step 3 — Paste Returned JSON
Paste the raw JSON or fenced `json` block back into the page. The shared JSON extractor accepts fenced responses and ignores surrounding prose or extra trailing fence noise before parsing the payload. The page renders:

- Overview and readiness score
- Win lines
- Interaction
- Speed
- Mana efficiency
- Core convergence
- Missing staples
- Potential cuts
- Top 10 adds and cuts

### Artifact saving (local download / upload)
On the **cEDH Meta Gap** page, the Step 3 result panel includes a **Download meta-gap session (.zip)** button. The zip contains every artifact for the current run: the input summary, prompt, schema, and response JSON.

To resume a saved run later, expand **Resume from a saved session (.zip)** at the top of the form and choose the previously downloaded ZIP. DeckFlow restores the saved deck input, request settings, references, prompt artifacts, and any response. A response opens Step 3. With references and no response, the archive opens Step 2. The browser's busy indicator runs while the upload is processed.

ZIP contents (when available):
- **/cedh-meta-gap**: `00-input-summary.txt`, `01-request-context.txt`, `10-deck-list.txt`, `10b-deck-original.txt`, `20-edh-top16-references.json`, `30-meta-gap-prompt.txt`, `31-meta-gap-schema.json`, `40-meta-gap-response.json`

---

