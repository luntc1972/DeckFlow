# Goldfish card rules

Use a local JSON file to teach the pilot a supported ability without rebuilding. DeckFlow ships rules for The Seriema, Rutherford, Upgraded Ensign, Genesis Device, Soul’s Attendant, Authority of the Consuls, Rhystic Study, Esper Sentinel, Urza, Lord High Artificer and Thousand Moons Smithy. The [bundled files](../DeckFlow.Core/Goldfish/CardRules/) are editable examples.

## Add one ability

Create a folder called `rules` and save the following as `rules/sphinx-summoner.json`. Include Sphinx Summoner and an artifact creature in the input deck.

```json
{
  "card": "Sphinx Summoner",
  "note": "Searches for an artifact creature on entry.",
  "rules": [
    {
      "line": "When this creature enters, you may search your library for an artifact creature card, reveal it, put it into your hand, then shuffle.",
      "when": "enters",
      "do": [
        {
          "action": "searchLibrary",
          "find": { "types": ["artifact", "creature"] },
          "to": "hand"
        }
      ]
    }
  ]
}
```

Run these commands with your usual knowledge source and data directory. Keep the deck, seed and settings fixed while comparing.

```sh
tool goldfish --deck deck.txt --seed 7 --games 200
tool goldfish --deck deck.txt --seed 7 --games 200 --card-rules ./rules
tool swap-test --deck deck.txt --swap "Island > Swamp" --card-rules ./rules
```

Choose a legal swap for your deck. For a table, give goldfish four `--deck` arguments. The command loads one snapshot for all players and swap variants. Edit the file and run the command again to change behavior. Omit the folder to restore embedded defaults. No publication step is required.

