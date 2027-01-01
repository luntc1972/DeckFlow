using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies that opponent draw taxes use spare mana and preserve the spell's payment state.</summary>
public sealed class GoldfishDrawTaxTests
{
    /// <summary>Rhystic Study cannot use the Island reserved for a counterspell.</summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void Cast_HeldCounterspell_PaysOnlyFromSpareMana(int islands, int draws) =>
        AssertHeldCounterspell(PrepareTable(), islands, draws);

    /// <summary>Esper Sentinel cannot use the Island reserved for a counterspell.</summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void Cast_EsperSentinel_HeldCounterspell_PaysOnlyFromSpareMana(int islands, int draws)
    {
        var sentinel = Profile(Card("Esper Sentinel", "Artifact Creature",
            "Whenever an opponent casts their first noncreature spell each turn, draw a card unless that player pays {X}, where X is this creature's power.",
            "{W}", 1) with
        { Power = "1", Toughness = "1" }).Library[0];

        AssertHeldCounterspell(PrepareTable(observerCard: sentinel), islands, draws);
    }

    /// <summary>Mana needed for a later combo spell cannot pay the current spell's draw tax.</summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void ResolveComboPieces_SecondSpellNeedsOneMana_OnlySurplusCanPay(int mana, int draws)
    {
        var (observer, caster) = PrepareTable(Spell("Second", 1));
        caster.Player.Mana.Float(new Mana(ManaColor.Green, mana));
        int before = observer.Hand.Count;

        Assert.True(caster.Player.Driver.ResolveComboPieces([1, 2], null, []));

        Assert.Equal(2, caster.Player.SpellsCastThisTurn);
        Assert.Equal(before + draws, observer.Hand.Count);
        Assert.Equal(0, caster.Player.Mana.Available);
    }

    /// <summary>A draw tax cannot tap the only mana creature when the combo needs it untapped.</summary>
    [Fact]
    public void ResolveComboPieces_OnlyManaSourceIsRequiredTapPiece_LeavesItUntapped()
    {
        var manaCreature = Body("Combo mana creature", 1, 1) with
        {
            HasHaste = true,
            PermanentMana = new Mana(ManaColor.Green, 1),
        };
        var (observer, caster) = PrepareTable(manaCreature);
        var player = caster.Player;
        player.Hand.Remove(2);
        player.Resolve(2);
        var piece = Assert.Single(player.Board);
        Assert.Equal(1, player.Mana.Available);
        int before = observer.Hand.Count;

        Assert.True(player.Driver.ResolveComboPieces([1], [piece], [piece.Id]));

        Assert.False(piece.Tapped);
        Assert.Equal(before + 1, observer.Hand.Count);
    }

    /// <summary>A tax paid with colorless mana preserves the two colors spent on the spell.</summary>
    [Fact]
    public void Cast_TaxPaidFromSpareMana_PreservesSpellPaidColorCount()
    {
        var spell = Profile(Card("Two-color spell", "Sorcery", "", "{U}{G}", 2)).Library[0];
        var prism = Blank with { Name = "Pentad Prism", IsPermanent = true, Types = CardType.Artifact };
        var (observer, caster) = PrepareTable(prism, first: spell);
        var player = caster.Player;
        player.Mana.Float(new Mana(ManaColor.Blue, 1));
        player.Mana.Float(new Mana(ManaColor.Green, 1));
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        int before = observer.Hand.Count;

        Assert.True(player.Mana.Pay(player.CostToPay(1, out int tax), tax));
        Assert.True(player.Cast(1));

        Assert.Equal(before, observer.Hand.Count);
        Assert.Equal(2, player.Mana.PaidColorCount);
    }

    /// <summary>Paying a draw tax preserves the protection granted by Delighted Halfling's mana.</summary>
    [Fact]
    public void TakeFromOrigin_TaxPaidFromSpareMana_PreservesLegendaryPaymentProtection()
    {
        var legend = Profile(Card("Legend", "Legendary Creature", "", "{U}", 1)).Library[0];
        var halfling = Profile(Card("Delighted Halfling", "Creature — Halfling Citizen",
            "{T}: Add {C}.\n{T}: Add one mana of any color. Spend this mana only to cast a legendary spell, and that spell can't be countered.",
            "{G}", 1) with
        { ProducedMana = ["W", "U", "B", "R", "G", "C"] }).Library[0] with
        { HasHaste = true };
        var (observer, caster) = PrepareTable(halfling, first: legend);
        var player = caster.Player;
        player.Hand.Remove(2);
        player.Resolve(2);
        player.Mana.Float(new Mana(ManaColor.Red, 1));
        int before = observer.Hand.Count;

        Assert.True(player.Mana.Pay(player.CostToPay(1, out int tax), tax));
        player.TakeFromOrigin(1);
        var stackSpell = player.Mana.ApplyPaidSpellProtection(legend);

        Assert.Equal(before, observer.Hand.Count);
        Assert.True(TableCounterspell.CannotBeCountered(stackSpell));
    }

    /// <summary>An Island with no answer to hold pays the tax and prevents the rival's draw.</summary>
    [Fact]
    public void Cast_NoHeldAnswer_PaysTaxFromSpareIsland()
    {
        var (observer, caster) = PrepareTable(Blank);
        caster.OwnTurns = 4;
        var player = caster.Player;
        player.Hand.Remove(3);
        player.EnterLand(3, forceTapped: false);
        Assert.Null(player.Policy.TableReserve());
        int before = observer.Hand.Count;

        Assert.True(player.Cast(1));

        Assert.Equal(before, observer.Hand.Count);
        Assert.True(Assert.Single(player.Board).Tapped);
    }

    /// <summary>Checks the draw and confirms that exactly one Island remains available for the answer.</summary>
    private static void AssertHeldCounterspell((GoldfishPlayer Observer, TableGame.Seat Caster) table, int islands, int draws)
    {
        var (observer, caster) = table;
        caster.OwnTurns = 4;
        var player = caster.Player;
        for (int id = 3; id < 3 + islands; id++)
        {
            player.Hand.Remove(id);
            player.EnterLand(id, forceTapped: false);
        }
        Assert.NotNull(player.Policy.TableReserve());
        int before = observer.Hand.Count;

        Assert.True(player.Cast(1));

        Assert.Equal(before + draws, observer.Hand.Count);
        Assert.NotNull(player.Policy.TableReserve());
        Assert.Single(player.Board, p => p.Land && !p.Tapped);
    }

    /// <summary>Opens a deterministic table with the draw-tax card on the rival's battlefield.</summary>
    private static (GoldfishPlayer Observer, TableGame.Seat Caster) PrepareTable(
        GoldfishCard? second = null, GoldfishCard? observerCard = null, GoldfishCard? first = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [first ?? Spell("Test", 0), second ?? Interaction("Counter target spell."), Island, Island]);
        decks[2] = Deck([Blank], [observerCard ?? Profile(Card("Rhystic Study", "Enchantment",
            "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.", "{2}{U}", 3)).Library[0]]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var observer = game.Seats[2].Player;
        observer.Open();
        observer.Hand.Remove(1);
        observer.Resolve(1);
        game.Seats[0].Player.Open();
        return (observer, game.Seats[0]);
    }
}
