---
title: Cut Lab
summary: Take an oversized 101-150 card Commander pool from intake through measured cut decisions, exact-100 tuning, and builder-compatible export.
order: 101
requires_flag: tool.cut-lab.enabled
---

# Cut Lab

The Cut Lab page (`/cut-lab`) is where you take an oversized Commander pool and work it down to a validated 100-card list. After intake, the workspace is a five-slot wizard: **Review pool**, **Plan and lock**, **Cut**, **Check goals**, and **Export**. **Review pool** holds How your pool competes, By type, By subtype, Structural findings, and Role floors; **Plan and lock** holds Plan profile (deck archetype, strategies, and commander themes), followed by Lock your pool with Packages at the end. **Cut** holds Cut rounds, Tune quantities, Cuts made, Kept, and Deferred; **Check goals** holds Goals, Scenarios, and What-if swap; **Export** holds the finished lists and CUT/ADD patches, while Constraints stays above the active step. The sticky step tabs show your progress and the number of cuts remaining; Export is available when the working list reaches 100. The completed intake collapses so the active workspace is not a single long scrolling page. Use the section links on wider screens to jump within the active step, or the **Sections** button on smaller screens to jump directly to a section in any available step. Sections expand when you jump to them, and their open or closed state is remembered. **Back to top** returns you to the Cut Lab heading. The workflow is deterministic and decision-support driven: Cut Lab measures what each cut changes in the deck's numbers, rather than making a judgmental claim that a card is "objectively worse." AI is optional here at most, as an explanation layer, not as a requirement to use the tool.

## Intake

Start from a public URL or paste the pool directly. Cut Lab expects a commander plus an oversized 101-150 card non-commander pool that still needs trimming.

You can independently choose whether to fold in the sideboard, the considering / maybeboard, or both when those boards are where the real candidate cards live. After import, the page shows a Main / Sideboard / Considering breakdown so you can see exactly where the pool size came from.

If the selected boards push the pool out of range, Cut Lab does not fail vaguely. It tells you that the pool is too large and names the per-board counts in the error so you know what to trim or deselect before moving on.

## Declare build intent

Before you start cutting, declare what the deck is trying to do. You can capture the primary plan, secondary plan, intended bracket, and target play experience.

That context matters because Cut Lab measures tradeoffs against the deck's actual goal. A cut that is acceptable in a slower value shell may be wrong for a deck trying to hit a specific payoff window, so the workflow starts by making that intent explicit.

### Choose a deck archetype

In **Plan and lock**, Cut Lab suggests a deck archetype and explains why it fits. You can accept that suggestion or choose a different archetype; your choice always wins. Each archetype adds preset strategies and supplies default turns for casting the commander, establishing the engine, and presenting a representative line. Choose **None** to keep the prior behavior without archetype presets or archetype goal defaults. Manually chosen goal turns are kept when you change archetypes. Strategy and commander theme selections apply as you change them; use the theme expansion control to see more than the most popular themes. Plan profile and Lock your pool open one at a time.

## Protect what cannot move

Some parts of the pool are non-negotiable. The commander is always locked. Beyond that, you can lock individual cards, lock named packages that must survive together, and lock whole role groups out of the cut pool when those cards are already settled. Individual card and package controls live in the Lock your pool section in **Plan and lock**.

In Role floors, **Lock all** locks every card in that role; **Unlock all** releases them. These controls stay in sync with the role controls in How your pool competes. Constraints reports the number of roles fully locked.

Beside the Constraints packages count, a **Manage packages** link switches to **Plan and lock** and opens the Packages section inside Lock your pool.

Use this step to remove "not up for debate" cards from the trimming conversation before the cut engine starts surfacing options.

If a pool card is part of a known Commander Spellbook combo, Cut Lab also marks it with a **Combo piece** badge and an inline disclosure describing which combo it belongs to and what that combo does. This is advisory decision-support, not an automatic lock and not a hidden engine rule: the card can still be considered for cuts, but the workspace makes the combo context explicit so you do not cut one half unknowingly.

## See the pool's structure

Once the pool is loaded and locked, Cut Lab reads the deck's functional composition. It surfaces structural findings such as role and slot competition, plus weak or unmet role floors that would make later cuts risky.

The pool view is also explorable in several lighter-weight ways: a **By type** section groups every card into one primary card-type bucket, and a **By subtype** search lets you ask "how many Allies / Lessons / Legendary cards do I have?" from the rendered pool itself.

