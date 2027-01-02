# Goldfish stack evaluation

**2026-12-30 · baseline `81bfdb346` · offline Release Core**

The current simulator can counter a spell after the responding player has left the game. It can also choose the wrong winner by resolving a cast trigger before a newer trigger that should resolve first. A temporary guard fixed the first example and left the second unchanged. See the [proposed design and implementation sequence](decisions/0016-goldfish-stack.md).

These are controlled timing experiments with synthetic cards. They establish specific failures, not their frequency in real decks. No production code changed during this evaluation.

## Experiment 1 · Who countered the creature?

Seat 0 controls Kambal, Consul of Allocation. It casts a five-mana creature for free. Seat 1 can pay for a one-mana instant that counters target spell. The other two players pass. Kambal only triggers for the opposing instant here.

| Seat 1 life | Instant available | Observed on T14 | Required | Temporary guard |
|---:|:---:|---|---|---|
| 2 | No | Creature enters | Creature enters | Same |
| 2 | Yes | Seat 1 loses, creature countered | Seat 1 loses, creature enters | Corrected |
| 3 | No | Creature enters | Creature enters | Same |
| 3 | Yes | Seat 1 survives, creature countered | Seat 1 survives, creature countered | Same |

Expected stack, bottom first, assuming all remaining players pass at each opportunity.

1. The creature spell is on the stack. Seat 1 casts the instant targeting that spell and pays its cost.
2. The stack now contains the creature, the instant and Kambal’s trigger, in that order.
3. The trigger resolves. Seat 1 loses two life and seat 0 gains two life. State-based actions eliminate seat 1 at zero life. The instant owned by seat 1 leaves the game with that player. The creature remains.
4. The creature resolves after the next round of passes. With three starting life, the instant instead survives to resolve and counters the creature.

In the failing case the baseline reported seat 0 at 42 life, one cast by seat 1, one counter used, one spell countered and no creature. The first three observations are compatible with the spell being cast. The last two require the counter to succeed. See [CR 117, 603, 704.5a and 800.4a](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=231).

**Smallest attempted correction.** In a scratch copy of [TableAnswers.TryCounterSpell](../DeckFlow.Core/Goldfish/TableAnswers.cs), keep the counter usage increment at cast, call `TakeFromOrigin`, then return false if the responding seat has a loss. Move the original caster’s `SpellsCountered` increment past that check. Build the copy and run the identical probe against its DLL. Only the two-life answer row changed. This guard assumes the drain already ran synchronously. It cannot handle a future trigger still waiting for priority.

## Experiment 2 · Can a new trigger overtake an older one?

Seat 2 casts the same creature on its own turn. Seat 3 passes. The other seats control synthetic listeners with no optional choices or targets.

- **Gain** starts at 39 life. Its controller gains one life when an opponent casts a spell. When that player gains life, each opponent loses 40 life.
- **Lethal** starts at 40 life. When an opponent casts a spell, each opponent loses 40 life.

The other players start at 40 life. The last listener in turn order places its trigger on top. If Gain resolves first, the new life-gain trigger goes above Lethal and eliminates the other three players. If Lethal resolves first, Gain’s controller leaves before gaining life. The original caster loses in both cases. The creature should never enter.

| Turn order | Gain seat | Lethal seat | Expected winner | T14 winner | Guard winner | Creature observed on caster’s board in both builds |
|---|---:|---:|---:|---:|---:|:---:|
| 2, 0, 1, 3 | 0 | 1 | 1 | 1 | 1 | Yes |
| 2, 1, 0, 3 | 0 | 1 | 0 | 1 | 1 | Yes |
| 2, 1, 0, 3 | 1 | 0 | 0 | 0 | 0 | Yes |
| 2, 0, 1, 3 | 1 | 0 | 1 | 0 | 0 | Yes |

The baseline left Gain at zero when it occupied seat 0 and at −1 in seat 1, regardless of turn order. This is consistent with seat-array collection and FIFO execution. The result cannot be repaired by reversing the queue alone. Simultaneous triggers require controller ordering, while a trigger created during resolution needs a new placement window. See [CR 117.5](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=32) and [CR 603.3b](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=96).

## Review follow-up · A ninth case

Replace the `var kambal = Read(...)` line in the probe with this generic listener. It observes all opposing spells. The stored caster position means “that player” and requires no target choice. In this fixture the only opposing cast it sees is the instant, so its drain has the same intended timing and result.

```csharp-variant
var kambal = Listener("Queued drain",
    new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentCastsSpell, 2) { DrainLifeGain = 2 });
```

At two life with the answer present, **both builds failed**. Seat 1 lost and the other player reached 42, yet both recorded one successful counter and no creature. The other seven output rows matched the initial controls. The guard checks for departure before this queued drain runs. Kambal’s immediate handler happened to run before the check.

Separate the two causes in experiment 2. The cast scope holds generic triggers until after the creature has resolved. Queue ordering then puts the nested trigger behind an older one. To test the new engine, force the answer with a scripted policy, wait for terminal frame outcomes and assert that no entry event occurred. A snapshot taken immediately after an asynchronous commit would be too early to prove either result.

## Reproduce offline

Build DeckFlow.Core in Release from `81bfdb346`. The DLL used here had SHA-256 `7b440e6933626ed81b7e4d042643b27eabe5a1eb78eaa0957342b69752895ec4`. Use a separate empty directory outside the repository. Copy the DLL into it. Save the two blocks below as `Trial.csproj` and `Program.cs`. The assembly name gives this isolated program the same internal access as the Core tests. It uses no test packages.

Build with `dotnet.exe build Trial.csproj -c Release` and run `dotnet.exe bin/Release/net10.0/DeckFlow.Core.Tests.dll`. Compare the eight output rows against the tables. For the guard experiment swap only the DLL in the executable directory for the scratch build. The script records state inside the first active main phase, immediately after the cast call returns. A full-game winner report would hide the early creature entry. During implementation add an event assertion that the creature never entered, even if later cleanup removes its evidence.

<details>
<summary>Standalone probe used for both experiments</summary>

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <AssemblyName>DeckFlow.Core.Tests</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="DeckFlow.Core">
      <HintPath>DeckFlow.Core.dll</HintPath>
    </Reference>
  </ItemGroup>
</Project>
```

```csharp
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;

