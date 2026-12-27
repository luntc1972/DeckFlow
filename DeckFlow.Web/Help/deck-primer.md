---
title: Deck Primer
summary: Build a grounded AI prompt that turns your decklist into a pilot-facing deck primer.
order: 15
requires_flag: tool.deck-primer.enabled
---

# Deck Primer

The Deck Primer page (`/deck-primer`) builds a prompt you paste into your AI chat to get back a **deck primer** — a structured, pilot-facing guide for playing a Commander deck. A primer can cover the commander's identity and role, win conditions and card choices, verified combo lines, gameplay sequencing and mulligan rules, matchup strategy, budget cuts and upgrade paths, and common-mistake reminders.

DeckFlow does not write the primer itself. It assembles a prompt grounded in your real decklist, live combo data, and metagame context, so the AI answers from facts instead of guessing. You pick which sections you want, copy the prompt, and paste it into your AI.

The workflow is three steps.

## Step 1 — Import the deck

Choose an **Input method**:

- **Paste text** — paste exported deck text (Moxfield bulk-editor output, Archidekt export, MTG Arena export, or plain text).
- **Use public deck URL** — paste a public Moxfield or Archidekt deck URL (for example `https://moxfield.com/decks/…` or `https://archidekt.com/decks/…`).

The deck is parsed and resolved. DeckFlow uses the card in the **Commander** section as your commander. If there is no Commander section, it uses the first card in the list without checking that it can be a commander, so mark your commander or list it first. The chosen input method round-trips with the form, so it survives refreshes and step navigation.

## Step 2 — Choose bracket, AI platform, and sections

Configure the primer:

| Setting | Purpose |
|---|---|
| **AI platform** | ChatGPT, Claude, or Gemini when enabled. This selects which prompt variant Step 3 shows — the wording is tuned per platform. |
| **Target Commander Bracket** | Exhibition, Battlecruiser, Clash, High-Power (default), or Unlimited. The bracket controls which sections are available and which matchup/meta context is pulled in. |
| **Primer style** | **Standard** (clean, paste-anywhere markdown) or **Moxfield-style rich** (adds a clickable table of contents, callout boxes, collapsible combo lines, matchup tables, and ASCII/markdown visuals for pasting into a Moxfield description). At **Unlimited** (tier 5) with **cEDH intent** enabled, a third option, **Full cEDH primer**, appears: it uses the rich formatting, forces full cEDH section coverage, and asks for extra competitive depth (fast-mana lines, operating under stax, free-interaction counts, win-by-turn windows, and named-archetype matchups). |
| **Primer sections** | The parts of the primer you want the AI to write. |

Sections are grouped into five collapsible groups — **Identity**, **Combos**, **Gameplay**, **Matchups**, and **Maintenance** — with checkboxes for each section and a running "selected" count per group. Each section has a short "What this adds" note describing what good AI output for that part looks like.

The available sections depend on the bracket and **cEDH intent**. Some are **Unlimited with cEDH intent only** (for example a cEDH-metagame matchup section), and some are available outside cEDH (for example battlecruiser-politics guidance). The list updates as you change the bracket or intent. If you leave the section choices alone, a sensible preset for the selected bracket is used. Your browser remembers the sections you pick for each bracket.

A Primer packet records the ruleset ID. Legacy packets with a cEDH target and no saved intent setting restore with cEDH intent when the target resolves to Unlimited. Other restored tiers clear that setting. If an uploaded packet shows a ruleset warning, regenerate the primer to enable copying the saved prompt.

Click **Generate Primer** to build the prompt. When building, DeckFlow:

- Loads and parses the deck and resolves the commander.
- Queries the **Commander Spellbook** API for verified combos and near-combos in the list.
- For Unlimited with cEDH intent, pulls current archetype names from **EDH Top 16** for the matchup targets.
- Counts matching rows for ramp, draw, tutors, and interaction from the commander's category data to ground the prompt.

## Step 3 — Generate and copy the prompt

Step 3 shows three things:

- **Suggested chat title** — for example `Deck Name | Deck Primer`. Rename your AI conversation to this before pasting, so the primer is easy to find later. A copy button is provided.
- **Deck summary** — deck name, format, commander, main deck and commander card counts, possible includes (maybeboard and sideboard together), and target bracket.
- **Primer prompt** — the prompt to paste into your AI, with a copy button and an approximate size (for example `~2.5 KB`). When Gemini is selected and the prompt is over 32 KB, a caution suggests trimming sections or pasting in parts.

Copy the prompt into the selected AI chat. The ChatGPT prompt requests a single fenced `markdown` block. The Claude and Gemini prompts request readable Markdown. Each asks for the selected sections in order. With **Moxfield-style rich** or **Full cEDH primer** selected, the prompt also asks for a table of contents, callout boxes, collapsible combo lines, tables, and ASCII/markdown visuals.

## Saving and resuming a session

Use **Download session (.zip)** to save the current setup — deck source, bracket, AI platform, and selected sections — along with the generated prompt variants and the normalized decklist. Use **Upload & Resume** later to restore that setup from the `.zip`. When the site operator enables `tool.primer.stale-flag`, resume restores the saved prompt verbatim. Use **Generate Primer** or **Regenerate primer** to refresh it. With the flag off, resume rebuilds the prompt using the deck source submitted in Step 1, if supplied, or the archived deck.

## Staleness banner (optional)

With the staleness flag enabled, Step 3 can warn when the restored prompt is out of date. The warning appears when the archive contains a saved generation hash and Step 1 contains a parsable pasted deck that differs from the saved deck. The banner reads *“Deck changed since this primer was generated — N cards differ. Regenerate to refresh the primer.”* Use **Regenerate primer** to refresh it.

Staleness checks compare board, card name, and quantity. Moving a card between boards can trigger the warning. Reordering cards or swapping printings leaves the comparison unchanged.
