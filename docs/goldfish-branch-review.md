# Goldfish branch comparison, 2027-01-01

This review compares `feature/goldfish-card-rules` with `fix/goldfish-known-issues` at `da2a7f6e7`. GitHub and the local checkout matched. That commit contains the Goldfish changes from `fix/goldfish-older-bugs` at `396598736` and `feature/goldfish-json-readings` at `5261dcdf0`. Their shared starting point with the pilot is `5787aae50`. The comparison spans 52 commits touching Core Goldfish code or tests. See the [earlier JSON import](goldfish-stack-evaluation.md#branch-comparison) for what was already shared.

## What the other branch fixed

The other branch still reads a fixed one-mana discount in `GoldfishOracle.cs`. Its table combat has a single damage step and it has no restricted stack pilot. The six new keyword and discount cases therefore stay on this branch in `419e37261`. The other branch already had a dedicated Dawnsire hook before individual attack effects. We handle attack declaration generically in `5dfee092c`.

| Priority | Evidence on the other branch | Finding on this branch | Resolution |
| --- | --- | --- | --- |
| High | `d862892fc` | Both exact and estimated descriptions threw for an accepted historic cast trigger. | `9810df429` tests all accepted triggers for readings and the entire trigger enum for estimates. |
| High | `e75e89d63` | Enterprise-C's death exchange lost 12 extra life to a Sheoldred leaving in the same event in the legacy scheduler. | `f7a4b2456` defers triggers across seats for combat, fixed and variable sweeps, and damage based on power. The stack pilot passed before and after. |
| High | `3efd4669e` | Solo and swap accepted multiplayer-only catalog loops. | `32c82350d` checks the game mode with the deck's JSON loop policy. The Vending Machine test needs its printed Food activation here. |
| High | `5bd0d6b34`, `396598736` | Sickening Dreams could kill its caster, and a Talisman payment could leave Toxic Deluge at X = 0. Free casts could discard more cards than the approved amount. | `045d18519` checks survivable payments, scores actual victims and retains X through reveal, discover and stack resolution. |
| High | `eb3aa6726` | Rituals, discards and combo attempts could be spent before a known casting limit blocked completion. | `c75910be5` projects category counts, protects required pieces and tries other cast orders. The search is bounded to eight other opening rituals. |
| Medium | `d07d07861` | Recorded threat games omitted the untap finish option. Reports marked enabled variable sweeps unsupported. | `4ea1f4144` tests both settings, paired games and disabled or stale rules. |
| High | `dab90828b` | Snort could draw while keeping the hand. | `c1f850b61` resolves the exchange before conditional damage and supports flashback. Raphael's Technique uses its normal cost. |
| High | `dab90828b` | Removal and an alternate draw or life mode could both resolve. | `38ef04f55` keeps a single chosen mode and target on copies. The pilot chooses one mode even with a Wizard. It omits Izzet Charm's loot and counter options. |
| Medium | `dab90828b`, `f20150025` | The pilot could sweep the wrong type or destroy its own combo piece. | `460305f3c` chooses a subtype mode before payment, protects combo pieces, rechecks victims on resolution and caches changeling. Abstract rivals count as non-Dragons. |
| Medium | `580db2b77` | The pilot already handled Archivist of Oghma but missed Wan Shi Tong's search trigger. | `34f8f4771` adds a power counter and draws once per search. Wan Shi Tong's X entry ability remains open. |
| High | `8eea4cb7d`, `ac3e14ba1` | Unrecognized end-step conditions could produce unconditional life changes or draws. | `cf9b47e42` skips unsupported conditions, preserves independent draws and checks recognized life-gained requirements. Individual conditional abilities still need explicit rules. |

## Replay evidence

The comparison used five test groups from the other branch. An isolated test folder supplied the original assertions and loaded the sibling's stored card fixture. The two trigger-description theories ran separately from the rest of the sibling reader tests. The temporary folder was removed after each run.

| Group | Cases | Failed at `419e37261` | Failed after `045d18519` | Failed at `460305f3c` |
| --- | ---: | ---: | ---: | ---: |
| Accepted trigger descriptions | 72 | 2 | 0 | 0 |
| Draw tax | 10 | 0 | 0 | 0 |
| Hand exchange | 10 | 5 | 5 | 0 |
| Chosen sweeps | 33 | 21 | 5 | 0 |
| Modal removal | 20 | 12 | 12 | 1 |
| **Total** | **145** | **40** | **22** | **1** |

The original sweep fixture uses blue mana for Crux of Fate. Its printed cost is {3}{B}{B}. The test hand provides both pairs. The one remaining failure checks for Flame of Anor in the graveyard after the correct two cards are drawn. The pilot skips maintaining a graveyard in solo decks without a consumer. Adding Galvanic Iteration to enable tracking passed all 145 cases with unchanged assertions. The replay is a targeted comparison. Tests depending on the sibling's forecast, search and reading APIs need adaptation before they can establish parity.

## Follow-up checks

- **High** — `8b2647fef` and `da2a7f6e7` distinguish spending a required sacrifice for mana from leaving a new eligible creature behind. Check both cases with the typed costs before recording an attempt.
- **High** — `GoldfishCastForecast` and related files on the other branch project mandatory life changes from cast, draw, entry, sacrifice and death listeners. The pilot's direct payment checks do not cover every triggered chain. Reproduce cases in both schedulers before adapting the forecast.
- **Already covered** — Warp legality before payment, token bonuses, pain when using discard mana, and searches for an untyped land have corresponding code here. The old library gate would block a valid Urza permission.

These results leave [stack adoption](decisions/0016-goldfish-stack.md#validation-for-adoption) pending.
