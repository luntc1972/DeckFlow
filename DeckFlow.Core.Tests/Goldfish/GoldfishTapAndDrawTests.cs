using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishTapAndDrawTests
{
    private const string Sisay = "Captain Sisay";
    private const string Data = "Lieutenant Commander Data";
    private const string Stone = "Mind Stone";
    private const string Search = "{T}: Search your library for a legendary card, reveal that card, put it into your hand, then shuffle.";
    private const string Counters = "{1}, Remove three counters from among creatures you control: Draw a card.";
    private const string Sacrifice = "{1}, {T}, Sacrifice this artifact: Draw a card.";
    private const string Rock = "{T}: Add {C}.\n" + Sacrifice;
    private const string RockJson = """
        {"card":"Travel Stone","note":"Spend and draw.","activation":{
          "line":"{2}, {T}, Sacrifice this artifact: Draw a card.","mana":"{2}",
          "tap":true,"sacrificeSelf":true,"action":"draw","count":1,"policy":{"maxHand":1}}}
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_LegendarySearch_TapsBeforeResponseAndSearchesCurrentLibrary(bool stack)
    {
        var card = Read(Sisay, "Legendary Creature — Human Soldier", Search) with { HasHaste = true };
        Run(card, stack, player => player.Board[0].Tapped, player =>
        {
            Assert.DoesNotContain(8, player.Hand);
            player.Remove(player.Board[0]);
            player.MillFromTop(1);
        }, player =>
        {
            var source = player.Board[0];
            player.Policy.Activate();
            Assert.True(source.Tapped);
            Assert.Contains(stack ? 9 : 8, player.Hand);
            Assert.DoesNotContain(stack ? 8 : 9, player.Hand);
        });
    }

    [Fact]
    public void Activate_SearchRequiresReadyCreatureAndLegendaryCard_MissStillTaps()
    {
        var card = Read(Sisay, "Legendary Creature — Human Soldier", Search);
        Run(card, false, null, null, player =>
        {
            var source = player.Board[0];
            int hand = player.Hand.Count;
            player.Policy.Activate();
            Assert.False(source.Tapped);
            source.TemporaryHaste = true;
            player.MillFromTop(2);
            player.Policy.Activate();
            Assert.True(source.Tapped);
            Assert.Equal(hand, player.Hand.Count);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_MixedCountersOnMultipleCreatures_PaysOnceBeforeDrawing(bool stack)
    {
        var card = Read(Data, "Legendary Artifact Creature — Android Officer", Counters);
        Run(card, stack, player => player.Board[0].PowerCounters == 0 && player.Mana.Available == 0, player =>
        {
            Assert.Equal(0, player.Board[1].Charge);
            Assert.Equal(0, player.Board[1].ForeshadowCounters);
            Assert.DoesNotContain(8, player.Hand);
            player.Remove(player.Board[0]);
        }, player =>
        {
            var source = player.Board[0];
            int before = source.Power;
            GoldfishEffects.AddPowerCounters(player, source, 1);
            var ally = new GoldfishPlayer.Permanent(TableTestDecks.Creature("Helper", 2), -1, 0, false, false, 2) { Charge = 1 };
            player.Board.Add(ally);
            var land = new GoldfishPlayer.Permanent(Land, -1, 0, true, true, 0) { Charge = 3 };
            player.Board.Add(land);
            player.Mana.Float(new Mana(ManaColor.Blue, 1));

            player.Policy.Activate();
            Assert.Equal(1, player.Mana.Available);
            Assert.Equal(1, source.PowerCounters);
            Assert.Equal(1, ally.Charge);
            ally.ForeshadowCounters = 1;
            player.Policy.Activate();
            Assert.Equal(0, player.Mana.Available);
            Assert.Equal(3, land.Charge);
            Assert.Equal(before, source.Power);
            Assert.Equal(0, ally.Charge);
            Assert.Equal(0, ally.ForeshadowCounters);
            Assert.Contains(8, player.Hand);
            Assert.DoesNotContain(9, player.Hand);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Activate_LastPowerCounters_OnlyZeroToughnessDonorDiesBeforePriority(bool stack, bool ballista)
    {
        var card = Read(Data, "Legendary Artifact Creature — Android Officer", Counters);
        var donor = TableTestDecks.Creature("Counter construct", 0) with { Toughness = 0 };
        if (ballista)
        {
            donor = donor with
            {
                Name = "Walking Ballista",
                Types = CardType.Artifact | CardType.Creature,
                CounterDamage = TableTestDecks.CounterDamage(true),
                CastingCost = new Cost { HasX = true },
                OracleText = "This creature enters with X +1/+1 counters on it.\n{4}: Put a +1/+1 counter on this creature.\nRemove a +1/+1 counter from this creature: It deals 1 damage to any target.",
            };
        }

        bool activating = false;
        Run(card, stack, player => activating && player.Mana.Available == 0, player =>
        {
            Assert.Contains(2, player.Graveyard);
            Assert.DoesNotContain(player.Board, piece => piece.Id == 2);
            Assert.DoesNotContain(8, player.Hand);
        }, player =>
        {
            var sparse = new GoldfishPlayer.Permanent(TableTestDecks.Creature("Sparse", 0), -1, 0, false, false, 0);
            player.Board.Add(sparse);
            Assert.True(player.Hand.Remove(2));
            player.Resolve(2, powerCounters: 3);
            var piece = Assert.Single(player.Board, permanent => permanent.Id == 2);
            Assert.Equal(3, piece.PowerCounters);
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            activating = true;
            player.Policy.Activate();
            Assert.True(piece.Removed);
            Assert.Contains(sparse, player.Board);
            Assert.Contains(8, player.Hand);
        }, donor: donor);
    }

    [Fact]
    public void Activate_GoodAndBadCountersAvailable_RemovesNegativeCountersFirst()
    {
        var card = Read(Data, "Legendary Artifact Creature — Android Officer", Counters);
        Run(card, false, null, null, player =>
        {
            var fragile = new GoldfishPlayer.Permanent(TableTestDecks.Creature("Construct", 0), -1, 0, false, false, 0)
            {
                BaseToughness = 0,
                Power = 3,
                PowerCounters = 3,
            };
            var infected = new GoldfishPlayer.Permanent(TableTestDecks.Creature("Veteran", 5), -1, 0, false, false, 5)
            {
                Power = 2,
                PowerCounters = -3,
            };
            player.Board.Add(fragile);
            player.Board.Add(infected);
            player.Mana.Float(new Mana(ManaColor.Blue, 1));

            player.Policy.Activate();

            Assert.False(fragile.Removed);
            Assert.Equal(3, fragile.PowerCounters);
            Assert.Equal(0, infected.PowerCounters);
            Assert.Equal(5, infected.Power);
            Assert.Contains(8, player.Hand);
        });
    }

    private static GoldfishCard Walker(int loyalty) => new()
    {
        Name = "Test Walker",
        IsPermanent = true,
        IsPlaneswalker = true,
        StartingLoyalty = loyalty,
        IsModelled = true,
    };

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public void Activate_CounterAnimatedWalker_RecomputesStatsAndDiesBeforeResponses(bool stack, int loyalty)
    {
        var card = Read(Data, "Legendary Artifact Creature — Android Officer", Counters);
        var equipment = new GoldfishCard { Name = "Luxior, Giada's Gift", IsPermanent = true, Types = CardType.Artifact };
        GoldfishPlayer.Permanent? walker = null;
        bool activating = false;
        Run(card, stack, player => activating && player.Mana.Available == 0, player =>
        {
            Assert.DoesNotContain(8, player.Hand);
            Assert.Equal(loyalty == 3, walker!.Removed);
            if (!walker.Removed)
            {
                Assert.Equal(1, GoldfishEffects.Toughness(player, walker));
            }
        }, player =>
        {
            for (int id = 2; id <= 3; id++)
            {
                Assert.True(player.Hand.Remove(id));
                player.Resolve(id);
            }
            walker = player.Board[1];
            var gear = player.Board[2];
            player.Mana.Float(new Mana(ManaColor.Blue, 2));
            activating = true;
            player.Policy.Activate();
            Assert.Equal(loyalty - 3, walker.LoyaltyCounters);
            Assert.Equal(loyalty == 3, walker.Removed);
            Assert.Contains(8, player.Hand);
            if (!walker.Removed)
            {
                Assert.Equal(1, GoldfishEffects.Power(player, walker));
                Assert.Equal(1, GoldfishEffects.Toughness(player, walker));
                Assert.False(walker.HasProtectiveEquipment);
                walker.LoyaltyCounters++;
                Assert.Equal(2, GoldfishEffects.Toughness(player, walker));
                GoldfishEffects.AddPowerCounters(player, walker, 1);
                Assert.Equal(4, GoldfishEffects.Power(player, walker));
                Assert.Equal(4, GoldfishEffects.Toughness(player, walker));
                walker.ClearTemporaryEffects();
                Assert.True(walker.Creature);
                player.Remove(gear);
                Assert.False(walker.Creature);
            }
        }, donor: Walker(loyalty), equipment: equipment);
    }

    [Fact]
    public void Remove_CounterEquipmentLeaves_ZeroLoyaltyWalkerGoesToGraveyard()
    {
        var gear = Blank with { Types = CardType.Artifact, IsPermanent = true };
        Run(Read(Data, "Legendary Artifact Creature", Counters), false, null, null, player =>
        {
            player.Hand.Remove(2);
            player.Hand.Remove(3);
            player.Resolve(2);
            player.Resolve(3);
            var host = player.Board[1];
            var equipment = player.Board[2];
            equipment.AttachTo(host, animateWithCounters: true);
            GoldfishEffects.AddPowerCounters(player, host, 1);
            host.LoyaltyCounters = 0;
            Assert.True(host.Creature);
            Assert.True(GoldfishEffects.Toughness(player, host) > 0);

            player.Remove(equipment);

            Assert.True(host.Removed);
            Assert.DoesNotContain(host, player.Board);
        }, donor: Walker(3), equipment: gear);
    }

    [Fact]
    public void Activate_OnlyManaSourceHasNegativeCounter_UsesOtherDonor()
    {
        var source = TableTestDecks.Creature("Sacrificial source", 3) with { SacrificeMana = new Mana(ManaColor.Green, 1) };
        Run(Read(Data, "Legendary Artifact Creature", Counters), false, null, null, player =>
        {
            var mana = new GoldfishPlayer.Permanent(source, -1, 0, false, false, 2) { PowerCounters = -1 };
            player.Board.Add(mana);
            var spare = new GoldfishPlayer.Permanent(TableTestDecks.Creature("Spare", 3), -1, 0, false, false, 6)
            {
                PowerCounters = 3,
            };
            player.Board.Add(spare);
            Assert.Equal(1, player.Mana.Available);

            player.Policy.Activate();

            Assert.Contains(8, player.Hand);
            Assert.Equal(0, spare.PowerCounters);
            Assert.True(mana.Removed);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_FixedAnimation_ZeroLoyaltyKillsOnlyPlaneswalker(bool planeswalker)
    {
        var card = Read(Data, "Legendary Artifact Creature — Android Officer", Counters);
        var donor = planeswalker ? Walker(3) : new GoldfishCard { Name = "Animate me", IsPermanent = true, Types = CardType.Artifact };
        Run(card, false, null, null, player =>
        {
            Assert.True(player.Hand.Remove(2));
            player.Resolve(2);
            var target = player.Board[1];
            target.AnimatedBasePower = 4;
            if (!planeswalker)
            {
                target.Charge = 3;
            }
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            player.Policy.Activate();
            Assert.Contains(8, player.Hand);
            Assert.Equal(planeswalker, target.Removed);
            if (!planeswalker)
            {
                Assert.Equal(4, GoldfishEffects.Toughness(player, target));
                Assert.Equal(4, GoldfishEffects.Power(player, target));
            }
        }, donor: donor);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_SpareCountersOnSeveralCreatures_PreservesStationAndFragileCreature(bool stack)
    {
        var card = Read(Data, "Legendary Artifact Creature — Android Officer", Counters);
        bool activating = false;
        Run(card, stack, player => activating && player.Mana.Available == 0, player =>
        {
            Assert.True(player.Board[1].Creature);
            Assert.Equal(1, player.Board[2].PowerCounters);
        }, player =>
        {
            var ship = new GoldfishCard
            {
                Name = "Stationed",
                Types = CardType.Artifact | CardType.Spacecraft,
                IsPermanent = true,
                Station = new StationProfile([3], 3),
                Toughness = 2,
            };
            var stationed = new GoldfishPlayer.Permanent(ship, -1, 0, false, false, 2) { Charge = 4 };
            var fragile = new GoldfishPlayer.Permanent(TableTestDecks.Creature("Construct", 0), -1, 0, false, false, 0)
            {
                BaseToughness = 0,
                Power = 2,
                PowerCounters = 2,
            };
            var spare = new GoldfishPlayer.Permanent(TableTestDecks.Creature("Helper", 2), -1, 0, false, false, 2)
            {
                Charge = 1,
            };
            player.Board.AddRange([stationed, fragile, spare]);
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            activating = true;
            player.Policy.Activate();
            Assert.True(stationed.Creature);
            Assert.Equal(3, stationed.Charge);
            Assert.False(fragile.Removed);
            Assert.Equal(1, fragile.PowerCounters);
            Assert.Equal(0, spare.Charge);
            Assert.Contains(8, player.Hand);
        });
    }

    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(false, 1, 0)]
    [InlineData(true, 1, 0)]
    [InlineData(false, 4, 3)]
    [InlineData(true, 4, 3)]
    public void Activate_NegativePowerCounters_RemoveOnlyThreeActualCounters(bool stack, int charge, int left)
    {
        var card = Read(Data, "Legendary Artifact Creature — Android Officer", Counters);
        bool activating = false;
        Run(card, stack, player => activating && player.Mana.Available == 0, player =>
        {
            Assert.DoesNotContain(8, player.Hand);
            Assert.Equal(0, player.Board[1].PowerCounters);
            Assert.Equal(left, player.Board[1].Charge);
        }, player =>
        {
            int negative = charge == 0 ? 3 : 2;
            var ally = new GoldfishPlayer.Permanent(TableTestDecks.Creature("Helper", 5), -1, 0, false, false, 5)
            {
                Charge = charge,
                PowerCounters = -negative,
                Power = 5 - negative,
            };
            player.Board.Add(ally);
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            activating = true;
            player.Policy.Activate();
            Assert.Equal(0, ally.PowerCounters);
            Assert.Equal(5, ally.Power);
            Assert.Equal(left, ally.Charge);
            Assert.Equal(0, player.Mana.Available);
            Assert.Contains(8, player.Hand);
            Assert.DoesNotContain(9, player.Hand);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Activate_TradeArtifact_RequiresOtherManaAndSmallHandBeforeSacrifice(bool stack, bool local)
    {
        var rules = local ? LocalRules(RockJson) : GoldfishCardRules.Default;
        var card = Read(local ? "Travel Stone" : Stone, "Artifact", local ? Rock.Replace("{1}", "{2}") : Rock, rules);
        Run(card, stack, player => player.Graveyard.Contains(1), player =>
        {
            Assert.DoesNotContain(8, player.Hand);
            Assert.Empty(player.Board);
            Assert.Equal(0, player.Mana.Available);
        }, player =>
        {
            var source = player.Board[0];
            int limit = local ? 1 : 2;
            player.Hand.RemoveRange(limit, player.Hand.Count - limit);
            player.Policy.Activate();
            Assert.False(source.Tapped);
            Assert.Equal(1, player.Mana.Available);
            player.Hand.Add(7);
            player.Mana.Float(new Mana(ManaColor.Blue, local ? 2 : 1));
            player.Policy.Activate();
            Assert.False(source.Tapped);
            Assert.False(source.Removed);

            player.Hand.Remove(7);
            player.Policy.Activate();
            Assert.True(source.Tapped);
            Assert.True(source.Removed);
            Assert.Equal(0, player.Mana.Available);
            Assert.Contains(8, player.Hand);
            Assert.Equal(1, Assert.Single(player.Graveyard));
        }, rules);
    }

    [Fact]
    public void Activate_DisabledSearch_NoTapOrLibraryAccess()
    {
        var rules = LocalRules("""{"card":"Captain Sisay","enabled":false}""");
        var captain = Read(Sisay, "Legendary Creature", Search, rules) with { HasHaste = true };
        Run(captain, false, null, null, player =>
        {
            player.Policy.Activate();
            Assert.False(Assert.Single(player.Board).Tapped);
            Assert.DoesNotContain(8, player.Hand);
        }, rules);
    }

    [Fact]
    public void Activate_DisabledArtifact_KeepsPrintedManaOnly()
    {
        var rules = LocalRules("""{"card":"Mind Stone","enabled":false}""");
        var card = Read(Stone, "Artifact", Rock, rules);
        Run(card, false, null, null, player =>
        {
            player.Hand.Clear();
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            player.Policy.Activate();
            Assert.Empty(player.Hand);
            Assert.True(player.Mana.Pay(new Cost { Generic = 2 }));
            Assert.True(Assert.Single(player.Board).Tapped);
        }, rules);
    }

    [Theory]
    [InlineData(Sisay, "Legendary Creature", Search)]
    [InlineData(Data, "Legendary Artifact Creature", Counters)]
    [InlineData(Stone, "Artifact", Sacrifice)]
    public void Profile_MissingOrExtendedPrintedLine_DoesNotBind(string name, string type, string line)
    {
        foreach (string text in new[] { "", line + " Then discard a card.", line + " \"This creature has flying.\"" })
        {
            Assert.DoesNotContain(Read(name, type, text).Effects, effect => effect.ActivationCost is not null);
        }
    }

    [Theory]
    [InlineData("true", "false")]
    [InlineData("{2},", "{1},")]
    [InlineData("\"count\":1", "\"count\":2")]
    [InlineData("\"maxHand\":1", "\"unknown\":1")]
    public void Load_UnmatchedPrintedCostOrEffect_Rejects(string from, string to)
    {
        Assert.Throws<InvalidDataException>(() => LocalRules(RockJson.Replace(from, to)));
    }

    [Fact]
    public void Load_OverrideKeepingOnlyCastTrigger_RejectsMissingActivation()
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules("""
            {"card":"Lieutenant Commander Data","note":"Partial.","rules":[
              {"line":"Whenever a player casts a noncreature spell, put a +1/+1 counter on Lieutenant Commander Data.",
               "when":"castSpell","spell":{"noncreature":true},"controller":"any",
               "do":[{"action":"addSourceCounters","counter":"power","count":1}]}]}
            """));
        Assert.Contains("activation", error.Message);
    }

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules? rules = null)
    {
        var source = Card(name, type, text, "{2}", 2);
        if (text.Contains("Add {C}", StringComparison.Ordinal))
        {
            source = source with { ProducedMana = ["C"] };
        }
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static void Run(GoldfishCard source, bool stack, Func<GoldfishPlayer, bool>? paid, Action<GoldfishPlayer>? respond,
        Action<GoldfishPlayer> test, GoldfishCardRules? rules = null, GoldfishCard? donor = null,
        GoldfishCard? equipment = null)
    {
        var legendary = Land with { IsLegendary = true };
        var deck = Deck([Blank], [source, donor ?? Blank, equipment ?? Blank, Blank, Blank, Blank, Blank, legendary, legendary])
            with
        {
            CardRules = rules ?? GoldfishCardRules.Default,
        };
        GoldfishPlayer? current = null;
        bool responded = false, ran = false;
        var pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (current is not null && !responded && paid!(current))
                {
                    responded = true;
                    respond!(current);
                }
            },
        } : null;
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Assert.True(player.Hand.Remove(1));
            player.Resolve(1);
            current = player;
            test(player);
            current = null;
            ran = true;
        });
        Assert.True(ran);
        Assert.Equal(stack, responded);
    }
}
