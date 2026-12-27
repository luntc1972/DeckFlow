---
title: Commander Bracket Checker
summary: Classify a Commander deck into its official 1–5 bracket using Game Changers, two-card combos, mass land denial, and a declared multi-extra-turn plan — computed locally, no AI needed for the bracket number.
order: 36
requires_flag: tool.bracket.enabled
---

# Commander Bracket Checker

The Commander Bracket Checker page (`/bracket`) classifies a Commander deck into the official WotC 1–5 bracket system using four measurable signals: Game Changers, two-card combos, mass land denial, and a declared multi-extra-turn plan. The classification is **computed directly in DeckFlow** — no AI round-trip is needed for the bracket number itself.

## Step 1 — Load a Deck

Choose an **Input method**:

- **Use public deck URL** — paste an Archidekt or Moxfield deck link.
- **Paste text** — paste a list, one card per line (e.g. `1 Sol Ring`).

Add an optional **Deck name** to label the report. Check **This deck has a multi-extra-turn plan** if you plan to take multiple extra turns.

## Step 2 — Pick a Target Bracket (Optional)

Every result shows the bracket's expected setup turns and a **Why this bracket** list. Leave the target unset for a classification and a copy-ready classification prompt. Pick a target (B1–B5) below the computed floor to also receive:

- The specific cards that push the deck over the target (**floor violations**).
- **Starter cuts** — a list of which over-bracket cards to remove and why.
- A copy-ready prompt that includes the classification, floor violations, and starter cuts to guide power-equivalent, Commander-legal swaps.

## How Brackets Are Determined

The Commander Brackets Beta ruleset effective December 14, 2026 determines the lowest bracket whose limits the deck meets.

| Signal | Effect |
|--------|--------|
| **Game Changers** | Brackets 1–2 allow none. Bracket 3 (Clash) allows up to 3, with no permanent fast mana Game Changers. Bracket 4 (High-Power) allows up to 6 total, including up to 3 permanent fast mana Game Changers. Bracket 5 (Unlimited) has no cap. |
| **Two-card combo** | Allowed in brackets 4–5. |
| **Mass land denial** | Allowed only in bracket 5 (e.g. Armageddon, Ravages of War). |
| **Extra turns** | A declared multi-extra-turn plan is allowed in brackets 4–5. Inferred extra-turn signals are informational. |

DeckFlow uses the bundled list of 59 Game Changers. Tutors on that list count toward the cap.

Bracket 1 (Exhibition) is self-declared. Zero signals defaults to Bracket 2 (Battlecruiser).

The full scale is 1 Exhibition, 2 Battlecruiser, 3 Clash, 4 High-Power, and 5 Unlimited. A deck can reach Unlimited through mass land denial or other bracket signals. Check with your pod about competitive play.

## Combo Detection

Two-card combo detection uses Commander Spellbook. Classification counts complete combos with exactly two named cards and no required template pieces, regardless of the combo’s result. Pairs beyond the display limit still count. If the service is temporarily unavailable, DeckFlow notes this on the result page and the copied prompt states that combo detection was unavailable — the classification degrades gracefully rather than asserting "no combos." The result shows “Provisional floor” when combo detection is unavailable and the reported bracket does not allow two-card combos. A complete two-card combo could raise the floor.

## Commander Ruleset Date

The result page shows the effective date of the Commander ruleset used for classification, including its Game Changers list.

Ban findings are listed separately from the bracket floor. DeckFlow uses the bundled Commander ban list and dated unban overrides, so stale card data does not block Griselbrand or Sylvan Primordial. Lutri, the Spellchaser is banned only as a companion.

## AI Platform

Choose **ChatGPT**, **Claude**, or **Gemini** when Gemini is enabled. Copy the prompt into a new conversation.
