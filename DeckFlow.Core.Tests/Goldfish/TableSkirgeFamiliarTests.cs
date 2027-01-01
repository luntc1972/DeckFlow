using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Find-then-activate payment with Skirge Familiar.</summary>
public sealed class TableSkirgeFamiliarTests
{
    private static readonly GoldfishCard Skirge = Read("Skirge Familiar", "Creature",
        "Flying\nDiscard a card: Add {B}.", "{4}{B}", 5);
    private static readonly GoldfishCard Feast = Read("Feast of Sanity", "Enchantment",
        "Whenever you discard a card, this enchantment deals 1 damage to any target and you gain 1 life.", "{3}{B}", 4);
    private static readonly GoldfishCard Spell = Read("Black threat", "Creature", "", "{B}{B}", 2);
    private static readonly GoldfishCard Piece = Read("Reserved piece", "Creature", "", "{B}", 1);
    private static readonly GoldfishCard Link = Read("Missing piece", "Creature", "", "{B}", 1);

    /// <summary>The pilot can spend spare cards before casting with an untapped or tapped, just-entered Skirge.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CastNext_SkirgeMana_RequiresEnoughSpareCardsWithoutUsingComboPiece(bool enough)
    {
        TableGame game = Game(win: false);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = caster.Player;
            var skirge = Add(player, Skirge, 1, game.Turn);
            skirge.Tapped = true;
            Add(player, Feast, 2, game.Turn);
            player.Hand.Clear();
            player.Hand.AddRange(enough ? [3, 4, 6, 7] : [3, 4, 6]);

            if (!enough)
            {
                Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());
                Assert.Equal(new[] { 3, 4, 6 }, player.Hand);
                Assert.Equal(40, caster.Life);
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(41, caster.Life);
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(42, caster.Life);
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Contains(player.Board, piece => piece.Card == Spell);
            Assert.Equal(new[] { 4 }, player.Hand);
            Assert.True(skirge.Tapped);
        });
    }

    /// <summary>Speculative discard mana cannot fund a reserve that requires untapped sources.</summary>
    [Fact]
    public void CanPayAfterSkirge_ReserveNeedsPersistentMana_LeavesHandUnchanged()
    {
        TableGame game = Game(win: false);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = caster.Player;
            Add(player, Skirge, 1, game.Turn);
            player.Hand.Clear();
            player.Hand.AddRange([3, 6, 7]);
            var black = Piece.CastingCost;
            Assert.False(player.Mana.CanPayAfterSkirge(black, reserve: black, excluded: 3));
            Assert.True(player.Mana.CanPayAfterSkirge(black, excluded: 3));
            Assert.Equal(new[] { 3, 6, 7 }, player.Hand);
            Assert.Equal(0, player.Mana.Available);
            Assert.Equal(0, player.DiscardManaActivations);
        });
    }

    /// <summary>Skirge can fund the spell only when the pilot can afford the Talisman's damage.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(40, true)]
    public void TryActivateDiscardManaFor_SkirgeWithTalisman_RequiresSpendableLife(int life, bool canActivate) =>
        AssertDiscardManaWithTalisman(Skirge, life, canActivate);

    /// <summary>Bog Witch can fund the spell only when the pilot can afford the Talisman's damage.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(40, true)]
    public void TryActivateDiscardManaFor_BogWitchWithTalisman_RequiresSpendableLife(int life, bool canActivate) =>
        AssertDiscardManaWithTalisman(Read("Bog Witch", "Creature", "{B}, {T}, Discard a card: Add {B}{B}{B}.", "{2}{B}", 3),
            life, canActivate);

    /// <summary>Actual mana can pay for a known line once all protected pieces remain available.</summary>
    [Fact]
    public void CastNext_SkirgeMana_PaysForAvailableWinningCombo()
    {
        TableGame game = Game(win: true);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = caster.Player;
            Add(player, Skirge, 1, game.Turn);
            player.Hand.Clear();
            player.Hand.AddRange([4, 5, 6, 7]);
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            player.Policy.CastNext();
            Assert.All(game.Seats.Where(seat => seat != caster), seat => Assert.Equal(TableLossCause.Combo, seat.Loss?.Cause));
            Assert.Empty(player.Hand);
        });
    }

    /// <summary>Creates a deterministic table for the Skirge Familiar mana and discard cases.</summary>
    private static TableGame Game(bool win)
    {
        var decks = TableTestDecks.Create();
        GoldfishCard piece = win ? Piece : Read(Piece.Name, "Creature", "", "{W}", 1);
        decks[0] = Deck([Blank], [Skirge, Feast, Spell, piece, Link, Blank, Blank], new GoldfishCombo([Piece.Name, Link.Name]));
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }

    /// <summary>Checks planning and activation when the spell needs both discard mana and a colored Talisman payment.</summary>
    private static void AssertDiscardManaWithTalisman(GoldfishCard engine, int life, bool canActivate)
    {
        var talisman = Blank with
        {
            Name = "Talisman of Creativity",
            IsPermanent = true,
            Types = CardType.Artifact,
            PermanentMana = new Mana(ManaColor.Blue | ManaColor.Red | ManaColor.Colorless, 1),
        };
        var swamp = Land with { Name = "Swamp", LandMana = new Mana(ManaColor.Black, 1), LandTypes = ManaColor.Black };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [engine, talisman, Blank, swamp]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            caster.Life = life;
            var player = caster.Player;
            Add(player, engine, 1, 0);
            player.Resolve(2);
            player.EnterLand(4, false);
            player.Hand.Clear();
            player.Hand.Add(3);
            var cost = new Cost { Symbols = [new Symbol(ManaColor.Black), new Symbol(ManaColor.Black), new Symbol(ManaColor.Blue)] };

            Assert.Equal(canActivate, player.Mana.CanPayAfterDiscardMana(cost));
            Assert.Equal(canActivate, player.Mana.TryActivateDiscardManaFor(cost));
            if (!canActivate)
            {
                Assert.Equal(new[] { 3 }, player.Hand);
            }
        });
    }

    /// <summary>Places a fixture permanent on the battlefield for Skirge Familiar tests.</summary>
    private static GoldfishPlayer.Permanent Add(GoldfishPlayer player, GoldfishCard card, int id, int turn)
    {
        var permanent = new GoldfishPlayer.Permanent(card, id, turn, false, false, card.Power);
        player.Board.Add(permanent);
        return permanent;
    }

    /// <summary>Profiles the printed spell or permanent used to test Skirge Familiar.</summary>
    private static GoldfishCard Read(string name, string type, string text, string cost, int manaValue) =>
        Assert.Single(Profile(Card(name, type, text, cost, manaValue)).Library, card => card.Name == name);
}
