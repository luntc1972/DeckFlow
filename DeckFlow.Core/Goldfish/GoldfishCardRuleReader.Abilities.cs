using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility PrintedAbility(JsonElement item, string at, string card, bool local)
    {
        string line = Text(item, "line", at);
        if (line.Contains('\n') || line.Contains('\r') || line != line.Trim() || GoldfishCardProfiler.RuleLine(line).Length == 0)
        {
            Error(at + ".line", "expected one nonempty, trimmed Oracle line");
        }

        CardType required = Text(item, "requires", at, "artifact", "creature", "artifactCreature", "artifactEquipment", "enchantment", "enchantmentCreature", "spacecraft", "instant", "sorcery") switch
        {
            "enchantmentCreature" => CardType.Enchantment | CardType.Creature,
            "instant" => CardType.Instant,
            "sorcery" => CardType.Sorcery,
            "spacecraft" => CardType.Artifact | CardType.Spacecraft,
            "enchantment" => CardType.Enchantment,
            "artifactEquipment" => CardType.Artifact | CardType.Equipment,
            "artifact" => CardType.Artifact,
            "creature" => CardType.Creature,
            _ => CardType.Artifact | CardType.Creature,
        };
        string when = Text(item, "when", at);
        string kind = Text(item, "kind", at);
        if (kind is "castFromTop" or "createArtifactCreature" or "beamMeUp"
            || (when == "activate" && kind == "cantBeBlocked"))
        {
            return PrintedPermission(item, at, line, required, when, kind);
        }
        if (kind == "drawAndCheckLibrary" || (when == "activation" && kind == "draw" && !Has(item, "sacrificeFood")))
        {
            bool legacy = kind == "drawAndCheckLibrary";
            if (when != "activation" || required is CardType.Instant or CardType.Sorcery || (legacy && required != CardType.Creature))
            {
                Error(at, "expected an activated draw on a permanent");
            }
            return PrintedActivation(item, card, at, required, legacy);
        }
        if (kind is "harness" or "returnToBattlefield" or "blink")
        {
            return ReadHarnessAbility(item, at, card, line, required, when, kind);
        }
        if (kind is "resolutionSequence" or "payForDrain" or "enterTapped" or "chooseLifeModes"
            || (when == "tokenBatchEntered" && kind == "draw"))
        {
            if (required is not (CardType.Creature or CardType.Enchantment or CardType.Artifact))
            {
                Error(at + ".requires", "expected a permanent source");
            }
            return RewardAbility(item, at, line, required, when, kind);
        }
        if (when is "selfOrOtherNontokenLegendaryEnters" or "firstMain" or "historicCast"
            || kind is "grantFlying" or "animate")
        {
            return PermanentAbility(item, at, card, line, required, when, kind);
        }
        if (required == CardType.Sorcery || kind is "drawThenPayOrTop" or "drawThenTop" or "reorderLibrary")
        {
            return LibraryAbility(item, at, line, required, when, kind);
        }
        if (kind is "noMaximumHandSize" or "gainLevel" or "extraDrawCounters" or "storeCounters" or "moveCounters"
            || when == "classLevel" || (when == "cardDrawn" && kind == "targetCreatureCounter"))
        {
            return HandAbility(item, at, card, line, required, when, kind);
        }
        if (kind is "additionalTrigger" or "addExistingCounter" or "vanishing" or "prowess"
            || (kind == "pumpSource" && when == "castOrCopyInstantOrSorcery")
            || (kind == "proliferate" && when == "playerSecondSpell"))
        {
            return MagecraftAbility(item, at, card, line, required, when, kind);
        }
        if (kind is "replaceTokens" or "addFoodToTokenCreation" or "chooseResource" or "chooseClueFoodTreasure" or "noncreatureTokenPump")
        {
            return ResourceAbility(item, at, card, line, required, when, kind, local);
        }
        if (when == "cast" && kind == "offspring")
        {
            Fields(item, at, "line", "requires", "when", "kind", "cost");
            string mana = Text(item, "cost", at);
            var cost = GoldfishCostParser.Parse(mana);
            if (!required.HasFlag(CardType.Creature) || line != $"Offspring {mana}" || !cost.IsPayable
                || !Regex.IsMatch(mana, @"\A(?:\{[1-9][0-9]?\})?(?:\{[WUBRGC]\}){0,10}\z"))
            {
                Error(at + ".line", "expected offspring with a matching additional mana cost on a creature");
            }
            return new(line, required, new Effect(EffectKind.Offspring, Trigger.Resolution, 1) { OffspringCost = cost });
        }
        if (when == "continuous" && kind == "lifeForMana")
        {
            Fields(item, at, "line", "requires", "when", "kind", "color", "life");
            var color = TypedChoice<ManaColor>(item, "color", at,
                [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green]);
            int life = Count(item, "life", at, 100);
            if (required == CardType.Instant || line != $"For each {ManaPip(color)} in a cost, you may pay {life} life rather than pay that mana.")
            {
                Error(at + ".line", "expected the exact printed mana symbol and life payment on a permanent");
            }
            return new(line, required, new Effect(EffectKind.LifeForMana, Trigger.Continuous, life)
            {
                LifePaymentColor = color,
            });
        }
        if (required == CardType.Instant)
        {
            Text(item, "policy", at, "whenAttacked");
            if (when == "resolve" && kind == "returnToHand")
            {
                Fields(item, at, "line", "alternateLine", "requires", "when", "policy", "kind", "objects");
                Text(item, "objects", at, "attackingCreatures");
                string? alternate = null;
                if (Has(item, "alternateLine"))
                {
                    const string Owners = " to their owners' hands.";
                    if (!line.EndsWith(Owners, StringComparison.Ordinal))
                    {
                        Error(at + ".line", "expected the plural owner wording for a return with alternateLine");
                    }
                    else
                    {
                        alternate = Text(item, "alternateLine", at, line[..^Owners.Length] + " to their owner's hand.");
                    }
                }
                return new(line, required, new Effect(EffectKind.ReturnAttackers, Trigger.Resolution, 1))
                {
                    AlternateLine = alternate,
                };
            }
            Fields(item, at, "line", "requires", "when", "policy", "kind", "objects", "protection", "lockLife", "until", "exileSelf");
            Text(item, "objects", at, "yourPermanents");
            Text(item, "protection", at, "everything");
            Text(item, "until", at, "yourNextTurn");
            bool? exileSelf = Flag(item, "exileSelf", at);
            if (when != "resolve" || kind != "phaseOut" || Flag(item, "lockLife", at) != true || exileSelf is null)
            {
                Error(at, "expected protection, life lock, phasing and an explicit exileSelf choice");
            }
            return new(line, required, new Effect(EffectKind.ProtectUntilUntap, Trigger.Resolution, 1)
            {
                ExileLine = exileSelf == true ? $"Exile {card}." : null,
            });
        }
        if (when == "continuous" && kind == "historicFromTop")
        {
            Fields(item, at, "line", "requires", "when", "kind", "token", "count");
            var token = TypedChoice(item, "token", at, Enum.GetValues<GoldfishTokenType>());
            int count = Count(item, "count", at, 10);
            const string permission = "Once each turn, you may play a historic land or cast a historic spell from the top of your library. When you do, create ";
            int label = line.IndexOf(" — ", StringComparison.Ordinal);
            string text = label > 0 ? line[(label + 3)..] : line;
            if (text != permission + CountedPhrase(count, token + " token") + ".")
            {
                Error(at + ".line", "expected the historic play permission and matching token reward");
            }
            return new(line, required, new Effect(EffectKind.HistoricFromTop, Trigger.Continuous, count) { TokenType = token });
        }
        if (when is "endStep" or "eachEndStep" && kind == "damageEachOpponent")
        {
            return EndStepDamage(item, at, card, line, required, when == "eachEndStep");
        }
        if (when is "endStep" or "eachEndStep" && kind == "perOpponent")
        {
            return OpponentRewards(item, at, line, required, when == "eachEndStep");
        }
        if (when == "yourTurn" && kind == "castFromGraveyard" && Has(item, "maximumManaValue"))
        {
            Fields(item, at, "line", "requires", "when", "kind", "spell", "maximumManaValue", "limit");
            Text(item, "spell", at, "permanent");
            int maximum = Count(item, "maximumManaValue", at, 100);
            Count(item, "limit", at, 1);
            if (required != CardType.Creature || line != $"Once during each of your turns, you may cast a permanent spell with mana value {maximum} or less from your graveyard.")
            {
                Error(at + ".line", "expected a creature granting the matching once-per-turn permanent casting permission");
            }
            return new(line, required, new Effect(EffectKind.CastFromGraveyard, Trigger.Continuous, 1)
            {
                GraveyardMaximumManaValue = maximum,
            });
        }
        if ((required & CardType.Spacecraft) != 0 || kind is "manaEqualToCharge" or "castFromGraveyard" or "hexproofDuringYourTurn")
        {
            return SpacecraftAbility(item, at, card, line, required, when, kind);
        }
        if ((required & CardType.Equipment) != 0 || kind is "equippedHaste" or "equip"
            or "equippedCounterBonus" or "equippedCreature" or "equipPlaneswalker")
        {
            return EquipmentAbility(item, at, line, required, when, kind);
        }
        if (when is "anyCardDiscarded" or "ownCardDiscarded" or "discardBatch" || kind == "opponentsDiscard")
        {
            return DiscardAbility(item, at, card, line, required, when, kind);
        }
        if (kind is "targetLosesLifeGained" or "returnAsEnchantment" or "loseLifeAndCreateTreasure"
            || (kind == "gainLife" && when is "activation" or "creatureOrArtifactEnters")
            || (kind == "draw" && when == "endStep"))
        {
            return LifePayoff(item, at, card, line, required, when, kind);
        }
        if ((required & (CardType.Creature | CardType.Enchantment)) == (CardType.Creature | CardType.Enchantment))
        {
            Error(at + ".requires", "unsupported enchantment creature ability");
        }
        if (kind is "powerMana" or "copyControlledSpell" or "playExiledTop"
            || (when == "noncreatureCast" && kind == "addSourceCounters"))
        {
            return SpellCountAbility(item, at, card, line, required, when, kind);
        }
        if (kind is "addSourceCounters" or "createCreatureToken")
        {
            return Foreshadow(item, at, card, line, required, kind);
        }
        if (when == "continuous" && kind is "grantFlash" or "additionalEntryTrigger" or "spellsUncounterable")
        {
            return StaticGrant(item, at, line, required, kind);
        }
        if (kind is "payGainedLifeToDraw" or "drainOpponents" or "surveilThenDraw" or "drainTargetOpponent")
        {
            return LifeDrawAbility(item, at, line, required, when, kind);
        }
        if (when == "opponentDrawsCard" && kind == "treasureUnlessPaid")
        {
            Fields(item, at, "line", "requires", "when", "kind", "cost");
            string cost = Text(item, "cost", at);
            if (!Regex.IsMatch(cost, @"\A\{[1-9][0-9]?\}\z")
                || line != $"Whenever an opponent draws a card, that player may pay {cost}. If the player doesn't, you create a Treasure token.")
            {
                Error(at + ".cost", "expected a matching generic payment for one Treasure unless paid");
                return new(line, required, new Effect(EffectKind.OpponentDrawTax, Trigger.OpponentDrawsCard, 0));
            }
            return new(line, required, new Effect(EffectKind.OpponentDrawTax, Trigger.OpponentDrawsCard, GoldfishCostParser.Parse(cost).Generic));
        }
        if (when == "continuous" && kind is "grantTokenMana" or "tokenGreenMana")
        {
            bool legacy = kind == "tokenGreenMana";
            Fields(item, at, legacy ? ["line", "requires", "when", "kind"] : ["line", "requires", "when", "kind", "color"]);
            ManaColor color = legacy ? ManaColor.Green : TypedChoice<ManaColor>(item, "color", at,
                [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green, ManaColor.Colorless]);
            if (required == CardType.Instant || line != $"Tokens you control have \"{{T}}: Add {ManaPip(color)}.\"")
            {
                Error(at + ".line", "expected a permanent granting all your tokens the matching tap ability");
            }
            return new(line, required, new Effect(EffectKind.GrantTokenMana, Trigger.Continuous, 1) { TokenTapColor = color });
        }
        if (required == CardType.Enchantment)
        {
            Error(at + ".requires", "expected an artifact or creature for this ability");
        }
        if (when == "selfAttack" && kind is "draw" or "damageEachOpponent")
        {
            Fields(item, at, "line", "requires", "when", "kind", "abilityWord", kind == "draw" ? "count" : "amount");
            return ReadAttack(item, at, card, required, kind);
        }
        if (when == "selfAttack" && kind == "annihilator")
        {
            Fields(item, at, "line", "requires", "when", "kind", "count");
            int count = Count(item, "count", at, 100);
            if ((required & CardType.Creature) == 0 || line != $"Annihilator {count}")
            {
                Error(at + ".line", "expected the printed annihilator keyword and count on a creature");
            }
            return new(line, required, new Effect(EffectKind.Annihilator, Trigger.SelfAttack, count));
        }
        if (when == "graveyardFromAnywhere" && kind == "shuffleGraveyard")
        {
            Fields(item, at, "line", "requires", "when", "kind");
            const string Tail = " is put into a graveyard from anywhere, its owner shuffles their graveyard into their library.";
            if (line != $"When {GoldfishOracle.ShortName(card)}{Tail}" && line != $"When {card}{Tail}" && line != "When this card" + Tail)
            {
                Error(at + ".line", "expected the complete graveyard trigger referring to this card");
            }
            return new(line, required, new Effect(EffectKind.ShuffleGraveyard, Trigger.GraveyardFromAnywhere, 1));
        }
        if (when == "activation" && kind == "discardMana")
        {
            return DiscardMana(item, at, line, required);
        }
        if (kind is "evolve" && (required & CardType.Creature) == 0)
        {
            Error(at + ".requires", "expected a creature source");
        }
        string[] allowed = ["line", "requires", "when", "kind"];
        Fields(item, at, (when, kind) switch
        {
            ("turnStart", "echo") or ("activation", "doubleCreatureCounters") => [.. allowed, "cost"],
            ("activation", "graveyardToHand") => [.. allowed, "sacrificeFood", "target"],
            ("activation", "draw") => [.. allowed, "sacrificeFood", "count"],
            ("activation", "targetCreatureCounter") => [.. allowed, "sacrifice", "count"],
            ("activation", "food") => [.. allowed, "cost", "tap", "count"],
            ("tokenSacrificed", "cantBeBlocked") => [.. allowed, "tokens", "duration", "affected", "activateBeforeCombat"],
            ("tokenSacrificed", "treasure") => [.. allowed, "tokens", "tapped", "count"],
            ("tokenSacrificed", _) => [.. allowed, "tokens", "count"],
            (_, "targetCreatureCounter" or "otherCreatureCounter" or "evolve" or "food") => [.. allowed, "count"],
            _ => allowed,
        });

        if (when == "tokenSacrificed")
        {
            return TokenSacrifice(item, at, line, required, kind, card);
        }

        Effect effect = (when, kind) switch
        {
            ("otherPermanentEnters", "millOpponents") => new(EffectKind.MillOpponents, Trigger.OtherPermanentEnters, 1),
            ("landfall", "targetCreatureCounter") => new(EffectKind.TargetCreatureCounter, Trigger.Landfall, Amount()),
            ("activation", "doubleCreatureCounters") => new(EffectKind.DoubleCreatureCounters, Trigger.Activation, 0)
            {
                ActivationCost = PrintedCost(item, at, line, echo: false),
            },
            ("otherCreatureEnters", "evolve") => new(EffectKind.Evolve, Trigger.OtherCreatureEnters, Amount()),
            ("selfCountersAdded", "investigate") => new(EffectKind.InvestigateFromCounters, Trigger.SelfCountersAdded, 0),
            ("turnStart", "echo") => new(EffectKind.Echo, Trigger.TurnStart, PrintedCost(item, at, line, echo: true).Generic),
            ("activation", "targetCreatureCounter") => SacrificeArtifact(),
            ("activation", "graveyardToHand") => GraveyardRecovery(),
            ("activation", "draw") => new(EffectKind.SacrificeFoodForDraw, Trigger.Activation, Amount())
            {
                ActivationCost = new Cost(),
                ActivationFoodCost = Count(item, "sacrificeFood", at, 100),
            },
            ("anyTokenMade", "otherCreatureCounter") => new(EffectKind.OtherCreatureCounter, Trigger.AnyTokenMade, Amount(1)),
            ("enters", "food") => new(EffectKind.Food, Trigger.Resolution, Amount()),
            ("activation", "food") => new(EffectKind.Food, Trigger.Activation, Amount())
            {
                ActivationCost = PrintedCost(item, at, line, echo: false, tap: true),
                ActivationTaps = RequiredTap(item, at, "tap"),
            },
            ("entersOrAttacks", "food") => new(EffectKind.Food, Trigger.EntersOrAttacks, Amount()),
            _ => UnknownAbility(at),
        };
        return new(line, required, effect);

        int Amount(int max = 100) => Count(item, "count", at, max);

        Effect GraveyardRecovery()
        {
            var target = TypedChoice(item, "target", at, Enum.GetValues<RecoveryFilter>());
            int count = Count(item, "sacrificeFood", at, 100);
            var printed = Regex.Match(line, @"\ASacrifice (?<cost>a|one|two|three|four|five|six|seven|eight|nine|ten|[1-9][0-9]{0,2}) Foods?: ");
            string action = $"Return target {RuleName(target)} card from your graveyard to your hand.";
            if (!printed.Success || GoldfishOracle.Count(printed.Groups["cost"].Value) != count
                || !printed.Value.EndsWith(count == 1 ? " Food: " : " Foods: ", StringComparison.Ordinal)
                || line[printed.Length..] != action)
            {
                Error(at + ".line", "expected a matching Food cost and graveyard target");
            }
            return new(EffectKind.GraveyardToHand, Trigger.Activation, 1)
            {
                ActivationCost = new Cost(),
                ActivationFoodCost = count,
                RecoveryTarget = target,
            };
        }

        Effect SacrificeArtifact()
        {
            Text(item, "sacrifice", at, "artifact");
            return new(EffectKind.SacrificeArtifactForCounter, Trigger.Activation, Amount()) { ActivationCost = new Cost() };
        }
    }

    private GoldfishPrintedAbility StaticGrant(JsonElement item, string at, string line, CardType required, string kind)
    {
        string expected;
        EffectKind effect;
        switch (kind)
        {
            case "grantFlash":
                Fields(item, at, "line", "requires", "when", "kind", "scope");
                bool all = Text(item, "scope", at, "all", "legendaryOrArtifact") == "all";
                string spells = all ? "spells" : "legendary spells and artifact spells";
                expected = $"You may cast {spells} as though they had flash.";
                effect = all ? EffectKind.GrantFlash : EffectKind.GrantFlashLegendaryOrArtifact;
                break;
            case "additionalEntryTrigger":
                Fields(item, at, "line", "requires", "when", "kind", "scope");
                Text(item, "scope", at, "legendaryOrArtifact");
                expected = "If a legendary permanent or an artifact entering or leaving the battlefield causes a triggered "
                    + "ability of a permanent you control to trigger, that ability triggers an additional time.";
                effect = EffectKind.AdditionalLegendaryOrArtifactEntry;
                break;
            default:
                Fields(item, at, "line", "requires", "when", "kind");
                expected = "Spells you control can't be countered.";
                effect = EffectKind.SpellsUncounterable;
                break;
        }

        if (line != expected)
        {
            Error(at + ".line", "expected the matching static ability and scope");
        }
        return new(line, required, new Effect(effect, Trigger.Continuous, 1));
    }

    private static string ManaPip(ManaColor color) => color switch
    {
        ManaColor.White => "{W}",
        ManaColor.Blue => "{U}",
        ManaColor.Black => "{B}",
        ManaColor.Red => "{R}",
        ManaColor.Green => "{G}",
        _ => "{C}",
    };

    private GoldfishPrintedAbility DiscardMana(JsonElement item, string at, string line, CardType required)
    {
        Fields(item, at, "line", "requires", "kind", "when", "color", "count", "tap", "cost");
        var color = TypedChoice<ManaColor>(item, "color", at,
            [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green, ManaColor.Colorless]);
        int count = Count(item, "count", at, 10);
        bool? tap = Flag(item, "tap", at);
        string? seed = Has(item, "cost") ? Text(item, "cost", at) : null;
        if (tap is null || (seed is not null && (tap != true || !Regex.IsMatch(seed, @"\A\{[WUBRGC]\}\z"))))
        {
            Error(at, "expected an explicit tap flag and at most one seed pip for a tap ability");
        }

        string symbol = ManaPip(color);
        string prefix = (seed is null ? "" : seed + ", ") + (tap == true ? "{T}, " : "");
        if (line != $"{prefix}Discard a card: Add {string.Concat(Enumerable.Repeat(symbol, count))}.")
        {
            Error(at + ".line", "expected the exact discard, tap and mana amounts printed on the ability");
        }
        // Mana abilities do not go through the ordinary activated-ability stack.
        return new(line, required, new Effect(EffectKind.DiscardMana, Trigger.Continuous, count)
        {
            DiscardManaColor = color,
            DiscardManaSeed = seed is null ? null : GoldfishCostParser.Parse(seed),
            ActivationTaps = tap == true,
        });
    }

    private GoldfishPrintedAbility EquipmentAbility(JsonElement item, string at, string line, CardType required,
        string when, string kind)
    {
        if (required != (CardType.Artifact | CardType.Equipment))
        {
            Error(at + ".requires", "expected artifactEquipment");
        }
        if (when == "continuous" && kind == "equippedHaste")
        {
            Fields(item, at, "line", "requires", "when", "kind", "protection");
            string protection = Text(item, "protection", at, "shroud", "hexproof");
            if (line != $"Equipped creature has haste and {protection}." && line != $"Equipped creature has {protection} and haste.")
            {
                Error(at + ".line", "expected the printed equipment grant");
            }
            var grant = protection == "shroud" ? EffectKind.EquippedHasteShroud : EffectKind.EquippedHasteHexproof;
            return new(line, required, new Effect(grant, Trigger.Continuous, 1));
        }
        if (when == "continuous" && kind is "equippedCounterBonus" or "equippedCreature")
        {
            Fields(item, at, "line", "requires", "when", "kind");
            bool bonus = kind == "equippedCounterBonus";
            string expected = bonus
                ? "Equipped creature gets +1/+1 for each counter on it."
                : "Equipped permanent isn't a planeswalker and is a creature in addition to its other types.";
            if (line != expected)
            {
                Error(at + ".line", "expected the matching printed equipment ability");
            }
            var grant = bonus ? EffectKind.EquippedCounterBonus : EffectKind.EquippedCreature;
            return new(line, required, new Effect(grant, Trigger.Continuous, 1));
        }
        if (when == "activation" && kind is "equip" or "equipPlaneswalker")
        {
            Fields(item, at, "line", "requires", "when", "kind", "cost");
            string cost = Text(item, "cost", at);
            bool walker = kind == "equipPlaneswalker";
            string prefix = walker ? "Equip planeswalker" : "Equip";
            if (line != $"{prefix} {cost}" || !Regex.IsMatch(cost, @"\A\{(?:0|[1-9][0-9]?)\}\z"))
            {
                Error(at + ".cost", "expected the printed braced generic equip cost");
            }
            return new(line, required, new Effect(walker ? EffectKind.EquipPlaneswalker : EffectKind.Equip, Trigger.Activation, 0)
            {
                ActivationCost = GoldfishCostParser.Parse(cost),
            });
        }
        return new(line, required, UnknownAbility(at));
    }

    private GoldfishPrintedAbility TokenSacrifice(JsonElement item, string at, string line, CardType required, string kind, string card)
    {
        string[] tokens = Items(item, "tokens", at, (value, path) => Choice(value, path, ["clue", "food"]));
        if (tokens.Distinct().Count() != tokens.Length)
        {
            Error(at + ".tokens", "expected distinct token types");
        }
        if (kind == "cantBeBlocked")
        {
            Text(item, "duration", at, "untilEndOfTurn");
            bool ally = Text(item, "affected", at, "source", "sourceAndUpToOneOther") == "sourceAndUpToOneOther";
            bool beforeCombat = Flag(item, "activateBeforeCombat", at) ?? false;
            if (!required.HasFlag(CardType.Creature) || tokens.Length != 1)
            {
                Error(at, "expected a creature and one sacrifice type");
                return new(line, required, UnknownAbility(at));
            }
            bool clue = tokens[0] == "clue";
            string token = clue ? "Clue" : "Food";
            string trigger = $"Whenever you sacrifice a {token}, ";
            string end = (ally ? " and up to one other target creature" : "") + " can't be blocked this turn.";
            if (line != trigger + card + end && line != trigger + "this creature" + end)
            {
                Error(at + ".line", "expected the printed sacrifice trigger, recipients and duration");
            }

            return new(line, required, new Effect(EffectKind.GrantEvasion, clue ? Trigger.ClueSacrificed : Trigger.TokenSacrificed, 1)
            {
                Evasion = new(line, ally, beforeCombat),
                TokenType = clue ? null : GoldfishTokenType.Food,
            });
        }
        int count = Count(item, "count", at, kind == "explore" ? 1 : 100);
        if (tokens.Length == 0)
        {
            return new(line, required, UnknownAbility(at));
        }
        return new(line, required, OnSacrifice(tokens[0]), tokens.Length > 1 ? OnSacrifice(tokens[1]) : null);

        Effect OnSacrifice(string token)
        {
            var trigger = token == "clue" ? Trigger.ClueSacrificed : Trigger.TokenSacrificed;
            var effect = kind switch
            {
                "treasure" when token == "food" => new Effect(EffectKind.Treasure, trigger, count)
                {
                    TokensEnterTapped = RequiredTap(item, at, "tapped"),
                },
                "explore" => new Effect(EffectKind.Explore, trigger, count),
                "otherCreatureCounter" when token == "clue" => new Effect(EffectKind.OtherCreatureCounter, trigger, count),
                _ => UnknownAbility(at),
            };
            return token == "clue" ? effect : effect with { TokenType = GoldfishTokenType.Food };
        }
    }

    private Effect UnknownAbility(string at)
    {
        Error(at + ".kind", "unknown printed ability");
        return new(default, default, 0);
    }

    private bool RequiredTap(JsonElement item, string at, string field)
    {
        if (Flag(item, field, at) != true)
        {
            Error(at + "." + field, "expected true");
        }
        return true;
    }

    private Cost PrintedCost(JsonElement item, string at, string line, bool echo, bool tap = false)
    {
        string cost = Text(item, "cost", at);
        if (cost.Length == 0 || !Regex.IsMatch(cost, @"\A(?:\{[1-9][0-9]?\})?(?:\{[WUBRGC]\}){0,10}\z")
            || (echo ? line != $"Echo {cost}" : !line.StartsWith(cost + (tap ? ", {T}: " : ": "), StringComparison.Ordinal)))
        {
            Error(at + ".cost", "expected the printed braced mana cost");
            return new Cost();
        }

        var parsed = GoldfishCostParser.Parse(cost);
        if (!parsed.IsPayable || (echo && parsed.Symbols.Count != 0))
        {
            Error(at + ".cost", echo ? "echo requires generic mana" : "unsupported mana cost");
        }
        return parsed;
    }
}
