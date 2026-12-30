using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Explicit payment of Bog Witch's black seed, tap and discard costs.</summary>
public sealed class TableBogWitchTests
{
    private static readonly GoldfishCard Witch = Read("Bog Witch", "Creature", "{B}, {T}, Discard a card: Add {B}{B}{B}.", "{2}{B}", 3);
    private static readonly GoldfishCard Feast = Read("Feast of Sanity", "Enchantment",
        "Whenever you discard a card, this enchantment deals 1 damage to any target and you gain 1 life.", "{3}{B}", 4);

    /// <summary>Black seed mana and a ready Witch are both necessary for the actual activation.</summary>
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void CastNext_BogWitchPaysSeedTapAndDiscard_DoesNotDoubleSpendTheSeedLand(bool ready, bool greenSpell, bool casts)
    {
        GoldfishCard target = Read("Bog payoff", "Creature", "", greenSpell ? "{G}{B}{B}" : "{B}{B}{B}", 3);
        var land = new GoldfishCard
        {
            Name = greenSpell ? "Bayou" : "Swamp",
            IsLand = true,
            EntersUntapped = true,
            LandMana = new Mana(greenSpell ? ManaColor.Green | ManaColor.Black : ManaColor.Black, 1),
        };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Witch, Feast, target, Blank, land]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = caster.Player;
            var witch = new GoldfishPlayer.Permanent(Witch, 1, ready ? 0 : game.Turn, false, false, 1);
            player.Board.Add(witch);
            player.Board.Add(new GoldfishPlayer.Permanent(Feast, 2, game.Turn, false, false, 0));
            player.EnterLand(5, false);
            var seed = Assert.Single(player.Board, piece => piece.Land);
            player.Hand.Clear();
            player.Hand.AddRange([3, 4]);

            Assert.Equal(casts ? GoldfishCastResult.Progress : GoldfishCastResult.None, player.Policy.CastNext());
            Assert.Equal(casts, witch.Tapped);
            Assert.Equal(casts, seed.Tapped);
            Assert.Equal(casts ? 41 : 40, caster.Life);
            if (casts)
            {
                Assert.Equal(new[] { 3 }, player.Hand);
                Assert.Equal(3, player.Mana.Available);
                Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
                Assert.Contains(player.Board, piece => piece.Card == target);
            }
            else
            {
                Assert.Equal(new[] { 3, 4 }, player.Hand);
            }
        });
    }

    /// <summary>Profiles the supplied printed Bog Witch fixture text through the production reader.</summary>
    private static GoldfishCard Read(string name, string type, string text, string cost, int manaValue) =>
        Assert.Single(Profile(Card(name, type, text, cost, manaValue)).Library, card => card.Name == name);
}
