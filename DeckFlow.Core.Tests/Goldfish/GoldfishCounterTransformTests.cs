using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using Mana = DeckFlow.Core.Goldfish.GoldfishCard.Mana;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;
using CardType = DeckFlow.Core.Goldfish.GoldfishCard.CardType;
using Cost = DeckFlow.Core.Goldfish.GoldfishCard.Cost;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Tests transforming in place after an actual mana payment, followed by a graveyard attack trigger.</summary>
public sealed class GoldfishCounterTransformTests
{
    private const string Front = "The Emperor of Palamecia";
    private const string Back = "The Lord Master of Hell";
    private const string Name = Front + " // " + Back;
    private const string ManaLine = "{T}: Add {U} or {R}. Spend this mana only to cast a noncreature spell.";
    private const string CastLine = "Whenever you cast a noncreature spell, if at least four mana was spent to cast it, put a +1/+1 counter on The Emperor of Palamecia. Then if it has three or more +1/+1 counters on it, transform it.";
    private const string AttackLine = "Starfall — Whenever The Lord Master of Hell attacks, it deals X damage to each opponent, where X is the number of noncreature, nonland cards in your graveyard.";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_FreeOrDiscountedSpell_DoesNotQualifyEvenWithEnoughCounters(bool stack)
    {
        Run(Read(), stack, (_, player, source) =>
        {
            GoldfishEffects.AddPowerCounters(player, source, 3);
            // An unrelated earlier payment must not be mistaken for the cost of a free cast.
            Pay(player, 1, 4);
            Assert.True(player.Cast(1, free: true));
            Assert.Equal(Name, source.Card.Name);
            Pay(player, 2, 3);
            Assert.True(player.Cast(2));
            Assert.Equal(Name, source.Card.Name);
            Assert.Equal(3, source.PowerCounters);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_FourManaIncludingTax_TransformsInPlaceAndKeepsFaceAcrossTurns(bool stack)
    {
        var card = Read();
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
        Run(card, stack, (game, player, source) =>
        {
            GoldfishEffects.AddPowerCounters(player, source, 2);
            source.Tapped = true;
            Pay(player, 3, 1, tax: 3);
            Assert.True(player.Cast(3));
            Assert.Same(source, Assert.Single(player.Board));
            Assert.True(source.Tapped);
            Assert.Equal(Back, source.Card.Name);
            Assert.True(source.Card.HasCreatureSubtype("Demon"));
            Assert.Equal(3, source.PowerCounters);
            Assert.Equal(6, source.Power);
            Assert.Equal(6, GoldfishEffects.Toughness(player, source));
            Assert.Equal(0, source.Card.PermanentMana.Amount);
            player.EndTurnState();
            player.StartOwnTurn();
            Assert.Equal(Back, source.Card.Name);

            // Count the resolved spell and an artifact, excluding creatures and lands.
            foreach (int id in new[] { 4, 5, 6 })
            {
                Assert.True(player.Hand.Remove(id));
                player.RecordGraveyardCard(id);
            }
            game.Seats[2].ProtectedUntilUntap = true;
            player.FireAttackTriggers(source);
            game.StackPilot?.FinishModelAction();
            Assert.Equal(38, game.Seats[1].Life);
            Assert.Equal(40, game.Seats[2].Life);
            Assert.Equal(38, game.Seats[3].Life);
            Assert.Equal(40, game.Seats[0].Life);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_ConvokeAndCreaturePayments_DoNotQualify(bool stack)
    {
        Run(Read(), stack, (game, player, source) =>
        {
            var helper = new Permanent(TableAnswerTestDecks.Body("Helper", 2, 2), -1, 0, false, false, 2);
            player.Board.Add(helper);
            source.Tapped = true;
            player.Mana.Float(new Mana(ManaColor.Blue, 3));
            Assert.True(player.Mana.Pay(player.CostToPay(1, out _), convoke: true, allowReadyConvoke: true));
            Assert.True(helper.Tapped);
            Assert.True(player.Cast(1));
            Assert.Equal(0, source.PowerCounters);
            Pay(player, 4, 4);
            Assert.True(player.Cast(4));
            Assert.Equal(0, source.PowerCounters);
        });
    }

    [Fact]
    public void Cast_PaymentTiedToDifferentSpell_DoesNotQualify()
    {
        Run(Read(), true, (_, player, source) =>
        {
            Pay(player, 1, 4);
            Assert.True(player.Cast(3));
            Assert.True(player.Cast(1));
            Assert.Equal(0, source.PowerCounters);
        });
    }

    [Theory]
    [InlineData(false, 2, 0)]
    [InlineData(true, 2, 0)]
    [InlineData(false, 3, 1)]
    [InlineData(true, 3, 1)]
    public void Cast_NoncreatureXSearch_CountsBothPaymentsAndMayTapForX(bool stack, int green, int counters)
    {
        Run(Read(), stack, (game, player, source) =>
        {
            player.Mana.Float(new Mana(ManaColor.Green, green));
            Assert.True(player.Mana.Pay(player.CostToPay(1, out int tax), tax));
            Assert.True(player.Cast(1));
            Assert.Equal(counters, source.PowerCounters);
            Assert.True(source.Tapped);
            Assert.Equal(0, player.Mana.Available);
        }, first: GoldfishDoctorSupportTests.ReadFinale());
    }

    [Fact]
    public void Cast_InterveningPayment_DoesNotChangeTheAnnouncedSpell()
    {
        bool responded = false;
        Run(Read(), true, (_, player, source) =>
        {
            Pay(player, 1, 4);
            Assert.True(player.Cast(1));
            Assert.True(responded);
            Assert.Equal(1, source.PowerCounters);
        }, (player, depth) =>
        {
            if (!responded && depth == 2)
            {
                responded = true;
                Pay(player, 3, 1);
            }
        });
    }

    [Fact]
    public void Cast_TriggerRespondedTo_NoCountersOnRemovedSource()
    {
        Permanent? tracked = null;
        bool responded = false;
        Run(Read(), true, (_, player, source) =>
        {
            tracked = source;
            Pay(player, 1, 4);
            Assert.True(player.Cast(1));
            Assert.True(responded);
            Assert.True(source.Removed);
            Assert.Equal(0, source.PowerCounters);
        }, (player, depth) =>
        {
            if (!responded && depth == 2 && tracked is not null)
            {
                responded = true;
                player.Remove(tracked);
            }
        });
    }

    [Fact]
    public void Attack_ResponseRemovesAttacker_CountsCardsAtResolution()
    {
        Permanent? tracked = null;
        bool responded = false;
        Run(Read(), true, (game, player, source) =>
        {
            GoldfishEffects.AddPowerCounters(player, source, 2);
            Pay(player, 1, 4);
            Assert.True(player.Cast(1));
            Assert.Equal(Back, source.Card.Name);
            tracked = source;
            player.FireAttackTriggers(source);
            game.StackPilot!.FinishModelAction();
            Assert.True(responded);
            Assert.True(source.Removed);
            Assert.Equal(38, game.Seats[1].Life);
        }, (player, depth) =>
        {
            if (!responded && depth == 1 && tracked is not null)
            {
                responded = true;
                player.Remove(tracked);
                Assert.True(player.Hand.Remove(2));
                player.RecordGraveyardCard(2);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_AlternateFaceAndThreshold_UsesDataWithoutNameHook(bool stack)
    {
        var rules = Alias();
        Run(Read(rules, alias: true), stack, (game, player, source) =>
        {
            Pay(player, 3, 2);
            Assert.True(player.Cast(3));
            Assert.Equal("Transformed", source.Card.Name);
            Assert.Equal(5, source.Power);
            Assert.Equal(1, source.PowerCounters);
            player.FireAttackTriggers(source);
            game.StackPilot?.FinishModelAction();
            Assert.Equal(39, game.Seats[1].Life);
        }, rules: rules);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_DisabledOrStaleFace_NoTransformOrUnrestrictedMana(bool disabled)
    {
        var rules = disabled ? LocalRules($$"""{"card":"{{Name}}","enabled":false}""") : GoldfishCardRules.Default;
        var card = Read(rules, stale: !disabled);
        Assert.NotEqual(GoldfishCardStatus.Full, card.ReadingStatus);
        Assert.Equal(0, card.PermanentMana.Amount);
        Run(card, true, (_, player, source) =>
        {
            GoldfishEffects.AddPowerCounters(player, source, 2);
            Pay(player, 1, 4);
            Assert.True(player.Cast(1));
            Assert.Equal(Name, source.Card.Name);
            Assert.Equal(2, source.PowerCounters);
        }, rules: rules);
    }

    internal static GoldfishCard Emperor => Read();

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Mana_MixedGenericReserve_UsesSeveralGrantedTaps(bool stack, bool spellFirst)
    {
        var grant = Spell("Grant artifact tap", 0) with
        {
            Types = CardType.Enchantment,
            IsPermanent = true,
            Effects =
            [
                new GoldfishCard.Effect(GoldfishCard.EffectKind.ArtifactTapMana, GoldfishCard.Trigger.Continuous, 1)
                {
                    ArtifactTapColor = ManaColor.Green,
                },
            ],
        };
        Run(Read(), stack, (game, player, emperor) =>
        {
            player.Board.Remove(emperor);
            Assert.True(player.Hand.Remove(1));
            player.Resolve(1);
            var copy = emperor.Card with
            {
                Name = "Artifact replica",
                IsLegendary = false,
                Types = CardType.Creature | CardType.Artifact,
            };
            for (int i = 0; i < 3; i++)
            {
                player.Board.Add(new Permanent(copy, -1, 0, false, false, 2));
            }

            var ability = new Cost { Generic = 2 };
            var spell = player.CostToPay(3, out int tax);
            Cost pay = spellFirst ? spell : ability;
            Cost reserve = spellFirst ? ability : spell;
            Assert.False(player.Mana.Pay(pay, tax: 1, reserve: reserve));
            Assert.True(player.Mana.Pay(ability with { Generic = 1 }, tax: 1, spend: false, reserve: spell));
            var twoBrid = new Cost { Symbols = [new(ManaColor.White, 2)] };
            Assert.True(player.Mana.Pay(spellFirst ? spell : twoBrid, spend: false, reserve: spellFirst ? twoBrid : spell));
            Assert.True(player.Mana.Pay(pay, spend: false, reserve: reserve));
            Assert.All(player.Board, source => Assert.False(source.Tapped));
            Assert.True(player.Mana.Pay(pay, reserve: reserve));
            Assert.Equal(pay.Generic, player.Board.Count(source => source.Tapped));
            Assert.True(player.Mana.Pay(reserve));
            Assert.Equal(3, player.Board.Count(source => source.Tapped));
            Assert.Equal(0, player.Mana.Available);
        }, first: grant);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Mana_ReserveDifferentPaymentTypes_OnlySpendRestrictedManaOnSpell(bool stack, bool spellFirst)
    {
        Run(Read(), stack, (game, player, emperor) =>
        {
            Assert.True(player.Hand.Remove(5));
            player.EnterLand(5, forceTapped: false);
            var land = player.Board.Single(piece => piece.Id == 5);
            var activation = new Cost { Generic = 1 };
            var spell = player.CostToPay(3, out int tax);
            Assert.Equal(0, tax);
            Cost pay = spellFirst ? spell : activation;
            Cost reserve = spellFirst ? activation : spell;

            Assert.False(player.Mana.Pay(activation, reserve: activation));
            Assert.True(player.Mana.Pay(pay, reserve: reserve, spend: false));
            Assert.False(emperor.Tapped);
            Assert.False(land.Tapped);
            Assert.True(player.Mana.Pay(pay, reserve: reserve));
            Assert.Equal(spellFirst, emperor.Tapped);
            Assert.Equal(!spellFirst, land.Tapped);
            Assert.True(player.Mana.Pay(reserve));
            Assert.True(emperor.Tapped);
            Assert.True(land.Tapped);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Reserve_IdenticalManaColors_MatchesEachSymbolToEligibleCost(bool spellFirst, bool twoBrid)
    {
        int units = twoBrid ? 2 : 1;
        var source = new Mana(ManaColor.Blue | ManaColor.Red, units);
        Mana[] sources = [source, source with { NoncreatureSpellOnly = true }];
        var ability = new Cost { Symbols = [twoBrid ? new GoldfishCard.Symbol(ManaColor.White, 2) : new GoldfishCard.Symbol(ManaColor.Blue)] };
        var spell = ability with { NoncreatureSpellSlot = 1 };
        int[] spent = new int[2];

        Assert.True(ManaPayment.TryPayWithReserve(sources, spellFirst ? spell : ability,
            spellFirst ? ability : spell, spent, life: 10, tax: 0));
        Assert.Equal(spellFirst ? 0 : units, spent[0]);
        Assert.Equal(spellFirst ? units : 0, spent[1]);
        Assert.False(ManaPayment.TryPayWithReserve(sources, ability, ability, spent, life: 10, tax: 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reserve_SurplusRestrictedMana_CannotPayOtherGenericCost(bool spellFirst)
    {
        Mana[] sources = [new(ManaColor.Blue, 1), new(ManaColor.Blue, 2) { NoncreatureSpellOnly = true }];
        var ability = new Cost { Generic = 2 };
        var spell = new Cost { Generic = 1, NoncreatureSpellSlot = 1 };

        Assert.False(ManaPayment.TryPayWithReserve(sources, spellFirst ? spell : ability,
            spellFirst ? ability : spell, new int[2], life: 10, tax: 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mana_NoMatchingUnrestrictedColor_RejectsBeforeSpending(bool spellFirst)
    {
        Run(Read(), true, (game, player, emperor) =>
        {
            player.EnterLand(5, forceTapped: false);
            var activation = new Cost { Symbols = [new(ManaColor.Red)] };
            var spell = player.CostToPay(3, out int tax);
            Assert.False(player.Mana.Pay(spellFirst ? spell : activation, reserve: spellFirst ? activation : spell));
            Assert.All(player.Board, piece => Assert.False(piece.Tapped));
        });
    }

    [Fact]
    public void Mana_NoncreatureSpellOnly_RequiresReadinessAndDoesNotPayActivatedCosts()
    {
        Run(Read(), false, (game, player, source) =>
        {
            Assert.Equal(ManaColor.Blue | ManaColor.Red, source.Card.PermanentMana.Colors);
            player.Board.Remove(source);
            var fresh = new Permanent(source.Card, 0, player.Driver.Turn, false, false, 2);
            player.Board.Add(fresh);
            Assert.False(player.Mana.Pay(player.CostToPay(3, out _)));
            Assert.False(fresh.Tapped);
            player.Board.Remove(fresh);
            player.Board.Add(source);
            Assert.False(player.Mana.Pay(new Cost { Generic = 1 }));
            Assert.False(player.Mana.Pay(player.CostToPay(4, out _)));
            Assert.True(player.Mana.Pay(player.CostToPay(3, out _)));
            Assert.True(source.Tapped);
            Assert.False(player.Mana.Pay(player.CostToPay(3, out _)));
        });
    }

    [Fact]
    public void Profile_LegacyLocalCopyOfBundledRule_RetainsBothFaces()
    {
        var rules = LocalRules(JsonSerializer.Serialize(new
        {
            card = Name,
            note = "Legacy syntax for the original bundled card.",
            counterTransform = new
            {
                mana = new { line = ManaLine, colors = new[] { "blue", "red" }, spend = "noncreatureSpell" },
                line = CastLine,
                when = "castNoncreature",
                minimumManaSpent = 4,
                count = 1,
                transformAt = 3,
                back = new
                {
                    abilityWord = "Starfall",
                    line = AttackLine,
                    when = "attacks",
                    effect = "damageEachOpponent",
                    amount = "noncreatureNonlandCardsInGraveyard",
                    colors = new[] { "blue", "red" },
                },
            },
        }));
        Assert.Equal(Back, Read(rules).CounterTransformFace?.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Attack_SingleFacedCreature_UsesTheSameGraveyardAction(bool stack)
    {
        const string Attacker = "Grave Reader";
        string line = AttackLine.Replace("Starfall — ", "").Replace(Back, Attacker);
        var rules = LocalRules(JsonSerializer.Serialize(new
        {
            card = Attacker,
            note = "Attack without a transform.",
            abilities = new[]
            {
                new
                {
                    line,
                    requires = "creature",
                    when = "selfAttack",
                    kind = "damageEachOpponent",
                    amount = "noncreatureNonlandCardsInGraveyard",
                },
            },
        }));
        var raw = Card(Attacker, "Creature — Wizard", line, "{1}{U}", 2) with { Power = "2", Toughness = "2" };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = raw, Quantity = 1 }], rules);
        Run(Assert.Single(cards), stack, (game, player, source) =>
        {
            Assert.True(source.Card.PrintedAbilitiesBound);
            Assert.True(player.Hand.Remove(2));
            player.RecordGraveyardCard(2);
            player.FireAttackTriggers(source);
            game.StackPilot?.FinishModelAction();
            Assert.Equal(39, game.Seats[1].Life);
        }, rules: rules);
    }

    private const string DrawLine = "Whenever Transformed attacks, draw a card.";

    private static object DrawBack(int count = 1) => new
    {
        colors = new[] { "blue", "red" },
        ability = new { line = DrawLine, when = "selfAttack", requires = "creature", kind = "draw", count },
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Attack_AlternatePrintedAction_DrawsOnceEvenAfterSourceLeaves(bool stack)
    {
        var rules = Alias(reverse: DrawBack());
        Permanent? tracked = null;
        int before = 0;
        bool responded = false;
        Run(Read(rules, alias: true, attack: DrawLine), stack, (game, player, source) =>
        {
            Pay(player, 3, 2);
            Assert.True(player.Cast(3));
            Assert.Equal("Transformed", source.Card.Name);
            before = player.Hand.Count;
            tracked = source;
            player.FireAttackTriggers(source);
            game.StackPilot?.FinishModelAction();
            Assert.Equal(stack, responded);
            Assert.Equal(before + 1, player.Hand.Count);
            Assert.Equal(40, game.Seats[1].Life);
        }, (player, depth) =>
        {
            if (!responded && depth == 1 && tracked is not null)
            {
                responded = true;
                Assert.Equal(before, player.Hand.Count);
                player.Remove(tracked);
            }
        }, rules: rules);
    }

    [Fact]
    public void Profile_AlternateActionRequiresExactLineAndCount()
    {
        Assert.Throws<InvalidDataException>(() => Read(Alias(reverse: DrawBack()), alias: true));
        Assert.Throws<InvalidDataException>(() => Alias(reverse: DrawBack(2)));
    }

    [Fact]
    public void Profile_StaleOrMismatchedLocalInstructions_RejectsDefinition()
    {
        Assert.Throws<InvalidDataException>(() => Read(Alias(), alias: true, stale: true));
        Assert.Throws<InvalidDataException>(() => Alias(minimum: 3));
    }

    private static void Pay(GoldfishPlayer player, int id, int amount, int tax = 0)
    {
        player.Mana.Float(new Mana(ManaColor.Blue, amount + tax));
        Assert.True(player.Mana.Pay(player.CostToPay(id, out _) with { Generic = amount }, tax));
    }

    private static GoldfishCardRules Alias(int minimum = 2, object? reverse = null) => LocalRules(JsonSerializer.Serialize(new
    {
        card = "Student // Transformed",
        note = "Count paid mana and transform in place.",
        counterTransform = new
        {
            mana = new { line = ManaLine, colors = new[] { "blue", "red" }, spend = "noncreatureSpell" },
            when = "castNoncreature",
            minimumManaSpent = minimum,
            line = CastLine.Replace(Front, "Student").Replace("four mana", "two mana").Replace("three or more", "one or more"),
            count = 1,
            transformAt = 1,
            back = reverse ?? new
            {
                abilityWord = "Starfall",
                line = AttackLine.Replace(Back, "Transformed"),
                when = "attacks",
                effect = "damageEachOpponent",
                amount = "noncreatureNonlandCardsInGraveyard",
                colors = new[] { "blue", "red" },
            },
        },
    }));

    private static GoldfishCard Read(GoldfishCardRules? rules = null, bool alias = false, bool stale = false, string? attack = null)
    {
        string name = alias ? "Student" : Front;
        string back = alias ? "Transformed" : Back;
        string cast = alias ? CastLine.Replace(Front, name).Replace("four mana", "two mana").Replace("three or more", "one or more") : CastLine;
        var raw = new ScryfallCardData
        {
            Name = name + " // " + back,
            Cmc = 2,
            Layout = "transform",
            TypeLine = "Legendary Creature — Human Noble Wizard // Legendary Creature — Demon Noble Wizard",
            CardFaces =
            [
                new ScryfallFaceData
                {
                    Name = name, ManaCost = "{U}{R}", Power = "2", Toughness = "2", TypeLine = "Legendary Creature — Human Noble Wizard",
                    OracleText = ManaLine + "\n" + cast,
                },
                new ScryfallFaceData
                {
                    Name = back, Power = alias ? "4" : "3", Toughness = "3", TypeLine = "Legendary Creature — Demon Noble Wizard",
                    OracleText = (attack ?? AttackLine.Replace(Back, back)) + (stale ? " Draw a card." : ""),
                },
            ],
        };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = raw, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static void Run(GoldfishCard card, bool stack, Action<TableGame, GoldfishPlayer, Permanent> check,
        Action<GoldfishPlayer, int>? priority = null, GoldfishCardRules? rules = null, GoldfishCard? first = null)
    {
        var spell = first ?? Spell("Spell", 4) with { Types = CardType.Sorcery };
        var deck = Deck([card], [spell, spell, spell with { ManaValue = 1, CastingCost = new Cost { Generic = 1 } },
            TableAnswerTestDecks.Body("Creature", 2, 1), Land, Spell("Artifact", 2) with { Types = CardType.Artifact, IsPermanent = true }])
            with
        { CardRules = rules ?? GoldfishCardRules.Default };
        TableGame? game = null;
        GoldfishStackPilot? pilot = null;
        pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ => priority?.Invoke(game!.Seats[0].Player, pilot!.Depth),
        } : null;
        game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                ran = true;
                var player = active.Player;
                var source = new Permanent(player.Card(0), 0, 0, false, false, card.Power);
                player.Board.Add(source);
                check(game, player, source);
            }
        });
        Assert.True(ran);
    }
}
