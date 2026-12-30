using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks life, permanent and graveyard dependencies of the four decks' mana sources.</summary>
public sealed class ManaCardModelTests
{
    /// <summary>Forecasting is side-effect free. Only a colored payment costs life.</summary>
    [Theory]
    [InlineData("Talisman of Creativity", ManaColor.Red)]
    [InlineData("Talisman of Progress", ManaColor.Blue)]
    [InlineData("Talisman of Hierarchy", ManaColor.Black)]
    public void Pay_Talisman_ChargesOnlyCommittedColoredPayments(string name, ManaColor color)
    {
        Play([Blank with { Name = name, IsPermanent = true, Types = CardType.Artifact,
            PermanentMana = new Mana(color | ManaColor.Colorless, 1) }], seat =>
        {
            var player = seat.Player;
            player.Resolve(1);
            var cost = new Cost { Symbols = [new Symbol(color)] };
            Assert.True(player.Mana.Pay(cost, spend: false));
            Assert.Equal(40, seat.Life);
            Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
            Assert.Equal(40, seat.Life);
            player.Board[0].Tapped = false;
            Assert.True(player.Mana.Pay(cost));
            Assert.Equal(39, seat.Life);
        });
    }

    /// <summary>Spending one counter retains the other counter on the artifact.</summary>
    [Fact]
    public void Pay_PentadPrism_SpendsCountersIndividually()
    {
        Play([Blank with { Name = "Pentad Prism", IsPermanent = true, Types = CardType.Artifact }], seat =>
        {
            var player = seat.Player;
            player.Resolve(1);
            player.Board[0].Charge = 2;
            Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
            Assert.Equal(1, player.Board[0].Charge);
            Assert.False(player.Board[0].Tapped);
            Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
            Assert.False(player.Mana.Pay(new Cost { Generic = 1 }));
        });
    }

    /// <summary>A creature is required and sacrificed on cast, before resolving the mana effect.</summary>
    [Fact]
    public void Cast_CullingTheWeak_PaysCreatureCostBeforeMana()
    {
        Play([Spell("Culling the Weak", 0), Creature("Victim", 1)], seat =>
        {
            var player = seat.Player;
            Assert.False(player.Cast(1));
            player.Hand.Remove(2);
            player.Resolve(2);
            Assert.True(player.Cast(1));
            Assert.Empty(player.Board);
            Assert.Equal(4, player.Mana.Available);
        });
    }

    /// <summary>The Drum can tap a creature before it loses summoning sickness.</summary>
    [Fact]
    public void Pay_DrumAndFreshCreature_TapsBothForOneMana()
    {
        Play([Blank with { Name = "Springleaf Drum", IsPermanent = true, Types = CardType.Artifact },
            Creature("Fresh", 1)], seat =>
        {
            var player = seat.Player;
            player.Resolve(1);
            Assert.Equal(0, player.Mana.Available);
            player.Resolve(2);
            Assert.True(player.Mana.Pay(new Cost { Symbols = [new Symbol(ManaColor.Blue)] }));
            Assert.All(player.Board, p => Assert.True(p.Tapped));
            Assert.Equal(0, player.Mana.Available);
        });
    }

    /// <summary>Threshold counts any card while Songs counts only creature cards.</summary>
    [Fact]
    public void Cast_RitualsWithSevenCardsInGraveyard_UseDifferentCounts()
    {
        Play([Spell("Cabal Ritual", 0), Spell("Songs of the Damned", 0), Creature("Creature", 1)], seat =>
        {
            var player = seat.Player;
            player.DiscardCard(3);
            player.MillFromTop(6);
            Assert.True(player.Cast(1));
            Assert.Equal(5, player.Mana.Available);
            Assert.True(player.Cast(2));
            Assert.Equal(6, player.Mana.Available);
        });
    }

    /// <summary>Rain does not sacrifice lands until the extra black mana is spent.</summary>
    [Fact]
    public void Pay_RainOfFilth_SacrificesTappedLandOnCommitOnly()
    {
        Play([Spell("Rain of Filth", 0), Land], seat =>
        {
            var player = seat.Player;
            player.Hand.Remove(2);
            player.EnterLand(2, forceTapped: true);
            Assert.True(player.Cast(1));
            var cost = new Cost { Symbols = [new Symbol(ManaColor.Black)] };
            Assert.True(player.Mana.Pay(cost, spend: false));
            Assert.Single(player.Board);
            Assert.True(player.Mana.Pay(cost));
            Assert.Empty(player.Board);
            Assert.Equal(0, player.Mana.Available);
        });
    }

    /// <summary>Runs a single scripted main phase with deterministic card ids.</summary>
    private static void Play(GoldfishCard[] opening, Action<TableGame.Seat> check)
    {
        var decks = Create();
        decks[2] = Deck([Blank], opening);
        TableGame game = new(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                check(seat);
            }
        });
    }
}