var blank = new GoldfishCard { Name = "Blank", CastingCost = new Cost { IsPayable = false } };
GoldfishDeck Deck(params GoldfishCard[] opening) => new([blank], opening.Concat(Enumerable.Repeat(blank, 60 - opening.Length)).ToArray(), []);
GoldfishCard Read(string name, string type, string text, string cost, int mv)
{
    ScryfallCardData Card(string n, string t, string oracle, string price, int value) =>
        new() { Name = n, TypeLine = t, OracleText = oracle, ManaCost = price, Cmc = value, Power = "2", Toughness = "3" };
    return GoldfishCardProfiler.Profile([
        new DeckCardEntry { Card=Card("Captain","Legendary Creature","","{1}",1), Quantity=1,IsCommander=true },
        new DeckCardEntry { Card=Card(name,type,text,cost,mv), Quantity=1 },
        new DeckCardEntry { Card=Card("Blank","Artifact","","{4}",4), Quantity=59 }]).Library.Single(c => c.Name == name);
}
var kambal = Read("Kambal, Consul of Allocation", "Legendary Creature — Human Advisor", "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.", "{1}{W}{B}", 3);
var counter = Read("Interaction", "Instant", "Counter target spell.", "{U}", 1);
var island = new GoldfishCard { Name = "Island", IsLand = true, HasLandFace = true, IsBasicLand = true, EntersUntapped = true, LandMana = new Mana(GoldfishCard.ManaColor.Blue, 1), LandTypes = GoldfishCard.ManaColor.Blue };
var parent = Read("Test Beast", "Creature", "", "{5}", 5);
foreach (var life in new[] { 2, 3 })
    foreach (var hasAnswer in new[] { false, true })
    {
        var game = new TableGame([Deck(kambal, parent), Deck(counter, island), Deck(), Deck()], 7, 0, [0, 2, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        game.Run(CancellationToken.None, active =>
        {
            if (game.Turn != 1) return;
            var a = game.Seats[0]; var b = game.Seats[1];
            a.Player.Hand.Remove(1); a.Player.Resolve(1);
            b.Life = life; b.Player.Hand.Remove(2); b.Player.EnterLand(2, forceTapped: false);
            if (!hasAnswer) b.Player.Hand.Remove(1);
            if (active != a) throw new Exception();
            var ok = a.Player.Cast(2, free: true);
            Console.WriteLine($"life={life} answer={hasAnswer} lost={b.Loss != null} KambalOwnerLife={a.Life} casts={b.Player.SpellsCastThisTurn} used={b.CounterspellsUsed} stopped={a.SpellsCountered} castResult={ok} beast={a.Player.Board.Any(p => p.Card.Name == parent.Name)}");
        });
    }

GoldfishCard Listener(string name, params Effect[] effects) => new() { Name = name, Power = 1, IsCreature = true, IsPermanent = true, Types = CardType.Creature, Effects = effects, IsModelled = true };
var gain = Listener("Gain", new Effect(EffectKind.LifeGain, Trigger.OpponentCastsSpell, 1), new Effect(EffectKind.OpponentLifeLoss, Trigger.LifeGained, 40));
var lethal = Listener("Lethal", new Effect(EffectKind.OpponentLifeLoss, Trigger.OpponentCastsSpell, 40));
foreach (int g in new[] { 0, 1 })
    foreach (bool gainLast in new[] { false, true })
    {
        int k = 1 - g;
        int[] order = gainLast ? [2, k, g, 3] : [2, g, k, 3];
        var decks = new[] { Deck(), Deck(), Deck(parent), Deck() };
        decks[g] = Deck(gain); decks[k] = Deck(lethal);
        var game = new TableGame(decks, 7, 0, order, new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        game.Run(CancellationToken.None, active =>
        {
            if (game.Turn != 1) return;
            foreach (int s in new[] { g, k }) { game.Seats[s].Player.Hand.Remove(1); game.Seats[s].Player.Resolve(1); }
            game.Seats[g].Life = 39;
            if (active != game.Seats[2]) throw new Exception();
            game.Seats[2].Player.Cast(1, free: true);
            Console.WriteLine($"nested order={string.Join(",", order)} gain={g} lethal={k} expected={(gainLast ? g : k)} winner={game.Winner?.Position} gainLife={game.Seats[g].Life} lethalLife={game.Seats[k].Life} beast={game.Seats[2].Player.Board.Any(p => p.Card.Name == parent.Name)}");
        });
    }
```

</details>

## S0–S2 pilot results

These results describe the earlier pilot. See the [S4 priority and defense](#s4-priority-and-defense) for the latest decision.

The experiments above describe T14 and the temporary guard. The subsequent implementation adds an internal, opt-in scheduler to scripted table games. Ordinary games, CLI commands and web requests still run the existing scheduler. No configuration or card rule enables the pilot.

- [Table tests](../DeckFlow.Core.Tests/Goldfish/GoldfishStackTableTests.cs) reproduce the baseline and exercise the same nine scenarios with the new scheduler. Both two-life counter cases now let the original creature resolve. All four nested cases select the expected winner and record zero entries for the creature. The three controls retain their expected results.
- Separate cases cover two counters targeting one spell, countering a counter, an unpaid response, the active player departing, unsupported fixtures and loss checks. A repeated chain of life gains and drains can now finish the game or reach the turn allowance and stop without a winner.
- [Scheduler tests](../DeckFlow.Core.Tests/Goldfish/GoldfishStackTests.cs) cover priority, trigger placement, instructed casts, causal order, departures and termination. The [scheduler](../DeckFlow.Core/Goldfish/GoldfishStack.cs) owns pending triggers and stack outcomes. The [adapter](../DeckFlow.Core/Goldfish/GoldfishStackPilot.cs) reuses the existing player, payment, listener matching and effect code. Only supported scripted actions are admitted. Unsupported events outside an advancing root are rejected.
- The reviewed build passed all 51 focused stack tests. The full Release solution run passed 18,319 tests with 230 skipped and zero failures. On the **default path** all 5,000 T14 game rows and 2,400 state samples were identical. The aggregate report differed only in its engine digest. This establishes isolation on those inputs. The four complete decks have not run on the new scheduler.

### Hostile review and decision

**Keep the default scheduler.** The stack adapter requires scripted turns and accepts only a free creature as its root cast. It rejects combos and unsupported cards at table construction. It has no ordinary or solo answer policy. The replay above tests the existing scheduler with the pilot disabled. It cannot demonstrate production readiness of the new stack.

The review exposed two wrong results in supported play. A drain that referred to a departed caster skipped its controller’s fixed gain. A rejected response prevented the next seat from acting. The regression tests now exercise both outcomes, including the separate Kambal path. They also check that a full action budget cannot spend mana, an illegal target does not count as a successful counter, and graveyard dispositions agree with frame outcomes.

The pilot rejects legacy answer handling and immediate reservations, reports why a simulation stopped and records rejected responses when tracing is enabled. A script can specify a table turn or root frame ID to reserve a later response. A rejected root reports a stopped outcome without changing the hand. Nested casts identify their own cast events explicitly so later instructions belong to the resolving parent.

The verified Release Core assembly has SHA-256 `bba2facaff2611744dd5230b6622753446f6b4d9e6f236810bf5823238f8c560`. The C# diff against `262620285` has SHA-256 `d18aae54ce7c96ea24ddf47e435fc66fd6a1cfb7efb7cedcb45cc0b49366233b` using `git diff --binary --no-ext-diff` with all changed C# files included. The T14 policy has separate tests such as [FirstLegalCounterPays](../DeckFlow.Core.Tests/Goldfish/TableAnswerTests.cs). The T14 scenario assertions capture outcomes and the replay captures game and state records. Neither is an instruction-by-instruction T14 event trace.

### Early cost check

One warmup and six measured pairs of 400 first-turn casts per scenario, alternating order, with one logical processor, Release Core, tiered compilation disabled and trace recording off. Each iteration created a table. The two timing windows covered construction and the cast call separately. Opening hands, fixture setup and the rest of the game were outside both windows. Values are medians per iteration. Parentheses show the measured range in microseconds.

| Scenario | Path | Construction µs | Construction bytes | Cast µs | Cast bytes |
|---|---|---:|---:|---:|---:|
| Three-life answer | Default | 4.46 (3.99–10.02) | 20,152 | 3.95 (3.70–4.87) | 7,544 |
| Three-life answer | Scripted stack | 5.53 (5.02–7.31) | 21,464 | 1.49 (1.39–1.61) | 1,424 |
| No answer | Default | 3.85 (3.61–4.35) | 20,152 | 3.54 (3.35–3.81) | 8,952 |
| No answer | Scripted stack | 4.71 (4.53–6.57) | 21,408 | 0.45 (0.44–0.49) | 632 |

The pilot pays extra construction cost for validation and stack storage. Its script supplies the response decision while the default path evaluates available answers. The cast figures include that difference. These small fixtures cannot determine whole-game speed, concurrent memory use or the adoption thresholds in S5.

**Next decision.** Review the supported scope before widening it. The initial pilot handles a free creature from hand, a one-blue counter, selected fixed life effects and the opposing noncreature drain rule. It lacks general response selection, optional tax payments, broad target handling, nonmana activations, arbitrary entries and solo play. Before enabling any of those routes, extend the whitelist and corresponding tests together. Preserve the T14 control and the single-owner check for each ability.

## S3 pilot review

**2026-12-31 · Keep the stack internal.** Claude’s static review found no incorrect result in the supported scenarios and made its S3 pass conditional on focused and full test evidence. Those runs passed. The review rejected default use. The earlier Foreman hostile review covered S0–S2. The changes below extend that work.

### What the scripted tests exercise

- Order triggers by controller choice and retry an invalid response with the same seat. Track the parent frame through nested responses.
- Resolve entry, search and draw triggers after the current effect finishes. Drawing then gaining life against Sheoldred at two life ends at one. A search with no match still triggers Archivist. The Urza, Gandalf and Soul’s Attendant fixture produces two Constructs and six life gains.
- Decide Rhystic Study and Esper Sentinel payments independently. A scripted payer can choose to spend reserved mana. Copy a live one-blue counter with Twincast and optionally change its target. The copy creates no cast event.
- Recheck targets for Unsummon, Repulse, Undo, Into the Void, River’s Rebuke and Cloudshift. Losing every chosen target differs from choosing zero. Only Unsummon and Cloudshift have paid targeted response paths here.
- Pay once for supported permanents and commanders through `CastNext`. Countering the commander still increases its tax. Station taps the crew as a cost and checks power on resolution, using last known power if the creature left. A ship that leaves and returns is a different object.

### Verification

- Release tests filtered to `GoldfishStack` passed 114/114. The full Release solution passed 18,382 with 230 skipped and zero failures. The changed C# lines passed the format gate.
- `python3 scripts/trace-goldfish-t14.py` reproduced the nine pinned T14 scenarios with and without instrumentation. A deliberately changed trace failed comparison.
- The default path matched all 5,000 GAME records and 2,400 CHECK records byte for byte. Only `engineSha256` changed in the report. This verifies the existing path stayed stable. It provides no measure of stack-enabled four-deck accuracy or speed.

### Remaining work

1. Test a boosted Sentinel leaving before its payment resolves and count stale targeted responses in the script diagnostics. The reviewer lacked the full scheduler tests. `BeginTurn_AfterTurnLimitReachedExactly_RestoresCaptureAllowance` already exercises the final slot in isolation. Check it with interacting effects too.
2. S4 needs an ordinary turn driver and support for life changes, draws and empty-library losses outside a cast. Combat damage would currently hit the active-cast guard. Implement automatic priority and legal responses, then cover combo interruptions, protection, alternate zones, remaining mana and solo play. The current policy excludes nonpermanent spells and the pilot rejects unsupported scenarios.
3. S5 requires stack-enabled comparisons across all four decks, profiling, compatibility review and rollback evidence before a default change.

## S4 ordinary turns

This section records the earlier turn driver. See [S4 combat priority](#s4-combat-priority) for the subsequent changes.

**Internal pilot only.** Supported four-seat fixtures can run ordinary turns without a callback. The public simulator keeps its existing scheduler. The S3 review above describes the previous implementation.

The normal draw happens before priority. The pilot checks for losses, places waiting triggers and lets the active player act first. After an instant resolves, everyone must pass again on an empty stack before the main phase. See [Magic Comprehensive Rules 502.4 and 504.1–504.2](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=78). Combat damage also gets a checkpoint. The pilot does not model every combat step separately.

The ordinary response policy uses the table’s existing threshold of mana value five and checks whether the caster is the highest threat. It pays for a supported counter only when legal. Tests cover passing on a cheaper spell or insufficient mana, preserving scripted counters through the draw step, and skipping targeted and copy spells without choices. Sentinel remembers a departed source’s power. Diagnostics include queued targeted responses. The interacting draw test checks both the last trigger slot and exhaustion.

Release verification passed all 1,843 Goldfish tests and the changed-lines format check. Claude’s static review passed this increment with notes. A stale scripted target can still delay a later answer during a turn action. Add commander damage and poison tests, then cover the remaining S4 callers including combo interruption, protection, alternate zones, mana abilities and solo play. The S5 four-deck comparison, performance and rollback checks remain open.

## S4 combat priority

The [follow-up](#s4-combat-follow-up) records the fixes and subsequent review.

**Keep the stack in pilot.** The table now offers priority at beginning of combat, after attackers and blockers are declared, after damage and at end of combat. No attackers means the blockers and damage steps are skipped. Supported first strike and double strike fixtures give each player a chance to respond between damage steps. See [Wizards’ Comprehensive Rules 507–511](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=82).

The tests cover removing an attacker, bouncing a blocker before and after declaration, responding between strikes, defender departure, commander damage, poison, and protecting a commander with a counterspell. Scripted answers for future spells no longer hide live responses in a turn action. The pilot recognizes a narrow set of static combat abilities. The default scheduler remains unchanged.

Release verification passed 1,861 Goldfish tests, including 145 stack tests. The changed-lines format check passed. The second static review still failed this increment. Reproduce the following before continuing the S4 caller migration.

1. Damage marked on a survivor must persist through the turn. Recheck lethal damage at each state-based action check when another artifact leaves and a Construct shrinks. Test both the first and ordinary damage steps.
2. A defender on eight poison may need to bounce an unblocked 2/2 with infect ahead of a 5/5. Compare the outcome after removing each legal threat.
3. If the active player leaves during combat, surviving players may still need priority in the remaining steps. Test this separately from defender departure.

## S4 combat follow-up

**Internal pilot only.** Claude’s static review passed the three findings from the combat checkpoint and graded this increment PASS_WITH_NOTES. S4 remains incomplete and the default scheduler is unchanged.

- Combat damage stays on the damaged permanent through the turn. Before priority, another state-based check removes creatures that die when toughness drops. Cleanup clears marked damage. Negative counters from infect remain.
- A defender considers lethal life damage, poison and cumulative commander damage. It can reassign blockers before declaration to account for a bounce, then reevaluates the remaining threats after each resolution. A second Construct loses power when an artifact leaves.
- Survivors keep their remaining combat priority windows if the active player leaves. The six departure fixtures cover the beginning of combat through combat damage, including a surviving first-strike blocker.

Release verification passed 1,883 Goldfish tests including 167 stack tests. The changed-lines formatter passed. The default scheduler matched all 5,000 GAME records and 2,400 CHECK records against T14. Only the assembly digest changed in the report. This replay does not measure stack-enabled accuracy or performance.

### Review notes at the combat checkpoint

Both examples are covered in the [next increment](#s4-priority-and-defense).

The static reviewer identified two cases to reproduce. Current block planning considers one bounce in advance, even when two spells can be paid for. At four life, a defender with a 1/2 Guard, two Islands and two Unsummons can survive two 2/2 Constructs and three 2/2 Bears by blocking a Bear, then bouncing one Construct and one Bear. Blocking a Construct can lose that combat. Also check the toughness used when forecasting a smaller Construct for a safe block. The projection currently reduces power alone.

S4 still requires the remaining callers and wider policy coverage. S5 still requires stack-enabled four-deck replay, profiling, compatibility checks and rollback evidence.

## S4 priority and defense

**The stack remains internal.** Claude’s static review passed this increment with notes. The public simulator still uses the earlier scheduler.

### Priority in ordinary turns

- The player who casts a spell or activates an ability gets priority again before opponents can respond. A real-card fixture puts two paid instants above the active player’s own creature spell before the next seat can act. The last instant resolves first.
- After a spell or ability resolves, the active player gets priority. If an opponent bounces a creature during the last round of passes in a main phase, the active player can cast it again on an empty stack. Everyone must pass again before the phase ends. See [CR 117.3b–c](https://media.wizards.com/2026/downloads/MagicCompRules%2020260619.pdf#page=32).
- Ordinary tables give priority during upkeep, after the draw, during both main phases, during the applicable combat steps and during the end step. There is no normal priority window during untap or cleanup. If the active player leaves, surviving seats finish the turn. A lethal Kambal trigger during a cast closes the current main phase after one empty-stack round of passes.

### Combat defense

Before assigning blocks the pilot checks the combined cost of the available bounce spells. It extends the best forecast one spell at a time, accounting for lost Construct power and toughness. Once blocks are declared, it keeps assignments fixed and recalculates legal targets on each response. When several targets save the defender, the pilot prefers to preserve favorable blocks. Tests cover casting the Bear before or after Urza, a two-spell defense, tapped Islands and unavailable colors.

### Verification and limits

Release checks passed all 1,897 Goldfish tests, including 181 stack tests, and the changed-lines format gate. The default simulator matched all 5,000 GAME and 2,400 CHECK records. Only the report’s assembly hash changed. The comparison does not establish stack-enabled four-deck parity.

Two strategy limits remained at this checkpoint. The active policy retries casting after a main-phase response but does not revisit land plays or activations. The greedy defense can miss a lifesaving combination. Reproduce a defender at five life and nine poison with one Guard and two payable Unsummons against four 4/4 Constructs and a 1/1 creature with infect. Blocking infect and bouncing two Constructs should leave the defender at one life. S4 caller migration and the S5 rollout checks remain open.

## S4 main phase and real decks

After a response in either main phase, the active player reconsiders unspent land plays, casting and activations. A station activation also returns the decision to the active player. The tests include an opponent returning the tapped crew in response. The ship gains three charge from the original activation, then the recast crew can station again before combat.

The pilot reserves blocks against lethal commander damage and poison before ordinary life damage. For a ground attacker it considers trample damage before saving a flying blocker for an unblocked flyer. Tests cover both the four-Construct defense above and a 6/6 trampler alongside a 2/2 flyer against a 1/6 flyer and a 1/1 guard. The latter defender survives at three life with either blocker order. The policy still chooses individual blocks greedily.

### Default engine corrections

The shared mana planner accounts for colored Talisman payments across a ritual sequence. A solo cast refusal with no state change can no longer keep the turn going. A direct regression starts at one life and bounds attempts. Additional regressions exercise fast lands, tapped basic fetches, Haliya’s end-step condition, Will of the Jeskai’s hand exchange and a sweep where Enterprise-E removes another creature during resolution. The sweep now skips removed objects. Simultaneous death counting still needs review.

### Evidence and adoption

The Release Goldfish filter passed 1,952 tests and the changed-lines format check passed. The default engine completed the frozen T14 comparison. Of 5,000 game records, 974 changed, including 545 changes to the winning seat or absence of a winner. Of 2,400 checks, 162 changed. The earlier run with just the refused-payment and pilot changes matched T14. Isolate and explain the changes from the subsequent card corrections before setting a new baseline.

The strict scripted pilot rejected the frozen table at Commander Spock. Its current eligibility check admitted 4 of 100 slots for Spock, 1 for Sarah Jane Smith and The Fourth Doctor, 8 for Ral and 5 for Niv-Mizzet. All commanders failed the check. These numbers measure which profiles the pilot will schedule. Many rejected profiles already have default-engine behavior. The next integration target is one complete four-deck game with no fallback, followed by the paired S5 comparisons. No pilot win rates were measured.

## S4 profiled deck experiment

An internal table can opt in with `new GoldfishStackPilot { UseCardModels = true }`. This mode uses the existing card profiles, policies and cost planner. The stricter scripted fixture mode and the public default remain available unchanged. The experiment admits profiles without certifying that every printed ability or timing choice is supported.

Paid spells retain their chosen target, protection and X on the stack. A cast during resolution commits without advancing the priority loop recursively. Each scheduled combo spell gives opponents a response window and preserves the mana and tap reservations of the remaining pieces. Board-only combo shortcuts offer one activation window and recheck the pieces. Cleanup repeats if discarding causes triggers. The token counter policy prefers a legal target that avoids creating another Clue when a counter would repeat the same trigger.

### Frozen comparison

The four unmodified decks ran with seed 12271 using the same inputs as the default control. The control matched its previous 5,000 GAME and 2,400 CHECK records. The opt-in run finished 4,968 games without legacy dispatch. All 32 incomplete games exhausted the 1,000-trigger allowance. These games are excluded from **both** columns.

| Outcome | Default | Profiled pilot |
| --- | ---: | ---: |
| Commander Spock | 1,960 | 2,194 |
| Fourth Doctor and Sarah Jane Smith | 439 | 396 |
| Ral | 889 | 693 |
| Niv-Mizzet | 1,652 | 1,589 |
| No recorded winner | 28 | 96 |

Of these paired games, 2,767 game records changed and 1,441 had a different winning seat or winner status. Of the 96 pilot games without a winner, 51 reached round 20. These differences remain unadjudicated. The pilot classified 47 wins as combos, but no completed game set the catalog attempt marker. The deterministic two-piece tests cover first and last piece counters, payment and successful completion. The board-only test covers removal in response. Those tests do not establish catalog coverage for these four decks.

### Remaining work

Investigate the first divergence in matched seeds and catalog eligibility before using these results for deck comparisons. Inspect token chains at game indices 488 and 849. Preserve the budget and report incomplete runs. The pilot still approximates activation timing and board-only combos, retains synchronous named effects, and lacks several automatic responses including counterspells with conditional payments. The Doctor flash policy is still restricted. S5 adoption remains blocked. The Release Goldfish filter passed 1,960 tests and the changed-lines format gate passed.

## S4 catalog attempts and token triggers

The previous attempt counter missed the specialized Bill and Lonis, Lonis and Extruder, Took and Vending Machine, and Vending Machine and Extruder paths. They now record the first committed attempt before opponents can interrupt. A rejected plan and a standalone Walking Ballista finish do not count. The shared finish check now recognizes mana choices such as “Add {G}, {W}, or {U}.” A second nonmana activation on the same land still blocks an unverified finish.

The profiled pilot settles the effects of each activation before choosing another. In the two Vending Machine lines, sacrifice triggers produce tokens before the pilot checks the next payment. Altar of the Brood observes actual token entries. Tests remove it before any entries, after one token pair and after all three pairs. The respective mill counts are zero, two and six. Ballista and empty-library losses retain combo credit at the stack checkpoint. Scripted profiled games also run upkeep through the stack.

### Results with seed 12271

All 5,000 default game records matched the previous default run. The pilot completed 4,955 games with zero legacy dispatches. All 45 other games stopped at the existing 1,000-trigger limit. Compared with the previous 32 incomplete games, 21 indices remained incomplete, 11 now finished and 24 newly hit the limit. The comparison excludes incomplete indices from both engines.

| Outcome | Default | Profiled pilot |
| --- | ---: | ---: |
| Commander Spock | 1,958 | 2,185 |
| Fourth Doctor and Sarah Jane Smith | 428 | 405 |
| Ral | 890 | 688 |
| Niv-Mizzet | 1,651 | 1,580 |
| No recorded winner | 28 | 97 |

The winning seat or winner status differed in 1,410 paired games. Neither engine recorded a catalog attempt. The pilot classified 41 wins as combos, all for the Niv deck. A combo outcome can also come from another card model. The Niv deck's three catalog entries use native card effects. The Doctor deck has ten specialized payoff combinations across five catalog lines.

A diagnostic run during development sampled the first main-phase priority window with a complete Doctor line in 228 games. All 228 had at least one other board or hand effect flagged by the finish checks. That sample preceded the three-color mana fix. It did not check funding, every later window, or whether each flag represented actual disruption. Test each rejection against the specific payoff before relaxing the finish checks.

The Release Goldfish filter passed 1,971 tests and the changed-lines format check passed. S5 remains blocked. Investigate the earliest changed outcome and the new trigger stops, including optional counter doubling and the resulting token volume, before assessing accuracy.

## S4 repeated activation decisions

The 45 stopped games from the previous checkpoint included repeated optional actions. In game 181 the Doctor player grew Lonis from five counters to 160 despite already having a lethal attack at 20. The profiled pilot now forecasts combat using the same blocker assignments as the attack policy before paying for another counter doubling. It also conserves mana if ordinary hits by the creatures with counters are already individually lethal, except when trample or a Ballista payoff warrants further growth. When Ballista has enough counters to cover all remaining life totals, the pilot stops spending on more counters. The separate legality check still decides whether a win is available. This distinction matters in game 1536. The pilot now wins that game through combat.

The profiled pilot carries the existing five-use limit on discretionary permanent activations across priority windows in the same turn. It budgets five Food activations when spending surplus Food for payoffs, allowing more to recover starting life. These are strategy choices. They can leave damage or value unused, particularly when another activation could win through a noncombat payoff. Mandatory triggers retain the same 1,000-trigger budget. The pilot offers priority before resolving counter doubling and Doctor Doom’s draw ability.

Both engines now draw the final card when available and lose one life before Doctor Doom’s empty-library victory. At one life with more than one card remaining the policy leaves Doom untapped. The simulator retains the existing Combo outcome for this alternate win. The diagnostic marker distinguishes these wins from catalog attempts.

### Matched runs

The profiled pilot completed all 5,000 games twice with byte-identical result logs at seed 12271. No run fell back to the legacy scheduler or stopped on a budget. Both engines used the same frozen inputs and Release assembly.

| Outcome | Default | Profiled pilot |
| --- | ---: | ---: |
| Commander Spock | 1,961 | 2,185 |
| Fourth Doctor and Sarah Jane Smith | 462 | 433 |
| Ral | 891 | 688 |
| Niv-Mizzet | 1,658 | 1,597 |
| No recorded winner | 28 | 97 |

The winner or winner status differed in 1,414 games. A total of 2,720 records differed when also comparing the cause, round and turn. Of the 97 pilot games with no winner, 48 reached round 20. Each engine recorded 50 Combo victories. Every one was a Doctor Doom victory. Neither engine committed to a catalog line in this sample. Completed simulations alone do not establish improved accuracy.

Relative to the previous default engine, five GAME records changed at indices 62, 1434, 1500, 2193 and 3581. Only 3581 changed winners. Three of 2,400 CHECK records changed, all table states with the same winner, cause and round. The solo checks matched. The Release Goldfish filter passed 1,988 tests and the changed-lines format check passed. Review the changed decisions, the excessive no-winner count and catalog eligibility before adoption. S5 remains open.

## S4 poison outcomes

The profiled pilot now checks for ten poison counters alongside lethal life loss and empty draws after resolution. It credits the source that crossed ten. If the last opponents reach ten while the caster also loses, all losses settle before the winner check. The default scheduler and the existing combat checks are unchanged.

### Matched games at seed 12271

Two profiled runs produced identical logs. All 5,000 games finished without fallback or budget stops. The default log matched the previous checkpoint byte for byte. Exactly 97 pilot records changed. All 97 now credit Ral with a poison win. Previously, 43 ended with a sole survivor at the round limit and 54 ended with everyone eliminated. No previously recorded winner changed.

| Outcome | Default | Profiled pilot |
| --- | ---: | ---: |
| Commander Spock | 1,961 | 2,185 |
| Fourth Doctor and Sarah Jane Smith | 462 | 433 |
| Ral | 891 | 785 |
| Niv-Mizzet | 1,658 | 1,597 |
| No recorded winner | 28 | 0 |

The engines disagreed on the winner or winner status in 1,334 games and on at least one of winner, cause, round or turn in 2,665. The 28 default games without a winner ended with all seats eliminated. Each engine still reported 50 Combo wins, all Doctor Doom alternate wins.

### Catalog eligibility

A temporary diagnostic build observed the main-phase combo checks. Its 5,000 GAME records per engine matched the corresponding uninstrumented results. Of 13 catalog lines, three use native resolution and bypass the catalog commitment counter. For the other ten, the lookup found all named cards in the command zone, hand or battlefield in 342 pilot games and 340 default games. All named permanents were on the battlefield together during a check in 245 pilot games and 248 default games. Neither engine committed to one of these lines.

The first failed check for each assembled line was recorded per evaluation. A game can reach several checks, so counts overlap. The pilot rejected a mill line over a battlefield effect in 165 games and rejected Walking Ballista over a battlefield or hand effect in 106. The Bill counter and effect checks blocked lines in 99 games. Across these evaluations, Exotic Orchard was a first blocking card in 20 games. The checks stop on the first match, so later blockers remain unknown. Test mana-only abilities in isolation and alongside genuine responses before changing the finish checks.

The Release Goldfish filter passed 1,992 tests. The changed-lines format gate passed. Independent static review passed the opt-in poison fix. Keep S5 on hold pending the remaining winner differences, combo coverage and rollout checks.

## S4 land abilities and postcombat plays

### Finish checks shared by both engines

The battlefield check now recognizes four complete land ability lines covering Exotic Orchard mana, the two-opponent entry condition, gaining one life on entry and the printed cycling reminder on the cycling duals. Additional abilities are still evaluated. The hand check still treats cycling as interaction. The shared change can allow finishes in other decks even though both 5,000-game logs at seed 12271 matched the preceding checkpoint exactly when testing this change alone.

In that isolated run, 245 pilot games and 248 default games had a specialized line assembled during a main-phase check. A temporary diagnostic build enumerated the remaining flagged effects on the battlefield, in opposing hands and, for mill, in opposing libraries. In the 216 pilot and 217 default games reaching those rejection checks, the closest rejected evaluations still flagged at least two distinct cards. For example, pilot game 3999 flagged Shore Leave Planet and Martha Jones. Flags identify risks to check, not proof of an effective response. Both diagnostic logs matched the corresponding game records.

### Profiled pilot decisions

In game 0 the observed hands, board names, tapped status, power counters, library sizes, life and poison first diverged on turn 27. Both engines started the second main phase with Starship Enterprise in hand. Stationing gave the pilot another casting decision. It cast Enterprise and drew Sulu, Heroic Helmsman. The default policy kept Enterprise in hand. This explains the first observed difference without attributing the final winner to a single action.

The pilot now revisits land and spell choices when the hand changes during combat, including same-size changes. The existing land allowance carries across both main phases. Outside that retry, the normal postcombat policy still checks legendary creature mana and convoke. New mana alone does not trigger a full retry. An experiment that reopened every postcombat hand hit the trigger limit in game 1844 after 453 triggers each from Rosie Cotton and Belladonna Took. The hand was unchanged through combat. The narrower policy retains the trigger limit.

### Matched results after both changes

| Winner | Default | Profiled pilot |
| --- | ---: | ---: |
| Commander Spock | 1,961 | 2,196 |
| Fourth Doctor and Sarah Jane Smith | 462 | 431 |
| Ral | 891 | 760 |
| Niv-Mizzet | 1,658 | 1,613 |
| No recorded winner | 28 | 0 |

Both pilot runs matched byte for byte, with no budget stops or legacy dispatch. The default log matched the previous checkpoint. Of 382 changed pilot outcome records, 171 changed winner. Disagreements with the default rose from 1,334 to 1,400 winners or winner statuses and from 2,665 to 2,784 results including cause, round and turn. The pilot recorded 53 Doctor Doom wins and the default recorded 50. Neither committed to a catalog line.

The Release Goldfish filter passed 2,004 tests and the changed-lines format check passed. Independent static review accepted the opt-in work. Hold S5 while investigating the changed winners and verifying second-main-phase decisions involving convoke and legendary creature mana against concrete game states.

## S4 catalog commitments

The table records a catalog attempt when a seat commits to executing a line, before opponents can interrupt it. Simply finding the pieces does not increment the counter. Of the 13 catalog lines for these decks, three resolve through ordinary spell and trigger handling. Doctor Doom wins are also tracked separately.

A diagnostic replay of the previous checkpoint at seed 12271 matched each of the 5,000 GAME records in each engine. In 247 pilot games at least one specialized line had all named permanents on the battlefield during a check. The table groups games by the furthest checks they reached, counting each game once.

| Reason the pilot stopped before committing | Games |
| --- | ---: |
| Potential interference with milling or Ballista damage | 219 |
| Too few counters on Lonis for the Bill loop | 14 |
| Insufficient Food for the Took loop | 10 |
| Unresolved effects in the Bill loop | 3 |
| Both Bill checks blocked different evaluations | 1 |

The final effect checks are conservative. A flagged card can be harmless in the current position. In game 3999, Martha Jones granting evasion on a Clue sacrifice had no bearing on mill. Shore Leave Planet was tapped and its controller had neither a creature to copy nor available mana. Both engines now recognize those circumstances during the mill check. They still examine the other ability lines, opposing hands and libraries.

Extruder can also start with Blood, Food or Treasure, including tapped tokens. The policy prefers a Clue and leaves other nontoken artifacts alone. Sacrificing a different token grants no Clue payoff counter. The paid investigation still resolves if Altar leaves or the last opposing library empties during the sacrifice triggers, provided Lonis remains. A departed Altar does not mill.

Each engine now commits once in 5,000 games. In game 3999 the Fourth Doctor and Sarah Jane Smith won through Lonis, Extruder and Altar of the Brood in round 8 on turn 28. They previously won by combat in round 9 on turn 29. The other 4,999 records in each engine matched the preceding checkpoint. Each engine reproduced its own log byte for byte on a second run. No game stopped on a budget or fell back to legacy dispatch.

The Release Goldfish filter passed 2,017 tests. The changed-lines format gate and independent static review passed. The narrow change affects both schedulers. One commitment provides little evidence about broader combo accuracy. The pilot remains opt-in with 1,400 winner differences.

## S4 token and counter loops

When Rosie Cotton of South Lane can put the next counter only on Lonis, Genetics Expert, each investigation creates another compulsory counter. Both table schedulers now record a mandatory loop draw once the investigation resolves with no legal exit and no other modeled trigger that might end the loop. Milling alone does not make an opponent lose. The table report includes these draws in the no-winner share and reports them separately in `ForcedLoopDrawShare`.

With another legal target, the simulation can repeatedly choose Lonis and then redirect the final counter. Walking Ballista is the preferred exit. The internal script can set `InvestigationCounterGoal`. The default target is 256 counters, or 40 with additional token listeners. The policy exits earlier for multiple-token replacements, counter multipliers or a low trigger budget. The model still resolves individual events. Target protection checks cover selected Oracle wording.

### Four-seed replay

Each row covers 5,000 pilot games. Repeated logs matched byte for byte. A trigger-limit stop is incomplete and is excluded from the mandatory draw count.

| Seed | Previous stops | Current stops | Mandatory draws | Catalog commitments |
| --- | ---: | ---: | ---: | ---: |
| 12271 | 0 | 0 | 0 | 1 |
| 24767 | 6 | 3 | 2 | 0 |
| 49157 | 3 | 2 | 1 | 0 |
| 98711 | 2 | 1 | 1 | 0 |

Before the loop change, 697 games across the three additional seeds reached a check with all specialized pieces present. Of those, 642 reached an effect check that flagged possible interference. No game was blocked solely by friendly Manufactor, Took or Bilbo replacements. The four confirmed forced loops now end as draws. Six large token chains remain incomplete.

At seed 12271 game 3999 still records the Altar finish in both engines. Compared with the preceding checkpoint, 40 pilot and 39 default games changed winner. The Release Goldfish filter passed 2,033 tests and the changed-lines gate passed. Keep S5 on hold. Review identified a possible missed Ballista kill when the pilot declines further counter doubling with a large Lonis and Rosie. Test whether the remaining trigger budget can support that line before relaxing the policy.

## S4 priority and imported readings

A profiled opponent with a lethal Walking Ballista can spend counters above a pending player protection spell. The pilot recognizes the complete lines “You have hexproof.” on a permanent and “You gain hexproof until end of turn.” on a spell. Each response costs one counter. Players receive priority before damage resolves, and the target must remain legal. This does not provide general support for other protection wording or migrate every existing combo shortcut to individual shots.

With one investigator and one counter per Clue, the pilot can double a large Lonis for lethal Ballista damage. The forecast checks remaining triggers, other token listeners and damage restrictions. It checks the actual finish again after responses. The pilot also avoids legendary spells that would force more mandatory draws than its library contains.

The six previously incomplete games finished in a diagnostic run with a higher limit. The busiest turns took 1,002 to 1,247 triggers. Four games lost the Doctor player to a mandatory draw from Reki. Preventing those losing casts alone left 41 games at the trigger limit. The profiled strategy now holds further ordinary casts, discretionary permanent activations and optional resource-token spending after 750 triggers. The 1,000-trigger limit still applies to every turn. Combat, priority and mandatory effects continue. This policy can leave playable cards unused.

### Branch comparison

Compared with `feature/goldfish-json-readings` at `5261dcdf0`, the earlier payment-loop and card-play fixes were already represented. Ported the active land-entry payment condition, proliferate eligibility, poison checks and nested draw handling for eliminated players. Existing search handling passed the imported search tests.

The other branch ships 37 JSON arrays. Seven files were imported byte for byte. Enthusiastic Mechanaut, Etherium Sculptor, Foundry Inspector, Geist of Saint Thalia, Iron Lad, Young Avenger and Longshot, Rebel Bowman reduce spell costs. Hot Dog Cart creates Food. The embedded adapter shares line ownership and the rules digest with the existing reader. User-supplied rules retain the existing object format. Only the rules digest changed in the stored one-deck report.

Four files overlap existing pilot rules and seven have named handlers. The remaining 19 need additional ownership or execution support, including type-specific bonuses, scry, surveil, sacrifice activations, search and lines with multiple effects. They remain outside the import.

### Replays

All 20,000 pilot games across seeds 12271, 24767, 49157 and 98711 finished, including four mandatory draws. The default ran 5,000 games at 12271. Each run repeated byte for byte. At the shared seed, the pilot changed 31 winners and the default changed two relative to the preceding checkpoint. The engines differed on 1,402 winners or winner statuses. Game 3999 remained the only catalog commitment per engine. The Release Goldfish filter passed 2,094 tests and changed-lines formatting passed. Keep S5 on hold pending broader accuracy evidence.

### Creature type bonuses

Four more embedded files match `5261dcdf0` byte for byte. Corsair Captain, Imperious Perfect and Legion Lieutenant give other Pirates, Elves and Vampires respectively +1/+1. Crucible of Fire gives Dragons +3/+3. The shared power and toughness calculation checks active sources, the creature’s recorded subtypes and changeling. See [embedded creature bonuses](goldfish-card-rules.md#embedded-creature-bonuses) for the JSON format.

This brings the imported total to 11 of 37 files. Four already have pilot definitions, seven have native handlers and 15 still need support. The four new cards are absent from the replay decks. Tests resolve the cards directly in tables configured with and without the stack pilot. They check a separate Treasure trigger, two copies of Imperious Perfect, an Elf Warrior token and removal of a bonus source. They do not cover casting these cards through the stack. Only the rules digest changed in the stored one-deck report. This adds card coverage without changing the decision to hold S5.

### Cleanup payment replay

The isolated cleanup fix at `ef06406a2` passed 4,604 Core Goldfish tests. The four-seat replay used the original inputs bundle, Oracle snapshot and combo catalog with the current table combo builder. At seed 12271 all 5,000 games finished in each scheduler, including all 107 that had hit the trigger limit. No game was declared a mandatory draw, and the pilot reported no legacy dispatches. Two pilot runs produced identical game logs. The [branch comparison](goldfish-branch-review.md#cleanup-and-graveyard-recycling) describes the repeated choice and the other branch’s treatment of Ulamog.

| Difference between pilot and default | Games |
|---|---:|
| Winner | 1,198 |
| Finish cause | 1,148 |
| Final round | 1,903 |

These categories overlap. This check establishes completion for the tested inputs. S5 still requires explanation of outcome differences, instrumentation controls and paired performance measurements.

## S4 solo spell and response pilot

At `1c94772a4`, set `useStack: true` on the internal `GoldfishGame` to compare solo play. Public callers still use the existing scheduler. The pilot uses one controller for the deck and one abstract response policy for the rivals. A rival counter attempt consumes a modeled answer. It has no card, mana payment or cast triggers. For choosing a defense, the pilot assumes the threat is an instant of unknown mana value. A real answer must be eligible, affordable and resolve before it can remove that attempt.

Simultaneous listeners are captured together. The pilot puts the first listener on top. A newly cast permanent cannot observe the entry or attack that led to its cast. A spell cast while resolving a trigger waits for that trigger to finish, then resolves ahead of older waiting abilities unless answered. The solo pilot waits for an empty stack to activate a fetch land. That delay is a strategy choice. Costs are paid when the activation is committed. The search happens on resolution.

Each solo event still consumes one of 1,000 units per turn, even without listeners. Multiple listeners on the same event share the charge. The first excess event stops the game with a reason. The frame, action and checkpoint limits remain independent. Interrupted games skip the usual outcome tally. The internal caller must check `StackStopReason` before using a result.

### Matched solo replay

The Release Goldfish filter passed 4,905 tests and the changed-lines format gate passed. The Spock replay compared 200 games in each of brackets 3, 4 and 5 for seeds 12271, 814 and 57721. All 1,800 pairs finished. Instrumented and uninstrumented runs matched on every recorded result, turn and state. The control matched the earlier control on the same inputs.

| Recorded difference | Pairs |
|---|---:|
| Outcome | 3 |
| Turn | 5 |
| Life, library, hand, graveyard, battlefield or next shuffle value | 54 |

These categories overlap. Two outcome changes followed a Janice Rand cast from Commander Spock’s reveal. The control gave Janice a trigger for an event she missed. This happened on attack in seed 12271, bracket 3, game 42 and on entry in seed 814, bracket 3, game 15. The third change was seed 57721, bracket 3, game 26. After Swan Song, the pilot waited to activate Fabled Passage. Spock revealed Chimil before the shuffle, and the pilot won by combat on turn ten. The control fetched before Spock resolved and lost on turn nine. Game indices start at zero.

### Table comparison and remaining work

At `f60a8f4d8`, a separate four-seat replay compared 200 games per seed. Instrumentation left all 1,200 recorded outcomes and states unchanged. Different seats won 133 pairs. In another six the control had no winner and the pilot did. The review found missed counter responses and attack triggers resolving between a free spell’s announcement and resolution. These are open findings at this checkpoint. No adoption decision follows from the winner totals.

Solo combo sequences and remaining timing callbacks still need integration. Before adoption, compare the final builds again using the controls and performance checks in [ADR 0016](decisions/0016-goldfish-stack.md#validation-for-adoption).

## S4 attack and counter response checkpoint

At `9b963e33e`, the Release Goldfish filter passed 4,992 tests. The four-seat pilot completed 5,000 games at seed 12271 without a limit exit. This check covers the attack and counter changes through that commit. The [earlier comparison](#table-comparison-and-remaining-work) used the same inputs and game indices.

| Observation across the same 600 table pairs | Earlier pilot | Updated pilot |
|---|---:|---:|
| Fierce Guardianship casts | 0 | 90 |
| An Offer You Can’t Refuse casts | 0 | 53 |
| Janice triggers interrupting a spell Spock revealed | 117 | 0 |
| Different winner field from the corresponding control | 139 | 130 |

The updated control cast Fierce Guardianship 93 times and An Offer You Can’t Refuse 58 times. The fresh control matters because the Treasure reward now works on both schedulers. The 1,200 instrumented games matched a separate uninstrumented build on all recorded results and final states.

Of the 130 winner differences, 124 switched seats. In the other six, the control recorded no winner. In those six control games the last rival lost in combat and the remaining player drew from an empty library before the simulator recorded a win. In four pilot games combat ended the game before the pending draw. The other two diverged earlier and ended through drain.

In 61 pairs, the first turn with a changed checkpoint included differing counter choices. In 34 of those cases, the pilot responded to a counter. In 12 cases the pilot missed the opportunity to defend its board against overloaded bounce. Additional examples exposed missed opportunities to remove a commander before attackers were declared. A different winner alone cannot distinguish a timing correction from a policy regression.

### Preliminary cost check

The separate Release harness ran on one logical processor with tracing off. Each mode warmed up for 1,200 games per scheduler. Five alternating pairs of 400 games then repeated the first 200 game indices twice at seed 12271. For the solo sample, the bracket cycles from 3 through 5 with the game index. The timers exclude loading and count allocations on the simulation thread.

| Mode | Control median ms/game (range) | Pilot median ms/game (range) | Control bytes/game | Pilot bytes/game |
|---|---:|---:|---:|---:|
| Table | 3.162 (3.042–3.518) | 4.094 (3.901–7.319) | 2,163,782 | 2,628,924 |
| Solo | 0.142 (0.139–0.161) | 0.177 (0.161–0.223) | 74,702 | 76,121 |

This run loaded inputs in 9.4 seconds. The process peaked at 428 MiB including the Oracle snapshot, combo catalog and replay harness. That figure does not measure web-tier headroom. Both time medians and the table allocation median exceeded the proposed 5% ceilings. Repeat the comparison on the final candidate, with service concurrency and cold load measured separately. Keep the current scheduler as the default.
