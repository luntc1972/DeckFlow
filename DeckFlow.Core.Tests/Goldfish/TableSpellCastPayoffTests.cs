using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Native instant and sorcery discounts and cast listeners.</summary>
public sealed class TableSpellCastPayoffTests
{
    private const string Discount = "Instant and sorcery spells you cast cost {1} less to cast.";
    private static readonly GoldfishCard Archmage = Read("Archmage of Runes", "Creature",
        Discount + "\nWhenever you cast an instant or sorcery spell, draw a card.", "{3}{U}{U}", 5);
    private static readonly GoldfishCard Spell = Read("Expensive draw", "Sorcery", "Draw two cards.", "{5}{U}", 6);
    private static readonly GoldfishCard Counter = Read("Counterspell", "Instant", "Counter target spell.", "{U}{U}", 2);

    /// <summary>A paid, discounted cast triggers a draw even when the original spell is countered.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_PaidCounteredInstantOrSorcery_ArchmageDrawsOnce(bool queued)
    {
        var decks = TableTestDecks.Create();
        var spell = queued ? Read("Expensive draw", "Instant", "Draw two cards.", "{5}{U}", 6) : Spell;
        var confessor = Read("Confessor", "Creature", "Whenever a player discards a card, you may gain 1 life.", "{W}", 1);
        decks[0] = Deck([Archmage], queued ? [spell, confessor] : [spell]);
        decks[1] = Deck([Blank], [Counter]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            player.Resolve(0);
            player.Hand.Clear();
            player.Hand.Add(1);
            player.Mana.Float(new Mana(ManaColor.Blue, 5));
            var defender = game.Seats[1].Player;
            defender.Hand.Clear();
            defender.Hand.Add(1);
            defender.Mana.Float(new Mana(ManaColor.Blue, 2));

            int library = player.Library.Length;
            Assert.Equal(GoldfishCardStatus.Full, Archmage.ReadingStatus);
            Assert.True(player.Mana.Pay(player.CostToPay(1, out int tax), tax));
            Assert.False(player.Cast(1));
            Assert.Equal(1, active.SpellsCountered);
            Assert.Equal(library - 1, player.Library.Length);
            Assert.Single(player.Hand);
            Assert.Equal(0, player.Mana.Available);
        });
    }

    /// <summary>Resolving an effect directly has no cast event.</summary>
    [Fact]
    public void Resolve_DirectResolution_DoesNotCountAsCast()
    {
        var deck = Deck([Archmage], [Spell]);
        var game = new GoldfishGame(deck, null, 7, 0, null, new GoldfishScript { KeepOpeningHand = true });
        var player = game.Player!;
        player.Open();
        player.Resolve(0);
        int library = player.Library.Length;

        player.Resolve(1);

        Assert.Equal(library - 2, player.Library.Length);
        Assert.Equal(0, player.CardsTakenFromOrigin);
    }

    [Theory]
    [InlineData(2, 3)]
    [InlineData(9, 0)]
    public void CostToPay_PrintedDiscount_ReducesOnlyGenericManaOnMatchingSpells(int discount, int remaining)
    {
        var source = Read("Another teacher", "Creature", Discount.Replace("{1}", $"{{{discount}}}"), "{R}", 1);
        var game = new GoldfishGame(Deck([source], [Spell, Archmage]), null, 1, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Player!;
        player.Open();
        player.Resolve(0);
        var cost = player.CostToPay(1, out _);
        Assert.Equal(remaining, cost.Generic);
        Assert.Single(cost.Symbols);
        Assert.Equal(3, player.CostToPay(2, out _).Generic);
    }

    [Fact]
    public void CostToPay_DiscountTier_RequiresCurrentCharge()
    {
        var source = Read("Study vessel", "Artifact — Spacecraft", "3+ | " + Discount, "{U}", 1);
        var game = new GoldfishGame(Deck([source], [Spell]), null, 1, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Player!;
        player.Open();
        player.Resolve(0);
        var ship = Assert.Single(player.Board);
        ship.Charge = 2;
        Assert.Equal(5, player.CostToPay(1, out _).Generic);
        ship.Charge = 3;
        Assert.Equal(4, player.CostToPay(1, out _).Generic);
    }

    /// <summary>Native exact discount wording does not imply a copy reader.</summary>
    [Fact]
    public void Profile_ExactWording_LeavesUnsupportedCopyListenerPartial()
    {
        var card = Read("Copy fixture", "Creature",
            Discount + "\nWhenever you cast or copy an instant or sorcery spell, draw a card.", "{3}{U}", 4);

        var effect = Assert.Single(card.Effects);
        Assert.Equal(EffectKind.SpellsCostLess, effect.Kind);
        Assert.Equal(GoldfishSpellFilter.InstantOrSorcery, effect.SpellFilter);
        Assert.Equal(GoldfishCardStatus.Partial, card.ReadingStatus);
    }

    /// <summary>Saved readings can express the spell-type union as one discount.</summary>
    [Fact]
    public void Read_SingleInstantOrSorceryFilter_AcceptsExistingEffectSchema()
    {
        var result = GoldfishReadingReader.Read("""
            [{"card":"Fixture","line":"Reduce some spells.","outcome":"approximate","reason":"Treat the supported reduction as one generic mana.",
              "effects":[{"kind":"spellsCostLess","trigger":"continuous","spells":"instantOrSorcery","amount":1}]}]
            """);

        Assert.Empty(result.Errors);
    }

    /// <summary>Builds a production profile from the printed text of a cast-trigger fixture card.</summary>
    private static GoldfishCard Read(string name, string type, string oracle, string cost, int manaValue) =>
        Assert.Single(Profile(Card(name, type, oracle, cost, manaValue)).Library, card => card.Name == name);
}
