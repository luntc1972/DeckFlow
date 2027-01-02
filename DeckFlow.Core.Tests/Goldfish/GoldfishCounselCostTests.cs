using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishCounselCostTests
{
    private const string Beseech = "Beseech the Mirror";
    private const string BeseechText = "Bargain (You may sacrifice an artifact, enchantment, or token as you cast this spell.)\nSearch your library for a card, exile it face down, then shuffle. If this spell was bargained, you may cast the exiled card without paying its mana cost if that spell's mana value is 4 or less. Put the exiled card into your hand if it wasn't cast this way.";
    private const string Intent = "Diabolic Intent";
    private const string IntentText = "As an additional cost to cast this spell, sacrifice a creature.\nSearch your library for a card, put that card into your hand, then shuffle.";
    private const string March = "March of Wretched Sorrow";
    private const string MarchText = "As an additional cost to cast this spell, you may exile any number of black cards from your hand. This spell costs {2} less to cast for each card exiled this way.\nMarch of Wretched Sorrow deals X damage to target creature or planeswalker and you gain X life.";
    private const string Split = "Revival // Revenge";
    private const string Front = "Return target creature card with mana value 3 or less from your graveyard to the battlefield.";
    private const string Back = "Double your life total. Target opponent loses half their life, rounded up.";

    internal static GoldfishCard ReadIntent() => Read(Card(Intent, "Sorcery", IntentText, "{1}{B}", 2));
    internal static GoldfishCard ReadBeseech() => Read(Card(Beseech, "Sorcery", BeseechText, "{1}{B}{B}{B}", 4));
    private static GoldfishCard ReadMarch() => Read(Card(March, "Instant", MarchText, "{X}{B}", 1));

    internal static GoldfishCard ReadRevenge(string tail = "", GoldfishCardRules? rules = null) =>
        Read(Card(Split, "Sorcery // Sorcery", "", "{W/B}{W/B} // {4}{W}{B}", 8) with
        {
            Layout = "split",
            CardFaces =
            [
                new ScryfallFaceData { Name = "Revival", TypeLine = "Sorcery", ManaCost = "{W/B}{W/B}", OracleText = Front },
                new ScryfallFaceData { Name = "Revenge", TypeLine = "Sorcery", ManaCost = "{4}{W}{B}", OracleText = Back + tail },
            ],
        }, rules);

    [Fact]
    public void Bind_StaleOrDisabled_DoesNotOfferFreeTutorOrSplitMode()
    {
        GoldfishCardRules Off(string card) => LocalRules(JsonSerializer.Serialize(new { card, enabled = false }));
        foreach (var card in new[]
        {
            Read(Card(Intent, "Sorcery", IntentText, "{1}{B}", 2), Off(Intent)),
            Read(Card(Intent, "Sorcery", IntentText.Replace("a creature.", "a land."), "{1}{B}", 2)),
            Read(Card(Beseech, "Sorcery", BeseechText, "{1}{B}{B}{B}", 4), Off(Beseech)),
            Read(Card(March, "Instant", MarchText, "{X}{B}", 1), Off(March)),
            Read(Card(March, "Instant", MarchText + " Draw a card.", "{X}{B}", 1)),
            ReadRevenge(" Draw a card."),
            ReadRevenge(rules: Off(Split)),
        })
        {
            Assert.Null(card.Search);
            Assert.Null(card.SpellMode);
            Assert.Null(GoldfishPlayer.ModelFor(card.Name));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_TutorCosts_SacrificesOnlyForRequiredAdditionalCost(bool bargain)
    {
        var spell = bargain ? ReadBeseech() : ReadIntent();
        var deck = Deck([Blank], [spell]);
        var game = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var p = game.Player!;
        p.Open();
        int before = p.Hand.Count;
        Assert.Equal(bargain, p.MayCast(1));
        var large = new GoldfishPlayer.Permanent(Crew(5), -1, 0, false, false, 5);
        var small = new GoldfishPlayer.Permanent(Crew(2), -1, 0, false, false, 2);
        p.Board.AddRange([large, small]);
        Assert.True(p.Cast(1, free: true));
        Assert.Equal(!bargain, small.Removed);
        Assert.False(large.Removed);
        Assert.Equal(before, p.Hand.Count);
    }

    [Fact]
    public void Cast_IntentCountered_SacrificeAlreadyPaidAndNoSearch()
    {
        bool paid = false;
        Run(ReadIntent(), true, (seat, pilot) =>
        {
            var p = seat.Player;
            seat.Game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            TableTestDecks.AddCreature(seat, Crew(2));
            int before = p.Hand.Count;
            Assert.False(p.Cast(1, free: true));
            Assert.True(paid);
            Assert.Empty(p.Board);
            Assert.Equal(before - 1, p.Hand.Count);
            Assert.Equal(StackOutcome.Countered, pilot!.RootOutcome);
        }, seat => paid |= !seat.Player.Hand.Contains(1) && seat.Player.Board.Count == 0, counter: true);
    }

    [Fact]
    public void Cast_LocalCreatureSacrifice_ReservesManaCreatureAndCanTapIt()
    {
        const string name = "Costly Lesson";
        var rules = LocalRules(JsonSerializer.Serialize(new
        {
            card = name,
            note = "Search for one card.",
            spellMode = new
            {
                type = "sorcery",
                lines = IntentText.Split('\n'),
                action = "searchToHand",
                additionalCost = "sacrificeCreature",
                policy = "lowestManaValue",
            },
        }));
        var source = Read(Card(name, "Sorcery", IntentText, "{1}{B}", 2), rules);
        var creature = Crew(1) with { SacrificeMana = new Mana(ManaColor.Black, 2) };
        var deck = Deck([Blank], [source, creature]) with { CardRules = rules };
        var game = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var p = game.Player!;
        p.Open();
        Assert.True(p.Cast(2, free: true));
        Assert.True(p.TrySelectSpellTarget(source, out var reserved));
        Assert.Same(Assert.Single(p.Board), reserved);
        Assert.False(p.Mana.PayForSpell(source, reserved, source.CastingCost, 0));
        Assert.False(reserved!.Removed);
        p.Mana.Float(new Mana(ManaColor.Black, 2));
        Assert.True(p.Mana.PayForSpell(source, reserved, source.CastingCost, 0));
        Assert.False(reserved.Removed);
        Assert.True(p.Cast(1, modeTarget: reserved));
        Assert.True(reserved.Removed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_March_UsesPaidXAndRespectsIndestructible(bool stack)
    {
        Run(ReadMarch(), stack, (seat, _) =>
        {
            var p = seat.Player;
            Assert.False(p.MayCast(1));
            var victim = TableTestDecks.AddCreature(seat.Game.Seats[1], Crew(2));
            victim.TemporaryIndestructible = true;
            var cost = p.CostToPay(1, out int tax);
            Assert.Equal(2, cost.Generic);
            p.Mana.Float(new Mana(ManaColor.Black, 3));
            Assert.True(p.Mana.Pay(cost, tax));
            Assert.True(p.Cast(1));
            Assert.Equal(42, seat.Life);
            Assert.False(victim.Removed);
        });
    }

    [Fact]
    public void Cast_MarchForFree_XIsZero()
    {
        Run(ReadMarch(), true, (seat, _) =>
        {
            var victim = TableTestDecks.AddCreature(seat.Game.Seats[1], Crew(1));
            Assert.True(seat.Player.Cast(1, free: true));
            Assert.False(victim.Removed);
            Assert.Equal(40, seat.Life);
        });
    }

    [Fact]
    public void Cast_MarchTargetRemoved_NoRetargetOrLife()
    {
        bool responded = false;
        Run(ReadMarch(), true, (seat, pilot) =>
        {
            TableTestDecks.AddCreature(seat.Game.Seats[1], Crew(2));
            var other = TableTestDecks.AddCreature(seat.Game.Seats[2], Crew(1));
            Assert.False(seat.Player.Cast(1));
            Assert.True(responded);
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot!.RootOutcome);
            Assert.False(other.Removed);
            Assert.Equal(40, seat.Life);
        }, seat =>
        {
            if (!responded && !seat.Player.Hand.Contains(1))
            {
                responded = true;
                var player = seat.Game.Seats[1].Player;
                player.Remove(Assert.Single(player.Board));
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_SplitMode_PaysSixAndHalvesOneOpposingLifeTotalRoundedUp(bool stack)
    {
        Run(ReadRevenge(), stack, (seat, _) =>
        {
            var p = seat.Player;
            var rival = seat.Game.Seats[1];
            rival.Life = 43;
            var cost = p.CostToPay(1, out int tax);
            Assert.Equal(4, cost.Generic);
            p.Mana.Float(new Mana(ManaColor.Black, 5));
            Assert.False(p.Mana.Pay(cost, tax, spend: false));
            p.Mana.Float(new Mana(ManaColor.White, 1));
            Assert.True(p.Mana.Pay(cost, tax));
            Assert.True(p.Cast(1));
            Assert.Equal(80, seat.Life);
            Assert.Equal(21, rival.Life);
            Assert.Equal(40, seat.Game.Seats[2].Life);
        });
    }

    [Fact]
    public void Cast_SplitTargetGainsProtection_CancelsLifeGain()
    {
        bool responded = false;
        Run(ReadRevenge(), true, (seat, pilot) =>
        {
            seat.Game.Seats[1].Life = 50;
            Assert.False(seat.Player.Cast(1, free: true));
            Assert.True(responded);
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot!.RootOutcome);
            Assert.Equal(40, seat.Life);
            Assert.Equal(50, seat.Game.Seats[1].Life);
            Assert.Equal(40, seat.Game.Seats[2].Life);
        }, seat =>
        {
            if (!responded && !seat.Player.Hand.Contains(1))
            {
                responded = true;
                seat.Game.Seats[1].ProtectedUntilUntap = true;
            }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Cast_CopyMarch_PreservesAnnouncedXAndCombinesDamage(bool stack, bool free)
    {
        Run(ReadMarch(), stack, (seat, _) =>
        {
            var player = seat.Player;
            var victim = TableTestDecks.AddCreature(seat.Game.Seats[1], Crew(4));
            Assert.True(player.Cast(2, free: true));
            if (!free)
            {
                player.Mana.Float(new Mana(ManaColor.Black, 3));
                Assert.True(player.Mana.Pay(player.CostToPay(1, out int tax), tax));
            }
            Assert.True(player.Cast(1, free: free));
            Assert.Equal(!free, victim.Removed);
            Assert.Equal(free ? 40 : 44, seat.Life);
            Assert.Equal(2, player.SpellsCastThisTurn);
        }, partner: CopySpell());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_CopyIntent_SearchesTwiceAndSacrificesOnlyOnce(bool stack)
    {
        Run(ReadIntent(), stack, (seat, _) =>
        {
            var player = seat.Player;
            var victim = TableTestDecks.AddCreature(seat, Crew(2));
            Assert.True(player.Cast(2, free: true));
            int library = player.Library.Length;
            int hand = player.Hand.Count;
            Assert.True(player.Cast(1, free: true));

            Assert.True(victim.Removed);
            Assert.Equal(library - 2, player.Library.Length);
            Assert.Equal(hand + 1, player.Hand.Count);
            Assert.Equal(2, player.SpellsCastThisTurn);
        }, partner: CopySpell());
    }

    [Fact]
    public void ResolveComboPieces_CopiedRevenge_BothHalveTheSameRival()
    {
        var game = Solo(ReadRevenge(), CopySpell());
        var player = game.Player!;
        game.Rivals[0].Life = 44;
        Assert.True(player.Cast(2, free: true));

        Assert.True(player.Driver.ResolveComboPieces([1], null, []));

        Assert.Equal(11, game.Rivals[0].Life);
        Assert.Equal(40, game.Rivals[1].Life);
        Assert.Equal(40, game.Rivals[2].Life);
    }

    [Fact]
    public void ResolveComboPieces_NoSacrifice_LeavesIntentInHand()
    {
        var player = Solo(ReadIntent(), Blank).Player!;
        Assert.False(player.Driver.ResolveComboPieces([1], null, []));
        Assert.Contains(1, player.Hand);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckCombo_IntentProtectsRequiredCreature_OnlyPaysWithSpareCreature(bool spare)
    {
        var creature = Crew(1);
        Run(ReadIntent(), true, (seat, _) =>
        {
            var player = seat.Player;
            player.Hand.Remove(2);
            var required = new GoldfishPlayer.Permanent(creature, 2, 0, false, false, 1);
            player.Board.Add(required);
            var other = new GoldfishPlayer.Permanent(Crew(3), -1, 0, false, false, 3);
            if (spare)
            {
                player.Board.Add(other);
            }
            player.Mana.Float(new Mana(ManaColor.Black, 2));

            player.Policy.CheckCombo();

            Assert.False(required.Removed);
            Assert.Equal(spare, other.Removed);
            Assert.Equal(!spare, player.Hand.Contains(1));
            Assert.Equal(!spare, player.Mana.Pay(ReadIntent().CastingCost, spend: false));
            Assert.Equal(spare, seat.FirstCatalogComboAttemptTurn is not null);
        }, partner: creature, combo: new GoldfishCombo([creature.Name, Intent]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResolveComboPieces_IgnitionAfterPermanent_RequiresLegalCreatureBeforeCommitting(bool creature)
    {
        var first = creature ? Crew(4) : Blank with { IsPermanent = true, IsCreature = false };
        var ignition = Read(Card("Chandra's Ignition", "Sorcery",
            "Target creature you control deals damage equal to its power to each other creature and each opponent.", "{3}{R}{R}", 5));
        var game = Solo(first, ignition);
        var player = game.Player!;

        Assert.Equal(creature, player.Driver.ResolveComboPieces([1, 2], null, []));
        if (creature)
        {
            Assert.Contains(player.Board, piece => piece.Id == 1);
            Assert.All(game.Rivals, rival => Assert.Equal(36, rival.Life));
        }
        else
        {
            Assert.Contains(1, player.Hand);
            Assert.Contains(2, player.Hand);
        }
    }

    [Fact]
    public void ResolveComboPieces_HeldCharmWithoutTableTarget_RemainsInHand()
    {
        var player = Solo(TableModalRemovalTests.Interaction("Izzet Charm"), Blank).Player!;
        Assert.False(player.Driver.ResolveComboPieces([1], null, []));
        Assert.Contains(1, player.Hand);
    }

    private static GoldfishGame Solo(GoldfishCard spell, GoldfishCard partner)
    {
        var game = new GoldfishGame(Deck([Blank], [spell, partner]), PodProfile.ForBracket(3), 7, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true, RivalAnswers = [[], [], []] });
        game.Player!.Open();
        return game;
    }

    private static GoldfishCard CopySpell() => Read(Card("Galvanic Iteration", "Instant",
        "When you next cast an instant or sorcery spell this turn, copy that spell. You may choose new targets for the copy.",
        "{U}{R}", 2));

    private static GoldfishCard Crew(int size) => TableTestDecks.Creature("Crew", size) with { ManaValue = size, Toughness = size };
    private static GoldfishCard Read(ScryfallCardData card, GoldfishCardRules? rules = null)
    {
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = card, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(library);
    }

    private static void Run(GoldfishCard card, bool stack, Action<TableGame.Seat, GoldfishStackPilot?> check,
        Action<TableGame.Seat>? priority = null, bool counter = false, GoldfishCard? partner = null, GoldfishCombo? combo = null)
    {
        TableGame.Seat? current = null;
        var answer = TableAnswerTestDecks.Interaction("Counter target spell.");
        StackAnswer[] answers = counter ? [new StackAnswer(1, 1, 1)] : [];
        var pilot = stack ? new GoldfishStackPilot(answers)
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (current is not null)
                {
                    priority?.Invoke(current);
                }
            },
        } : null;
        var game = new TableGame([Deck([Blank], [card, partner ?? Blank], combo is null ? [] : [combo]), Deck([Blank], [answer]), Deck([Blank], []), Deck([Blank], [])],
            7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                current = seat;
                check(seat, pilot);
                current = null;
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
