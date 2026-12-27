---
title: Commander Mana Base Analyzer
summary: Check whether a deck has enough lands and colored sources using Frank Karsten's source-count math — no AI needed for the verdict.
order: 35
requires_flag: tool.manabase.enabled
---

# Commander Mana Base Analyzer

The Commander Mana Base Analyzer page (`/manabase`) scores your deck's land count and colored-source supply against [Frank Karsten's source-count method](https://www.channelfireball.com/articles/how-many-sources-do-you-need-to-consistently-cast-your-spells/). The verdict is computed **directly in DeckFlow** — there is no AI round-trip needed to tell you whether the mana base holds up.

## Step 1 — Load A Deck

Pick one of two inputs:

- **Public URL** — paste an Archidekt or Moxfield deck link.
- **Paste decklist** — paste a list, one card per line (e.g. `4 Island`). Set and collector number are optional but help cards resolve to the exact printing.

Add an optional **Deck name** to label the report.

### Finding your commander

DeckFlow figures out your commander from the pasted list across the common export shapes — an explicit `Commander` section header or `#commander` tag, and Moxfield's header-less **Copy for MTGO** / **Copy Plain Text** formats, which leave the commander as a lone line *after* the `SIDEBOARD` section. Each detected commander is then validated for legality (Legendary Creature, Legendary Vehicle, Legendary Spacecraft with power and toughness, a *"can be your commander"* planeswalker, or a Legendary Enchantment Background), and partner / background pairs are kept together. If nothing in the list is marked as the commander, DeckFlow tries the first card or two.

If validation leaves no valid commander after DeckFlow detects one or you select one, DeckFlow shows a **Pick your commander** panel with a drop-down of the deck's own commander-eligible cards, plus a name-search box. The commander you choose must be in your pasted list, or the panel comes back. The picker sets one commander only; for a partner or Background pair, put both cards under a `Commander` header in your list instead. Choose one and press **Analyze Mana Base** again; your decklist and every other option carry over. Lists with no detected or selected commander can still be analyzed without one. (URL imports already carry the command zone, so the picker is mainly for pasted lists.)

### Deck type and commander importance

- **Deck type** — *Casual* (default; Karsten's full land target) or **cEDH** (a lower land count that assumes heavy fast mana: never below 28 lands with the flag described next off, or 22 with it on). A dark-launch flag, `analysis.manabase.cedh-land-target`, ships OFF by default and is enabled on deckflow.gg; when on, it recalibrates **cEDH only** to a curve-anchored target that nudges toward how many lands winning lists of *your* commander actually run — a per-commander baseline built from the last six months of [TopDeck.gg](https://topdeck.gg/) tournament results (with a commander-specific top-up for lower-play commanders). This drops the flat 28-land floor that flagged most real cEDH winners as "add lands," while still reading grindy, high-land commanders as healthy. When the flag is off, the current cEDH target stays byte-identical. A second experimental cEDH-only flag, `analysis.manabase.ritual-land-credit`, also ships OFF by default and is enabled on deckflow.gg; with both flags enabled, qualifying rituals can trim the target further. The **Numbers** tab shows any ritual land credit on its own line.
- **How important is casting your commander?** — *Central* (must cast as early as possible every game, e.g. Brago), *Standard* (matters, cast when convenient), or *Low* (optional / late value). Central holds the commander's colors to a stricter threshold; it does not change the land target. Both selectors persist when you re-analyze.

### Reduced / alternative costs (optional)

Some cards cost far less than their printed mana value: pitch / free spells (Force of Will), board-scaling self-reducers (Blasphemous Act `{8}{R}` that you usually cast for `{R}`), evoke / suspend, and creature-power reducers (The Skullspore Nexus `{4}{G}{G}`, which *"costs {X} less, where X is the greatest power among creatures you control"*). DeckFlow **auto-detects** these and pre-fills the **"Reduced / alternative costs"** box under **Companion & reduced costs (optional)** — one card per line as `Card Name: cost`, for example:

```
Force of Will: 0
Blasphemous Act: {R}
The Skullspore Nexus: {G}{G}
```

Press **Load deck & detect costs** first to fill the box and review the lines before you analyze. If you go straight to **Analyze Mana Base**, free spells and creature-power reducers are applied at once, but evoke, suspend and board-scaling costs count only when you analyze again with the filled box.

A creature-power reducer like The Skullspore Nexus is resolved against the **greatest fixed creature power in your deck** (the optimistic on-board value) and **auto-applied** to the analysis — so it casts at the reduced cost out of the box, not just as a suggestion. Edit its line to model a different assumption (or type the full printed cost to score it un-discounted).

Edit or clear any line you disagree with (the cost is what the card *effectively* costs you, not its printed cost). The value is a mana **cost**, so it can change colors, not just lower the number: `0` makes a card behave like a true 0-cost spell (it stops demanding its colors), while `{R}` keeps one red pip. An applied override flows through the whole verdict — the castability simulation, the on-curve turn, and the per-color source findings — and the affected rows are flagged with a `*`. Clearing an evoke or suspend line scores that card at its printed cost. Clearing a board-scaling card such as Blasphemous Act leaves it with no castability estimate. Free or pitch spells, creature-power reducers and always-on deck-wide reducers still apply after you clear them; to score a free or creature-power card at full price, type its printed cost.

Once you edit the box, your text is honored exactly as typed — including a box you deliberately empty to reject the suggestions. It is only pre-filled with the detected suggestions until you first touch it, so clearing it sticks instead of silently refilling on the next analysis. Any line the analyzer could not use — an unreadable cost, or a card name that matches nothing in your deck (usually a typo) — is called out under the box as **"N override line(s) not applied"** rather than dropped silently, so you can fix or remove it.

Then press **Analyze Mana Base**. Cards resolve through Scryfall by exact printing first, so alternate or flavor names still match; anything unresolved is listed separately.

## Step 2 — Read The Report

**Download analysis (.txt)** saves the report as text you can paste into an AI chat. The result panel shows:

- **Health verdict** — a four-tier scale that grades the *mana base*, not the curve:
  - **Excellent** — land count is at least the target minus one and no color has any shortfall.
  - **Solid** — the base works with only minor notes: within a land or two of target, or a few demanding cards that cast late because they are *expensive* (a curve problem the mana base can't fix). The report shows how many there are and names the hardest one (e.g. *1 demanding card — hardest: Grand Abolisher (77%)*), and the `.txt` download names them all, so you can decide whether they're worth the strain.
  - **Workable** — one contained color problem the base can fix: a single color short by a source or two, or one color with more color-starved cards than a small ratio of that color. The weakest color also counts as a problem when its hardest spell casts below the bar for your deck type (80% Casual, 85% Focused, 88% cEDH) and color is what holds back at least one of its under-supported cards. A deck with a good average on-curve cast rate, no catastrophic color, no severe color deficit, and no broad color-access shortfall also stays here when a paper land shortfall stacks with one soft color issue.
  - **Needs work** — a real, broad shortage: a color is short by more than about two Karsten sources, or two or more colors are short — or the deck is two-plus lands short *and* the simulation corroborates it (a color issue or broad simulated under-support riding alongside). Broad under-support on its own does **not** red the verdict, and a paper land deficit alone never does either — a ramp-saturated deck whose cards all cast fine in the sim stays out of the red.

  Crucially, a card that casts late only because of its **mana cost** (not its colors) never fails the base — that is a curve issue, surfaced in the castability table, not a mana-base fault. The source requirements are **mulligan-aware** (they account for Commander's free first mulligan) and clamped to Karsten's table as a ceiling, so a tight double-pip like a turn-two `{W}{W}` is neither flagged against an inflated requirement nor pushed past the math.
- **Biggest fix** — one actionable line, chosen so it never contradicts the health/land read: it points at the color that is genuinely short (add ~N sources), else at the land count (add ~N lands), else at trimming the top end, naming the hardest demanding card in the weakest color (or the hardest under-supported card when none survives on the demanding list) — and never tells you to add a negative or "remove" source count. It also will **not** tell you to add lands when the deck is below the Karsten count but the simulation shows every spell still casts fine (ramp covers the gap); in that case the land line reads *"~N under the Karsten count, but ramp covers it"* instead.
- **Land count** — your actual land total vs. the count Karsten's math recommends for your curve (cEDH lowers that target), with an OK / short note. Modal double-faced cards with a **land back** (Agadeem's Awakening, Shatterskull Smashing, and the rest of the Zendikar / spell-side MDFC lands) count toward your land total, since that back really is a land you can play — so an MDFC-heavy deck reads closer to its recommended count.
- **Ramp** — how much acceleration the deck runs: the count of **mana rocks / dorks** (artifacts and creatures that tap for mana — not land-back MDFCs, and not a creature merely handed a mana ability by a granter like Cryptolith Rite) plus the ramp/draw pieces at ≤2 mana value. This acceleration is what lowers the recommended land count. The standard land-target reduction credits **repeatable** ramp and literal card draw. In cEDH, qualifying one-shot rituals can earn the separate land credit described above.
- **Color findings** — for each color: how many effective sources you run (duals, any-color rocks, and fetchlands are credited to every color they can make), the spell driving the requirement (shown as “this deck” if that spell has a board-scaled cost with no castability estimate), and how many of that color's cards are under-supported. The mean cast chance per color is in the **Numbers** tab. An experimental flag, `analysis.manabase.scry-credit`, ships ON for new databases and is enabled on deckflow.gg; when on, each cheap nonland spell with a real **scry N** effect adds **+0.2 any-color effective sources** to the per-color source counts only, and the page and `.txt` download name the exact **N cheap scry spells × 0.2** credit when it applies. Scry credit leaves the land target, castability simulation, and turn-one untapped availability unchanged. It increases the total-source count used to calculate the overall and per-color untapped-source percentages. A card that both draws and scries can count toward both this source credit and the ramp/draw land-target credit. A second experimental flag, `analysis.manabase.colorless-snow`, also ships ON for new databases and is enabled on deckflow.gg; when on, the table gains dedicated **Colorless** and **Snow** rows, so true `{C}` costs need real colorless-producing sources and `{S}` costs need snow sources. Mana rocks with those costs can drive those rows too, and snow status comes from the card's front-face type line. The **weakest color** highlighted is the one a new source would most help (the broadest color-limited shortfall), so it points you at fixable mana — not at a color that merely happens to own a single expensive, late-casting bomb. A well-supported color carries no alarm bar even if it holds a hard-to-cast card (that card surfaces as a curve issue in the castability table instead). The per-color deficit badges are **heuristic guidance** about where another source would help most, not an exact promise about every draw.
- **Conditional Mox modeling** — the five commander-legal conditional Moxen stay in the color-source pool, but they are no longer all treated as perfect untapped fast mana. **Mox Amber** and **Chrome Mox** are capped to your commander's color identity; Amber keeps full untapped fast-mana credit only in legend-dense decks, **Mox Opal** does the same only in artifact-dense decks, **Mox Tantalite** is always treated as delayed/tapped, and **Mox Diamond** keeps full untapped fast-mana credit. This is a density-graded heuristic, not a turn-by-turn simulation.
- **Restricted-source disclosure** — when the experimental `analysis.manabase.restricted-lands` flag is enabled by an administrator (it ships OFF by default and is enabled on deckflow.gg), lands such as Cavern of Souls or Ancient Ziggurat that only spend mana cleanly in some deck compositions are marked with a `†` in their own small disclosure table, plus a footnote and an Unsupported Interactions panel entry naming those lands. That marker means DeckFlow is using a deck-composition approximation for that land, not a spell-by-spell spend simulation.
- **Unsupported interactions** — an honest disclosure (shown only when relevant) of cards the analysis cannot fully model: **X / variable-cost** spells are skipped from the castability simulation, and **flexible split pips** (**hybrid / Phyrexian / twobrid**) carry no hard color requirement (correct per Karsten — they are payable more than one way — but it means their color need is approximated). These cards are listed by name so a clean verdict never quietly hides them.
- **Castability** — a table of each real spell's estimated chance to be cast **on its on-curve turn**, worst-first, with a low / ok / good chip, its **average delay** (how many turns late it typically becomes castable — *on curve* when it lands on time, else *+N.N turns*), and what's limiting it (*mana*, *color: X*, or *mana + color*). Your commander appears in its own **Command-zone castability** section; it is pinned at the top of this table only when an administrator turns that section off. Long tables show the first rows, with **Show all N castability rows** for the rest. Mana rocks, dorks, and lands are counted in the math but not listed as rows. When `analysis.manabase.colorless-snow` is on (it ships ON for new databases and is enabled on deckflow.gg), this same sim also treats true `{C}` and `{S}` costs as real requirements, so the limiting factor can read **color: Colorless** or **color: Snow**; when the flag is off, behavior stays unchanged and colorless-folded pips are not simulated. A `*` next to a card's mana value means a reduced / alternative cost from your overrides was applied. Spells with board-scaled costs have no castability estimate unless you enter a concrete effective-cost override. In cEDH, the table appears when the Early interaction lens is enabled and there are rows to display.

The castability number comes from a **20,000-trial Monte-Carlo simulation**: it plays out games with a London mulligan — including **Commander's free first mulligan** (the first mulligan keeps seven; only later ones bottom a card) — **drawing every turn, including turn 1**. With `analysis.manabase.accuracy` enabled (the default), the simulation also models **how much** mana each source makes (Sol Ring and Ancient Tomb pay 2, Gilded Lotus pays 3 of one color) and is **color-aware when mulliganing** — it ships an opening hand that has enough lands but the wrong colors (a 2+ color deck wants at least two colors in its opening lands), the way a real player would. The flag also enables repeatable **land-ramp** modeling (Cultivate, Rampant Growth): the fetched land joins the simulation as persistent (colorless) mana one turn after the ramp spell resolves, so expensive payoffs in ramp decks are not under-rated. A card on its mana-value turn N has therefore seen its opening 7 plus one card per turn (7 + N). The sim still goes **first for board development** (one land drop per turn, no earlier plays), which is the conservative case for land sequencing, but it draws every turn. Read the number as a **ranking aid**, not a guarantee.

A dark-launch beta flag, `analysis.manabase.ritual-burst-mana` (default OFF), lets **cEDH** and **Focused** analyses credit one-shot rituals as temporary mana on a cast attempt. Culling the Weak and similar rituals require a creature drawn with mana value below the current turn. Each eligible creature can pay for one ritual per attempt, and the spell being tested and any commanders are ineligible. Songs of the Damned uses half the eligible creatures drawn, rounded down, as a conservative estimate of creature cards in the graveyard. Creatures with X in their cost count as if X were 1. Rain of Filth counts all lands in play and helps only non-commander finishers. Finishers include storm spells that drain or damage a player, such as Tendrils of Agony. Ritual burst can affect castability and opening-hand plan and keep-shape metrics. The separate cEDH land-target flag counts only unconditional rituals.

### Command zone callout and companion handling

By default (the `analysis.manabase.commander-castability` flag, on — an admin can hide it), the report adds a **command zone** callout above the per-card Castability table. That callout lists each commander card that starts outside the 99, including partner pairs and Backgrounds, with its estimated chance to be cast on curve. Those cards move out of the per-card table for display only; the underlying health verdict and color findings stay the same. For a single commander, a small **Earlier turns** line under the headline shows the cumulative chance your ramp and fast mana could pay for the commander *before* its on-curve turn (for example `T2 12% · T3 48%` for a four-drop) — turns with a 0% chance are simply omitted, so a ramp-less deck shows no line at all.

Companions are handled separately from the command zone cards. DeckFlow can auto-detect a companion from the **Moxfield direct API**. Archidekt does not expose a reliable Companion category, so Archidekt decks, pasted lists, and the Moxfield Commander Spellbook fallback path rely on the **Companion name** field under **Companion & reduced costs (optional)** instead.

When you name a companion, DeckFlow estimates its castability by adding the companion's "put into hand" step as a simple **+3 generic mana** tax before the spell is cast. This is an approximation meant to rank how castable the companion is relative to the rest of the deck. It is not a rules-exact simulation of every game action or timing edge case.

A standing **"analysis is in beta"** notice appears inside **Deep dive** in every manabase result, whether or not the command-zone flag is enabled. It is a reminder that these numbers are a heuristic guide for comparing options, not a guarantee - treat them as directional.

### Untapped-source (Tap) analyzer

With the accuracy flag enabled, shocklands and other **"pay N life"** lands (Steam Vents, Godless Shrine, and pay-life MDFC backs like Agadeem, the Undercrypt) are counted as entering **untapped** — the way you actually play them — so they help your turn-one casts. Conditional lands are handled more broadly than they used to be: **bond lands** (Sea of Clouds, Training Center) are treated as untapped in Commander; **check lands** (Glacial Fortress) and **Snarls** (Frostboil Snarl) are treated as untapped when your deck runs enough matching land types; and **fast lands**, **slow lands**, and **Mystic Sanctuary-style "three other Islands" lands** are resolved **inside the simulation, turn by turn, at the moment you play them**. Verge lands, Training Compound-style lands, and Vivid lands are also recognized, but those affect color access or limited-use fixing more than the untapped readout. Plain taplands still stay tapped.

By default (the `analysis.manabase.tap-analyzer` flag, on), the report (and its paste artifact) add an **untapped-source** readout — a land that enters tapped can't help you cast on curve, so this measures how much of your mana is available right away:

- **Untapped-source frequency** — the overall share of your mana sources that come in untapped.
- **Turn-1 untapped availability** — the deck-level chance you have an untapped source to spend on turn one.
- **Per-color untapped breakdown** (multi-color decks only) — the same untapped view split by color, so you can see which color is stuck behind tapped lands.

This layer is **informational only**. It never changes the land count, color counts, castability table, or health verdict. The flag is on by default; an admin can hide the block from `/Admin/Flags`.

### Opening hand and plan presence

By default (the `analysis.manabase.mulligan-eval` flag, on), the report (and its paste artifact) add an **opening-hand** block — a mulligan-focused read from the same Monte-Carlo sim:

- **Keepable hands** — the share of London-mulligan openers that keep, with a high/medium/low band. The ideal keep has **3 lands**. A **2-land** seven-card hand requires ramp. At six cards, a two-land hand can keep without ramp. **4–5 land hands** at seven or six cards phase in gradually as the deck’s average nonland mana value rises from 2.75 to 3.25. Cards costing 7+ count as 7 for this purpose. Mulligans to five are not counted as keepable.
- **Keep-size process** — how often the deck keeps at seven versus mulligans to six or five.
- **Colors / curve** — the deck's color count and average mana value.
- **Representative openers** — a few sample kept hands (at seven, six and five cards), each naming a card it can cast on curve and that turn, or saying it is a slow start or has no castable plan.

With the `analysis.manabase.plan-presence` flag on (default; it needs the opening-hand block above, so it also requires `mulligan-eval`), that block gains a **plan-presence** line. It leads with **payoff on curve** — the share of keepable openers holding a **payoff** you can cast on curve, with its own high/medium/low band — because the broader "any win-directed card" number saturates high on real decks and does not separate stronger builds from weaker ones. The line then shows that composite percentage and a per-role breakdown (engine / tutor-combo / interaction; the `.txt` download also repeats payoff).

- A combo or control deck reading **low payoff** is a correct profile, not a fault — its closer is the combo (a tutor-combo card), which shows in the role breakdown.
- **Payoffs & interaction need a permanent:** a **payoff** (a board threat) or **interaction** (removal / counters) counts toward a plan only when it is a **permanent** you can cast on curve — a one-shot burn/extra-turn finisher or a one-shot removal/counter leaves nothing on the board, so it earns no plan role. **Tutors and card draw still count even as instants/sorceries** — a sorcery tutor points at the permanent win, and card advantage furthers the plan. (A pure counterspell, being a non-permanent, no longer makes a hand "have a plan" on its own.)
- The representative openers prefer, at each mulligan depth (7 / 6 / 5), a hand that holds such a castable permanent plan card and name it — so you can see what a hand *with a plan* looks like, down to a mulligan to five.
- Roles come from your Category Knowledge Store, then Commander Spellbook combo pieces, then an oracle-text heuristic. It is a **consistency signal, never keep/mulligan advice**.

Both flags are on by default; an admin can hide either block from `/Admin/Flags`. The separate ritual-burst beta flag above is default OFF.

### Deck types

The **Deck type** selector has three profiles:

- **Casual** — the historic default: Karsten's singleton land target, per-card castability table, plain-language verdict, and the 80% color-support bar.
- **Focused** — a mid-power profile behind `analysis.manabase.focused-tier` (default **OFF**). It behaves exactly like Casual except the color-support reliability bar is **85%** instead of 80%.
- **cEDH** — lower land count, fast-mana heavy, tighter early-color expectations, and cEDH-only lenses.

The **cEDH** mode sets competitive intent independently of your bracket. When an administrator enables `analysis.manabase.baseline` (off by default), the **Community baseline bracket** selector offers **Auto** and tiers **2–5** on the December 2026 scale. **Auto** uses the deck's assessed bracket floor, with a minimum of 2. If classification fails, it uses tier 2 for Casual, tier 3 for Focused, or tier 5 for cEDH. When the community data still uses the older scale, tiers 3 and 4 use approximate old rows 3 and 4. Tier 5 uses old row 5 with cEDH intent and approximate old row 4 otherwise. The baseline identifies an approximate row when one is shown. It appears under your land count as the average number of lands in community decks at that bracket, and it is hidden when the cEDH tournament range is shown.

With the Focused flag **OFF**, the radio stays hidden and a hand-crafted Focused form post falls back to Casual, so the page remains byte-identical to the historic two-mode behavior.

### cEDH keep shapes and casual curve coverage

A dark-launch flag, `analysis.manabase.keep-shapes` (default **OFF**, enabled by an admin after testing), sharpens the opening-hand read for the two formats it serves. It rides on the opening-hand block above, so it also needs `mulligan-eval`.

In **cEDH**, a keepable hand (the mana floor above) is necessary but not sufficient — three lands and nothing to *do* is not a real cEDH keep. So the block adds a **second headline, plan-keepable %**, beside the existing mana-keepable %. A hand is plan-keepable only when it is mana-keepable **and** passes one of three keep shapes:

- **Explosive keep** — a payoff or tutor-combo card you can deploy by **turn 3**, crediting in-hand fast mana (a Sol Ring line that powers out a four-mana payoff on turn 3 counts, even though its printed cost would land later on lands alone). Casting your commander by turn 3, at least one turn ahead of its mana value, also counts.
- **Early engine keep** — a card-advantage / value engine online by **turn 2**.
- **Interaction bridge keep** — at least **two** cheap interaction pieces (counterspells count even though they are non-permanents) plus at least **two** development pieces (lands + ramp) — the hand that survives to reach its plan.

Because plan-keepable openers are a subset of the mana-keepable ones, plan-keepable is always **≤ mana-keepable**. The representative openers each carry a **shape label** (*explosive / engine / bridge keep*, or *no plan by turn 4 — mulligan*), and the line is **turn-capped**: a payoff that only comes online on turn 5 or later is never presented as a workable line. For a **commander-central** deck — one whose commander is a reliably-castable, win-directed early engine — the commander itself can surface as the representative opener when it deploys ahead of curve.

In **Casual** and **Focused** mode, the same flag instead adds a **curve-coverage** line — *plays a spell on ~N of first 5 turns* — a plain read of how often the deck does something in the first five turns, independent of any win-plan tagging.

The flag is seeded **OFF**. With it off (and in casual with it off), the page, the `.txt` artifact, and the swap prompt are **byte-identical** to before; turning it on is an admin action from `/Admin/Flags`. It is a **consistency signal, never keep/mulligan advice**.

### Mana-source disclosure lists

A separate dark-launch flag, `analysis.manabase.source-list` (default **OFF**, enabled by an admin after testing), adds two small nested disclosures inside the existing **Untapped sources** lens.

- **Mana sources** — every physical mana source in the deck, lands and non-lands alike, grouped by card name and shown with compact pip letters (`W U B R G C`).
- **Tapped sources** — only the sources that enter tapped and therefore cannot make mana the turn they are played.

This flag is **display-only**. The Core report always carries the underlying source listing so the analysis stays deterministic; the flag only decides whether that HTML renders on the page. With the flag **OFF**, the page stays byte-identical.

### cEDH: Early interaction

In **cEDH** mode, DeckFlow can also measure your deck's early cheap interaction coverage. For each qualifying interaction spell, the simulation checks whether you have enough **untapped** colored access to hold that spell up on at least one of turns 1-3, then rolls that into a per-card **holdable** percentage.

By default (the `analysis.manabase.cedh-interaction-lens` flag, on), **cEDH only** adds an **Early interaction** lens to the header strip:

- **Qualifying spells** — interaction with an effective mana value of 2 or less after any reduced or alternative cost overrides, including qualifying instant and sorcery counters and removal.
- **Headline support check** — **N / M interaction held up by turn 3** at the same **88%** threshold the report uses for a met support read.
- **Tail-risk disclosure** — the lens shows the **worst 5** holdable interaction spells first, with a native **view all** expander for the rest.
- **Empty-state caution** — if no spells qualify, the lens shows a caution-style **no cheap interaction found** warning instead of silently disappearing.

This interaction lens is a **raw-availability** read and **assumes you hold mana open**.

This layer is **informational only**. It never changes the land count, color counts, castability math, castability sort, castability percentages, or health verdict. It adds a **holdable** badge on qualifying interaction rows. See **How the analysis works** and the **Numbers** tab for the exact interaction formulas and the deck-specific numbers plugged into them.

### Reading the deck

By default (the plain-language layer, on), the result also explains itself in plain English:

- **Metric glosses** — brief plain-English help under the Karsten source check and simulated cast-rate lenses, plus the demanding-cards note when that warning renders.
- **Reading the deck** (Casual and Focused) — a prioritized summary of the top fixes for colors, lands, ramp and draw when there are issues, or a specific why-it-is-fine explanation when the mana base already clears the important checks.
- **Ramp / draw budget** (Casual and Focused) — an advisory line comparing your counts to a ramp target for the deck's threshold proxy and the Command Zone template's threshold-independent 10-12 draw band. The draw band counts card draw (including “draw that many” and “additional card”), Clue/investigate, connive, recruit, and impulse draw from your own library, including draw abilities on lands and commanders.

This layer is advisory only. It never changes the land count, color counts, castability table, or health band. The ramp target is a **community heuristic, not Karsten math**. Its threshold is a single-point proxy taken from either the commander's mana value or the deck's 75th-percentile curve point and applies to ramp only; the draw band follows the Command Zone template. If the verdict surfaces more than three distinct issues, the summary shows the top three and then appends **"...plus N more"** so nothing is silently hidden. In cEDH, the short explanations can still appear, but the **Reading the deck** summary and the ramp/draw budget are not shown.

## Step 3 — See The Formula

Open **How the analysis works** for the methodology. After analyzing a deck, select the **Numbers** tab for the deck-specific calculation.

- **How the analysis works** — the methodology (Karsten's land regression, the cEDH adjustment, and the castability simulation), shown even before you analyze. A cEDH result adds the early-interaction explanation.
- **Numbers** — the land-target formula with *your* deck's values plugged into every term, the per-color source tally, and the simulation parameters, including the cEDH interaction metric when that mode is active. Use it to audit why a color or a card was flagged.

## Step 4 — Optional: Land-Swap Prompt

The math tells you *what* is short, but not *which* lands to add for your specific deck. The optional **"Want specific land swaps?"** block builds a small ChatGPT / Claude prompt framing the deficits. This is the only part of the workflow that needs an AI — the verdict itself does not.

## Notes

- The analyzer is tuned for Commander / cEDH singleton decks.
- The land count uses Frank Karsten's published source-count work; the castability estimate is DeckFlow's own simulation, cross-checked against community mana calculators.
- The same scoring engine is available from the CLI as the `manabase` command. It accepts `--mode casual`, `--mode focused`, or `--mode cedh`. Use `--bracket` with a value from 2 to 5 to select a community baseline bracket. If you omit `--bracket`, the CLI classifies the deck automatically and falls back to the selected mode if classification is unavailable.
- This tool can be turned off by an administrator; when it is, this help topic is hidden too.
