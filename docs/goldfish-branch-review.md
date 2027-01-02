# Goldfish branch comparison, 2027-01-01

This review compares `feature/goldfish-card-rules` with `fix/goldfish-known-issues` at `da2a7f6e7`. GitHub and the local checkout matched. That commit contains the Goldfish changes from `fix/goldfish-older-bugs` at `396598736` and `feature/goldfish-json-readings` at `5261dcdf0`. The local work-in-progress branch `fix/goldfish-known-issues-b` at `90a129bd3` added 65 test methods. All 65 names are present in `da2a7f6e7`. The shared starting point of `fix/goldfish-known-issues` with the pilot is `5787aae50`. The comparison spans 52 commits touching Core Goldfish code or tests. See the [earlier JSON import](goldfish-stack-evaluation.md#branch-comparison) for what was already shared.

## What the other branch fixed

The other branch still reads a fixed one-mana discount in `GoldfishOracle.cs`. Its table combat has a single damage step and it has no restricted stack pilot. The pilot handles these gaps in `419e37261`, including six keyword and discount regression cases. The other branch already had a dedicated Dawnsire hook before individual attack effects. We handle attack declaration generically in `5dfee092c`.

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
| High | `8eea4cb7d`, `ac3e14ba1` | Unrecognized end-step conditions could produce unconditional life changes or draws. | `cf9b47e42` skips unsupported conditions, preserves independent draws and checks recognized life-gained requirements. `b3fa899cd` adds JSON for Lux Artillery, Lasting Tarfire, Oath of Chandra and Smuggler's Share and preserves rival triggers on a departed player's turn. |
| High | `8b2647fef`, `da2a7f6e7` | Funding Diabolic Intent could sacrifice its only creature or reserve the same token twice. | `c68b332cc` and `d63fcd755` separate the costs, protect required permanents and allow guaranteed death tokens to pay later costs. The planner also tries a line without sacrifice rituals. |
| High | First-main choices checked while adapting `3fe25c47e` | Two Black Market Connections could each spend the same spare life. | `e5ea73921` reserves mandatory losses before deciding which extra modes are affordable. |
| High | `537a17ca5`, `3fe25c47e`, `d862892fc`, `56c415550` | Paying life to draw ignored some pending spell instructions, opposing cast drains and the next draw in a sequence. | `d100d4716` covers optional payments, direct pending costs, opposing draw triggers and paired rewards. Reanimate already deferred its entry triggers until after the life loss. |
| Medium | `537a17ca5` | Songs of the Damned with an empty graveyard was selected as a normal spell before Dark Ritual could fund the payoff. | `605941c3c` keeps all rituals in the mana planner even when they produce zero. |
| High | `e6ceec232` | The pilot could kill itself by destroying Zulaport Cutthroat and fail to cast safe spells in hand. | `5da99ebf9` checks fixed death drains, including targeted drains with only one legal opponent. The pilot can skip the unsafe removal or choose a safe target. |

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

## Additional replay

I ran the ten dependent-mana and five removal-selection cases from `da2a7f6e7` with their original assertions and just the required fixture helpers. Ten passed on the first run. The remaining five were one empty-graveyard ritual and four lethal removal choices against Zulaport Cutthroat. All 15 passed with the fixes. A lower-priority gap remains when paying for mana costs life. The pilot may decline an unaffordable target without retrying a cheaper target.

A third replay adapted only two API calls in the sibling's 58 end-step tests. I supplied the pilot's rule set to the Oracle parser and used the profiled interaction for Slip Out the Back. Before the four new rules, 41 passed. Afterward, 57 passed. The sibling expects a single unconditional draw for Braids, Arisen Nightmare. That draw depends on first sacrificing a permanent and then on each opponent's choice. The pilot marks the instruction unsupported until it can represent both decisions.

At `b3fa899cd`, 216 of 218 cases across the three groups passed with their original assertions. The Release solution built and the Goldfish filters passed 4,448 Core, 7 Hosting, 85 Web and 149 CLI tests. The two differences above are visible in tests for the solo graveyard fixture and for conditional wording. These results do not establish parity for untested cards or performance.

## Cleanup and graveyard recycling

At `da2a7f6e7`, `GoldfishPlayer.Descend.cs` clears the graveyard and its permanent count when Ulamog triggers. It does not return those cards to the library. Its optional draw policy checks available life and library size but still accepts a replacement draw while discarding to the hand limit. That branch has no equivalent stack replay. Porting its graveyard behavior would lose cards.

In the pilot’s 5,000-game replay at seed 12271 during the spacecraft migration, 107 games reached the 1,000-trigger limit. All 107 repeated cleanup with Confessor, Niv-Mizzet and Ulamog. Sheoldred amplified 16 of them. Increasing the limit to 4,000 in a diagnostic run still left 69 unfinished. The committed limit is unchanged.

At `ef06406a2` the player discarding to the hand limit declines optional life payments for draws when already full. Other players can still accept those payments. The discard, gain and graveyard shuffle still resolve. The focused regression failed before this change in both schedulers. Afterward, both schedulers completed all 5,000 games, and the repeated pilot log matched byte for byte. Winners still differed between schedulers in 1,198 games. See the [stack evaluation](goldfish-stack-evaluation.md#cleanup-payment-replay).

## Follow-up checks

- **High** — `GoldfishCastForecast` and related files on the other branch project mandatory life changes from cast, draw, entry, sacrifice and death listeners. The pilot now covers known direct obligations for optional draws. Longer trigger chains, recursive token forecasts and costs incurred after a search need separate scenarios.
- **Already covered** — Warp legality before payment, token bonuses, pain when using discard mana, and searches for an untyped land have corresponding code here. The old library gate would block a valid Urza permission.

These results leave [stack adoption](decisions/0016-goldfish-stack.md#validation-for-adoption) pending.
