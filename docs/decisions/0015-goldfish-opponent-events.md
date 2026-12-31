# 0015 – Opponent library searches and second draws

## Decision

Two cases from the 18-card trial share ordered reactions to a rival's actions. Archivist of Oghma gains one life and draws one card for each opposing library search. Gleaming Splendor creates one Treasure when an opponent draws their second card that turn. Both previously required named handlers. The new table events reuse existing actions and the shared reaction budget. Solo play has no rival library or individually simulated rival draws.

## Correctness criteria

Use the printed trigger and an independent positive and negative test to define expected behavior. Replay equality alone cannot establish correctness. The legacy Archivist test covered a main-phase Transmute. The previous implementation also rewarded unrelated shuffles and missed library searches outside a main phase.

| Situation | Expected response |
| --- | --- |
| Opponent searches their own library, including a failed find | One trigger per eligible source, regardless of phase |
| Tutor takes several cards in one search | One trigger per source for the search |
| Opening shuffle, Chaos Warp, Urza, looking at the top cards or choosing only a graveyard card | None for a search listener |
| Opponent draws across their second card in a batch | One trigger per eligible source for that opponent this turn |
| Opening hand, third draw or the listener’s controller draws | None for a second-draw listener |

## Execution

Keep randomization independent of search notifications. Capture the listeners when the pilot actually searches, after costs and target planning. Dispatch after handling the selected cards and shuffling. Do not notify for a declined optional search. A mandatory search still counts with an empty library. This simulator resolves local reactions at the search boundary and does not implement a general stack.

Use the existing per-player, per-turn draw count and nested draw handling. Snapshot qualifying permanents before their reactions can alter the board. Reserve one table reaction per rule, keep the action order and skip a lost controller. Retain native handling of other draw effects. Each event can draw, gain life or create Treasure or Food using a fixed count. Reserve listeners across the table before resolving the first one, so nested draws cannot consume the original event’s last slots. Defer queued effects until all actions of a rule finish. For example, a drain triggered by Archivist’s life gain waits for its required draw. Native draw reactions such as Sheoldred still run synchronously, so the reader rejects any action after a draw on these two events. Catalog validation still rejects duplicate owners.

## Acceptance

Run an independent author trial and the Goldfish test suites. Replay the previous seeds with a migration-only control and with the corrected event boundaries. Explain changes in outcomes separately from parser coverage and repeat the warmed benchmark.
