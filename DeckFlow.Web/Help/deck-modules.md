---
title: Deck Modules
summary: Compile one baseline Commander deck's fixed command zone against 2-4 named strategy alternatives with linked mana support, then review each completed configuration's Commander checks against Scryfall card data and compare its mana-base impact.
order: 102
requires_flag: tool.deck-modules.enabled
---

# Deck Modules

The Deck Modules page (`/deck-modules`) is for a deck that already runs one strategy and is asking
"what if I swapped the whole game plan?" rather than "what if I cut one card?" — that comparison is
Cut Lab's job. Deck Modules keeps your fixed command zone and lets you assign the
rest of the pool to a shared Core plus one or more named strategy modules, each with its own linked
mana support, then compiles exactly one 100-card configuration at a time so you can see what the Commander
checks find, what it changes, and how it plays.

Everything here is session-only: there is no saved project, no share link, and no collaboration
surface. The draft lives in this browser tab only. The server keeps only short-lived in-memory
caches for card lookups and analysis handoffs; no decks are stored.

## Import

Start from a public Archidekt/Moxfield URL or a pasted decklist. Deck Modules reads the command
zone only from a commander section in the import (when pasting, a `Commander` header);
it does not guess the commander from the card list, so a paste without one shows a warning and an
empty command zone. Mainboard, maybeboard and sideboard cards are all imported into Unassigned, so
the cards you would swap in are available to assign; a card you leave in Unassigned is left out of
every configuration. If Moxfield blocks the request, the import falls back to Commander Spellbook,
which cannot supply the maybeboard or sideboard: paste the Moxfield export text instead to include
them.

An import stays valid for 30 minutes. After that, re-import the deck to continue compiling,
downloading or analyzing configurations.

## Guided first-run setup

The first import walks you through naming the imported baseline strategy. First enter a name, a
one-sentence play plan, and a declared profile, then select **Add strategy alternative**. You can then
place the cards into three groups:

- **Core** — the shared cards every configuration keeps. The fixed command zone is separate from Core.
- **Strategy (the first alternative)** — the cards specific to that named game plan.
- **Mana Support** — the mana base tied to that specific strategy, since a different plan can
  need a different manabase.

From there you create additional alternatives (2-4 total, each a manually curated, equal-card-count
strategy) the same way, giving each a one-sentence play plan and a **Declared profile** — Casual,
Bracket 4 High Power, or cEDH.

That profile is not only a label: it also selects the mana-base mode used when you analyze the
compiled configuration. cEDH sets competitive intent and selects the cEDH mode; Bracket 4 High
Power maps to Focused. Both raise the color-support bar above Casual, and cEDH also lowers the
land target. The equal-card-count
balance check counts each alternative's strategy cards only — linked mana support is excluded.

## Compile one configuration

Select one alternative, then choose **Compile modules**. Deck Modules compiles Core plus that alternative's
cards plus its linked mana support, laid over the immutable command zone from the import. Compile
looks up each card in the selected configuration using Scryfall card data through DeckFlow's shared
Scryfall rate limit. It remembers found cards for a day and names Scryfall reports as not found for
an hour; other unresolved names are not remembered.
Compile and Download share a limit of 30 requests a minute per client. If you exceed it, the request returns HTTP
429 and you see "Too many Deck Modules requests. Wait a minute and try again."

The report covers three Commander checks:

- Whether cards are banned or not legal in Commander, using the bundled Commander ban rules and dated unban overrides,
  with Scryfall's Commander status as a fallback.
- Copy limits: only one copy of each card is allowed unless it is a basic land or its text allows
  more. If the text allows up to N copies, the count is checked against N.
- Color identity against the combined color identity of the command zone.

The report puts problems under a "Findings" heading. Information that is not a finding about the
deck, such as cards that could not be verified or a skipped check, appears under "Notices".

Compile does not check commander eligibility, partner or Background pairing, companion, deck size
beyond the existing 100-card count, or printing or set legality.

The "could not be verified" line means that card data was unavailable, not that there is a finding
about the deck. It appears when Scryfall is slow, down, does not know a card name, or upstream lookups
are paused for two minutes after a Scryfall outage. It names up to
ten cards, with the rest behind "Show the other N card(s)", which opens the hidden names as a list.
Download and Copy still work.

When the commander cannot be verified, the color identity check does not run and the report says
so. If lookup is turned off, the report says legality was not checked. Only a verified configuration
with no findings or notices shows **No legality findings.** followed by the "Checked with Scryfall
card data" sentence.

While a compile runs, the **Compile modules** button reads "Compiling…" and **Download compiled text**
and **Copy compiled text** are disabled until it finishes. The previous report stays on
screen until the new one replaces it, unless the configuration was edited in the meantime or the
compile fails.

Compile also reports:
- The exact **swap checklist** for moving from the imported baseline to this configuration: what to
  add, what to cut, and what a full reset back to baseline looks like.

## Per-configuration analysis

Once alternatives are balanced, select **Analyze mana base** to see what it actually changes, compared against
the Mana Base results and the December 2026 Commander assessment. The assessment shows the bracket
floor, which cards are Game Changers, their total, and the Permanent Fast Mana count. Deck Modules
does not check two-card combos, so the bracket floor is provisional and a full check may raise it.

- **Mana-base analysis** — land count against the configuration’s target and color-source shortfalls,
  using the same calculations as the Mana Base page. It also shows overall health, ramp sources, and
  hard-to-cast cards.
- **Interaction by module** — how many interaction cards each module contributes when Deck Modules
  can identify their source. Commander assessment totals cover the entire configuration.
- **Comparison table** — compare two analyzed configurations side by side for land-count changes, per-color
  source changes when both have source data, and each module’s interaction count.
  It also compares the land target gap, ramp sources, hard-to-cast cards, and health. If one has not been analyzed,
  the page asks you to `Analyse <name> first.` Every metric is tracked as present, absent, or unchanged;
  missing metrics read as "Not analysed" rather than zero.

Deck Modules deliberately shows compact status and deltas here, then hands you to the existing full
Mana Base report for the deep read rather than duplicating its per-card castability table, tap
analysis, or opening-hand simulation.

## Hand off to Mana Base

From an analyzed configuration, one link opens the full Mana Base report already populated
with that configuration's decklist — no re-resolution, no manual copy/paste. That handoff link is
short-lived (minutes, not a saved or shareable link): once it expires, following it lands on the
ordinary empty Mana Base form with a notice instead of an error.

## Download and copy

Copy or download the selected configuration's complete list alongside its IN/OUT/reset swap
checklist. The text includes headings and swap lines, so paste it into your AI, or copy only the card
lines into Moxfield or Archidekt. Both include a legality section when
applicable, with findings and notices (including unverified cards), verified clearance or a statement
that lookup was turned off. Download checks legality again before producing the file; Copy uses the
current report. If the downloaded result differs, a notice tells you to compile again to update the
report and Copy.
Download is unavailable until compilation has no structural diagnostics (such as failing the 100-card
count), while Copy still copies the current report.

Deck Modules is behind the `tool.deck-modules.enabled` feature flag and lives in the Build section
of the tools nav.
