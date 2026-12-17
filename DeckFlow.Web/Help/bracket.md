---
title: Commander Bracket Checker
summary: Classify a Commander deck into its official 1–5 bracket using Game Changers, two-card combos, mass land denial, and a declared multi-extra-turn plan — computed locally, no AI needed for the bracket number.
order: 36
requires_flag: tool.bracket.enabled
---

# Commander Bracket Checker

The Commander Bracket Checker page (`/bracket`) classifies a Commander deck into the official WotC 1–5 bracket system using four signals: Game Changers, two-card win combos, mass land denial, and a declared multi-extra-turn plan. The classification is **computed directly in DeckFlow** — no AI round-trip is needed for the bracket number itself.

## Step 1 — Load a Deck

Pick one of two inputs:

- **Public URL** — paste an Archidekt or Moxfield deck link.
- **Paste decklist** — paste a list, one card per line (e.g. `1 Sol Ring`).

Add an optional **Deck name** to label the report.

## Step 2 — Pick a Target Bracket (Optional)

Leave the target unset to get a pure classification. Pick a target (B1–B5) to also receive:

- The specific cards that push the deck over the target (**floor violations**).
- **Starter cuts** — a list of which over-bracket cards to remove and why.
- A **copy-ready AI prompt** that asks the AI to replace each over-bracket card with a power-equivalent legal swap and re-confirm the bracket.

## How Brackets Are Determined

The Commander Brackets Beta ruleset effective December 14, 2026 determines the lowest bracket whose limits the deck meets.

| Signal | Effect |
|--------|--------|
| **Game Changers** | Brackets 1–2 allow none. Bracket 3 (Clash) allows up to 3, with no permanent fast mana Game Changers. Bracket 4 (High-Power) allows up to 6 total, including up to 3 permanent fast mana Game Changers. Bracket 5 (Unlimited) has no cap. |
| **Two-card win combo** | Allowed in brackets 4–5. |
| **Mass land denial** | Allowed only in bracket 5 (e.g. Armageddon, Ravages of War). |
| **Extra turns** | A declared multi-extra-turn plan is allowed in brackets 4–5. Inferred extra-turn signals are informational. |

Tutors on the Game Changers list count toward the Game Changer cap.

Bracket 1 (Exhibition) is self-declared. Zero signals defaults to Bracket 2 (Battlecruiser).

## Combo Detection

Two-card win combo detection queries the Commander Spellbook database. If the service is temporarily unavailable, DeckFlow notes this on the result page and the copied prompt asks the AI to double-check for combos — the classification degrades gracefully rather than asserting "no combos."

## Game Changers List Freshness

The Game Changers list used for classification is dated and shown on the result page. The copied prompt asks the AI to re-confirm current Game Changers membership before suggesting swaps, so a slightly stale list degrades gracefully rather than misclassifying silently.

## AI Platform

If you request a balancer prompt (by selecting a target bracket), choose your AI platform — the prompt is pre-formatted for **ChatGPT** or **Claude**. Paste it directly into a new conversation to get fair, power-equivalent card swaps and a re-confirmed bracket.