You can also set configurable minimums per role. The default ramp floor scales with the commander's mana value; the default draw floor is the low end of the Command Zone template's draw band (10), and both can be raised by commander data or plan strategies. Those floors become hard guardrails for the trimming process, so the deck does not accidentally cut below the baseline you want to preserve for lands, ramp, targeted removal, mass removal, tutors, or any other tracked role.

Role counts are deliberately generous, since they are a decision aid rather than a verdict: ramp includes mana-symbol producers (rocks and dorks, not just "add one mana" text), draw counts you-anchored card draw of any size plus clue/connive card-advantage, and the engines role is limited to repeatable permanents so a one-shot "draw two" spell is not mistaken for an engine. These Cut Lab role tallies are intentionally separate from the Commander Mana Base Analyzer tool's mana-source math, which is tuned for castability rather than counting. In Cut Lab, a land front face or a modal double-faced card with a land back face counts as a land and is excluded from the nonland mana curve. A transforming card with a land back face does not count as a land solely because of that back face.

### Recursion, Stax, and Enablers

- **Recursion** returns or puts cards from a graveyard into your hand or onto the battlefield, as Reanimate does; graveyard hate and effects that only return the card itself do not qualify.
- **Stax** covers continuing restrictions or taxes on opponents, such as Authority of the Consuls making their creatures enter tapped; one-shot effects such as Silence stay Protection.
- **Enablers** covers cards that make you gain life, such as Soul Warden, including cards with or granting lifelink; effects that only say "target player gains life" do not qualify.

These three roles have no minimums and are not part of role floor checks. Stax cards now appear in a Stax role group rather than as a stranded-theme finding.

Enablers appears only when your commander rewards you for gaining life, through a trigger (including "you gain or lose life") or a condition such as "if you gained life this turn". Lifegain is the only supported family today; a commander that only gains life or has lifelink does not activate it. Otherwise, both the Enablers group and its **Add a role** option are hidden. An Enablers edit saved on another deck has no effect in a deck without a matching commander.

## Correct a card's roles

Select a card's name in the pool to open the card window. It shows the card's current roles as chips. Use a chip's remove button to remove that role, or expand **Add a role**, pick a missing role, and choose **Add**. The commander and view-only card windows show read-only chips with no edit controls. Edits save in place without reloading, one edit at a time. Prior cut decisions are kept; the Goals and Compare panels update on **Recalculate**. Lands is fixed, and Ramp is unavailable for lands. An **Edited** chip marks pool rows with role edits. Targeted removal and mass removal are mutually exclusive; a card with no remaining roles is shown as Other. Role edits are limited to 200 cards. Edits on a card that leaves the pool (for example when **Include maybeboard** is unticked) are kept and apply again when the card returns.

In the card window, choose **Reset card roles** to restore that card's inferred roles. This control appears only for edited cards. Edits stay with saved scenarios and affect role floors, cut rounds, and simulation. They do not change exports.

## Inspect any card

Anywhere a card appears in the workspace — a role pill, a structural findings chip, a pool-row name, or a cut proposal — you can click it to open a card popup. The popup shows the card's oracle text so you can check what it actually does without leaving Cut Lab, and it carries **Lock / Unlock** and **Close** so you can lock or unlock the card on the spot. Card text is served from the page itself, so opening a card is instant and needs no extra lookup. Double-faced card names display with a single slash (Front / Back); exports preserve the stored name for Moxfield and convert spaced single slashes to double slashes (Front // Back) for Archidekt.

## Guided cut rounds

When no non-commander cards are locked, **Cut** shows a callout explaining lock protection and a **Lock your pool** link to **Plan and lock**.

Cut Lab then walks you through iterative cut rounds. As you make decisions, the simulation and metrics engine recalculates the deck's consistency numbers so the workspace stays current instead of showing stale advice from the opening snapshot. The cut count and current proposal controls stay visible as you scroll through the evidence. Open **Lands right now** to see the current land count and target, or consult Role floors, Structural findings, and Constraints without leaving the cut step.

Non-infrastructure cards with targeted interaction, mass interaction, or protection stay out of the early off-plan round when one of their own interaction roles is at or below that role’s positive floor in your current working list. They appear in Round 2 when they have a counted finding, otherwise Round 3. When no commander themes are checked and there is no plan signal, rounds stay unchanged. Within a round, they rank as on-plan. Above the floor, surplus interaction remains eligible for early cuts; after an accepted cut reaches the floor, the remaining cards are held on the next queue build.

The important part is the stance: the tool does not tell you that a card is bad. It shows the measurable tradeoff of removing that card. You see what each proposed cut changes in the deck's numbers, which makes Cut Lab a decision-support workspace rather than a judgment engine.

