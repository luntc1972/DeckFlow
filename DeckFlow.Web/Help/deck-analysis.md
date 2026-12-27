---
title: Deck Analysis
summary: Five-step workflow that builds an analysis prompt and renders the returned JSON.
order: 10
requires_flag: tool.deck-analysis.enabled
---

# Deck Analysis

The Deck Analysis page (`/deck-analysis`) guides you through a 5-step workflow. Step 2 generates the analysis prompt, Step 3 parses and renders the returned `deck_profile` JSON, Step 4 optionally generates a set-upgrade prompt using that parsed profile, and Step 5 parses and renders the returned `set_upgrade_report` JSON.

## Workflow layout modes

The desktop toolbar offers **Full**, **Compact**, and **Advanced** layouts. They present the same underlying steps with different amounts of context and guidance text.

## Step 1 — Deck Setup

Choose an **Input method** (paste text or public deck URL) and provide either a **Moxfield** / **Archidekt** deck URL or pasted Moxfield, Archidekt, or MTG Arena deck export text. The chosen mode round-trips with the form so it survives refreshes and step navigation. The service:

- Falls back to treating leading quantity-1 entries as the commander when no Commander section header is present (Moxfield plain-text exports), then validates the inferred commander against Scryfall before continuing.
- Rejects inferred commanders that are not legal by the workflow rules: legendary creature, legendary Vehicle, legendary Spacecraft with power and toughness, legendary enchantment with the Background subtype, or a planeswalker whose oracle text says it can be your commander.

### Companion designator (optional)

When the site operator has enabled the `analysis.command-zone-awareness` feature flag, Step 1 shows an optional **Companion** input (collapsible). Use it to name your deck's companion (for example, *Jegantha, the Wellspring*) so the generated analysis prompt records the companion and its deckbuilding restriction as side metadata.

Moxfield direct imports auto-detect the companion, so you usually do not need to fill this in for them. Archidekt decks, pasted decklists, and the Moxfield Commander Spellbook fallback path have no reliable companion signal — name the companion here for those sources. A typed value always wins over auto-detection. The designator only adds context to the prompt; it never changes the parsed decklist.

## Step 2 — Analysis

Configure the analysis:

| Setting | Purpose |
|---|---|
| **Analyze with** | ChatGPT, Claude, or Gemini when enabled. Selects which prompt variant you get. |
| **Target Commander Bracket** | Choose 1 Exhibition, 2 Battlecruiser, 3 Clash, 4 High-Power, or 5 Unlimited. Your AI uses this when evaluating card quality, interaction density, and upgrade suggestions. |
| **Format** / **Deck name** | Set the format and a label for the deck. |
| **Strategy notes** / **Meta notes** | Optional context about your plan and your playgroup. |
| **Include sideboard/maybeboard cards** | Adds reference text for those cards and labels them as candidates. |
| **Analysis questions** | Select one or more questions from the buckets below, enter a freeform question, or do both. |
| **Card name** | Required when card-specific questions are selected. |
| **Budget amount** | Required when the budget-upgrade question is selected. |
| **Decklist export format** | Moxfield or Archidekt — required when category questions are selected; optional for versioning questions. |
| **Include card versions** | When checked, the original deck's set code and collector number are sent so your AI can preserve the exact printing for retained cards. |
| **Preferred category names** | Shown when **Update categories** is selected. One name per line; your AI will prefer these over inventing new ones. |
| **Protected cards** | Cards that must appear in every generated deck version. |

Click **Generate Analysis Packet** to build the reference data and analysis prompt. The ChatGPT prompt uses `##` section headings (DECK CONTEXT, EVIDENCE RULES, BRACKET GUIDANCE, ANALYSIS QUESTIONS, OUTPUT FORMAT, REFERENCE DATA, DECKLIST) to keep long prompts structured; the Claude prompt uses XML-style tags.

The packet records the ruleset ID in `commander_ruleset` (currently `commander-2026-12-14`). When the multi-axis score is enabled, the prompt includes DeckFlow's computed bracket floor and the constraints behind it for the AI's bracket assessment.

The REFERENCE DATA block lists every deck card with its mana cost, type, and, by default, full Oracle text. If the site operator disables `analysis.reference.full-oracle-text`, the block omits Oracle text for dated non-commander cards in the current deck that are older than a year. Commanders, candidate inclusions, and cards without a known printing date keep their full text. The block also lists Commander bans and identifies cards banned only as companions.

## Step 3 — Analysis Results

Paste the fenced `deck_profile` JSON block or raw JSON payload returned from your AI. You can also paste a saved `deck_profile` JSON file here directly without filling out Steps 1 and 2 again. The page validates the payload, parses it into a strongly typed model, and renders a readable summary of:

- Format and commander
- Earliest win turn, assessed bracket, and bracket rationale
- Game plan, speed, primary axes, and synergy tags
- Strengths, weaknesses, deck needs, and weak slots
- Per-question answers with basis notes
- Full deck versions when versioning questions were requested

### Multi-axis deck score (optional)

When the site operator has enabled the `analysis.multi-axis-score` feature flag, Step 3 leads with a four-axis **Power / Speed / Control / Consistency** score (it also rides along inside all three paste artifacts). Each axis shows a coarse **0–5** band (*None* … *Extreme*) with a numeral, a 5-pip meter, a band pill, and a one-line rationale, plus a note cross-checking whether the **Power** band agrees with the deck's computed bracket.

