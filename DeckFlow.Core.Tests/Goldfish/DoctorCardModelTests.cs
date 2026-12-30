using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises the Doctor's historic and artifact effects through table play.</summary>
public sealed class DoctorCardModelTests
{
    /// <summary>Spot counts itself and other legendary entries, without responding to ordinary creatures.</summary>
    [Fact]
    public void Resolve_SpotAndLegendaryEntries_MakesFoodForEachLegend()
    {
        Play([Creature("Spot, Felis catus", 2) with { IsLegendary = true },
            Creature("Friend", 3) with { IsLegendary = true }, Creature("Visitor", 1)], player =>
        {
            player.Resolve(1);
            player.Resolve(2);
            player.Resolve(3);
            Assert.Equal(2, player.TokenCount(GoldfishTokenType.Food));
        });
    }

    /// <summary>Oko's loyalty ability cannot be activated in both main phases.</summary>
    [Fact]
    public void Activate_OkoTwiceInOneTurn_MakesOneFood()
    {
        Play([Spell("Oko, Thief of Crowns", 3) with { IsPermanent = true }], player =>
        {
            player.Resolve(1);
            player.Policy.Activate();
            player.Policy.Activate();
            Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
            Assert.Equal(2, player.Board[0].LoyaltyCounters);
        });
    }

    /// <summary>Each token maker creates an artifact creature and includes it in its own power.</summary>
    [Theory]
    [InlineData("Urza, Lord High Artificer", 1)]
    [InlineData("Thousand Moons Smithy // Barracks of the Thousand", 2)]
    public void Resolve_ArtifactCreatureFactory_CreatesOneScaledToken(string name, int power)
    {
        Play([Creature(name, 1)], player =>
        {
            player.Resolve(1);
            var token = Assert.Single(player.Board, p => p.Id < 0);
            Assert.True(token.Creature && token.Artifact);
            Assert.Equal(power, token.Power);
        });
    }

    /// <summary>Each Urza entry creates a distinct Construct whose size follows current artifact count.</summary>
    [Fact]
    public void Resolve_UrzaEntersAgain_CreatesAnotherConstructAndResizesBoth()
    {
        Play([Creature("Urza, Lord High Artificer", 1)], player =>
        {
            player.Resolve(1);
            player.ReturnToHand(player.Board.Single(p => p.Id == 1));
            player.Hand.Remove(1);
            player.Resolve(1);
            var tokens = player.Board.Where(p => p.Id < 0).ToArray();
            Assert.Equal(2, tokens.Length);
            Assert.All(tokens, token => Assert.Equal(2, token.Power));
            player.Remove(tokens[0]);
            Assert.Equal(1, tokens[1].Power);
            Assert.Equal(1, GoldfishEffects.Toughness(player, tokens[1]));
        });
    }

    /// <summary>Surplus mana can transmute Drift for a three-drop, without casting it.</summary>
    [Fact]
    public void Activate_DriftWithMana_TradesForThreeDrop()
    {
        Play([Creature("Drift of Phantasms", 0), Blank, Blank, Blank, Blank, Blank, Blank,
            Spell("Target", 3) with { ManaValue = 3 }], player =>
        {
            player.Mana.Float(new Mana(ManaColor.Blue, 3));
            player.Policy.Activate();
            Assert.DoesNotContain(1, player.Hand);
            Assert.Contains(8, player.Hand);
        });
    }

    /// <summary>Runs the action on the first seat with a known seven-card opener.</summary>
    private static void Play(GoldfishCard[] cards, Action<GoldfishPlayer> check)
    {
        var decks = Create();
        decks[2] = Deck([Blank], cards);
        TableGame game = new(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        bool invoked = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                check(seat.Player);
                invoked = true;
            }
        });
        Assert.True(invoked);
    }
}