### Commander staples

For a deck with one commander, Cut Lab recognizes commander-specific staples from bundled EDHREC data. It routes those cards into the **Mana base & staples** infrastructure round alongside lands and ramp, so they are proposed only after the other first-pass rounds rather than being treated as ordinary early cut candidates. Commander staple data is provided by EDHREC.

## How it works

The loop is straightforward once the pool is loaded:

1. Lock the cards that must stay. A locked card stays in the deck until you unlock it, and the commander is always locked automatically. Use **Lock** on the current proposal to protect that card and move on to the next eligible proposal without recording a decision.
2. Cut Lab chooses the proposed cut. You do not pick the next card yourself; the engine surfaces one candidate at a time based on the current locked pool, findings, floors, and goals.
3. Work through the proposal queue with **Accept**, **Reject**, or **Defer**. Accept removes the card and moves to the next proposal. Reject keeps the card permanently in this session's deck unless you undo or explicitly reconsider that decision; Cut Lab does not propose it again while that decision stands. Defer sets the card aside to revisit later. **Kept** and **Deferred** list unlocked cards whose latest decision is Reject or Defer, respectively. Use **Undo** on either list to remove that card's latest decision, or **Lock** to protect the card and remove it from the list. Use **Re-run all rounds — your accepted cuts are kept** to reconsider rejected and deferred first-pass proposals and second-pass rejections without undoing accepted cuts.
4. When you are close to 100, use the quantity tuner to adjust basics and other legal multiple-copy cards so the final list lands exactly where you want it.

Lock changes affecting the proposal or Kept and Deferred lists refresh them from the server. If refresh fails, the local lock remains in effect and the lists are rebuilt locally. A locked proposal may remain on screen with its decision controls disabled; unlock it before deciding or retry the lock change. A failed list-row refresh reports that the card was locked and the refresh failed; group lock refresh failures can show a Try again message. Unlock and lock the affected card again to retry a lock refresh. Lock controls are disabled while a decision or **Re-run all rounds** request is pending. Lock changes made while a what-if, adjustment, plan, or role-override request is pending are ignored and the checkboxes return to their saved state; package deletion waits for the request to finish.

Structural findings also use two combo-related labels that mean different things. **Combo-protected** means all pieces for that combo line are present, so the workspace is warning you that the card is part of a currently live line. **Enabler-starved** means that specific line is missing a partner, but the card may still be fully live in another combo or still show up elsewhere as combo-protected. Near-combo suggestions omit known lines outside the commanders’ combined color identity.

## Goals and what-if swaps

Choose **What if I swap this?** on an accepted cut in **Cut** to open **What-if swap** in **Check goals** with that card selected for restoration and focus the working-list card control.

If you care about specific timing goals, pin them directly in the workspace. Goal probabilities and the **Compare to baseline** table are point-in-time snapshots: use **Recalculate goals** and **Recalculate analysis** to refresh them after cuts, while cut counts and structural findings update live per cut. Changing a goal turn hides the old probability until you recalculate.

You can also save named scenarios locally in your browser, which makes it easy to compare different cut paths without losing your current line. For one-off experiments, run a what-if swap to replace card A with card B and immediately see every tracked goal and consistency metric recomputed before you decide whether to keep or discard the change.

## Save and move sessions

Named scenarios keep alternative cut paths side by side, but they live only in the browser you saved them in. When you want to continue on another device — or keep a durable copy of where a build stands — use **Download session** below the step tabs (also in Scenarios) to save a `.json` file named after the deck when a name is available. Loading that file from the empty Cut Lab start page elsewhere restores the same run through the same scenario-restore path. Sessions stay on your machine; nothing is stored server-side.

## Tune to exactly 100

When you are close to the finish line, the **Cut** step gives you direct quantity controls for basics. Inline `+/-` steppers let you raise or lower basic-land counts without leaving the page, and you can add basics from the fixed supported set to land exactly on 100 cards. Jump to **Tune quantities** from the Lands role group, Lands right now, or the under-100 prompt.

Singleton legality is still enforced, so this tuning step helps you finish the list cleanly rather than papering over legality rules.

## Export

Once the deck is a validated 100, export the finished list plus an add / cut patch in both Moxfield and Archidekt text formats. That makes the last step practical: copy the final list or patch straight back into your builder instead of manually reconstructing the cuts.

Cut Lab is behind the `tool.cut-lab.enabled` feature flag. Across screen sizes, the workspace sections collapse into expandable panels so the workspace stays usable without dropping the shipped functionality. The shipped workspace is also verified readable and keyboard-accessible across all supported guild themes.