The bands are **deterministic heuristic estimates** computed in DeckFlow from signals like tutors, fast mana, ramp/draw, counters, the bracket, and combo availability — there is no AI round-trip for the numbers. They are framed in the prompt as a starting read the AI re-checks, not a final grade. The flag defaults off, so the page and the artifacts are unchanged until an admin enables it.

Step 3 can render a saved profile on its own when the deck source is blank. If a source is present, DeckFlow loads it and may validate inferred commanders.

### If your AI splits the answer or says it's "too long"

If your AI breaks the reply into parts or offers to "continue," reply: **"Output only the deck_profile JSON in a single response — skip the prose, keep each justification to one short sentence."** (The same tip is shown on the page beside the generated prompt.) Don't paste a partial into Step 3 — the page needs one complete `deck_profile` object and can't merge parts. Get the whole block first, then paste once. The set-upgrade step behaves the same with `set_upgrade_report`.

## Step 4 — Set Upgrade (optional)

Select one recent MTG set or paste a condensed set packet override. Choose a **Set upgrade focus**: best additions (default), lateral moves, strict upgrades, or both. The page generates a set-upgrade prompt that references the parsed deck profile and asks your AI to evaluate new cards from each set as potential inclusions, with suggested cuts, bracket-fit notes, speculative tests, and traps called out per set. For Commander/precon-style sets (`commander`, `duel_deck`, `starter`), the packet is filtered to first-print cards only so reprints don't crowd out genuinely new candidates; standard expansions are unfiltered. A deck in Step 1 is required; the parsed Step 3 deck profile is optional but strongly recommended — without it your AI gets an empty schema and produces generic recommendations.

## Step 5 — Set Upgrade Results (optional)

Paste the fenced `set_upgrade_report` JSON block or raw JSON payload returned from your AI. The page validates the payload, parses it into a strongly typed model, and renders a readable summary of:

- Per-set panels: top adds with suggested cuts and reasoning, traps, and speculative tests
- Final shortlist broken into must-test, optional, and skip columns

You can paste a saved `set_upgrade_report` JSON file into Step 5 without rerunning the earlier steps. If a set is selected, DeckFlow may fetch its card data to display rules text.

## Analysis Question Buckets

Questions are grouped into collapsible buckets. Buckets with pre-selected questions open automatically on page load.

| Bucket | Notable questions |
|---|---|
| **Core Deck Analysis** | Bracket assessment, strengths/weaknesses, win condition, consistency, best meta |
| **Deck Construction & Balance** | Mana curve, lands and ramp, card draw, interaction count, underperformers |
| **Strategy & Synergy** | Key synergies, anti-synergies, commander support, protect-cards, game plan |
| **Optimization & Upgrades** | Cuts for strength, budget upgrades, missing staples, faster/competitive, board-wipe resilience |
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
- Use the deck builder's inline format when an export format is chosen (Moxfield or Archidekt inline format, with categories when requested).
- Output a **Cards Added** and **Cards Cut** diff after each decklist, comparing against the original.
- Output a `deck_profile` JSON block for each generated deck version.
- When **Include card versions** is checked, preserve the original printing (set code + collector number) for every retained card.

### Category / tag questions

- **Assign categories** — Your AI assigns functional role categories to every card in the deck. Plain-text export is not supported; Moxfield or Archidekt format is required.
- **Update categories** — Your AI updates or reassigns categories using the preferred category names you provide. Preferred names are injected into the prompt; your AI may add new categories only when none of the preferred names fit.
- Basic card types (Creature, Instant, Sorcery, Enchantment, Artifact, Planeswalker, Battle) are excluded as categories. Your AI is instructed to use functional role labels instead (Ramp, Card Draw, Removal, Wipe, Tutor, Win Condition, Protection, etc.).

### Commander Spellbook combo lookup

When either combo question is selected, the service queries the Commander Spellbook `find-my-combos` API before building the prompt:

- Returns up to 20 **included combos** (all named cards are in the deck) and up to 15 **almost-included combos** (exactly one card missing, within the deck's color identity). For conditional matches, the `Requires` line lists the additional pieces and how many of each are needed.
- Each combo entry lists the card names, results, and up to 300 characters of instructions.
- Results are injected as a reference block in the prompt. Your AI is told to treat this data as authoritative.
- API failures degrade gracefully — the analysis continues without combo data rather than failing.

## Artifact saving

Use **Download session (.zip)** in the sticky bar at the top of the page (always available, regardless of step) or in the Step 3 / Step 5 results panel to save the current artifacts locally.

The zip can contain: `00-input-summary.txt`, `01-request-context.txt`, `10-deck-list.txt`, `10b-deck-original.txt`, `60-interaction-audit.json`, `61-wincon-map.json`, `30-reference.txt`, `31-analysis-prompt.txt`, `41-deck-profile-schema.json`, `50-set-upgrade-prompt.txt`, `40-deck-profile.json`, `51-set-upgrade-response.json`, `all-prompts.txt`, and `all-responses.txt`.

Use **Resume from a saved session (.zip)** at the top of the page to upload the same zip later. Resume restores saved inputs and available result JSON. An archive with request context but no saved profile or set-upgrade report opens at Step 1. DeckFlow restores the bracket by tier number first and tries the saved name if needed. Check any notice about a remapped or unmatched bracket.