The pilot chooses to search. Both types must match the same card. See [card filters](#card-filters) to search by subtype or supertype. An artifact that is not a creature and a nonartifact creature both stay in the library. With no match, the search still shuffles. See [the regression test](../DeckFlow.Core.Tests/Goldfish/GoldfishCardRuleAuthorTests.cs) for the same-build check.

## Which lines qualify?

Defender prevents the creature from attacking. “This creature can't block” excludes it from blocking. The goldfisher checks these restrictions when it forecasts combat as well as when it chooses attackers and blockers. On a modal land back, the printed life payment must match the entry rule before the pilot can pay it. Station thresholds count as part of a supported ability's line.

- Use the full Oracle text from the card data that the deck resolves to, including reminder text. A deck list containing names and quantities supplies no ability text. Keep the test input independent of the rule being tested. Check both the expected effects and the status of each line. A creature can count as modeled even when its triggered ability did not bind.
- Food and Treasure rules can accept a quoted reminder when it describes the matching token's standard ability with “Sacrifice this token” or “Sacrifice this artifact”. A different quoted ability blocks the match.
- Use an exact card name and copy the front-face Oracle line. For scaling tokens on entry, copy the entire printed line including quoted abilities and reminder text. For other actions, the profiler strips reminder text when matching. Escape any double quotes inside a JSON string as `\"`. Match one wholly unread line. A protection instant can also match a line the solo simulator already recognizes as an answer. Its solo answer flags remain available even if the table rule is disabled. The profiler supplies the current Station threshold even when the number is on a preceding line.
- The [selection and proliferate handoff](#operation-reference) is the one supported replacement of a generic spell effect. Other rules cannot replace a generic effect, a native ability, a special search or a land-ramp action. Ral, Crackling Wit combines its JSON cast trigger with a separate list of loyalty abilities. Other card-specific native models still reserve the whole card. Preserve distinct saved readings. A conflicting local definition is an input error. Use the file and field path in the diagnostic to locate the problem.
- Set a short `note` describing the supported behavior. A covered line does not mean all of the card’s abilities work. Genesis Device’s activated sacrifice ability remains outside these rules.
- The optional folder accepts top-level JSON files, one file per card, up to 64 KiB per file. A replacement of a bundled card must cover its bundled lines. To turn the card’s rules off entirely use `{"card":"The Seriema","enabled":false}`. Removing that file restores the embedded selection on the next invocation.
- `--no-ai-cards` controls saved readings separately. `--ai-cards` imports and saves readings. `--card-rules` selects local files for the current command.

## End-step conditions

Use `endStep` for the controller's end step and `eachEndStep` to include opposing turns. Damage rules check an intervening condition when they trigger and again on resolution.

- [Lux Artillery](../DeckFlow.Core/Goldfish/CardRules/lux-artillery.json) uses `minimumArtifactCreatureCounters`. Count an artifact creature once. The sunburst grant is outside this rule.
- [Lasting Tarfire](../DeckFlow.Core/Goldfish/CardRules/lasting-tarfire.json) uses `youPutCounterOnCreature`. The player placing the counter gets credit even when someone else controls the creature.
- [Oath of Chandra](../DeckFlow.Core/Goldfish/CardRules/oath-of-chandra.json) uses `planeswalkerEntered`. The targeted entry ability remains unmodeled.
- [Smuggler's Share](../DeckFlow.Core/Goldfish/CardRules/smugglers-share.json) uses `perOpponent`. On resolution count living opponents separately for the draw and Treasure rewards. Abstract rivals provide no observed draws or land entries.

An intervening `if` after the end-step trigger gates the whole ability. Without a supported condition the general reader skips that ability. This also applies to unconditional local clauses. A later conditional sentence or scaled action after “, then” can be skipped separately, leaving an independent first draw intact. The reader still checks the life gained this turn for “draw a card if you've gained 3 or more life this turn.”

## Individual instructions

Use a `clause` to model one instruction within a line. For example, [Prologue to Phyresis](../DeckFlow.Core/Goldfish/CardRules/prologue-to-phyresis.json) gives each opponent a poison counter and draws a card. Disabling its clause leaves the draw intact.

```json
{
  "card": "Prologue to Phyresis",
  "note": "Give each opponent one poison counter.",
  "clause": {
    "text": "each opponent gets a poison counter",
    "when": "any",
    "action": "poisonOpponents",
    "count": 1
  }
}
```

Copy the instruction after its trigger, omitting the final period. Matching ignores case. The timing must also match. Use `landfall`, `otherNontokenCreatureEnters` or `opponentDrawsCard` for the matching trigger. Use `resolution` for an untriggered instruction. Only `poisonOpponents` accepts `any`, which inherits timing from the surrounding ability.

| Action | Parameters |
|---|---|
| `landsEnterUntapped` | Use `resolution` and the entire untriggered instruction. The effect lasts while its source is active. |
| `repeatProliferate` | Use `resolution` and the entire untriggered instruction. Set `count` from 2 to 10. Each active replacement multiplies the number of proliferations. |
| `drawingPlayerLosesLife` | Use `opponentDrawsCard`. Set `count` from 1 to 10 to match the amount in `they lose 2 life` or the corresponding printed instruction. [Sheoldred](../DeckFlow.Core/Goldfish/CardRules/sheoldred-the-apocalypse.json) triggers once per card. The legacy table simulation shares a limit of 1,000 triggers per turn and skips additional triggers once it reaches that limit. |
| `manaAnyColor`, `poisonOpponents` | Set `count` from 1 to 10. |
| `createToken` | Set `count` from 1 to 10 and `token` to `food` or `treasure`. For a choice use `tokens` and `choose`, as in [Tireless Provisioner](../DeckFlow.Core/Goldfish/CardRules/tireless-provisioner.json). |

Bundled definitions can set `share: true` to recognize identical instructions on other cards. Local files affect only the named card. Omit `share` when copying a bundled file into a local folder. Preserve the original instruction and timing when overriding a bundled clause.

## Printed permanent abilities

Use `abilities` for the event and effect pairs below. Use `rules` for the separate [operation reference](#operation-reference). You can combine a single `clause` with a printed graveyard recovery ability, as in [Samwise Gamgee](../DeckFlow.Core/Goldfish/CardRules/samwise-gamgee.json). Include both sections when overriding that file. Keep `abilities` separate from `rules`. The [Urza example](../DeckFlow.Core/Goldfish/CardRules/urza-lord-high-artificer.json) shows how to pair an entry rule with artifact mana and a library activation.

```json
{
  "card": "Pantry",
  "note": "Trade Food for cards.",
  "abilities": [
    {
      "line": "Sacrifice two Foods: Draw a card.",
      "requires": "creature",
      "when": "activation",
      "kind": "draw",
      "sacrificeFood": 2,
      "count": 1
    }
  ]
}
```

Each `line` must match one front-face line, including any quoted grant. Omit reminder text on unquoted lines. Set `requires` to `artifact`, `creature` or `artifactCreature`. The draw tax also accepts `enchantment`. Every listed line must match before the group takes effect. A local mismatch fails validation. The report marks a mismatched bundled group as unmatched. To override a group, retain each line exactly once, or disable the entire card. Disabling a group leaves unrelated generic keyword handling intact.

| `when` | `kind` | Other fields and behavior |
|---|---|---|
| `activation` | `drainOpponents` | Set `tap: true`, `count` for each opponent’s life loss and `gain` for the controller’s single life gain (1–100 each). Pay the tap before priority. |
| `lifeGained` | `targetLosesLifeGained` | Use `requires: "enchantmentCreature"`. The targeted opponent loses the amount gained in this event. |
| `diesAsCreature` | `returnAsEnchantment` | Use `requires: "enchantmentCreature"`. Return the same card from the graveyard as a noncreature enchantment. |
| `creatureOrArtifactEnters` | `gainLife` | Use a creature source. Gain `count` (1–100) life for each creature or artifact you control entering, including the source. An artifact creature counts once. |
| `endStep` | `draw` | Use a creature source and `count: 1`. On resolution check `minimumLifeGained` (1–100) against all life gained that turn. |
| `playerSecondSpell` | `loseLifeAndCreateTreasure` | Use a creature source. Lose `lifeLoss` (1–100) and create one Treasure (`count: 1`) for each player’s second spell each turn. |
| `activation` | `gainLife` | Use an artifact source and `sacrifice: "land"`. Gain `count` life. The pilot sacrifices at most one tapped land per turn when life is at or below `lifeAtMost` or to enable a draw. Both numbers take 1–100. |
| `lifeGained` | `payGainedLifeToDraw` | Use the whole gain from one event. The pilot checks the payment on resolution. During that player's cleanup, decline if the hand is already full. This avoids an optional discard and redraw loop without suppressing mandatory draws or other players' triggers. It reserves known mandatory draws, their direct life costs and losses from active draw triggers. It counts the current gain once. Opposing responses and indirect chains of new triggers can still change the outcome. |
| `enters` | `surveilThenDraw` | Surveil `count` (1–10), then draw and lose `lifeLoss` (1–100) for each kept card. The pilot keeps at most one. |
| `cardDrawn` | `addSourceCounters` | On an enchantment, use `counter: "foreshadow"` and `count` (1–10) to add counters per card drawn. Pair with the following activation. |
| `activation` | `createCreatureToken` | Pay `cost: {"counter":"foreshadow","count":8}` with 1–10 counters on the source before priority. Give the token a single `color`, `power`, `toughness` (1–100 each) and one `subtype`. See [Ominous Seas](../DeckFlow.Core/Goldfish/CardRules/ominous-seas.json). |
| `cardDrawn` | `drainTargetOpponent` | Set `minimumGraveyardPermanents` (1–10), `count` for life lost and `gain` for life gained (1–100 each). Check the threshold at draw and resolution. The target stays fixed. |
| `continuous` | `grantFlash` | Use a creature source with `scope: "all"` or `scope: "legendaryOrArtifact"`. The pilot can respond to an opposing spell with one affordable permanent per turn, subject to ordinary casting restrictions. |
| `continuous` | `additionalEntryTrigger` | Use a creature with `scope: "legendaryOrArtifact"`. Each source adds one repetition of supported entry triggers. Leave triggers remain outside this model. |
| `continuous` | `spellsUncounterable` | Use an artifact source. A counterspell cannot counter its controller’s spell while this effect applies. |
| `tap` | `manaEqualToCharge` | Use `requires: "spacecraft"`, the printed `minimumCharge` and `mana: "oneColor"`. Each tap produces mana of a single color. Keep the ordinary colorless tap as an alternative. |
| `yourTurn` | `hexproofDuringYourTurn` | Use `requires: "spacecraft"` and `appliesTo: "sourceAndCreatures"`. The source can grant hexproof before it becomes a creature. |
| `yourTurn` | `castFromGraveyard` | For a creature, use a [mana value limit](#playing-cards-from-the-graveyard) instead of a land sacrifice. |
| `yourTurn` | `castFromGraveyard` | Use `requires: "spacecraft"`, the printed `minimumCharge`, `spell: "permanent"`, `sacrifice: "land"` and `limit: 1`. Casting requires both the ordinary costs and a land. |
| `selfAttack` | `annihilator` | Use a creature and set `count` to match the keyword, from 1 to 100. The defending player sacrifices that many permanents or all they control if fewer. |
| `graveyardFromAnywhere` | `shuffleGraveyard` | Give the complete printed trigger, including the name or “this card”. The pilot shuffles the owner’s graveyard on resolution even if the card that triggered it has since moved. See [Ulamog](../DeckFlow.Core/Goldfish/CardRules/ulamog-the-infinite-gyre.json). |
| `opponentDrawsCard` | `treasureUnlessPaid` | Use the entire two-sentence line and the matching generic `cost` from `"{1}"` to `"{99}"`. The drawing opponent chooses whether to pay on resolution. See [Smothering Tithe](../DeckFlow.Core/Goldfish/CardRules/smothering-tithe.json). |
| `anyCardDiscarded` | `gainLife` | Use `requires: "creature"`. Set `optional: true` and `count` from 1 to 100. The pilot accepts the gain once for each card any player discards. |
| `ownCardDiscarded` | `damageAnyTarget` | Use `requires: "enchantment"`. For each card you discard, deal `count` damage and gain `gain` life (1–100 each) on resolution. The pilot chooses a legal opponent or itself and skips both effects if that target becomes illegal. |
| `enters` | `opponentsDiscard` | Use `requires: "creature"`. Each opponent discards `count` cards (1–10) or their whole hand if smaller. |
| `discardBatch` | `damageOpponents` | Use `requires: "creature"`. Deal `count` damage (1–100) to each opponent once per player who discarded one or more cards together. |
| `activation` | `discardMana` | Each activation discards one card. Set `color` to a single mana color or `colorless`, `count` from 1 to 10, and `tap` to `true` or `false`. A tap ability may also specify a one-symbol `cost` such as `"{B}"`. The printed line must match the costs and output exactly. See [Skirge Familiar](../DeckFlow.Core/Goldfish/CardRules/skirge-familiar.json) and [Bog Witch](../DeckFlow.Core/Goldfish/CardRules/bog-witch.json). |
| `activation` | `graveyardToHand` | Set `target` to `historic`, `artifact` or `creature`. Set `sacrificeFood` to the printed cost (1 to 100). Choose a card in your graveyard before paying. The pilot spends Food tokens first and can also sacrifice Food artifacts. A card that leaves and returns to the graveyard is a new object and the ability loses its target. |
| `activation` | `draw` | Pay `sacrificeFood` Food for `count` cards. Both are positive integers through 100. The pilot reserves the full draw during payment. The numbers in JSON govern execution, so check both against the printed wording when authoring a rule. |
| `activation` | `food` | Supply the printed mana `cost`, `tap: true` and `count`. The printed cost must include the tap symbol after the mana. |
| `enters` | `food` | Make `count` Food tokens. |
| `tokenSacrificed` | `treasure` | Use `tokens: ["food"]`, `tapped: true` and `count` for the Treasures. |
| `anyTokenMade` | `otherCreatureCounter` | Set `count: 1`. Each token puts a +1/+1 counter on another legal creature you control. |
| `activation` | `targetCreatureCounter` | Set `sacrifice: "artifact"` and `count` for the number of +1/+1 counters. |
| `activation` | `doubleCreatureCounters` | Set `cost` to the printed mana cost, such as `"{3}{G}{G}"`. |
| `turnStart` | `echo` | Set `cost` to the printed generic cost, such as `"{4}"`. |
| `landfall` | `targetCreatureCounter` | Put `count` +1/+1 counters on a creature. |
| `otherCreatureEnters` | `evolve` | Requires a creature. Set `count` to the number of counters. |
| `selfCountersAdded` | `investigate` | Investigate once per added +1/+1 counter. |
| `otherPermanentEnters` | `millOpponents` | Each opponent mills one card per entrant. |
| `tokenSacrificed` | `otherCreatureCounter` | Use `tokens: ["clue"]` and `count` for another creature you control. |
| `tokenSacrificed` | `cantBeBlocked` | Use `tokens` with one of `"clue"` or `"food"`, `duration: "untilEndOfTurn"`, and `affected` set to `source` or `sourceAndUpToOneOther`. Set `activateBeforeCombat: true` to spend one resource when doing so can help an attacker. See [Martha Jones](../DeckFlow.Core/Goldfish/CardRules/martha-jones.json). |
| `tokenSacrificed` | `explore` | Use `tokens` with `"clue"`, `"food"` or both. Set `count: 1`. |
| `continuous` | `grantTokenMana` or `replaceTokens` | Grant tokens a tap ability for one mana or replace token creation. The older `addFoodToTokenCreation` form still works. |
| `continuous` | `noncreatureTokenPump` | A creature gets +1/+1 per noncreature token. Set `count: 1`. |
| `enters` | `chooseResource` | Choose a token using ordered conditions. Set `count: 1`. The older `chooseClueFoodTreasure` form still works. |
| `entersOrAttacks` | `food` | Make `count` Food tokens. |

See [Lonis](../DeckFlow.Core/Goldfish/CardRules/lonis-genetics-expert.json) for multiple lines and [Astrid](../DeckFlow.Core/Goldfish/CardRules/astrid-peth.json) for one line that watches two token types. The simulator still uses native strategy and combo logic for some of these cards.

### Equipment

Group the printed grants and their equip costs in the same `abilities` list. Each requires `artifactEquipment`.

| `when` | `kind` | Fields |
|---|---|---|
| `continuous` | `equippedHaste` | Set `protection` to `shroud` or `hexproof` as printed. |
| `activation` | `equip` | Use the printed `cost`, including `"{0}"` for a free activation. |
| `continuous` | `equippedCounterBonus` | Add +1/+1 per tracked counter on the equipped creature. |
| `continuous` | `equippedCreature` | Make the equipped permanent a creature and remove the planeswalker type while attached. |
| `activation` | `equipPlaneswalker` | Pay the printed planeswalker equip `cost`, separate from ordinary equip. |

[Luxior, Giada’s Gift](../DeckFlow.Core/Goldfish/CardRules/luxior-giadas-gift.json) uses the two continuous counter and creature grants with both equip actions. The pilot prefers a planeswalker with loyalty, then a creature with counters. Each equip checks the selected permanent again on resolution. An animated planeswalker retains its loyalty abilities. Its power and toughness change as counters change.

[Lightning Greaves](../DeckFlow.Core/Goldfish/CardRules/lightning-greaves.json) grants shroud, which blocks your own targeted abilities too. [Swiftfoot Boots](../DeckFlow.Core/Goldfish/CardRules/swiftfoot-boots.json) grants hexproof, so your own abilities can still target the creature. The pilot prefers a newly entered creature and keeps the current attachment when moving it would accomplish nothing. The grant starts on resolution, and ends if either object leaves or the attachment becomes illegal.

## Embedded creature bonuses

To add another continuous bonus for a single creature type, add a JSON file under `DeckFlow.Core/Goldfish/CardRules/` and rebuild. The project embeds every JSON file in that directory. Use the exact card name and one otherwise unread Oracle line. For example, `imperious-perfect.json` contains

```json
[
  {
    "card": "Imperious Perfect",
    "line": "Other Elves you control get +1/+1.",
    "outcome": "effects",
    "effects": [
      {"kind": "teamPump", "trigger": "continuous", "amount": 1, "duration": "lasting", "excludesSource": true, "creatureType": "Elf"}
    ]
  }
]
```

Use the singular subtype from the type line, such as `Elf` for “Elves”. The amount adds equally to power and toughness. Set `excludesSource` to true for “other”. Two Imperious Perfects each boost the other. Removing one ends only its own bonus. The simulator checks the creature’s recorded subtypes and recognizes changeling.

This one-entry array is for embedded files. The local `--card-rules` folder still uses the object format above. Run the `GoldfishShippedRulesTests` cases when adding a card and check that the one-deck report changes only where expected.

## Transmute

No JSON file is needed. The simulator recognizes one standalone front-face line after removing reminder text. It supports `Transmute {1}{U}{U}`, `Transmute {1}{U}{B}` and `Transmute {1}{B}{B}`. A card name alone does not grant the ability. Other costs, duplicate Transmute lines and abilities that require Station counters are outside this model.

During its main phase the pilot tries each name once per turn, highest mana value first, then in ordinal name order. It spends spare mana only if a card with the same mana value is available. It prefers a combo piece and breaks ties in library order. For example, Tolaria West can find a land or another card with mana value zero. The pilot pays the printed activation cost, discards the source, takes the chosen card if it remains in the library and shuffles. Muddle the Mixture can still counter an instant or sorcery when cast.

A local rule targeting the Transmute line is rejected. A saved reading for that line is skipped with a warning. A different unread ability can still use a rule or reading when it meets the usual ownership checks.

## Creature entry

Use `otherCreatureEnters` to draw cards or gain life for the listener’s controller whenever another creature enters. For example, [Soul’s Attendant](../DeckFlow.Core/Goldfish/CardRules/souls-attendant.json) accepts the optional gain for creatures on either side of the table.

```json
{
  "line": "Whenever another creature enters, you may gain 1 life.",
  "when": "otherCreatureEnters",
  "controller": "any",
  "do": [{ "action": "gainLife", "count": 1, "choice": "accept" }]
}
```

`controller` selects who controls the entering creature relative to the listener’s controller. Choose `you`, `opponent` or `any`. Each eligible permanent sees each other entering creature, including creature tokens. The source never sees its own entry. Use `required` for a mandatory action. For an optional action, pick `accept` or `decline` as the pilot’s fixed choice for the run.

To draw one card instead, use the following action in `do`. Both `draw` and `gainLife` also work on the source’s own `enters` event.

```json
{ "action": "draw", "count": 1, "choice": "required" }
```

[Authority of the Consuls](../DeckFlow.Core/Goldfish/CardRules/authority-of-the-consuls.json) uses `opponent` and `required`. Its separate printed line “Creatures your opponents control enter tapped.” changes how creatures enter before the gain triggers. Disabling the bundled rule leaves that effect in place. A local rule cannot claim the tapped-entry line. A saved reading that targets a rule’s gain line conflicts with that rule. Remove the overlapping reading or disable the bundled rule before using it.

## Scaling tokens

An `enters` rule can create one artifact creature token. Choose `construct` or `gnomeSoldier`. Put only the `createToken` action in that rule. For example, the [Urza rule](../DeckFlow.Core/Goldfish/CardRules/urza-lord-high-artificer.json) contains this action.

```json
{ "action": "createToken", "token": "construct" }
```

| Token | Color and subtypes | Current power and toughness |
|---|---|---|
| `construct` | Colorless Construct | Number of artifacts you control |
| `gnomeSoldier` | White Gnome Soldier | Number of artifacts or creatures you control, with each permanent counted once |

Each token counts itself. Both sizes update when permanents enter or leave. A second Urza entry, including an attacking copy, creates another Construct. Gandalf the White can give an eligible source an additional trigger. Peregrin Took adds a Food to each creation event.

The bundled [token catalog](../DeckFlow.Core/Goldfish/scaling-token-types.json) defines each template once. Reference its `id` from an entry rule or Saga grant. Use `subtypes` for the token’s creature types and `colors` for its colors (an empty list means colorless). In `countAnyOf`, list `artifact`, `creature` or both. Each matching permanent contributes once, even if it has both types. Combat and bounce decisions use the same formula, including when several permanents would leave together. Local files can use those descriptions without redefining them. Disabling a card leaves the template available to other cards and Saga grants. For a new card, copy the complete Oracle line, escaping quotation marks as `\"`. An unread line can use either supported template. If the parser already recognizes the 0/0 prefix, the complete token body must match the supported sizing ability. The subject can be the full name, short name or `this creature` as printed. A shortened prefix cannot replace a quoted ability. Saved readings covering the same line conflict with the rule, including older readings that retained only the prefix.

[Urza’s definition](../DeckFlow.Core/Goldfish/CardRules/urza-lord-high-artificer.json) includes the Construct trigger, an `artifactMana` grant and a `shuffleExile` activation. Keep all three in a local replacement. Disabling the file turns off all three.

Use `shuffleExile` on a nonland permanent. Set `line` to the full ability, `cost` to the printed generic cost from `"{1}"` to `"{99}"`, `duration` to `"untilEndOfTurn"` and `playFree` to `true`. The ability shuffles and exiles on resolution. The pilot can then play that card this turn, using a land play for a land or casting a spell without paying its mana cost. Timing restrictions still apply.

To grant artifact mana, use an exact `line` such as `"Tap an untapped artifact you control: Add {U}."` and a matching `color` such as `"blue"`. The source can tap an untapped artifact that entered this turn. Only bundled files can set `shared: true` to recognize the same line on other cards. Omit `shared` in local overrides. When several artifacts have alternative mana abilities, the pilot tests individual choices and up to 64 combinations per group size. It can miss payments that require more combinations.

[Thousand Moons Smithy](../DeckFlow.Core/Goldfish/CardRules/thousand-moons-smithy.json) uses the full double-faced name. The rule covers the front-face Gnome Soldier trigger only. It does not implement transformation or the back-face ability.

## Activated draw and search

Add one top-level `activation` with a complete printed `line`. The pilot pays costs before priority. Removing the source in response leaves the paid ability on the stack.

| Example | Cost | Effect |
| --- | --- | --- |
| [Captain Sisay](../DeckFlow.Core/Goldfish/CardRules/captain-sisay.json) | `tap: true` | Use `action: "searchLibrary"`, `find: {"supertypes":["legendary"]}` and `to: "hand"`. The other supported filters are artifact alone or creature alone. Shuffle even if nothing is found. |
| [Mind Stone](../DeckFlow.Core/Goldfish/CardRules/mind-stone.json) | `mana: "{1}"`, `tap: true`, `sacrificeSelf: true` | Use `action: "draw"` with `count` from 1 to 3. Optional `policy.maxHand` (1–20) tells the pilot when to spend the artifact. The same tap cannot also produce mana. |
| [Lieutenant Commander Data](../DeckFlow.Core/Goldfish/CardRules/lieutenant-commander-data.json) | `mana: "{1}"`, `removeCreatureCounters: 3` | Draw one. Choose 1–3 counters from one or more creatures you control. This cost can combine counter types and replaces the tap cost. Removing a −1/−1 counter restores power and toughness. A creature reduced to zero toughness dies before priority. |

Generic mana costs from `{1}` to `{99}` are optional. Use the printed cost and instruction order. Keep cast triggers on separate lines.

## Source counters

Use `castSpell` for spells that were cast, including spells later countered. Ordinary spell copies do not trigger this event. The optional `controller` selects the caster relative to the listener. Choose `you` (the default), `opponent` (table games only) or `any`. The required `spell` filter can select noncreature spells with `"noncreature": true`. An artifact creature passes an artifact filter and fails the noncreature filter.

[Lieutenant Commander Data](../DeckFlow.Core/Goldfish/CardRules/lieutenant-commander-data.json) counts noncreature spells from every player. Each matching source gets its own counters.

```json
{
  "line": "Whenever a player casts a noncreature spell, put a +1/+1 counter on Lieutenant Commander Data.",
  "when": "castSpell",
  "controller": "any",
  "spell": { "noncreature": true },
  "do": [{ "action": "addSourceCounters", "counter": "power", "count": 1 }]
}
```

[Ral, Crackling Wit](../DeckFlow.Core/Goldfish/CardRules/ral-crackling-wit.json) uses `loyalty` and listens to its controller. [Uthros Research Craft](../DeckFlow.Core/Goldfish/CardRules/uthros-research-craft.json) uses the artifact filter and two ordered actions. At three or more charge, draw first and then add one charge. Include the printed `3+ |` prefix when it appears on the same line. A recognized tier alone leaves its ability available for a cast rule. Recognized effects in the ability body still prevent a second owner. Override both Uthros lines together, including the continuous power bonus.

For timing, source eligibility and the ordering of simultaneous triggers, see [the design decision](decisions/0014-goldfish-source-counters.md).

## Investigation loops

When creating a token puts a +1/+1 counter on another creature and receiving a counter triggers investigation, a Clue can start the sequence again. The [combo policy](../DeckFlow.Core/Goldfish/CardRules/combo-resolution.json) sets the stopping preference in `investigation`.

- `counterGoal` sets the preferred number of counters when another creature can receive the last counter.
- `extraTriggerGoal` sets a lower goal when other triggered abilities need time to resolve.
- `reserveTriggers` leaves space in the simulator’s turn limit for pending effects.

These choices only apply when there is a legal way out. On the table, a mandatory loop with no eligible alternate recipient and no other modeled way to end the sequence is a draw. A protected creature that the ability cannot target does not provide an exit. The normal activation cost, trigger queue, targeting checks and response windows also apply to cards with different names.

## Bounded combo loops

Use the bundled [combo policy](../DeckFlow.Core/Goldfish/CardRules/combo-resolution.json) to register combinations that the table simulator can repeat a finite number of times. A catalog label cannot win the game for these combinations. Each role must have an enabled ability and the simulator must find a way to finish, enough resources and legal targets. A mill finish empties libraries. Losing for an empty library still requires an attempted draw.

Add an object to `boundedLoops`. The catalog can list cards in any order. Inside the policy, list `pieces` in role order, with the activated ability first. The same combination cannot appear twice or also appear in `resolveIndividually`.

| `activate` | Roles in order | Other fields |
| --- | --- | --- |
| `doubleCreatureCounters` | Double counters, investigate when counters are added, create one of each resource or grant token mana | Use `fuel: "treasure"` or `fuel: "tokenMana"`. The activated ability supplies the actual mana cost. |
| `sacrificeArtifactForCounter` | Sacrifice outlet, investigate and put counters on another creature for Clue sacrifices | Two pieces |
| `sacrificeArtifactForCounter` | Sacrifice outlet, create a tapped Treasure per Food sacrificed, expand each resource token into all three | Three pieces |
| `sacrificeFoodForDraw` | Add a Food and sacrifice Foods to draw one card, create a tapped Treasure per Food sacrificed | Set `foodCost` to match the draw activation. Each Food produces two entries. Counter damage also needs a token-triggered counter source. |

Local card definitions can disable the relevant abilities, which prevents the shortcut. The policy itself is bundled with Core. A new kind of loop needs a separate check that it can be paid for, resolved and stopped safely.

## Combos that resolve one effect at a time

[The combo policy](../DeckFlow.Core/Goldfish/CardRules/combo-resolution.json) lists combinations whose actual draws, payments and triggers determine whether they win. The pilot still prioritizes finding and keeping the pieces. A catalog win label alone cannot end the game for a listed combination.

To add one, append an object with a `pieces` array of two to four distinct names to the bundled `resolveIndividually` list. Matching uses the exact set, ignoring case and order. Local overrides can disable an ability but cannot remove this safeguard. The rules hash includes the policy.

## Spell modes and creature targets

Use a top-level `spellMode` with `type` (`instant` or `sorcery`), the full front-face `lines` in printed order and an `action`. For modal spells, `choice` counts the bullets starting at 1. The pilot uses one mode. An explicit saved reading that supplies an effect takes precedence.

| Action | Fields and behavior |
| --- | --- |
| `draw` | [Flame of Anor](../DeckFlow.Core/Goldfish/CardRules/flame-of-anor.json) draws when it has no suitable removal target. Use `target: "you"` and `count` from 1 to 10. |
| `gainLife` | [Light of Hope](../DeckFlow.Core/Goldfish/CardRules/light-of-hope.json) chooses life gain as a fallback. Set `count` from 1 to 100. Use `lifeAtMost` to limit automatic use to a low life total. |
| `hold` | [Izzet Charm](../DeckFlow.Core/Goldfish/CardRules/izzet-charm.json) waits for a removal target. Its draw and discard mode remains unmodeled. |
| `addCountersAndEvade` | [Stealth Mission](../DeckFlow.Core/Goldfish/CardRules/stealth-mission.json) adds `count` (1–10) +1/+1 counters and prevents blocking that creature for the turn. |
| `grantDoubleStrike` | [Temur Battle Rage](../DeckFlow.Core/Goldfish/CardRules/temur-battle-rage.json) checks for a creature with power at least `trampleThreshold` (1–100) on resolution. |
| `damageOthersByPower` | [Chandra’s Ignition](../DeckFlow.Core/Goldfish/CardRules/chandras-ignition.json) uses the target’s power at resolution to deal damage to each other creature and each opponent. |

Add a `removal` array to offer removal alongside a fallback. Each option has a numbered `choice`, an `action` of `destroy` or `damage` and a supported target type. Damage also takes a `count`. For example, Flame of Anor can destroy an artifact or deal five damage to a creature. The pilot picks one mode even if a Wizard allows two. Copies keep the chosen mode and target. If that target becomes illegal, the spell gets no fallback effect.

The three creature actions use `target: "strongestReadyAlly"`. The target is chosen before payment and checked again at resolution. A creature returning after leaving play is a new object. The policy can tap the target for mana when necessary, except when that would use the intended attacker to pay for its own temporary double strike. It will not sacrifice the target for mana.

## Spell triggers

Use `castOrCopyInstantOrSorcery` for your own instants and sorceries. Each modeled copy triggers the rule independently, even though it does not increase the turn’s cast count. Veyran and Harmonic Prodigy can multiply qualifying triggers. [Archmage Emeritus](../DeckFlow.Core/Goldfish/CardRules/archmage-emeritus.json) draws a card. [Storm-Kiln Artist](../DeckFlow.Core/Goldfish/CardRules/storm-kiln-artist.json) uses the following rule to create a Treasure.

```json
{
  "line": "Magecraft — Whenever you cast or copy an instant or sorcery spell, create a Treasure token.",
  "when": "castOrCopyInstantOrSorcery",
  "do": [{ "action": "createToken", "token": "treasure", "count": 1 }]
}
```

Storm-Kiln Artist’s second ability in the catalog is a separate `continuous` power modifier. Each artifact adds one power, including the Treasures still in play. Spending a Treasure removes its bonus. [Uthros Research Craft](../DeckFlow.Core/Goldfish/CardRules/uthros-research-craft.json) uses the same operation at its printed Station tier. An override of Storm-Kiln Artist must include both lines.

In table games, `opponentCastsSpell` listens for `any` spell, a `noncreature` spell or the `firstNoncreatureEachTurn` for each opponent. Each rule takes one action. Payment offers resolve before fixed reactions within each scope. [Kambal](../DeckFlow.Core/Goldfish/CardRules/kambal-consul-of-allocation.json) drains the caster. [The Queen of Dale](../DeckFlow.Core/Goldfish/CardRules/the-queen-of-dale.json) recruits by drawing and discarding, then making a 1/1 white Human Soldier if the discard was a nonland. If the caster loses before an offer, they cannot pay. An eligible surviving listener still gets its unpaid draw or other reaction while the game continues.

## Opponent searches and draws

These table-only events watch each opponent separately. Omit `controller` and `scope`. Each qualifying permanent on the battlefield gets one reaction. The legacy scheduler reserves reactions in seat order until its reaction budget runs out. The stack pilot queues these abilities through its separate stack limits.

[Wan Shi Tong, Librarian](../DeckFlow.Core/Goldfish/CardRules/wan-shi-tong-librarian.json) puts a +1/+1 counter on itself before drawing. Use `{"action":"addSourceCounters","counter":"power","count":1}` on a creature for this search trigger. Removing the original creature prevents the counter while the draw still resolves. Wan Shi Tong’s X entry ability is outside this rule.

[Archivist of Oghma](../DeckFlow.Core/Goldfish/CardRules/archivist-of-oghma.json) responds to an opponent searching their own library in any phase. A failed find counts. Finding multiple cards in one search still counts once. Looking at the top cards, declining a search and shuffling without a search do not count.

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

[Gleaming Splendor](../DeckFlow.Core/Goldfish/CardRules/gleaming-splendor.json) makes a Treasure on each opponent’s second draw of the turn, even when several cards are drawn together. Opening hands are excluded. Its activated ability remains unmodeled.

List actions in printed order. Queued life-gain triggers wait for the rule to finish. A draw must come last because some native draw reactions resolve immediately. Leave lines with actions after a draw unmodeled.

## Land entry conditions

Use `landEntry` in place of `rules` to set the tap condition on a land face. Use the exact full card name, including both names on a modal double-faced card. The simulator checks the condition before adding the land. A land entering this way does not count itself. This setting leaves unrelated abilities and line coverage intact.

```json
{
  "card": "Glacial Fortress",
  "note": "Enters untapped if you control a Plains or Island.",
  "landEntry": { "condition": "minimumTypedLands", "count": 1, "types": ["Plains", "Island"] }
}
```

| Condition | When the land can enter untapped |
| --- | --- |
| `minimumLands`, `minimumBasicLands`, `minimumTypedLands` | You control at least `count` matching lands. For typed lands, give a `types` list. A dual land matching two types counts once. |
| `maximumLands` | You control at most `count` lands. |
| `revealLand` | You can show a land in hand matching any of the supplied `types`. Omit `count`. |
| `minimumOpponents`, `minimumOpponentLands` | At least `count` opponents remain or they control at least `count` lands in total, respectively. Solo play uses the normal land profile for the opponent land count. |
| `legendaryCreature` | You control a legendary creature. Omit `count`. |
| `payLife` | The pilot pays `count` life when current life exceeds both `lifeFloor` and the cost. A forced tapped entry or a separate effect granting untapped entry skips payment. |

Use integers from 1 to 100 and distinct basic land types from `Plains`, `Island`, `Swamp`, `Mountain` and `Forest`. See [Breeding Pool](../DeckFlow.Core/Goldfish/CardRules/breeding-pool.json) for the payment example. Disabling a land definition restores the tap behavior from its underlying land profile.

### Land entry triggers

Use `landTrigger` alone or alongside `landEntry`. The simulator checks `when` after entry replacements. Choose `enters` for every entry or `entersUntapped` for an untapped entry. Choose `gainLife` with a count from 1 to 100, or `scry` or `surveil` with count 1. To recover a card, use `graveyardToTop` with a `find` filter and `choice` of `accept` or `decline`. [Mystic Sanctuary](../DeckFlow.Core/Goldfish/CardRules/mystic-sanctuary.json) matches instants and sorceries. The pilot chooses the target when placing the trigger on the stack. The choice to return it happens on resolution. A missing target removes only that trigger. The pilot chooses a mode when the land enters. Players can respond before the trigger resolves, even if the land leaves play. The legacy scheduler resolves the effect immediately.

```json
{
  "card": "Moonlit Station",
  "note": "Gain four or surveil when the land enters untapped.",
  "landEntry": { "condition": "minimumLands", "count": 1 },
  "landTrigger": {
    "when": "entersUntapped",
    "action": "gainLife",
    "count": 4,
    "onDescendShortfall": { "action": "surveil", "count": 1, "lifeAbove": 13 }
  }
}
```

An optional `onDescendShortfall` selects the alternate action only when the pilot is short of Descend 8 and life is strictly above `lifeAbove`. See [Federation Outpost](../DeckFlow.Core/Goldfish/CardRules/federation-outpost.json). Ni’Var Science Academy and Q Continuum always choose surveil. Their creature-targeting modes remain unsupported. A local override must keep both parts of a bundled land definition, or disable the whole definition.

## Fetch lands

Use `landFetch` for an ability that taps and sacrifices the source to search for a land. It can share a file with `landEntry` or `landTrigger`. For example, [Polluted Delta](../DeckFlow.Core/Goldfish/CardRules/polluted-delta.json) can fetch a nonbasic land with either listed subtype.

```json
{
  "card": "Polluted Delta",
  "note": "Find an Island or Swamp.",
  "landFetch": {
    "basicOnly": false,
    "types": ["Island", "Swamp"],
    "payLife": 1,
    "entersTapped": false
  }
}
```

- Supply both booleans. When `basicOnly` is false, list at least one of Plains, Island, Swamp, Mountain or Forest. A land that produces blue mana without the Island subtype cannot qualify as an Island. With `basicOnly: true`, omitting `types` allows any basic land.
- `payLife` is optional. The pilot keeps the land if the cost would use its last life or if there is no eligible land in the library. A land may still have a printed mana ability.
- `entersTapped: false` leaves the fetched land’s own entry conditions in force. With `entersTapped: true`, an optional `untapAtLands` checks the land count after entry. [Fabled Passage](../DeckFlow.Core/Goldfish/CardRules/fabled-passage.json) uses four. A later untap cannot trigger an ability that required untapped entry.
- The stack pilot pays all costs before priority. It searches the current library on resolution and shuffles even if the eligible cards have left it.
- For other names, the bundled [basic fetch template](../DeckFlow.Core/Goldfish/CardRules/basic-fetch.json) matches the entire land text. Named definitions take precedence. A local rule must use an exact card name. It cannot change the shared template.

## Activated land abilities

Use `landActivation` on a land with an unclaimed activated ability. It can accompany `landEntry`. Leave the line to the generic parser if it already handles the effect, as with proliferate on Karn’s Bastion. The pilot pays costs, including any required tap, before responses. An ability on the stack can resolve even if its land leaves the battlefield.

```json
{
  "card": "Academy Ruins",
  "note": "Recover a useful artifact.",
  "landActivation": {
    "line": "{1}{U}, {T}: Put target artifact card from your graveyard on top of your library.",
    "cost": "{1}{U}",
    "tap": true,
    "action": "graveyardToTop",
    "target": "artifact"
  }
}
```

- Copy the exact front-face line. Match its mana cost and set `tap` to indicate whether the source must tap. Use `tapCreature: true` for a separate untapped creature you control. Summoning sickness does not prevent it from paying this additional cost. Neither tap cost can also pay the mana cost.
- Set `condition: "legendaryCreature"` to require a legendary creature at activation. See [Rivendell](../DeckFlow.Core/Goldfish/CardRules/rivendell.json).
- For `scry`, supply `count`. For `createToken`, supply `count` and a `token` of `clue`, `food`, `treasure` or `blood`. See [The Shire](../DeckFlow.Core/Goldfish/CardRules/the-shire.json).
- For `graveyardToTop`, choose a `target` of `artifact`, `creature`, `instant` or `sorcery`. The pilot chooses a card in its own graveyard before opening priority. If the target leaves and comes back, it is a new object and the ability loses its target.
- For `animate`, set `tap: false`, `duration: "untilEndOfTurn"`, `power` and `toughness`. [Inkmoth Nexus](../DeckFlow.Core/Goldfish/CardRules/inkmoth-nexus.json) adds `artifact`, `subtypes`, `flying` and `infect`. [Mutavault](../DeckFlow.Core/Goldfish/CardRules/mutavault.json) uses `allCreatureTypes: true`. The combat policy keeps the land untapped to attack. The ability applies only to the original permanent.
- `cantBeBlocked` and `pump` take `target` of `creature` or `legendaryCreature` and `duration: "untilEndOfTurn"`. For `pump`, specify positive `power` and `toughness` bonuses. The pilot tries to keep the chosen attacker untapped. See [Okina](../DeckFlow.Core/Goldfish/CardRules/okina-temple-to-the-grandfathers.json).
- `untap` also accepts `legendaryPermanent` as a target. The pilot prefers another tapped permanent. An already untapped permanent is still a legal target. See [Minamo](../DeckFlow.Core/Goldfish/CardRules/minamo-school-at-waters-edge.json).

### Sacrificing a land

Use `sacrifice: true` alongside `tap: true` for a source that must leave as part of paying the cost. It cannot also tap for mana. Two examples show how to separate the card’s requirements from the pilot’s choices.

- [Inventors’ Fair](../DeckFlow.Core/Goldfish/CardRules/inventors-fair.json) pairs `action: "searchToHand"` and `type: "artifact"` with `minimumArtifacts: 3`. Check this threshold at activation. The search uses the library at resolution. Its separate `landUpkeep` ability uses `action: "gainLife"` with a positive `count`. That condition must hold both as upkeep starts and as the trigger resolves.
- [Treasure Vault](../DeckFlow.Core/Goldfish/CardRules/treasure-vault.json) sets `cost: "{X}{X}"` and `count: "X"` for `createToken`. Each Treasure costs two mana. The optional `policy` sets `afterCombat`, `minimumLands` and `minimumX`. These guide the pilot’s decision. The pilot saves existing Treasures when choosing X. The value of X is fixed when the ability goes on the stack.

## Channel from hand

Use `landChannel` on the land. Copy the complete Oracle `line`, including its discount. Use the printed braced `cost` with one colored symbol and set `discount: "legendaryCreatures"`. Each legendary creature reduces the generic part by one. Use the printed order for the `targets` array.

- [Boseiju, Who Endures](../DeckFlow.Core/Goldfish/CardRules/boseiju-who-endures.json) uses `action: "destroy"` with `artifact`, `enchantment` and `nonbasicLand`. An opponent must control the target. With `replacement: "basicLandType"`, that opponent chooses to search when a matching land remains. The pilot skips known indestructible targets. If the target gains indestructible in response and remains legal, the search still happens.
- [Otawara, Soaring City](../DeckFlow.Core/Goldfish/CardRules/otawara-soaring-city.json) uses `action: "returnToHand"` with `artifact`, `creature`, `enchantment` and `planeswalker`. You may also target your own permanent, even if it has hexproof. Shroud still prevents targeting.

The table pilot chooses an opposing permanent during its main phase and channels at most once per turn. It pays mana and discards the card before priority. Discard triggers can resolve above the ability. Effects that copy or counter spells cannot select channel. If the target becomes illegal, the cost stays paid and the ability has no effect.

## Land Sagas

[Urza’s Saga](../DeckFlow.Core/Goldfish/CardRules/urzas-saga.json) uses a `saga.chapters` array on an enchantment land. Give each chapter its consecutive `number`, complete printed `line` including quoted abilities, and `action`. The loader supports one to five individual chapters starting at I. Grouped chapters and read ahead are outside this model.

| Action | Supported fields |
|---|---|
| `grantTapMana` | Set `colors` to a single printed option, such as `["colorless"]` or `["green"]`, and `amount` to 1. |
| `grantLandActivation` | Set `kind` to `construct`, `tap` to true and `cost` to a positive generic mana cost such as `"{2}"`. |
| `searchToBattlefield` | Set `type` to `artifact`, `printedCosts` to one or both of `"{0}"` and `"{1}"`, and `shuffle` to true. |

Use at most one grant of each kind. The first lore counter arrives on entry. Another arrives as the controller’s first main phase starts. Proliferation can also advance lore. Each chapter crossed creates a separate trigger. Grants apply on resolution to that battlefield object. The final chapter can still search if the Saga leaves. The controller sacrifices a Saga at or above its final chapter once no chapter abilities from it remain pending.

## Conditional mana

Use `conditionalMana` with the exact front-face `line`, `requires` set to `artifact` or `creature`, `tap: true` and `amount: 1`. The `condition` selects the available colors and when they can be spent.

| Condition | How to configure it |
|---|---|
| `legendaryColors` | [Mox Amber](../DeckFlow.Core/Goldfish/CardRules/mox-amber.json) uses the current colors of your legendary creatures and planeswalkers. |
| `minimumArtifacts` | Set `count` to match the printed threshold. [Mox Opal](../DeckFlow.Core/Goldfish/CardRules/mox-opal.json) needs three artifacts, including itself. |
| `legendarySpell` | Include the printed colorless `alternative` and set `uncounterable: true`. Only the colored mode protects a legendary spell. See [Delighted Halfling](../DeckFlow.Core/Goldfish/CardRules/delighted-halfling.json). |

## Mana with a damage cost

A bundled `manaModes`, `chargeMana` or `ritual` rule can include `manaOracle` when the rule accounts for every line on the front face. Copy the complete Oracle text, including costs, reminder text and quoted grants. Check gameplay against the source independently. The profiler compares the active role and the complete text before crediting those lines. A local override cannot declare its own coverage with this field. Omitting the field preserves normal mana behavior.

Use `manaModes` for a nonland artifact that taps for one colorless mana safely or one colored mana with one damage. See [Talisman of Progress](../DeckFlow.Core/Goldfish/CardRules/talisman-of-progress.json).

```json
{
  "card": "Test stone",
  "note": "White or blue costs one damage. Colorless is safe.",
  "manaModes": { "safe": "colorless", "damage": 1, "colors": ["white", "blue"] }
}
```

Choose distinct values from `white`, `blue`, `black`, `red` and `green`. Only a committed use of the damaging mode costs life. Disabling a bundled definition leaves its printed colorless mana available. Like land conditions, these settings describe the simulator’s model without claiming generic Oracle line coverage.

## Charge counters for mana

[Pentad Prism](../DeckFlow.Core/Goldfish/CardRules/pentad-prism.json) shows how a noncreature artifact with Sunburst can spend charge counters for mana.

```json
{
  "card": "Local Spectrum",
  "note": "Each charge counter can supply one mana of any color.",
  "chargeMana": { "entersWith": "sunburst", "cost": "charge", "produces": "anyColor" }
}
```

The engine records distinct colors spent on the spell before responses. A free cast starts with zero counters. Removing a charge counter does not tap the artifact, so the pilot can use counters even after tapping the artifact for another ability. Only ordinary casts track the colors paid per spell. The solo combo shortcut uses a combined payment. The planner takes the first feasible hybrid assignment, which can yield fewer colors than another legal payment.

## Rituals and additional casting costs

An instant or sorcery can use `ritual` in place of `rules`. Specify one mana color, including `colorless` if appropriate. The pilot keeps a zero-output ritual in hand, even when another ritual can pay for a useful spell. It checks for a legal sacrifice before casting. A countered spell still costs the creature and produces no mana.

The planner reserves a distinct creature for each sacrifice in a sequence and keeps required combo permanents available. With one ordinary creature, Culling the Weak cannot fund Diabolic Intent. Afterlife or a death trigger that creates a creature can supply the second sacrifice. A Treasure alone cannot. The pilot checks the actual battlefield again after the ritual resolves.

```json
{
  "card": "Local Threshold",
  "note": "Add two red mana or six with threshold.",
  "ritual": { "color": "red", "amount": 2, "thresholdAmount": 6 }
}
```

| Example | Fields |
| --- | --- |
| [Cabal Ritual](../DeckFlow.Core/Goldfish/CardRules/cabal-ritual.json) | `amount` is the normal output. Optional `thresholdAmount` replaces it when the graveyard contains at least seven cards on resolution. Both amounts range from 1 to 100. |
| [Songs of the Damned](../DeckFlow.Core/Goldfish/CardRules/songs-of-the-damned.json) | Use `"amount": "creatureCardsInGraveyard"` for one mana per creature card in the graveyard. |
| [Culling the Weak](../DeckFlow.Core/Goldfish/CardRules/culling-the-weak.json) | Add `"additionalCost": "sacrificeCreature"` to require one creature when casting. |
| [Rain of Filth](../DeckFlow.Core/Goldfish/CardRules/rain-of-filth.json) | Use `"untilEndOfTurn": "sacrificeLand"` in place of an amount. Only lands controlled at resolution gain the ability. The pilot offers those lands for one mana each once tapped. A land entering later needs a new grant. The ability lasts through the end step and expires in cleanup before any cleanup priority. |

Disabling a bundled ritual removes its additional cost and its mana output, including any output inferred from its printed text.

## Milling on entry

[Altar of the Brood](../DeckFlow.Core/Goldfish/CardRules/altar-of-the-brood.json) uses `when: "otherPermanentEnters"` with `kind: "millOpponents"`. The entering permanent must be under your control. The source ignores its own entry. Each other permanent, including each token, mills each opponent for one card.

The finite combo planner checks for the bound entry ability. A local rule with another name can qualify. Disabling the rule removes both the entry effect and eligibility for this finish. The planner skips the shortcut when multiple active triggers would change the number of cards milled.

## Damage from counters

[Walking Ballista](../DeckFlow.Core/Goldfish/CardRules/walking-ballista.json) uses `counterDamage`. For an artifact creature with the same entry and damage text, a local file can change how many X symbols and how much mana the abilities require.

```json
{
  "card": "Counter Archer",
  "note": "Spend counters to deal damage.",
  "counterDamage": {
    "manaPerX": 1,
    "addCounterCost": 2,
    "damagePerCounter": 1
  }
}
```

Use one to three X symbols and no other mana in the casting cost. If present, the middle printed ability pays one to 100 generic mana to put a +1/+1 counter on the creature. Omit `addCounterCost` for a creature without that ability. Only the bundled definition supplies the shared entry and damage wording. The parser requires one damage per counter.

Table play chooses a payable X while preserving the selected mana reserve. A free cast gets zero counters from X. The policy spends counters for lethal damage, including in response to pending player hexproof. It also considers threatened creatures before a protection spell resolves. A player already protected from opposing targets cannot be chosen. Finite combo attempts use the actual names of the profiled damage source and token-triggered counter source. The historical report field `WalkingBallistaWins` counts wins from this mechanic.

## Counterspells

Use `counterspell` with the printed `line`, an `action` and, for targeted actions, a `target`. The scripted stack can respond to a counterspell. The default table simulator sees a single pending spell.

| Example | Settings |
| --- | --- |
| [Fierce Guardianship](../DeckFlow.Core/Goldfish/CardRules/fierce-guardianship.json) | Use `target: "noncreature"` and `freeWithCommander: true`. The alternative requires a commander in play. Taxes still apply. |
| [An Offer You Can’t Refuse](../DeckFlow.Core/Goldfish/CardRules/an-offer-you-cant-refuse.json) | Set `controllerTreasures` to the printed number from 1 through 10. The target’s controller creates that many Treasures in one batch. A legal target that cannot be countered still earns the Treasures. A missing target does not. |
| [Dovin’s Veto](../DeckFlow.Core/Goldfish/CardRules/dovins-veto.json) | `action: "counter"`, `target: "noncreature"` and `uncounterable: true`. |
| [Flare of Denial](../DeckFlow.Core/Goldfish/CardRules/flare-of-denial.json) | `target: "any"` and `sacrificeNontokenCreature: "blue"` give an alternative to paying mana. |
| [Swan Song](../DeckFlow.Core/Goldfish/CardRules/swan-song.json) | Set `target: "enchantmentInstantSorcery"`. The `controllerToken` object sets `power`, `toughness`, `color`, `subtypes` and `flying` for the targeted spell’s controller. This effect still happens if a legal target becomes uncounterable. |
| [Reject Imperfection](../DeckFlow.Core/Goldfish/CardRules/reject-imperfection.json) | `proliferateAtMost: 3` checks the targeted spell’s mana value. |
| [Reverse the Polarity](../DeckFlow.Core/Goldfish/CardRules/reverse-the-polarity.json) | `action: "counterOthers"` omits `target` and attempts to counter each other spell still on the stack. Only this mode is supported. |
| [Bilbo’s Gambit](../DeckFlow.Core/Goldfish/CardRules/bilbos-gambit.json) | `action: "returnToHand"` and `target: "any"` work even on uncounterable spells. The bundled `gift` text has `policy: "decline"`. No Treasure or casting restriction applies. |

## Removal effects

Use `targetedSpell` with a single target and the printed text. Local rules use the matching bundled template. Each additional effect depends on the target still being legal at resolution.

| Example | Action and additional effect |
| --- | --- |
| [Chaos Warp](../DeckFlow.Core/Goldfish/CardRules/chaos-warp.json) | `shuffle` a `permanent`. With `revealTopPermanent: true` the owner reveals the top card after shuffling and puts a permanent onto the battlefield. The table simulator assumes the controller owns the permanent. |
| [Rapid Hybridization](../DeckFlow.Core/Goldfish/CardRules/rapid-hybridization.json) | `destroy` a `creature`. Its controller creates the `controllerToken` even if the creature has indestructible. |
| [Serum Snare](../DeckFlow.Core/Goldfish/CardRules/serum-snare.json) | `bounce` a `nonlandPermanent`. `proliferateAtMost: 3` uses its mana value on the battlefield. |
| [Swords to Plowshares](../DeckFlow.Core/Goldfish/CardRules/swords-to-plowshares.json) | `exile` a `creature`. With `controllerGains: "power"` its controller gains life equal to its last power. |

## Phasing and combat responses

A phased-out permanent keeps its identity and counters. It neither leaves the battlefield nor triggers entry abilities when it phases in.

- Slip Out the Back uses `targetedSpell` with `action: "phaseOut"` and `powerCounters: 1`. Check the target before adding the counter and phasing it out.
- U.S.S. Defiant, Mirror Migrant uses `selfEnters`, `kind: "phaseOut"` and `includeSource: true`. The `threatened` policy can choose up to one other creature you control. With no target the ship phases out alone. If the only chosen target becomes illegal the entire effect fails.
- Aetherize and Teferi’s Protection use `when: "resolve"` and `policy: "whenAttacked"`. The attacker return rule can list an `alternateLine` that changes “their owners’ hands” to “their owner’s hand” using straight apostrophes in JSON. Exactly one version must be present on the card. Aetherize returns all creatures still attacking to their owners’ hands. Teferi’s Protection protects its controller, locks that player’s life total, phases out their permanents and exiles itself on resolution. Set `exileSelf` to `false` for a spell that lacks the separate exile instruction. The pilot checks the complete instant text before applying the definition.

## Creatures entering attacking

Attack triggers use the creatures declared as attackers. A creature that enters tapped and attacking joins the same combat against the selected defender without triggering another attack. The stack pilot lets players respond to each trigger before it resolves.

- [Winota, Joiner of Forces](../DeckFlow.Core/Goldfish/CardRules/winota-joiner-of-forces.json) uses `nonSubtypeAttacks` with `lookAtTop`. Each declared non-Human generates one look per source. Choose the eligible Human with the highest power, grant indestructible for the turn and put the remaining cards on the bottom in random order. The subtype and look count come from the action.
- [U.S.S. Stargazer, Here and There](../DeckFlow.Core/Goldfish/CardRules/uss-stargazer-here-and-there.json) uses `selfAttacks` with `createToken`. Declare token characteristics, `to: "tappedAndAttacking"` and `exile: "endOfCombat"`. The delayed exile tracks the specific token.

## Token replacements and choices

Use `kind: "replaceTokens"` with `when: "continuous"`. A lower `order` applies first. Each applicable source modifies a token creation event once.

| Example | Behavior |
| --- | --- |
| [Peregrin Took](../DeckFlow.Core/Goldfish/CardRules/peregrin-took.json) | `scope: "batch"` adds `to: ["food"]` once for the event, including a batch of creature tokens. |
| [Academy Manufactor](../DeckFlow.Core/Goldfish/CardRules/academy-manufactor.json) | `scope: "each"` replaces each token listed in `from` with one of every type listed in `to`. Both lists contain Clue, Food and Treasure. |
| [Bilbo, Fellow Conspirator](../DeckFlow.Core/Goldfish/CardRules/bilbo-fellow-conspirator.json) | `from: ["food"]` and `to: ["food", "treasure"]` add a Treasure for each Food in the event. |

For `chooseResource`, list `choices` in priority order with an unconditional last choice. [The Third Doctor](../DeckFlow.Core/Goldfish/CardRules/the-third-doctor.json) uses `minMana`, `maxLife` and `emptyHand`. A choice creates the indicated `token` and the normal replacements apply.

## Loyalty abilities

The `loyalty` array orders the pilot’s preferred choices. Each entry gives a printed `line`, signed `cost`, and `action`. The engine pays loyalty before opening priority. A legal activation remains on the stack if the source leaves. Use `maxHand` and `keepLoyalty` to limit when the pilot chooses a particular mode. An override must keep every bundled loyalty line or disable the whole card. Saved readings cannot replace a loyalty cost.

- [Ral, Crackling Wit](../DeckFlow.Core/Goldfish/CardRules/ral-crackling-wit.json) prefers `drawAndGrantStorm`. It chooses `drawDiscard` with a small hand and sufficient loyalty, then falls back to `createProwessToken`. Storm counts earlier spells cast by the controller within the simulator’s existing copy limits.
- [Chandra, Torch of Defiance](../DeckFlow.Core/Goldfish/CardRules/chandra-torch-of-defiance.json) supports `grantDamageOnCast` and `addMana`. The policy targets opponents with the damage emblem.
- [Chandra, Chill of Compliance](../DeckFlow.Core/Goldfish/CardRules/chandra-chill-of-compliance.json) supports `grantDrawOnCast` and `surveilToHand`. The latter puts a qualifying card into the graveyard before moving it to hand.

## Loyalty targets and related triggers

Combine a `loyalty` array and an independent `rules` array on the same planeswalker. An activation pays the signed cost once. The source does not need to survive for that activation to resolve. A chosen target must still be legal at resolution.

| Card | Loyalty actions | Trigger |
| --- | --- | --- |
| Jace, Arcane Strategist | `draw` | `secondCardDrawn` adds a counter to a creature you control. |
| The Theorist, Jace Beleren | `createCreatureToken` or `draw` with `teamCounters: "handSize"` | `opponentDrawStep` draws after the opponent’s turn-based draw. |
| Ral, Storm Conduit | `scry` or `copyNextInstantOrSorcery` | `castOrCopyInstantOrSorcery` targets an opponent for damage. The stack pilot keeps the original choices and checks their legality again when the copy resolves. A copy can resolve after the original has been countered. The older simulator resolves copies immediately and does not reproduce every interaction with a target. |
| Tezzeret, Cruel Captain | `searchLibrary` or `untap` | `artifactEnters` adds loyalty for each artifact, including each token in a batch. |

Use `require` to indicate a preference for a mode with a library match, a creature on the battlefield or an instant or sorcery in hand. Tezzeret’s untap uses a union of artifact and creature targets and `counterIf` to test for both types on resolution. His emblem remains outside this model.

## Repeatable untap finishes

Use `untapLoop` to supply a printed ability to the table’s repeatable mana and damage check. Each entry in `abilities` gives a complete printed line, its action and cost. The check needs all three of the following capabilities.

1. A creature untaps a stated number of distinct lands. [Argothian Elder](../DeckFlow.Core/Goldfish/CardRules/argothian-elder.json) requires two. A land such as [Gaea’s Cradle](../DeckFlow.Core/Goldfish/CardRules/gaeas-cradle.json) can supply mana based on the live creature count.
2. An artifact can untap both itself and a creature. [Staff of Domination](../DeckFlow.Core/Goldfish/CardRules/staff-of-domination.json) spends one mana to reset itself and three to untap a creature.
3. A separate creature can tap to deal damage to a legal player target. [Goblin Sharpshooter](../DeckFlow.Core/Goldfish/CardRules/goblin-sharpshooter.json) also uses `skipsUntap` to skip its normal untap.

The lands must produce **more** mana than the cycle spends. The pilot checks the board again after opponents respond. This shortcut does not play each activation separately. `otherLines` preserves printed text without granting those abilities. The Sharpshooter’s death trigger and the remaining Staff modes are outside this check. The bundled `settledLandAbilities` list in [combo-resolution.json](../DeckFlow.Core/Goldfish/CardRules/combo-resolution.json) identifies printed land instructions that cannot interfere with the repeat. The separate `millWithoutManaOrCreatures` condition only exempts a land instruction during the mill check when its activation is unavailable.

## Token mana grants

Use `when: continuous`, `kind: grantTokenMana` and a `color` of `white`, `blue`, `black`, `red`, `green` or `colorless`. The complete printed line must grant the matching tap ability to all tokens you control. For example, Jaheira grants green with `Tokens you control have "{T}: Add {G}."`. The old `tokenGreenMana` form accepts this exact green line without a color field.

A ready token can use one of its available tap abilities. Multiple grants give it more choices. A Treasure tapped this way cannot also pay by tapping and sacrificing itself. Removing the grant ends access to that mana ability.

## Removal and death triggers

Before spending mana on targeted removal, the pilot adds the spell's direct life loss and mandatory fixed losses from opposing death triggers. If destroying a creature would be lethal to the caster, the pilot can choose another target or another spell. A targeted drain counts only if the caster is the sole legal opponent. The check skips exile, bounce, phasing, shuffling and nonlethal damage. When mana itself costs life, payment can still fail after target selection. It makes no prediction about future responses or longer trigger chains.

## Creature subtype sweeps

[Crux of Fate](../DeckFlow.Core/Goldfish/CardRules/crux-of-fate.json) uses `"subtypeSweep": {"effect":"destroy","subtype":"Dragon"}`. The printed spell must offer both the named group and its complement. The table normally requires a two-to-one power advantage. A combo may cast into an empty board and chooses the best net power change that preserves required pieces. Both choose before paying and check the creatures still present on resolution. Copies retain the same choice. Changeling counts as every creature type. Abstract opponents have no typed creatures, so their pressure belongs to the complementary group.

## Variable sweep costs

Use `variableSweep` for a sorcery with an additional cost that sets X. Supply both printed lines, `costLine` and `effectLine`. Set `maxX` to the largest amount the pilot will choose. Each cast has its own X. A copy keeps that value without a second payment. Countering the spell leaves the payment in place.

For automatic casts, compare the creatures each positive X can remove, including marked damage and protection. Try the largest useful size that leaves enough life and cards after mana payments. An abstract opponent has no creature sizes, so only a full sweep clears its pressure. Explicit casts can still choose zero. The forecast covers payment and direct damage. Other triggered losses and responses can change the outcome.

- [Sickening Dreams](../DeckFlow.Core/Goldfish/CardRules/sickening-dreams.json) uses `discardCards` with `damageEachCreatureAndPlayer`. The pilot discards up to three other cards, firing normal discard triggers.
- [Toxic Deluge](../DeckFlow.Core/Goldfish/CardRules/toxic-deluge.json) uses `payLife` with `weakenAllCreatures`. The pilot pays up to four life and keeps at least one. A locked life total prevents positive payments. The reduction lasts until end of turn and can remove an indestructible creature at zero toughness.

## Copies and hand replacement

For a local rule, reuse the complete printed line and single action from the bundled JSON. On a `spellResolution` rule, use `copyNextSpell` to schedule one copy of the next instant or sorcery its controller casts this turn. The pilot retains the original targets. Each delayed ability triggers once. Copying a spell never counts as casting it. Galvanic Iteration can set up another copy by paying its flashback cost from the graveyard. The pilot can prioritize it before an affordable follow-up spell, such as a draw spell.

Use `bottomAndDraw` to put cards from hand on the bottom of the library and draw that many plus one. The current policy selects all lands beyond the first in hand, even if the player can choose any cards. Valakut Awakening uses this on the front face.

## Reanimation and Aura attachments

Use `reanimation` with the complete printed `lines`. Each example targets a `creatureCard` from `anyGraveyard`. The `ownHighestManaValue` policy only selects a creature from the pilot’s own graveyard. Goldfish does not model changes in controller. The target is locked in when announced. A card that leaves and returns to the graveyard is a new object.

- [Reanimate](../DeckFlow.Core/Goldfish/CardRules/reanimate.json) uses `type: "sorcery"`, `when: "resolve"` and `loseLife: "manaValue"`.
- [Animate Dead](../DeckFlow.Core/Goldfish/CardRules/animate-dead.json) uses `type: "aura"` and `when: "selfEnters"`. Its entry trigger returns the creature if the Aura remains in play. `attach`, `reducePower` and `onLeave: "sacrifice"` link the Aura to that creature. The pilot tracks one reanimation Aura per creature.

## Optional hand exchange

For `spellResolution`, use `exchangeHand` with `scope: "eachPlayer"`, `choice: "netGain"` and the printed draw `count` from 1 to 100. A player accepts only with fewer cards in hand than the draw count and enough cards in their library. The casting decision and leftover mana check exclude the spell itself from hand size. Each player chooses before any discards. All accepting players discard before anyone draws. The stack pilot groups triggers from the entire exchange by controller. The legacy queue processes discard listeners before queued draw listeners, so mixed trigger order can differ.

[Snort](../DeckFlow.Core/Goldfish/CardRules/snort.json) adds `damageToAcceptingOpponents` to the exchange. Apply damage after draws to opposing players who accepted. This does not target. The pilot declines when the damage alone would be lethal. Abstract opponents have no hands and decline.

For an exchange or delayed copy spell with printed flashback, add the fixed mana cost as `flashback` on the rule. The pilot can use it from the graveyard in its own main phase. Pay the alternative cost once, then exile the spell when it leaves the stack, including when countered. [Raphael’s Technique](../DeckFlow.Core/Goldfish/CardRules/raphaels-technique.json) offers a seven-card exchange at normal cost. Sneak remains unsupported.

[Will of the Jeskai](../DeckFlow.Core/Goldfish/CardRules/will-of-the-jeskai.json) selects the five-card exchange. Its flashback mode remains unsupported.

## Opponent cast triggers and player hexproof

The restricted stack uses [stack-abilities.json](../DeckFlow.Core/Goldfish/CardRules/stack-abilities.json) to check complete instructions against the bound action and its parameters. The bundled templates define supported wording. Authors can add a card using `opponentCastsSpell` with `drawUnlessPaid` or `drainCaster`. Match the printed scope, amount and optionality. Only the caster gets the payment offer. A tax based on the source’s power uses its current nonnegative power.

The separate lines `You have hexproof.` on a permanent and `You gain hexproof until end of turn.` on a spell grant player hexproof. A spell or copy grants protection on resolution. While the grant is pending, opponents can still target the player. The permanent grant ends when the source leaves. Neither grant prevents untargeted effects.

## Storm copies

Use `storm` with `line: "Storm"` and the complete `effectLine`. [Radstorm](../DeckFlow.Core/Goldfish/CardRules/radstorm.json) uses `effect: "proliferate"`. [Tendrils of Agony](../DeckFlow.Core/Goldfish/CardRules/tendrils-of-agony.json) uses `effect: "targetPlayerLosesLife"` with `count`, `gain` and `chooseNewTargets: true`.

The table counts earlier casts this turn by all players. Copies are never casts. The stack pilot puts the storm trigger above the original and makes each copy a separate spell. Countering the original leaves the trigger and copies intact. Each targeted copy checks its own target at resolution. An illegal target prevents both life changes. Solo games count only the casts they simulate. The legacy queue resolves copies synchronously.

## Modal and overloaded removal

Use a complete `targetedSpell` template for these instants. A renamed printing can share the template. Keep every printed mode in `text` even if the pilot selects only one. A disabled rule or changed wording cannot use the bundled removal behavior.

- [Untimely Malfunction](../DeckFlow.Core/Goldfish/CardRules/untimely-malfunction.json) sets `action: "destroy"`, `target: "artifact"` and `mode` to the entire destruction instruction. Changing a target and preventing blocks remain unread.
- [Cyclonic Rift](../DeckFlow.Core/Goldfish/CardRules/cyclonic-rift.json) uses `action: "bounce"`, `target: "nonlandPermanent"`, `opponentsOnly: true` and the printed `overload` cost. Normal casts require a legal opposing target. Overload returns opposing nonlands without targeting. Casting for free does not grant overload.

## Playing cards from the graveyard

[Tablet of Discovery](../DeckFlow.Core/Goldfish/CardRules/tablet-of-discovery.json) uses `when: "enters"` with the single action `mill`, `count: 1`, `permission: "playThisTurn"`. Its `restrictedMana` offers one red for any purpose or two red for instant and sorcery spells. Both choices require tapping the artifact. A leftover restricted mana keeps its spending restriction. Resolve the mill before granting permission. A spell costs mana and a land uses an available land play. The permission follows that graveyard object until turn end, even if the source leaves. Moving that card away and back invalidates permission. The pilot uses its normal proactive casting choices.

[Lurrus of the Dream-Den](../DeckFlow.Core/Goldfish/CardRules/lurrus-of-the-dream-den.json) uses a creature ability with `when: "yourTurn"`, `kind: "castFromGraveyard"`, `spell: "permanent"`, `maximumManaValue: 2` and `limit: 1`. Each active source grants a single cast on each of its controller’s turns. For a spell with {X}{X}, count the chosen X twice toward the limit before applying cost reductions. Reserve life for modeled entry loss during payment. Successful announcement consumes it even if the spell is countered. This rule does not supply a companion setup or waive mana costs.

## Spacecraft triggers

Use `abilities` for printed Spacecraft instructions. A charge threshold only activates the abilities at or below that threshold.

- Dawnsire, Sunstar Dreadnought uses `teamAttack` to deal damage once per attack. U.S.S. Defiant, Tough Little Ship uses `selfEnters` to destroy an artifact or enchantment. The table policy `largestVulnerableOpponent` chooses a legal opposing permanent if available. Solo play has no opposing battlefield.
- U.S.S. Enterprise-C, Time-Tossed uses `selfEntersOrDies` with `discardHand`. The pilot declines the exchange if it would discard a combo piece.
- U.S.S. Enterprise-E, Sovereign uses `selfEnters` with `destroy` to affect tapped creatures, including the pilot’s creatures.
- U.S.S. Prometheus, Prototype uses `combatDamageToOpponent` to apply matching damage to other opponents.

## Shared combat and timing keywords

[stack-abilities.json](../DeckFlow.Core/Goldfish/CardRules/stack-abilities.json) supplies the printed words for first strike, double strike, infect, flash, station and flying. The restricted scheduler checks the matching ability, timing flag or charge tier. In full table games the stack pilot reads active strike effects even when a line lists multiple keywords. Legacy combat still estimates damage in one step.

The `instantSorceryDiscount` template accepts a positive generic mana amount such as `{2}` in place of `{amount}`. A permanent reduces the generic cost of its controller’s instant and sorcery spells only while the ability is active. Matching text needs no new card file.

## Additional costs and split spells

Use `spellMode` with both printed lines and a matching supported template. [Diabolic Intent](../DeckFlow.Core/Goldfish/CardRules/diabolic-intent.json) uses `searchToHand` with `sacrificeCreature`. The pilot chooses a creature with the lowest mana value and sacrifices it while casting, even when casting for free. A copy searches without paying again. [Beseech the Mirror](../DeckFlow.Core/Goldfish/CardRules/beseech-the-mirror.json) declines bargain and puts the selected card in hand.

[March of Wretched Sorrow](../DeckFlow.Core/Goldfish/CardRules/march-of-wretched-sorrow.json) uses `damageAndGainLife` with an opposing creature or planeswalker as the target. It declines the optional exile cost and selects X = 2 when paying mana or 0 when cast without paying. The pilot prefers a lethal target but may deal nonlethal damage to gain life. [Revival // Revenge](../DeckFlow.Core/Goldfish/CardRules/revival-revenge.json) uses `doubleAndHalveLife` for the second half only. It targets the legal opponent with the most life at announcement. Copies retain the chosen mode, X and target.

## Token and first-main rewards

[Belladonna Took](../DeckFlow.Core/Goldfish/CardRules/belladonna-took.json) uses `resolutionSequence` on `anyTokenMade`. Each permanent counts its own resolutions each turn. Its first three give life, draw a card and put counters on the team, in that order. [Mister Fantastic](../DeckFlow.Core/Goldfish/CardRules/mister-fantastic-reed-richards.json) uses `tokenBatchEntered` with an optional draw once for the whole batch.

[Black Market Connections](../DeckFlow.Core/Goldfish/CardRules/black-market-connections.json) uses `chooseLifeModes` at `firstMain`. The pilot chooses Treasure even at one life. It reserves the mandatory loss across all such sources before adding draws that leave more than one life. It omits the Shapeshifter. [Blind Obedience](../DeckFlow.Core/Goldfish/CardRules/blind-obedience.json) makes opposing artifacts and creatures enter tapped, including tokens. Its separate `payForDrain` trigger offers the hybrid payment on resolution.

## Historic plays, library choices and token effects

| Example | Rule and pilot choice |
| --- | --- |
| [The Fourth Doctor](../DeckFlow.Core/Goldfish/CardRules/the-fourth-doctor.json) | `historicFromTop` permits one historic play from the top each turn and queues a Food trigger for using that permission. Countering the spell leaves the trigger intact. |
| [Teshar](../DeckFlow.Core/Goldfish/CardRules/teshar-ancestors-apostle.json) | `historicCast` targets a creature card of mana value three or less in the graveyard. Prefer a combo piece, then mana value. |
| [Finale of Devastation](../DeckFlow.Core/Goldfish/CardRules/finale-of-devastation.json) and [Nature's Rhythm](../DeckFlow.Core/Goldfish/CardRules/natures-rhythm.json) | `searchToBattlefield` announces X using spare mana, up to 100. Only Finale includes the graveyard and grants +X/+X and haste at X of ten or more. Harmonize remains unsupported. |
| [Sensei's Divining Top](../DeckFlow.Core/Goldfish/CardRules/senseis-divining-top.json) | The pilot pays one once per turn to rank all three cards, preserving their order on ties. The pilot uses the tap ability to draw a combo piece and put Top on the library. |
| [Sylvan Library](../DeckFlow.Core/Goldfish/CardRules/sylvan-library.json) | `drawThenPayOrTop` chooses the two lowest-ranked cards drawn this turn that are still in hand. It pays to keep the better of the two first, with an eight-life reserve. It declines the optional draw if it cannot afford to keep at least one of those two. The forecast includes known draw-trigger losses even for cards that go back on top. |
| [Seven of Nine](../DeckFlow.Core/Goldfish/CardRules/seven-of-nine-unassimilated.json) and [Jadzia Dax](../DeckFlow.Core/Goldfish/CardRules/jadzia-dax-living-legacy.json) | `firstMain` supports drawing then conditionally discarding, or adding a counter then getting mana for all counters. Their activated abilities remain unsupported. |
| [Spot](../DeckFlow.Core/Goldfish/CardRules/spot-felis-catus.json) and [Oko](../DeckFlow.Core/Goldfish/CardRules/oko-thief-of-crowns.json) | Spot makes Food on its own entry or another nontoken legendary entry. Oko makes Food with +2. Other activated abilities remain unsupported. |
| [City of Death](../DeckFlow.Core/Goldfish/CardRules/city-of-death.json) | The first chapter creates Treasure. Later chapters copy a scaling creature token or an artifact resource token. |
| [Cyberdrive Awakener](../DeckFlow.Core/Goldfish/CardRules/cyberdrive-awakener.json) | Other artifact creatures gain flying. Entry makes noncreature artifacts 4/4 creatures until end of turn. |

## Artifact combat and casting permissions

- [Antagonist Incorporator](../DeckFlow.Core/Goldfish/CardRules/antagonist-incorporator.json) uses `artifactCreatureCombatDamage` with `createArtifactCreature`. Each artifact creature that hits a player offers a separate one-mana payment for a Borg.
- [Jefferies Tube](../DeckFlow.Core/Goldfish/CardRules/jefferies-tube.json) pays three mana and taps to give a controlled creature `cantBeBlocked` before combat. The target must still be legal on resolution.
- [Federation Resupply](../DeckFlow.Core/Goldfish/CardRules/federation-resupply.json) uses `beamMeUp` to cast from the graveyard for an alternate cost that includes returning a creature. Exile the card when it leaves the stack.
- [Zefram Cochrane](../DeckFlow.Core/Goldfish/CardRules/zefram-cochrane-warp-pioneer.json) uses `castFromTop` with an artifact filter. The top card must be a castable artifact spell. The permission is limited to once on each of your turns.

## Transforming after a mana payment

[The Emperor of Palamecia](../DeckFlow.Core/Goldfish/CardRules/the-emperor-of-palamecia.json) uses `counterTransform`. Its tap ability makes blue or red mana restricted to casting noncreature spells. The trigger checks the mana actually spent to cast a noncreature spell, including taxes. Spending at least four grants a counter. At three or more +1/+1 counters the same permanent transforms. The back face counts noncreature, nonland cards in the graveyard when its attack trigger resolves and deals that much damage to each opponent.

Use `back.colors` and one printed `back.ability` with `requires: "creature"` and `when: "selfAttack"`. Set `kind` to `draw` with a `count` from 1 to 10, or to `damageEachOpponent` with `amount: "noncreatureNonlandCardsInGraveyard"`. Include the complete printed line and any `abilityWord`. Existing local rules with a flat attack description still load.

## Class levels and counters

- [Wizard Class](../DeckFlow.Core/Goldfish/CardRules/wizard-class.json) combines `noMaximumHandSize` with paid `gainLevel` activations. Reaching level two triggers the draw. At level three, each draw can put a +1/+1 counter on a creature you control.
- [Proft’s Eidetic Memory](../DeckFlow.Core/Goldfish/CardRules/profts-eidetic-memory.json) uses the same hand-size permission. At combat start, `extraDrawCounters` counts cards drawn beyond the first this turn.
- [The Ozolith](../DeckFlow.Core/Goldfish/CardRules/the-ozolith.json) uses `storeCounters` when a creature leaves and `moveCounters` at combat start. [Ichormoon Gauntlet](../DeckFlow.Core/Goldfish/CardRules/ichormoon-gauntlet.json) uses `addExistingCounter` on a controlled permanent. Both support only tracked counters. The granted planeswalker abilities remain unsupported.
- [Dreamtide Whale](../DeckFlow.Core/Goldfish/CardRules/dreamtide-whale.json) pairs `vanishing` with `playerSecondSpell`. Each player counts their own casts. Removing the last time counter triggers a separate sacrifice.
- [Harmonic Prodigy](../DeckFlow.Core/Goldfish/CardRules/harmonic-prodigy.json) and [Veyran](../DeckFlow.Core/Goldfish/CardRules/veyran-voice-of-duality.json) use `additionalTrigger`. A source matching both of the Prodigy’s type conditions receives one extra trigger. Veyran can repeat its own magecraft trigger.

## Transforming and copying spells

For a legendary creature returning as a planeswalker, set `coinTransform.when` to `castSpell`, `castNoncreature` or `castInstantOrSorcery`, and `turn` to `own` or `any`. Exactly one of `win` and `lose` must specify `{ "kind": "returnTransformed", "optional": true }`. The pilot takes the option when legal. The other outcome uses `damageSelf` or `gainLife` with a `count`. Set `entryBonus.per` to `spell`, `noncreature` or `instantOrSorcery` and give the loyalty `count` per matching cast this turn. The printed trigger and entry lines must match. The older `lossDamage` form remains available for local overrides.

- [Ral](../DeckFlow.Core/Goldfish/CardRules/ral-monsoon-mage.json) uses `coinTransform` on instant or sorcery casts during your turn. Losing the flip deals one damage to you. Winning can exile Ral and return him as a new planeswalker with extra loyalty for those casts. The pilot supports the +1 discount and assigns the −2 damage to one opponent. The −8 remains unsupported.
- [Casal](../DeckFlow.Core/Goldfish/CardRules/casal-lurkwood-pathfinder.json) uses `attackTransform`. The front face finds a Forest on entry. Paying {1}{G} on attack changes the same permanent. The back face grants other legendary creatures +2/+2 and trample for the turn and transforms back on upkeep.

For an `attackTransform` rule, provide both faces and their printed stats. Use `onAttack` with `cost`, `optional: true` and `action: "transform"`. The pilot pays on resolution when it can. Add `onTransform` for a temporary bonus. Set `recipients` to `otherCreatures` or `otherLegendaryCreatures`. Use `bonus` for equal power and toughness increases and `grant` for a list of keywords drawn from `trample`, `doubleStrike`, `haste`, `hexproof` and `indestructible`. Set `until` to `endOfTurn`. Add `onUpkeep: { "action": "transform" }` only if the back face transforms back at upkeep. The previous flat form still loads.

- [Stella Lee](../DeckFlow.Core/Goldfish/CardRules/stella-lee-wild-card.json) uses `playExiledTop` on your second spell each turn. After three casts, `copyControlledSpell` can copy a controlled instant or sorcery on the stack.
- [Vivi](../DeckFlow.Core/Goldfish/CardRules/vivi-ornitier.json) uses `powerMana` once on your turn. A noncreature cast adds a +1/+1 counter and deals one damage to each opponent.

## Temporary death triggers

[Malakir Rebirth](../DeckFlow.Core/Goldfish/CardRules/malakir-rebirth-malakir-mire.json) uses `grantDeathReturn`. The pilot targets a creature it controls. The spell costs two life on resolution only if the announced target remains legal. For the rest of the turn, death can return that card tapped. The trigger checks the same graveyard object, so leaving and reentering the graveyard breaks the link. Automatic responses protect a noncommander combo creature from targeted destruction or lethal damage. The land face remains playable.

## Responses that affect players

Use `spellResponse` to configure these effects. The choice of target or gift belongs to the cast. The effect waits for resolution.

- [Chain of Smog](../DeckFlow.Core/Goldfish/CardRules/chain-of-smog.json) can target the caster to put permanents in the graveyard for descend. Otherwise the pilot prefers a legal opponent with the largest hand. The affected player declines the optional copy.
- [Dawn’s Truce](../DeckFlow.Core/Goldfish/CardRules/dawns-truce.json) grants hexproof to the caster and their permanents. With a promised gift the opponent draws first and those permanents also gain indestructible. Walking Ballista can activate above the spell while it is pending.
- [Silence](../DeckFlow.Core/Goldfish/CardRules/silence.json) prevents further opposing casts this turn. Activated abilities remain available and spells already on the stack still resolve.

## Life payments and optional costs

For a printed draw activation, use `activation.action: "draw"` or an ability with `when: "activation"` and `kind: "draw"`. Match the printed cost with `tap` and optional generic `mana`, or `removeCreatureCounters`. Set `count` to 1, 2 or 3. Optional `lifeLoss` applies once to the whole draw. Include `win: "emptyLibrary"` only when the printed ability has that condition. Existing local `drawAndCheckLibrary` definitions remain supported. The simulator still requires payment on each activation, including another tap after untapping.

- [K’rrik](../DeckFlow.Core/Goldfish/CardRules/krrik-son-of-yawgmoth.json) uses `lifeForMana` to pay two life for a black symbol. Hybrid symbols and K’rrik’s growth trigger remain unsupported.
- [Starscape Cleric](../DeckFlow.Core/Goldfish/CardRules/starscape-cleric.json) commits `offspring` as an additional casting cost. Its entry trigger makes a 1/1 token copy only if the cost was paid.
- [Doctor Doom](../DeckFlow.Core/Goldfish/CardRules/doctor-doom-unrivaled.json) uses an activated `draw` with `lifeLoss` and `win: "emptyLibrary"`. The draw, life loss and win check resolve together before state-based losses. If the draw empties the library, this can win even at zero life.
- [The Mind Stone](../DeckFlow.Core/Goldfish/CardRules/the-mind-stone.json) and [The Soul Stone](../DeckFlow.Core/Goldfish/CardRules/the-soul-stone.json) use `harness`. Pay the printed mana and tap the artifact. The Soul Stone also requires exiling a creature. The harnessed abilities blink a permanent at end step or return a creature from the graveyard on upkeep.

## Targeted stack spells

Use `targetedSpell` for a matching printed instant or sorcery in the scripted stack pilot. A bundled template sets `share: true`. Local rules omit `share` and use a matching template. The full `text` includes any draw instruction on its own line. The pilot locks the chosen targets before payment and rechecks all of them before moving any object.

| Printed spell | Contract |
| --- | --- |
| [Unsummon](../DeckFlow.Core/Goldfish/CardRules/unsummon.json) | Set `action: "bounce"`, `target: "creature"`, `count: 1` and `responseColor: "blue"`. A paid response requires a single mana symbol of that color. |
| [Cloudshift](../DeckFlow.Core/Goldfish/CardRules/cloudshift.json) | Set `action: "blink"`, `target: "yourCreature"`, `count: 1` and `responseColor: "white"`. A returning card is a new object. Tokens stay gone. |
| [Repulse](../DeckFlow.Core/Goldfish/CardRules/repulse.json) | Set `draw: 1` on a single-creature bounce. Draw only if the target is still legal. |
| [Undo](../DeckFlow.Core/Goldfish/CardRules/undo.json) and [Into the Void](../DeckFlow.Core/Goldfish/CardRules/into-the-void.json) | Set `count: 2` for two distinct creatures. With `upTo: true`, the pilot may also choose one or none. |
| [River’s Rebuke](../DeckFlow.Core/Goldfish/CardRules/rivers-rebuke.json) | Set `action: "returnNonlands"`, `target: "player"` and `count: 1`. Check the player’s protection, even when every permanent is otherwise legal. |

## Casting restrictions

Before committing mana, discards or a combo attempt, the table checks the planned casts in order. Count earlier spells in the plan by category and account for restrictions entering or leaving during the sequence. When a restriction blocks the first ritual plan, the pilot tries up to eight other opening rituals and retains hand order for the rest. If a combo piece would restrict later spells, the pilot tries other legal orders for the pending pieces and checks entry charge again. Rituals cannot sacrifice a required onboard piece to enable that sequence. Each actual cast still checks current restrictions.

The table checks each live permanent’s `castingRestriction` when a player tries to cast a spell, including a free cast. A bundled definition sets `share: true` to apply the same rule to matching printed lines on other cards. A local definition omits `share` and must match an existing template’s line and behavior. Disabling a card locally leaves the shared template available to other cards.

| Rule | Printed examples | Fields |
| --- | --- | --- |
| Limit spells per turn | [Eidolon of Rhetoric](../DeckFlow.Core/Goldfish/CardRules/eidolon-of-rhetoric.json), Deafening Silence, Ethersworn Canonist | Use `players: "each"`, `limitPerTurn: 1` and `spell` set to `any`, `noncreature` or `nonartifact` respectively. |
| Limit cast origins | [Drannith Magistrate](../DeckFlow.Core/Goldfish/CardRules/drannith-magistrate.json) | Use `players: "opponents"` and `onlyFrom: "hand"`. |
| Restrict opposing spells on your turn | Voice of Victory and [Grand Abolisher](../DeckFlow.Core/Goldfish/CardRules/grand-abolisher.json) | Use `players: "opponents"` and `during: "yourTurn"`. Grand Abolisher’s `activationTypes` records its additional restriction. The simulator only enforces the spell restriction and marks the line partly read. |

## Opponent casts and native abilities

[The Cabbage Merchant](../DeckFlow.Core/Goldfish/CardRules/the-cabbage-merchant.json) uses `opponentCastsSpell` with scope `noncreature` and a single `createToken` action. In the stack pilot, the Food trigger goes above the spell. Players can respond before the Food exists. The legacy scheduler checks listeners before casting flash responses, so a Merchant entering in response sees only later spells. It charges the shared trigger budget and skips the reaction when that budget is exhausted. A local file containing `{"card":"The Cabbage Merchant","enabled":false}` disables all three abilities.

- Use `creatureDealsCombatDamageToYou` with `{"action":"sacrificeToken","token":"food"}` to sacrifice one token per creature that deals combat damage to the controller. The trigger chooses a resource on resolution, including tapped tokens. The other supported token types are `clue`, `blood` and `treasure`.
- Use `manaAbility` with `{"action":"tapWithCreatureForMana"}` to tap the source and an untapped creature for one mana of any color. [Springleaf Drum](../DeckFlow.Core/Goldfish/CardRules/springleaf-drum.json) can use a creature that just entered. The pilot pairs the source with an otherwise idle creature, keeping it out of convoke and other mana payments. During a ritual forecast it tracks both taps before planning the follow-up spell.
- Use `manaAbility` with `{"action":"tapArtifactsForMana","subtype":"food","count":2}` to tap two untapped Foods for one mana of any color. The source can be tapped. This activation bypasses the stack and can use tokens or printed artifact subtypes. The other supported subtypes are `clue` and `blood`. Enter a cost from 1 to 100. A payment cannot also spend those artifacts through another mana ability.

The five Medallions use the shipped `spellsCostLess` effect. Set `spells` to `white`, `blue`, `black`, `red` or `green` to match the spell’s color. Each matching permanent reduces only the generic part of the cost. See [Sapphire Medallion](../DeckFlow.Core/Goldfish/CardRules/sapphire-medallion.json).

Remove the old C# handler when migrating a line. Check the bundled rule, an override and a disabled rule. No card currently reserves individual lines for native execution. The empty reservation file remains as a migration check until the remaining whole-card handlers are retired.

The prefix file ships with Core and contributes to the rules hash. It stays in effect for every local selection. Only a build can change these reservations. Adding a rule for an unclaimed card still works through the local folder alone.

## Opponent payments

Use `opponentCastsSpell` to let an opposing caster pay generic mana to prevent a single draw. This event runs only in table games. Solo rivals have no modeled mana pool. The simulator reports matched rules of this kind as `table only`.

[Rhystic Study](../DeckFlow.Core/Goldfish/CardRules/rhystic-study.json) listens for every opposing spell. Here is its rule inside the card’s `rules` array.

```json
{
  "line": "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.",
  "when": "opponentCastsSpell",
  "scope": "any",
  "do": [{ "action": "drawUnlessPaid", "cost": 1, "choice": "accept" }]
}
```

[Esper Sentinel](../DeckFlow.Core/Goldfish/CardRules/esper-sentinel.json) uses `firstNoncreatureEachTurn`, `"cost": "sourcePower"` and `"choice": "required"`. Only creatures can use this cost. The pilot reads the creature’s power when the opponent casts the spell. Zero or negative power makes payment free. Each opponent gets a separate first spell each turn. A countered spell still counts, even if the listener enters later.

The caster pays when possible while protecting held answers or resources committed to pending combo spells. Payment happens before the spell resolves, so Treasure created by that spell cannot pay. Each copy can trigger separately. For a given controller the pilot handles `any` before `firstNoncreatureEachTurn`, then uses battlefield order within each group. Use `required` for a mandatory draw. For optional draws, `accept` draws when unpaid and `decline` skips both the offer and the draw. These choices stay fixed during a run.

## Operation reference

Each rule contains a printed `line`, a `when` event and an ordered `do` array. The event determines which operations are legal.

| Event | Action | Parameters |
|---|---|---|
| `enters` | `createToken` | One action. Set `token` to `construct` or `gnomeSoldier`. |
| `enters` | `searchLibrary` | `find` filter and `to` of `hand` or `battlefieldTapped`. The battlefield destination requires a land filter. |
| `enters` | `mill` | [Mill a card and play it this turn](#playing-cards-from-the-graveyard). |
| `enters` | `lookAtTop` | `count` from 1 to 100, `find`, `pick: "first"`, `take: 1`, `rest: "bottomRandom"`. |
| `spellResolution` | `lookAtTop` | As for `enters`. You can also use `find: "any"` or keep the remaining cards in order with `rest: "bottom"`. To exile a card to play this turn, set `exileToPlay: 1` with both of those settings and `count` of at least 3. The pilot takes a card for hand and reserves one for the bottom before exiling. |
| `spellResolution` | `protectPermanents` | Use the exact instant wording in [Heroic Intervention](../DeckFlow.Core/Goldfish/CardRules/heroic-intervention.json). This action must stand alone with `grants: ["hexproof", "indestructible"]` and `duration: "untilEndOfTurn"`. Both abilities apply to permanents controlled at resolution. Later arrivals gain neither. |
| `spellResolution` | `exchangeHand` | Use one [optional hand exchange](#optional-hand-exchange) with the printed count. |
| `spellResolution` | `copyNextSpell` | Use the [delayed copy](#copies-and-hand-replacement) instruction as the only action. |
| `spellResolution` | `bottomAndDraw` | Use the [hand replacement](#copies-and-hand-replacement) instruction as the only action. |
| `spellResolution` | `proliferate` | Proliferate once at this point in the sequence. To replace an existing generic proliferate effect on a partially read selection spell, use exactly `lookAtTop` then `proliferate` on the matching printed line. See [Experimental Augury](../DeckFlow.Core/Goldfish/CardRules/experimental-augury.json). |
| `castSpell` | `addSourceCounters` | Require `spell`. Choose `counter` of `power` (+1/+1 on a creature), `charge` (artifact) or `loyalty` (planeswalker), with `count` from 1 to 100. |
| `castSpell` | `draw` | Require `spell`. Supply `count` from 1 to 100 and `choice` of `required`, `accept` or `decline`. |
| `castSpell` | `addPowerCounters` | Put `spell` on the rule. Supply `count` from 1 to 100 and `target: "strongestOwnCreature"` on the action. |
| `enters` | `draw` or `gainLife` | Supply `count` from 1 to 100 and `choice` of `required`, `accept` or `decline`. |
| `otherCreatureEnters` | `draw` or `gainLife` | Set `controller` on the rule. Supply exactly one action with `count` from 1 to 100 and `choice` of `required`, `accept` or `decline`. |
| `opponentSearchesLibrary` | `addSourceCounters` | Creature source only. Set `counter` to `power` and `count` from 1 to 100. Put this before any final draw. |
| `opponentSearchesLibrary` or `opponentDrawsSecondCard` | `gainLife`, `createToken` or `draw` | Each action needs `count` from 1 to 100. For tokens set `token` to `treasure` or `food`. Otherwise set `choice` to `required`, `accept` or `decline`. Draw must be last. |
| `opponentCastsSpell` | `drawUnlessPaid` | Set `scope` to `any`, `noncreature` or `firstNoncreatureEachTurn`. Supply one action with `cost` of 1 through 100 or `"sourcePower"` and `choice` of `required`, `accept` or `decline`. |
| `castOrCopyInstantOrSorcery` or `opponentCastsSpell` | `draw` or `gainLife` | One action. Supply `count` from 1 to 100 and `choice` of `required`, `accept` or `decline`. |
| `castOrCopyInstantOrSorcery` or `opponentCastsSpell` | `createToken` | One action. Set `token` to `treasure` or `food` and `count` from 1 to 100. |
| `opponentCastsSpell` | `drainCaster` | Supply `count` from 1 to 100. The caster loses that much life and the controller gains that much. |
| `opponentCastsSpell` | `recruit` | No additional fields. |
| `creatureDealsCombatDamageToYou` | `sacrificeToken` | One action. Set `token` to `food`, `clue`, `blood` or `treasure`. |
| `manaAbility` | `tapWithCreatureForMana` | Tap the source and one untapped creature. No additional fields. |
| `manaAbility` | `tapArtifactsForMana` | One action. Set `subtype` to `food`, `clue` or `blood` and `count` to the number of artifacts tapped for one mana of any color. |
| `continuous` | `addPowerPerArtifact` | Supply `count` from 1 to 100. The source gains that much power per artifact you control while it is a creature. |
| `continuous` | `grantIndestructible` | `to` is a filter object selecting protected permanents you control. Use `excludeSource: true` for “other”. |

### Card filters

Filters combine supplied conditions. `types` supports artifact, creature, instant, land, sorcery and spacecraft. `supertypes` supports basic and legendary. `subtypes` accepts individual printed subtype words such as `goblin` or `assembly-worker`, matched without regard to case. Rule details flag local search and look subtypes absent from the starting library. For `battlefieldTapped`, include the land type or a known land subtype (Plains, Island, Swamp, Mountain, Forest or Planet) in every alternative. Use `anyOf` with an array of filters for alternatives. Only permanent recipients accept `tapped` and `excludeSource`. See [Genesis Device](../DeckFlow.Core/Goldfish/CardRules/genesis-device.json) for a basic land **or** a Planet.

For example, [Darksteel Forge](examples/goldfish/darksteel-forge.json) protects all your artifacts, including itself. Copy just that JSON file into your local rules folder. Its action uses a filter for `to`, while a library search uses a destination string.

```json
{ "action": "grantIndestructible", "to": { "types": ["artifact"] } }
```

Entry actions run when the permanent enters, including attacking creature copies and permanents put onto the battlefield without casting. The simulator checks Station charge at entry and runs the actions in order before later spell resolution effects. Gandalf the White repeats each eligible entry trigger for a legendary nonland or artifact. For example, The Seriema searches twice when its controller has Gandalf. A triggered draw also repeats. Counters a permanent enters with apply once because they modify how it enters.

The catalog supports the specific activations described in this guide. It does not support arbitrary activated abilities, back-face bindings or the separate agent simulator. A new type of action needs a shared engine change. The loader validates structure and ownership. Authors still need a positive and a negative case to check the meaning of a valid rule.

## Compare results

Inspect `cardRulesHash`, `cardRulesDetails` and `readingsHash` in command data alongside the seed, decks, build and knowledge snapshot. Keep a copy of the exact files for replay. A rule-set hash alone cannot establish which Oracle lines matched. Confirm the intended line and search result before interpreting win-rate changes.
