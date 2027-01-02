using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishDoctorSupportTests
{
    private const string City = "City of Death";
    private const string CityText = "(As this Saga enters and after your draw step, add a lore counter. Sacrifice after VI.)\nI — Create a Treasure token.\nII, III, IV, V, VI — Create a token that's a copy of target non-Saga token you control.";
    private const string CityType = "Enchantment — Saga";
    private const string CityCost = "{2}{G}";
    private const string Finale = "Finale of Devastation";
    private const string FinaleText = "Search your library and/or graveyard for a creature card with mana value X or less and put it onto the battlefield. If you search your library this way, shuffle. If X is 10 or more, creatures you control get +X/+X and gain haste until end of turn.";
    private const string FinaleType = "Sorcery";
    private const string FinaleCost = "{X}{G}{G}";
    private const string Rhythm = "Nature's Rhythm";
    private const string RhythmText = "Search your library for a creature card with mana value X or less, put it onto the battlefield, then shuffle.\nHarmonize {X}{G}{G}{G}{G} (You may cast this card from your graveyard for its harmonize cost. You may tap a creature you control to reduce that cost by an amount of generic mana equal to its power. Then exile this spell.)";
    private const string RhythmType = "Sorcery";
    private const string RhythmCost = "{X}{G}{G}";
    private const string Top = "Sensei's Divining Top";
    private const string TopText = "{1}: Look at the top three cards of your library, then put them back in any order.\n{T}: Draw a card, then put this artifact on top of its owner's library.";
    private const string TopType = "Artifact";
    private const string TopCost = "{1}";
    private const string Sylvan = "Sylvan Library";
    private const string SylvanText = "At the beginning of your draw step, you may draw two additional cards. If you do, choose two cards in your hand drawn this turn. For each of those cards, pay 4 life or put the card on top of your library.";
    private const string SylvanType = "Enchantment";
    private const string SylvanCost = "{1}{G}";

    [Theory]
    [InlineData(City, CityText, CityType, CityCost)]
    [InlineData(Finale, FinaleText, FinaleType, FinaleCost)]
    [InlineData(Rhythm, RhythmText, RhythmType, RhythmCost)]
    [InlineData(Top, TopText, TopType, TopCost)]
    [InlineData(Sylvan, SylvanText, SylvanType, SylvanCost)]
    public void Bind_ExactAndDisabled_AvoidsFallbackNameOrEffects(string name, string text, string type, string cost)
    {
        var printed = Read(name, text, type, cost);
        Assert.True(printed.IsModelled);
        if (name == City)
        {
            Assert.Contains(printed.Lines, line => line.Status == GoldfishLineStatus.Read);
            Assert.Contains(printed.Lines, line => line.Status == GoldfishLineStatus.PartlyRead);
        }
        if (name == Rhythm)
        {
            Assert.Contains(printed.Lines, line => line.Status == GoldfishLineStatus.Unread && line.Text.StartsWith("Harmonize"));
        }
        if (name is Sylvan or Top)
        {
            Assert.Equal(GoldfishCardStatus.Full, printed.ReadingStatus);
        }
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        foreach (var unbound in new[] { Read(name, text, type, cost, disabled), Read(name, "No printed abilities.", type, cost) })
        {
            Assert.Null(unbound.Saga);
            Assert.Empty(unbound.Effects);
            Assert.Null(unbound.Search);
            Assert.Null(unbound.VariableSearch);
        }
    }

    internal static GoldfishCard ReadFinale() => Read(Finale, FinaleText, FinaleType, FinaleCost);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_ExtraManaSpentBeforePriority_SearchesAndAppliesBonusOnlyAtThreshold(bool stack)
    {
        bool observed = false;
        Run([ReadFinale(), .. Enumerable.Repeat(Blank, 7), Crew], stack, (p, _) =>
        {
            p.Mana.Float(new Mana(ManaColor.Green, 12));
            Assert.True(p.Mana.Pay(p.CostToPay(1, out int tax), tax));
            Assert.True(p.Cast(1));
            var crew = Assert.Single(p.Board);
            Assert.Equal(9, crew.Id);
            Assert.True(crew.TemporaryHaste);
            Assert.Equal(12, GoldfishEffects.Power(p, crew));
            Assert.Equal(stack, observed);
        }, (p, pilot) =>
        {
            if (!observed && !p.Hand.Contains(1) && pilot.Depth > 0)
            {
                Assert.Equal(0, p.Mana.Available);
                p.Mana.Float(new Mana(ManaColor.Green, 1));
                observed = true;
            }
        });
    }

    [Theory]
    [InlineData(false, 2, 3, false)]
    [InlineData(true, 2, 3, false)]
    [InlineData(false, 2, 0, true)]
    [InlineData(true, 2, 0, true)]
    [InlineData(true, 4, 3, false)]
    [InlineData(false, 5, 3, true)]
    [InlineData(true, 5, 3, true)]
    public void CastNext_SearchOnlyWhenXCanFindCreature(bool stack, int available, int value, bool cast)
    {
        Run([ReadFinale(), .. Enumerable.Repeat(Blank, 7), Crew with { ManaValue = value }], stack, (p, _) =>
        {
            p.Mana.Float(new Mana(ManaColor.Green, available));
            Assert.Equal(400, p.Policy.Score(1, p.Card(1)));
            Assert.Equal(cast ? GoldfishCastResult.Progress : GoldfishCastResult.None, p.Policy.CastNext());
            Assert.Equal(cast, p.Board.Exists(piece => piece.Id == 9));
            Assert.Equal(!cast, p.Hand.Contains(1));
            Assert.Equal(cast ? 0 : available, p.Mana.Available);
        });
    }

    [Fact]
    public void PlayLeftovers_UnproductiveVariableSearch_PreservesMana()
    {
        var p = Open([ReadFinale(), .. Enumerable.Repeat(Blank, 7), Crew with { ManaValue = 3 }]);
        p.Mana.Float(new Mana(ManaColor.Green, 2));

        GoldfishLeftovers.Play(p);

        Assert.Contains(1, p.Hand);
        Assert.Equal(2, p.Mana.Available);
    }

    [Fact]
    public void Cast_RejectedStackCommit_LeavesExtraManaUnspent()
    {
        var deck = Deck([Blank], [ReadFinale(), Crew]);
        var pilot = new GoldfishStackPilot { UseCardModels = true, ActionLimit = 1 };
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0,
            [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var p = seat.Player;
            Assert.True(p.Cast(2, free: true));
            p.Mana.Float(new Mana(ManaColor.Green, 4));
            Assert.False(p.Cast(1));
            Assert.Equal("Action limit", pilot.StopReason);
            Assert.Equal(4, p.Mana.Available);
            Assert.Contains(1, p.Hand);
            ran = true;
        });
        Assert.True(ran);
    }

    [Fact]
    public void CastNext_NoSearchCandidate_StillAcceptsTeamBonus()
    {
        var p = Open([ReadFinale(), Crew]);
        Assert.True(p.Cast(2, free: true));
        p.Mana.Float(new Mana(ManaColor.Green, 12));
        Assert.Equal(GoldfishCastResult.Progress, p.Policy.CastNext());
        Assert.True(Assert.Single(p.Board).TemporaryHaste);
    }

    [Fact]
    public void Announce_SearchWithoutCommit_LeavesManaUnspent()
    {
        var p = Open([ReadFinale(), .. Enumerable.Repeat(Blank, 7), Crew]);
        p.Mana.Float(new Mana(ManaColor.Green, 4));
        Assert.Equal(4, p.AnnounceCast(p.Card(1)).ChosenSearchX);
        Assert.Equal(4, p.Mana.Available);
        Assert.Contains(1, p.Hand);
    }

    [Fact]
    public void ResolveComboPieces_SearchRespectsTapCosts()
    {
        var rock = Spell("Combo rock", 0) with
        {
            IsPermanent = true,
            Types = CardType.Artifact,
            PermanentMana = new Mana(ManaColor.Green, 1),
        };
        var p = Open([ReadFinale(), rock, .. Enumerable.Repeat(Blank, 6), Crew]);
        Assert.True(p.Cast(2, free: true));
        var source = Assert.Single(p.Board);
        p.Mana.Float(new Mana(ManaColor.Green, 2));
        Assert.True(p.Driver.ResolveComboPieces([1], [source], [2]));
        Assert.False(source.Tapped);
        Assert.Equal(1, p.Mana.Available);
        Assert.DoesNotContain(p.Board, piece => piece.Id == 9);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_DelayedCopySearchesAtSameXWithoutPayingAgain(bool stack)
    {
        var copy = Read("Galvanic Iteration", "When you next cast an instant or sorcery spell this turn, "
            + "copy that spell. You may choose new targets for the copy.", "Instant", "{U}{R}");
        Run([ReadFinale(), copy, .. Enumerable.Repeat(Blank, 6), Crew, Crew], stack, (p, _) =>
        {
            Assert.True(p.Cast(2, free: true));
            p.Mana.Float(new Mana(ManaColor.Green, 5));
            Assert.True(p.Mana.Pay(p.CostToPay(1, out int tax), tax));
            Assert.True(p.Cast(1));
            Assert.Equal(2, p.Board.Count(piece => piece.Card.Name == Crew.Name));
            Assert.Equal(0, p.Mana.Available);
        });
    }


    [Fact]
    public void Cast_CounteredManaVariableSearch_NoRefundOrEntry()
    {
        Run([Read(Rhythm, RhythmText, RhythmType, RhythmCost), .. Enumerable.Repeat(Blank, 7), Crew], true, (p, pilot) =>
        {
            ((TableGame.Seat)p.Driver).Game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            p.Mana.Float(new Mana(ManaColor.Green, 5));
            Assert.True(p.Mana.Pay(p.CostToPay(1, out int tax), tax));
            Assert.False(p.Cast(1));
            Assert.Equal(StackOutcome.Countered, pilot!.RootOutcome);
            Assert.Equal(0, p.Mana.Available);
            Assert.Empty(p.Board);
        }, counter: true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_SoloSearch_OnlyPermittedZoneAndX(bool graveyard)
    {
        var spell = graveyard ? ReadFinale() : Read(Rhythm, RhythmText, RhythmType, RhythmCost);
        var p = Open([spell, Crew, .. Enumerable.Repeat(Blank, 6), Crew with { ManaValue = 6 }]);
        p.DiscardCard(2);
        p.Mana.Float(new Mana(ManaColor.Green, 5));
        Assert.True(p.Mana.Pay(p.CostToPay(1, out int tax), tax));
        Assert.True(p.Cast(1));
        Assert.Equal(graveyard, p.Board.Exists(piece => piece.Id == 2));
        Assert.DoesNotContain(p.Board, piece => piece.Id == 9);
    }

    [Fact]
    public void Cast_FreeXLeavesFloatingMana_OnlyZeroManaValueEligible()
    {
        var p = Open([ReadFinale(), .. Enumerable.Repeat(Blank, 7), Crew with { ManaValue = 0 }, Crew]);
        p.Mana.Float(new Mana(ManaColor.Green, 12));
        Assert.True(p.Cast(1, free: true));
        Assert.Equal(12, p.Mana.Available);
        Assert.Equal(9, Assert.Single(p.Board).Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReorderLibrary_ThreeDifferentValues_RanksAllThreeAndPreservesTheFourth(bool stack)
    {
        var top = Read(Top, TopText, TopType, TopCost);
        var mana = Blank with { PermanentMana = new Mana(ManaColor.Green, 1) };
        Run([top, .. Enumerable.Repeat(Blank, 6), mana, Blank, mana with { PermanentMana = new Mana(ManaColor.Green, 2) }, Crew], stack, (p, _) =>
        {
            Assert.True(p.Cast(1, free: true));
            p.ReorderLibrary(Assert.Single(p.Board), 3);
            Assert.Equal(new[] { 10, 8, 9, 11 }, p.Library[^4..].ToArray().Reverse());
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrawThenPayOrTop_LowValueEarlierDraw_ReturnsItBeforeEitherExtraDraw(bool stack)
    {
        var source = Read(Sylvan, SylvanText, SylvanType, SylvanCost);
        var mana = Blank with { PermanentMana = new Mana(ManaColor.Green, 1) };
        Run([source, .. Enumerable.Repeat(Blank, 7), mana, mana], stack, (p, _) =>
        {
            ((TableGame.Seat)p.Driver).Life = 14;
            p.Draw(1);
            p.DrawThenPayOrTop(Assert.Single(source.Effects));
            Assert.Equal(10, p.Driver.Life);
            Assert.Equal(8, p.Library[^1]);
            Assert.Contains(9, p.Hand);
            Assert.Contains(10, p.Hand);
            Assert.Contains(2, p.Hand);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrawThenPayOrTop_PriorTurnOrReturnedCard_DoesNotChooseThatSlot(bool returned)
    {
        var source = Read(Sylvan, SylvanText, SylvanType, SylvanCost);
        var mana = Blank with { PermanentMana = new Mana(ManaColor.Green, 1) };
        Run([source, .. Enumerable.Repeat(Blank, 6), Crew, mana, mana], true, (p, _) =>
        {
            ((TableGame.Seat)p.Driver).Life = 14;
            p.Draw(1);
            if (returned)
            {
                Assert.True(p.Cast(8, free: true));
                p.ReturnToHand(Assert.Single(p.Board));
            }
            else
            {
                p.BeginTurnState();
            }
            p.DrawThenPayOrTop(Assert.Single(source.Effects));
            Assert.Equal(10, p.Driver.Life);
            Assert.Contains(8, p.Hand);
            Assert.Contains(p.Library[^1], new[] { 9, 10 });
        });
    }

    [Theory]
    [InlineData(18, 10, 3)]
    [InlineData(14, 10, 2)]
    [InlineData(12, 12, 1)]
    public void DrawStep_LifeReserve_ChoosesCardsAfterDrawingBoth(int life, int remainingLife, int retained)
    {
        bool observed = false;
        Run([Read(Sylvan, SylvanText, SylvanType, SylvanCost)], true, (p, _) =>
        {
            ((TableGame.Seat)p.Driver).Life = life;
            Assert.True(p.Cast(1, free: true));
            while (p.Hand.Count > 1)
            {
                p.DiscardCard(p.Hand[0]);
            }
            p.PlayOwnTurn();
            Assert.True(observed);
            Assert.Equal(remainingLife, p.Driver.Life);
            Assert.Equal(retained + 1, p.Hand.Count);
        }, (p, pilot) =>
        {
            if (!observed && pilot.Depth > 0 && p.Board.Count == 1 && p.Hand.Count <= 2)
            {
                observed = true;
                Assert.Equal(2, p.Hand.Count);
                Assert.Equal(life, p.Driver.Life);
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Resolve_ChapterGroups_CreateThenCopyThenSacrifice(bool stack)
    {
        Run([Read(City, CityText, CityType, CityCost)], stack, (p, _) =>
        {
            Assert.True(p.Cast(1, free: true));
            Assert.Equal(1, p.ResourceTokenCount(GoldfishTokenType.Treasure));
            for (int i = 2; i <= 6; i++)
            {
                p.BeginFirstMain();
                Assert.Equal(i, p.ResourceTokenCount(GoldfishTokenType.Treasure));
            }
            Assert.DoesNotContain(p.Board, source => source.Card.Name == City);
        });
    }

    [Fact]
    public void Resolve_TargetTreasureReplaced_DoesNotCopyReplacement()
    {
        bool responded = false;
        Run([Read(City, CityText, CityType, CityCost)], true, (p, _) =>
        {
            Assert.True(p.Cast(1, free: true));
            p.BeginFirstMain();
            Assert.True(responded);
            Assert.Equal(1, p.ResourceTokenCount(GoldfishTokenType.Treasure));
        }, (p, pilot) =>
        {
            if (!responded && pilot.Depth > 0 && p.Board.Exists(piece => piece.Saga?.Lore == 2))
            {
                responded = true;
                p.Remove(p.Board.Single(piece => piece.ResourceToken == GoldfishTokenType.Treasure));
                p.MakeTokens(GoldfishTokenType.Treasure, 1);
            }
        });
    }

    [Fact]
    public void Activate_ReorderThenExchange_PaysBeforePriorityAndSourceCanLeave()
    {
        bool tapped = false;
        Run([Read(Top, TopText, TopType, TopCost), .. Enumerable.Repeat(Blank, 8), Crew], true, (p, _) =>
        {
            Assert.True(p.Cast(1, free: true));
            p.Mana.Float(new Mana(ManaColor.Colorless, 2));
            p.Policy.Activate();
            Assert.True(tapped);
            Assert.Contains(10, p.Hand);
            Assert.Empty(p.Board);
            Assert.DoesNotContain(1, p.Library.ToArray());
            Assert.Equal(1, p.Mana.Available);
        }, (p, pilot) =>
        {
            if (!tapped && pilot.Depth > 0 && p.Board is [{ Tapped: true }])
            {
                tapped = true;
                p.Remove(p.Board[0]);
            }
        }, combo: true);
    }

    [Fact]
    public void Activate_AliasAndNoCombo_ReordersOnlyOncePerTurn()
    {
        const string name = "Reader";
        var lines = TopText.Split('\n');
        var rules = LocalRules(JsonSerializer.Serialize(new
        {
            card = name,
            note = "Arrange cards, then draw a combo piece.",
            abilities = new[]
            {
                new { requires = "artifact", line = lines[0], when = "activation", kind = "reorderLibrary", cost = "{1}", count = 3, policy = "highestScore" },
                new { requires = "artifact", line = lines[1], when = "activation", kind = "drawThenTop", cost = "{T}", count = 1, policy = "comboPiece" },
            },
        }));
        var card = Read(name, TopText, TopType, TopCost, rules);
        var p = Open([card, .. Enumerable.Repeat(Blank, 8), Crew with { IsModelled = true }], rules);
        Assert.True(p.Cast(1, free: true));
        p.Mana.Float(new Mana(ManaColor.Colorless, 2));
        p.Policy.Activate();
        p.Policy.Activate();
        Assert.Equal(10, p.TopCard);
        Assert.Equal(1, p.Mana.Available);
        Assert.False(Assert.Single(p.Board).Tapped);
    }

    private static GoldfishCard Crew => TableTestDecks.Creature("Crew", 2) with { ManaValue = 3, IsModelled = true };
    private static GoldfishCard Read(string name, string text, string type, string cost, GoldfishCardRules? rules = null)
    {
        var source = Card(name, type, text, cost, 2);
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules ?? GoldfishCardRules.Default);
        return Assert.Single(library);
    }

    private static GoldfishPlayer Open(GoldfishCard[] cards, GoldfishCardRules? rules = null)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules ?? GoldfishCardRules.Default };
        var game = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var p = game.Player!;
        p.Open();
        return p;
    }

    private static void Run(GoldfishCard[] cards, bool stack, Action<GoldfishPlayer, GoldfishStackPilot?> check,
        Action<GoldfishPlayer, GoldfishStackPilot>? priority = null, bool counter = false, bool combo = false)
    {
        GoldfishPlayer? current = null;
        GoldfishStackPilot? pilot = null;
        if (stack)
        {
            StackAnswer[] answers = counter ? [new StackAnswer(1, 1, 1)] : [];
            pilot = new GoldfishStackPilot(answers)
            {
                UseCardModels = true,
                BeforePriority = _ =>
                {
                    if (current is not null)
                    {
                        priority?.Invoke(current, pilot!);
                    }
                },
            };
        }
        var answer = TableAnswerTestDecks.Interaction("Counter target spell.");
        GoldfishCombo[] combos = combo ? [new GoldfishCombo(["Crew", "Partner"])] : [];
        if (combo)
        {
            cards = [.. cards, Blank with { Name = "Partner" }];
        }
        var deck = Deck([Blank], cards, combos);
        var game = new TableGame([deck, Deck([Blank], [answer]), Deck([Blank], []), Deck([Blank], [])], 7, 0,
            [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                current = seat.Player;
                check(current, pilot);
                current = null;
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
