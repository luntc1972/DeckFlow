# 0016 · Resolve Goldfish spells and abilities on a shared stack

**Proposed on 2026-12-30 against T14, `81bfdb346`.** The internal scripted table pilot covers S0–S2, selected S3 effects and initial S4 support for ordinary turns, paid casts, counterspells and stationing. The default simulator still uses the trigger queue. [Review and verification](../goldfish-stack-evaluation.md#s4-priority-and-imported-readings) identify the remaining S4 work. S5 adoption is deferred.

## Decision

Build one stack per simulated game for supported spells, activated abilities and triggered abilities. Start with the cast, counterspell and resulting trigger sequence in a four-seat table. Prove it changes the two wrong outcomes in the [evaluation](../goldfish-stack-evaluation.md) before adding more timing events to JSON.

Keep the existing pilot in charge of strategy. A player who has no modeled response passes. The engine decides when that player can act, which choices are legal, what resolves next and whether it succeeded. The same stack can run solo with a synthetic rival policy. No interactive priority prompts, general Oracle parser or new public configuration format are needed.

Run two architectural milestones in parallel. The stack determines when actions resolve. [Removing card-specific C#](#milestone-m-for-removing-card-specific-c) determines where their behavior is defined. S5 evaluates both before the pilot becomes the default.

The immediate consequence for T15 is to establish a reliable priority window first. Jadzia Dax and Seven of Nine should eventually share a first-main-phase event. Neither card should need its own ordering code.

## Evidence and alternatives

In four counterspell trials the two-life responder died to Kambal yet countered the spell. A small guard fixed that row. In four nested-trigger trials it still produced two wrong winners and left the original creature on the board in all four. The timing defect exists independently of which card names live in JSON. [Fixtures, temporary patch and runnable reproduction](../goldfish-stack-evaluation.md).

| Candidate | Dead responder | Nested trigger and turn order | Cost and decision |
|---|---|---|---|
| Guard after casting the counter | Fixes the observed synchronous case | No change in four trials | Small emergency fix if needed. Does not cover later removal or a counter targeting a counter. |
| Reverse the queue or add deferral scopes | Still commits the counter too early | Reversing collection order cannot express both controller choice and separate waves of triggers | Cheap per instance, with each new hook responsible for timing. Reject as the shared solution. |
| Shared stack, pending triggers and a priority loop | Counter targets a live spell and succeeds only on resolution | Each wave is ordered by controller and placed over earlier work | Recommended. Requires separating selection, payment and resolution and making loss checks explicit. |
| Complete rules interpreter and strategic response search | Could cover the same cases | Could support much broader interactions | Defer. No evidence these failures require implementing the full card pool, general replacement ordering or adversarial search. |

Only the first option was implemented experimentally. The proposed stack has no measured speed or win-rate claim.

## Where the simulator currently decides timing

| Current path | Change in responsibility |
|---|---|
| [GoldfishPlayer.Cast and TakeFromOrigin](../../DeckFlow.Core/Goldfish/GoldfishPlayer.cs) remove the card, notify listeners, ask for an answer and resolve the spell in a single call | Separate commitment from completion. Only the top-level main-phase pilot can wait for the stack to empty. |
| [TableAnswers](../../DeckFlow.Core/Goldfish/TableAnswers.cs), [TableProtection](../../DeckFlow.Core/Goldfish/TableProtection.cs) and [table interactions](../../DeckFlow.Core/Goldfish/TableGame.Interactions.cs) choose and apply answers directly | Reuse candidate ranking and cost checks. A candidate becomes a proposed action. Its effect and riders execute only if its own frame resolves. |
| [TableGame](../../DeckFlow.Core/Goldfish/TableGame.cs) tracks turn order, seat losses and outcomes. Its spell notifications walk the seat array. | Pass the active seat and actual turn order to the engine. Split recording a life change from eliminating players and declaring a winner. |
| [GoldfishTriggerQueue](../../DeckFlow.Core/Goldfish/GoldfishTriggerQueue.cs) drains FIFO entries, defers some casts and limits recursion | Retain the event budget and causal history. Separate captured triggers from objects already on the stack. Remove redundant scopes as paths migrate. |
| [Card models](../../DeckFlow.Core/Goldfish/GoldfishPlayer.CardModels.cs), [opponent payments](../../DeckFlow.Core/Goldfish/GoldfishPlayer.OpponentCastRules.cs), [rule actions](../../DeckFlow.Core/Goldfish/GoldfishPlayer.CardRules.cs) and [opponent events](../../DeckFlow.Core/Goldfish/GoldfishPlayer.OpponentEvents.cs) also run effects inline | Produce trigger instances. Keep action evaluation and card-specific decisions behind typed handlers. |
| [GoldfishGame](../../DeckFlow.Core/Goldfish/GoldfishGame.cs) approximates solo answers and [IGoldfishDriver](../../DeckFlow.Core/Goldfish/IGoldfishDriver.cs) exposes a boolean answer | Use a solo policy adapter. Label synthetic outcomes separately. Never fabricate an opposing card, cost or cast event from a probability roll. |

## Proposed internal contract

```mermaid
flowchart LR
    P[Pilot or response policy] -->|propose action| G[Game and legality checks]
    G -->|committed spell or ability| S[Shared stack]
    G -->|observed event| T[Pending triggers]
    T -->|placement at priority checkpoint| S
    S -->|resolve top after passes| E[Existing effect handlers]
    E -->|change state and record events| G
    G -->|priority and legal choices| P
```

Use small internal value types in `DeckFlow.Core/Goldfish`. These are proposed responsibilities. Implement the first slice with concrete types and existing test seams.

| Concept | Minimum state and invariant |
|---|---|
| `GoldfishStack` | One game-owned LIFO buffer, a separate pending list, resolving depth, active seat, priority holder, consecutive passes, monotonic IDs and the shared turn budget. Only the outer loop advances priority. |
| `StackFrame` | Unique frame ID, kind, owner and controller, object identity, chosen modes, targets, cast values such as X, resolution handler and cause ID. One ability with three instructions is one frame. Copies get distinct IDs. |
| `PendingTrigger` | Triggering event ID, controller at trigger time, source incarnation, ability index, relevant event facts, captured values and causal parent. It has no position on the stack until placement. Each qualifying source or multiplier creates a separate instance. |
| `ObjectRef` | Seat, zone, object identity and incarnation. A permanent that leaves and returns is a new object. Stack targets use frame IDs. Retain only last known values required by the supported effect. |
| `ActionProposal` | A legal candidate, intended choices, target identities and a proposed payment. No hand, mana, random stream or reporting mutation during enumeration. Revalidate before commitment. |
| `FrameOutcome` | Distinguish rejected before commit, resolved, countered, all targets illegal, removed with player and simulation stopped. Record cast, costs, result and attribution separately. |

Keep direct references to immutable compiled rules and use indices or small typed payloads for native effects. Never retain a span, a mutable selection buffer or a closure over a later-changing loop variable. A source can disappear without cancelling its ability. Read current values on resolution when the ability asks for them, and use last known information where required. Recheck source identity before placing counters on it.

## Execution model

Use the [Wizards Comprehensive Rules](https://magic.wizards.com/en/rules) as the authority. The numbered references below use the [June 19, 2026 edition](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf). Recheck the applicable edition when implementing a new mechanic. The proposed simulator covers a subset of the rules.

### 1. Commit a legal action

Under [CR 601–602](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=90), reserve a provisional stack object during announcement. Choose modes, X, alternatives and legal targets, determine costs, use permitted mana abilities, then pay. No other player gets priority partway through this process. Preserve the correct order of events caused by payment, including sacrifice, discard and mana production. Capture triggers from those events without placing them yet.

- Preflight the entire proposed payment before mutating live state. A rejected proposal spends nothing and publishes no events. If a supported cost cannot be committed safely, reject it during preflight. Never partially pay and try a second candidate against the changed state.
- Some current callers already pay before `Cast`. Move each caller to one payment owner. During migration, an explicit already-paid adapter carries the payment record and starts capture before paying. Never charge twice.
- A completed cast records the origin change, cast count, commander tax history and actual cost once. Update first and second spell counts before matching cast triggers. A copied spell normally enters the stack without a cast event. Casting a copy when an effect instructs that action is a cast.
- Mana abilities resolve immediately. A land play is a special action. Static effects, replacement effects and turn-based actions do not use frames. Their consequences may still trigger abilities. A triggered ability that happens to add mana, such as Jadzia’s first-main trigger, does not automatically qualify as a mana ability. See [CR 405.6 and 605](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=101).
- An effect can explicitly instruct a player to cast a spell during resolution. Commit that spell above the resolving object, finish the original instructions and defer the next priority checkpoint. Do not recursively run the priority loop.

### 2. Capture at the event, place when priority is due

Match listeners using the event’s actual before or after state, including look-back where the rules require it. Snapshot all eligible controllers before executing any reactions. Capture actual changes, such as life gained or separate cards drawn. An attempted empty draw is a pending loss condition, not a successful draw. A search can find nothing. A shuffle alone remains unrelated.

At a checkpoint, perform applicable state-based actions simultaneously and repeat until stable. Then detach the waiting trigger batch. Place it using [CR 603.3b–d and 603.4](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=96).

1. Start with the active player and follow the actual turn order, skipping departed players. Each controller orders their ordinary waiting triggers from bottom to top. This is active player, nonactive player order (APNAP).
2. Repeat APNAP for the remaining triggers whose trigger condition is another ability triggering. Keep this pass empty until such listeners are supported.
3. Make placement choices for each trigger, including required targets and modes. If there is no legal mandatory choice, remove that trigger. An optional zero-target choice differs from choosing a target that later becomes illegal.
4. Repeat state-based actions and placement for new events produced during this process. Only then grant priority. Preserve the active turn’s position if the active player leaves. The next eligible player takes priority.

An intervening “if” condition must hold at the event and again at resolution. An ordinary instruction containing “unless” is evaluated when that instruction executes. A triggered “may” decision normally belongs at resolution. A source’s controller orders simultaneous triggers even if their event timestamps differ within this batch.

Use explicit ordering in test scripts. The default pilot can rank existing strategic preferences, then break ties by stable source and ability order. Reverse a desired resolution order when placing a controller’s group. Do not depend on dictionary iteration, seat number or file order. Never reorder across controllers to favor a payment offer.

### 3. Give priority and resolve one object

The priority rules come from [CR 117.3–5](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=32). One game loop owns every pass and resolution.

```text
before granting priority to the designated player
    settle state-based actions and pending triggers to a fixed point
    stop if the game ended
    redirect priority if the designated player left

while the game is live
    ask the priority holder for a legal action or a pass
    if an action is committed
        reset consecutive passes
        checkpoint with that player designated to receive priority again
    else if another living player still needs to pass
        advance in turn order
    else if the stack is empty
        return the all-passed result to the step or phase driver
    else
        reset consecutive passes
        resolve exactly the top object, recording events as they happen
        checkpoint with the active player designated to receive priority
```

Split the existing boolean cast contract into two operations.

- `Commit(proposal)` returns rejection or a frame ID. All casts from responses, triggers and resolving effects use this operation. A nested caller may inspect whether a cast happened. It cannot branch on a future result. A sequence that needs a later outcome records a continuation keyed by frame ID and yields to the outer driver at a legal boundary.
- `AdvanceToEmptyStackDecision(rootId)` belongs exclusively to the top-level turn driver. It returns a legal empty-stack pilot decision, all passed on empty, active pilot departed, game ended or simulation aborted. If the active pilot leaves, transfer any pending work and the next priority position back to the same turn driver. Continue the turn without an active player under [CR 800.4j](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=232). Do not clear the stack or skip remaining priority windows. The legacy wrapper returns false for a departed pilot. It exposes the recorded root outcome even when that frame left the stack earlier. Only the main-phase wrapper may adapt this to a legacy final boolean. Reject recursive advancement. A resolving effect completes its own instructions before any other frame resolves.

The main-phase pilot must be able to take its next ordinary action when it has priority with an empty stack. Returning control to that pilot is not a pass. For a synchronous bridge, yield at that decision point with the original frame’s outcome. End the phase only after all players actually pass on empty. Preserve no-priority steps and cleanup exceptions in the turn driver. Never resolve the whole stack just because all players passed once.

The first response policy may use existing threat rankings, answer reserves, flash restrictions and counter filters. A response can target a legal spell below the top, including another counterspell. Check legality independently of whether the pilot wants to act. A spell that cannot be countered can still be a legal target. Apply its protection when the counter tries to resolve. Auto-pass a seat only when its policy would pass, without spending random draws or skipping required checkpoints.

### 4. Finish an object without interruption

Apply [CR 608](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=105) to each supported frame.

- Recheck intervening conditions and target legality. If at least one target was chosen and all are now illegal, skip the entire effect, including unrelated instructions. If some remain legal, execute the applicable instructions. Never silently retarget.
- Run the frame’s printed instructions in order. Record new triggers immediately but resolve none of them within those instructions. During a payment request allow the applicable mana abilities. Do not run priority or ordinary state-based actions between instructions.
- For Archivist, gain life then draw. Enduring Tenacity’s trigger waits. For a custom draw followed by gain, Sheoldred’s trigger also waits. Check the ability’s remaining instructions even if a player reaches zero life temporarily. Explicit game-ending effects and actual departures still take effect as the rules direct.
- Move a resolving permanent onto the battlefield once. Apply replacements and continuous effects at their proper times, capture entries and multipliers, and finish the frame before placing their triggers. Spells that leave the stack use one finalization path for destination, costs already paid and reporting.
- On a successful counter remove only the targeted frame. Its independent cast triggers survive. If the counter disappears or its target becomes illegal, it cannot increment the success count or apply a success-only rider. Follow the individual rider’s wording.

### 5. Check losses and clean up

Start with life totals and attempts to draw from empty libraries. Integrate supported creature death, toughness, loyalty, poison and commander damage checks before enabling interactions that depend on them. Compute each wave from one state snapshot. Preserve causes and last known information for simultaneous losses and deaths. Determine the winner after the wave, including no survivor. See [CR 704](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=195).

For [CR 800.4](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=231), remove objects owned by a departing player, end control effects, remove remaining noncard stack objects they control and exile applicable remaining objects under their control. Suppress pending triggers that cannot be placed for that player. Leave other players’ objects intact and recheck affected targets at resolution. If a control-changing interaction cannot be represented, keep it outside the pilot. Preserve previous casts and costs in the trace. Stop awarding wins from callbacks partway through a resolving frame.

## Keep authoring card rules simple

The current [card authoring guide](../goldfish-card-rules.md) remains the interface. Authors continue to supply printed ability text, a supported event, constraints and an ordered list of actions. One matched ability yields one pending trigger per eligible source and repetition. A handler translated from native code uses the same contract. Authors never set a stack position, priority, event budget, callback or seat order.

| Example | Capture | Decide later |
|---|---|---|
| Archivist of Oghma | Actual opponent search, even outside a main phase | Resolve life and draw in one frame. Both can create future triggers. |
| Gleaming Splendor | The draw that crosses each opponent’s second-card threshold this turn | Create one Treasure per captured trigger. A nested draw starts its own event. |
| Esper Sentinel and Rhystic Study | Qualifying cast and identity of the caster | Use the relevant current or last known power, payment options and available mana at resolution. Reevaluate after each payment. |
| Kambal | Opposing noncreature cast | Apply life changes in order, then check losses before an older counter can resolve. |
| Urza and Gandalf | Qualifying entry with applicable extra triggers | Each trigger makes its own Construct. Recompute dynamic power when state changes. |
| Jadzia and Seven of Nine | Beginning of the controller’s first main phase, once | Each ability resolves separately. Read Jadzia’s counter total after adding the counter. Check distinct land names after Seven draws. |

A delayed tax consults the payer’s **current pilot plan**. Store the reserved costs and unavailable tap sources in owned, versioned plan data. Recompute or invalidate them when a combo piece disappears, the plan advances or the payer leaves. A strategic reserve may make the default pilot decline a legal payment. A scripted pilot can spend that mana. Never snapshot a borrowed span in the trigger or treat the reserve as a rule of legality.

For example, this existing rule should work without a schema change. Its two actions share one position on the stack.

```json
{
  "line": "Whenever an opponent searches their library, you gain 1 life and draw a card.",
  "when": "opponentSearchesLibrary",
  "do": [
    { "action": "gainLife", "count": 1, "choice": "required" },
    { "action": "draw", "count": 1, "choice": "required" }
  ]
}
```

Preserve the single-owner check for each printed ability. An adapter can change how a selected handler is scheduled without adding a second listener. A disabled rule stays disabled. Keep T14’s draw-last validation until **all** relevant draw paths, including Sheoldred, use the checkpoint. Remove that restriction only with a formerly rejected positive test and an independent negative case. New timing vocabulary still needs real cards and an authoring trial.

## Safety, speed and observation

- Keep the current 1,000-unit turn allowance for the comparison. Reserve each table trigger once at capture, including deferred triggers. Moving it to the stack and resolving it consume no second unit. Preserve the solo event charge, including empty events. Capture all eligible listeners before dispatch. Track any change to the accounting separately.
- Retain causal parent IDs across placement, targeting, responses and resolution. Keep legacy ancestor suppression only in the old control. Do not drop an event because an ability repeats on its causal path. A life-gain and drain chain can legitimately end in a win. Test finite chains, the Revenant draw interaction and limit exhaustion separately. Bound repeated actions, pending frames and checkpoint iterations separately from the trigger budget. On exhaustion report an incomplete simulation with a reason. Never declare a winner based on dropped work.
- Use reusable per-game buffers and compact frame payloads. Do not allocate one delegate per trigger. Keep ordinary traces off in production. Fast paths for sparse decks must preserve cast records, checkpoint semantics and random streams. Never infer that there can be no responses merely because a deck has no JSON rules.
- Provide an opt-in trace with game seed, turn, active player, priority holder, action, event ID, parent ID, frame ID, source incarnation, controller, target IDs, pass count, stack depth, budget and outcome. Record state changes and reasons for invalidation. Keep traces outside normal CLI and web reports.
- Compare a native and JSON version of the same ability under the same scheduler. Then compare scheduler behavior separately. A changed winner is a prompt to inspect the first differing event. An unchanged winner can hide wrong sequencing, as the two matching winners in experiment 2 illustrate.

## Milestone M for removing card-specific C#

**Accepted goal, migration in progress.** A contributor can add a card that uses supported mechanics by writing JSON and tests. Adding a genuinely new mechanic may require reusable C# and a corresponding addition to the authoring guide. The milestone covers all production Goldfish paths, including solo, table, the stack pilot and any retained fallback. It extends [ADR 0013](0013-goldfish-card-rules.md) beyond selected abilities.

### Ownership

| Owner | Responsibility |
|---|---|
| Card JSON | Select the card and printed ability. Declare costs, modes, targets, conditions, events, ordered actions, durations and replacement effects. |
| Strategy and combo data | Describe preferences, response conditions, combo requirements, repeat choices and legal exits using the same ability references. |
| Shared C# engine | Profile cards, validate definitions, execute generic mechanics, enumerate legal choices, evaluate preferences, run priority and state checks, and enforce budgets. |

Card names, IDs and printed text may identify data. They must never select a special execution path in production C#. This includes named handlers, hardcoded ability text, card-specific flags, lookup tables, scoring exceptions and single-card operations hidden behind JSON. Generic text recognition can continue where it owns an ability. Tests and examples may name cards.

Compile definitions once during profiling. Give each supported ability exactly one execution owner and report conflicts with the card, line and definition path. Preserve the existing local override contract. Embedded definitions do not automatically expand what local files can do. Record the selected rules and strategy versions for replay. Keep stack order, legality, costs and safety limits under engine control. A preference can select only a legal action. A combo shortcut must preserve response windows, mandatory outcomes and legal ways to stop.

### M0 inventory and regression check

The [open inventory](../goldfish-native-inventory.tsv) tracks decisions by card or face and production source file. Each row identifies the behavior C# owns and the mechanic needed to migrate it. One ability can have separate rows for recognition, execution and strategy. Source paths start under `DeckFlow.Core/Goldfish`. Test paths start under `DeckFlow.Core.Tests/Goldfish`. A suite name points to relevant tests. `missing` means no test was confirmed. Verify the individual assertion before retiring a branch.

The reviewed baseline spans 180 production files. It contains 597 decisions across 250 card names or faces and 12 shared patterns. Of these, 288 lacked a confirmed test reference. Filter the inventory by category for the remaining work.

| Category | Initial rows | Category | Initial rows |
|---|---:|---|---:|
| Trigger | 87 | Land | 77 |
| Activation | 65 | Ownership | 64 |
| Policy | 63 | Resolution | 47 |
| Combo | 45 | Mana | 37 |
| Replacement | 21 | Targeting | 25 |
| Profile | 30 | Continuous | 23 |
| Response | 13 | **Total** | **597** |

The Goldfish test filter runs two complementary checks.

- [GoldfishNativeInventoryTests](../../DeckFlow.Core.Tests/Goldfish/GoldfishNativeInventoryTests.cs) checks the rows, counts quoted names and flags common forms of new name dispatch. The first row for a card and file records the count under `fileLiterals`. A dash refers to the same count. Zero denotes indirect behavior such as a capability flag. Supply a source expression in the anchor column for those rows. The anchor must match one source line unless it has a count prefix such as `2x ` for two matching lines. String constant declarations do not count.
- [GoldfishOracleDispatchTests](../../DeckFlow.Core.Tests/Goldfish/GoldfishOracleDispatchTests.cs) compares exact wording checks, switch arms, selected helpers and referenced constants with a [reviewed snapshot](../../DeckFlow.Core.Tests/Goldfish/Fixtures/goldfish-oracle-dispatch.txt). This catches edits to comparisons such as the life payment and drain options for Niv-Mizzet, Ghost Counsel, even when the card name count stays fixed. The snapshot includes shared grammar encountered in these checks. Only the inventory tracks migration work.

For each changed expression, check which ability, policy or special restriction it selects. Keep shared exceptions such as the pilot’s limited combat keyword support visible until the restriction is removed or proved generally applicable. Ordinary operations such as investigate, proliferate and explore can remain in the shared parser. A special rule doubling proliferations still needs its own migration row.

When retiring behavior, remove the corresponding rows and leave the literal count on the first remaining row. To update the snapshot, set `GOLDFISH_RECORD_DISPATCH=1` for the `Production_OracleDispatch_MatchesReviewedExpressions` test only. Recording deliberately fails the test. Review the diff against the inventory and run the filter again with the variable unset.

The checks use source text. They cannot prove completeness. Review indirect calls, flags, aliases, alternate syntax, equal-count branch swaps and code outside the scanned folder. Follow each from profiling through the stack and the fallback. Removing the name from a combo recognizer while retaining a dedicated payoff handler leaves an open row.

### Delivery alongside S3 and S4

| Step | Work | Exit evidence |
|---|---|---|
| M0 · Inventory | Start now. Trace card-specific behavior through profiling, ownership, resolution, land play, targeting, scoring, responses, combo recognition and shortcuts. Include behavior split between JSON and C#. | Check in a baseline with one row per ability or decision, source location, current owner, required mechanic, test and migration status. Add a regression check against new exceptions and review indirect dispatch manually. Report remaining rows by category. |
| M1 · Reuse existing mechanics | Try the current vocabulary first. Move one family at a time and delete its C# branch with the migration. Start with simple effects and filtered bonuses, then separate entry triggers from activated abilities on mixed cards such as Urza. | Show each ability runs exactly once. Disable its definition and prove that only that behavior disappears. Preserve unrelated lines, including activations on the same permanent. |
| M2 · Add missing mechanics | For a blocked row, write a failing scenario and identify the smallest reusable operation. Exercise it with a second, differently named card. Cover costs, replacements, targets and timing as the corresponding stack events become available. | Prove the operation works without checking card identity. Cast through the stack, allow responses and recheck legality on resolution. Test continuous effects through combat and removal. |
| M3 · Move strategy and combos | Replace named play priorities, finish detection and shortcut code with data and generic decision logic. Preserve the distinction between an available action and the pilot choosing it. | Prove Walking Ballista can respond above pending hexproof and cannot target a protected player after resolution. Test a forced counter loop with no exit and a finite repeat ending on another legal creature. |
| M4 · Retire exceptions | Remove remaining named dispatch, native ownership reservations and duplicate execution routes. Review every retained fallback. | Zero open inventory rows and zero production exceptions. Require the [native line reservations](../../DeckFlow.Core/Goldfish/NativeLinePrefixes.json) to be empty, then retire the file and loader. Require a clean scan and an independent review of indirect dispatch. Have a second author add a supported card using JSON alone and run it under both schedulers without rebuilding Core. |

**Migration controls.** Compare the old and new ability with the scheduler fixed, then vary only the scheduler. Keep decks, game seeds, card data and decisions fixed. Check traces, costs, targets, triggers and final state. Resolve discrepancies against a focused rules example. A legacy result can be wrong. An unsupported line stays visible as a gap. Dropping supported behavior, renaming a handler or counting JSON files cannot close an inventory row.

## Implementation sequence and exit checks

Each step is independently reviewable. Keep changes to the author vocabulary separate from scheduling changes.

| Step | Deliverable | Required proof before proceeding |
|---|---|---|
| S0 · Characterize | Translate the [eight probe rows](../goldfish-stack-evaluation.md) into deterministic Core tests. Add event observations for cast, entry, life, loss and counter success. Pin T14 inputs and traces. | Add the queued-drain variant as a ninth case. Script the answer and passes, with separate policy tests. Show both two-life failures, both wrong winners and all four early entries on T14. Keep the three-life and no-answer controls. Test actual active turns with permuted seats. |
| S1 · Isolated stack | Implement value types, the two buffers, APNAP placement, controller ordering, scripted priority, pass reset, nested waves and state checks in Core. Use synthetic actions first. | Prove one object per pass cycle, priority retained after casting, active priority after resolution, a response after the first resolution, a controller choosing either order and a departed active player. Test an instructed cast followed by life gain, completion of the outer ability, placement of waiting triggers and only then priority. No public behavior change. |
| S2 · Table vertical slice | Support a free creature cast, permanent entry, one Island payment per instant, counters with stack-frame target revalidation, Kambal, generic opponent-cast and nested life triggers, simultaneous life losses, player departure and frame cleanup. Use scripted priority. Keep T14 as a whole-game control. | All nine cases pass with terminal frame outcomes, no early entry events and zero legacy dispatches. Include countering a counter and finite versus capped drain loops. Costs and destination moves occur once. Measure time and allocation before expanding. |
| S3 · Migrate interacting effects | Extend S2 to optional payments, copies, triggered entries, search, draw and remaining native life effects. Extend target checks to permanents, players and multiple targets. Support nonmana activations. | Test draw then gain against Sheoldred at two life, Archivist plus lethal drain, two opponents’ payments, reserved combo mana versus a scripted tax payment, an uncounterable target, a trigger surviving source removal, a search with no match, lost targets, zero targets, source reentry, Urza plus Gandalf, simultaneous deaths and the last budget slot. |
| S4 · Finish caller integration | Cover combo sequences, protection, additional free-cast routes, alternate zones, remaining mana abilities, turn actions, stationing and solo policy. Test any remaining legacy callbacks before removing their timing scopes. | A stopped combo cannot consume the next piece. Responding to a station activation cannot undo the paid tap. A mana ability produces mana immediately. Recheck relevant Descend 8 conditions with discard, mill, sacrifice and graveyard exits. No duplicate listeners, answer prompts or cost payments. |
| S5 · Adoption decision | Replay, profile, review compatibility, then switch the default only for verified modes. Remove superseded timing code once rollback has been demonstrated. | Require M4 and the correctness, compatibility and performance gates below. Report stack readiness and migration readiness separately. Resume the T15 first-main event with Jadzia and Seven under the verified scheduling path. |

**Two additional S2 exit tests from design review**

- The active player at two life casts a creature. A rival’s queued drain removes that player while three players survive. Record the root as removed with player, zero creature entries and no more decisions for that pilot. Complete the turn, then start the next living player’s turn.
- Two opponents each pay for a counter targeting the same creature spell. The top counter succeeds. The other resolves no effects because its only target is gone. Require one successful counter, one creature disposition, two committed answers and exactly one payment per answer. Record the older counter’s outcome as all targets illegal.

The ninth fixture uses `TargetOpponentLifeLoss` with a stored caster position to express “that player”. Bind it to the player who cast the spell. Do not choose a fresh opponent or treat this relationship as targeting.

**First implementation boundary.** Do S0–S2 before committing to full migration. Whitelist the minimal fixture capabilities before starting each pilot game. Defer general last known information, copies, solo, new JSON and the second APNAP pass until needed. Require a small drain chain to win and a longer chain over the allowance to stop incomplete without a winner. Profile matching scripted actions before S3. Review the evidence before widening scope. If the stack cannot pass those fixtures without large changes to unrelated pilot code, revisit the adapter boundary. Do not ship a partially routed table. Choose the scheduler once per game through internal test construction, with no per-card switch. During the pilot, explicitly reject unsupported test scenarios and count unexpected legacy dispatches. A live game must never fall back mid-resolution. Rollback selects T14 for new games and restores the prior schema restrictions and baseline reporting behavior.

### Validation for adoption

1. Run focused Core, CLI, Hosting and Web Goldfish tests, format changed lines, build cleanly and run the full suite before release. Check old public result shapes, version or identify the engine separately from the catalog hash, and exercise both swap-test arms. Repeat the same-binary author test with bundled, local, disabled and removed rules.
2. Hold the T14 Release inputs, decks, Oracle snapshot, combo catalog, scripts and seat order constant. Run seed 12271 for 5,000 table games. Compare 200 games each for seeds 12271, 814 and 57721 across the table and solo Spock brackets 3, 4 and 5. Record outcomes, finish causes, next random values, hands, libraries, battlefield, counters, graveyards, pending work and first divergence. Verify instrumentation against an uninstrumented run.
3. Keep a control with the existing scheduler and the new routing adapters before switching timing. Require parity there. For each intentional timing change, isolate it with a control or minimal fixture and explain every changed outcome category. Require repeatability across runs and no unexplained divergence. Preserve pilot and shuffle randomness independently.
4. Warm both Release builds on the same host. Compare at least five paired simulation-only runs using identical inputs and one logical processor. Report median time and allocated bytes per game, spread, cold load, peak working set, limit exits and concurrency headroom on the 512 MB web tier. Carry forward the proposed 5% ceilings on median time and allocation growth. Investigate noise or excess before enabling by default.

The design deliberately leaves complete priority strategy, unsupported card effects, arbitrary player control changes and full loop adjudication outside the first implementation. A stack can enforce ordering only for effects the simulator actually models.
