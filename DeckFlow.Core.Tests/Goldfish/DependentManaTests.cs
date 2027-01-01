using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.ForecastGapTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks ritual plans and combo taxes against mana that remains available after payment.</summary>
public sealed class DependentManaTests
{
    private static readonly GoldfishCard Culling = Read("Culling the Weak", "Instant",
        "As an additional cost to cast this spell, sacrifice a creature.\nAdd {B}{B}{B}{B}.", "{B}", 1);
    private static readonly GoldfishCard Drum = Read("Springleaf Drum", "Artifact",
        "{T}, Tap an untapped creature you control: Add one mana of any color.", "{1}", 1);
    private static readonly GoldfishCard Opal = Read("Mox Opal", "Legendary Artifact",
        "Metalcraft — {T}: Add one mana of any color. Activate only if you control three or more artifacts.", "{0}");
    private static readonly GoldfishCard Urza = Read("Urza, Lord High Artificer", "Legendary Creature — Human Artificer",
        "When Urza enters, create a 0/0 colorless Construct artifact creature token with "
        + "\"This token gets +1/+1 for each artifact you control.\"\nTap an untapped artifact you control: Add {U}.\n"
        + "{5}: Shuffle your library, then exile the top card. Until end of turn, you may play that card without paying its mana cost.",
        "{2}{U}{U}", 4, 1, 4);
    private static readonly GoldfishCard Myr = Read("Myr Retriever", "Artifact Creature — Myr",
        "When this creature dies, return another target artifact card from your graveyard to your hand.", "{2}", 2, 1, 1);

    /// <summary>Excludes sources whose mana depends on the creature Culling will sacrifice.</summary>
    [Theory]
    [InlineData("Blood Pet", false)]
    [InlineData("Grim Haruspex", false)]
    [InlineData("Urza, Lord High Artificer", false)]
    [InlineData("Mox Opal", false)]
    [InlineData("Blood Pet", true)]
    [InlineData("Mox Opal", true)]
    public void CastNext_CullingTheWeak_PreservesManaDependencies(string source, bool shouldCast)
    {
        var victim = source switch
        {
            "Blood Pet" => Read("Blood Pet", "Creature — Thrull", "Sacrifice this creature: Add {B}.", "{B}", 1, 1, 1),
            "Grim Haruspex" => Read("Grim Haruspex", "Creature — Human Wizard",
                "Morph {B}\nWhenever another nontoken creature you control dies, draw a card.", "{2}{B}", 3, 3, 2),
            _ => Myr,
        };
        GoldfishCard[] board = source switch
        {
            // The Swamp pays for Culling. After Blood Pet dies, the Bears can tap with the
            // Drum for {U}. Three of Culling's four black mana cover {2}{B}.
            "Blood Pet" when shouldCast => [Drum, victim, Read("Grizzly Bears", "Creature — Bear", "", "{1}{G}", 2, 2, 2)],
            "Blood Pet" or "Grim Haruspex" => [Drum, victim],
            "Urza, Lord High Artificer" => [Urza, victim],
            _ => OpalBoard(victim, shouldCast),
        };
        bool genericPayoff = source == "Grim Haruspex";
        var payoff = Read("Test Payoff", "Creature — Beast", "", genericPayoff ? "{6}" : "{2}{U}{B}",
            genericPayoff ? 6 : 4, 5, 5);

        RunScenario([Culling, payoff], genericPayoff ? [Swamp, Swamp] : [Swamp], board, null, (pilot, _) =>
        {
            var player = pilot.Player;
            if (source == "Urza, Lord High Artificer")
            {
                // Set up a board where Urza has exactly one artifact to tap for blue.
                foreach (var token in player.Board.Where(p => p.Id < 0).ToArray())
                {
                    player.Remove(token);
                }
                Assert.Equal(victim, Assert.Single(player.Board, p => p.Artifact).Card);
            }

            var creature = Assert.Single(player.Board, p => p.Card == victim);
            int casts = player.SpellsCastThisTurn;
            int expectedCasts = shouldCast ? 2 : 0;
            var result = player.Policy.CastNext();
            int actualCasts = player.SpellsCastThisTurn - casts;

            Assert.True(actualCasts == expectedCasts,
                $"The ritual plan must cast exactly {expectedCasts} spells. Actual: {actualCasts}.");
            Assert.Equal(shouldCast, result == GoldfishCastResult.Progress);
            Assert.Equal(shouldCast ? Array.Empty<int>() : [1, 2], player.Hand.ToArray());
            Assert.Equal(shouldCast, creature.Removed);
            Assert.Equal(!shouldCast, player.Board.Contains(creature));
            Assert.Equal(shouldCast, player.Board.Exists(p => p.Card == payoff));
            Assert.Equal(40.0, pilot.Life);
            Assert.Null(pilot.Loss);
        });
    }

    private static GoldfishCard[] OpalBoard(GoldfishCard victim, bool extraArtifact)
    {
        var relic = Read("Darksteel Relic", "Artifact", "Indestructible", "{0}");
        var spellbook = Read("Spellbook", "Artifact", "You have no maximum hand size.", "{0}");
        // The Swamp pays for Culling. With Spellbook, three artifacts remain after the
        // Myr dies. Opal makes {U}, and three of Culling's four black mana cover {2}{B}.
        return extraArtifact ? [Opal, relic, victim, spellbook] : [Opal, relic, victim];
    }

    /// <summary>Skips an empty Songs of the Damned when Dark Ritual can fund the payoff.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CastNext_EmptySongsOfTheDamned_UsesDarkRitual(bool hasSongs)
    {
        var songs = Read("Songs of the Damned", "Instant",
            "Add {B} for each creature card in your graveyard.", "{B}", 1);
        var payoff = Read("Test Payoff", "Creature — Beast", "", "{3}{B}{R}", 5, 5, 5);
        GoldfishCard[] hand = hasSongs ? [songs, DarkRitual, payoff] : [DarkRitual, payoff];

        RunScenario(hand, [Swamp, Swamp, Mountain], [], null, (pilot, _) =>
        {
            var player = pilot.Player;
            Assert.Empty(player.Graveyard);
            int casts = player.SpellsCastThisTurn;

            var result = player.Policy.CastNext();

            Assert.True(player.SpellsCastThisTurn == casts + 2 && player.Board.Exists(p => p.Card == payoff)
                && (!hasSongs || player.Hand.Contains(1)),
                "Dark Ritual and the payoff must be the only spells cast, and Songs must stay in hand.");
            Assert.Equal(GoldfishCastResult.Progress, result);
            Assert.Equal(hasSongs ? [1] : Array.Empty<int>(), player.Hand.ToArray());
            Assert.Equal(40.0, pilot.Life);
            Assert.Null(pilot.Loss);
        });
    }

    /// <summary>Pays Rhystic Study from spare lands when the pending pieces consume the blue mana.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolveComboPieces_RhysticStudy_UsesManaOutsideUnpayableAnswer(bool extraIslands)
    {
        var study = Read("Rhystic Study", "Enchantment",
            "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.", "{2}{U}", 3);
        var negate = Read("Negate", "Instant", "Counter target noncreature spell.", "{1}{U}", 2);
        var first = Read("First combo piece", "Enchantment", "", "{U}", 1);
        var second = Read("Second combo piece", "Artifact", "", "{U}", 1);
        var plains = BasicLand("Plains", "W");
        GoldfishCard[] lands = [Swamp, Swamp, Swamp, plains, plains, Island, Island];
        if (extraIslands)
        {
            lands = [.. lands, Island, Island];
        }

        RunScenario([first, second, negate], lands, [], study, (pilot, rival) =>
        {
            var player = pilot.Player;
            pilot.OwnTurns = 4;
            Assert.NotNull(player.Policy.TableReserve());
            int rivalLibrary = rival.Player.Library.Length;
            int casts = player.SpellsCastThisTurn;

            Assert.True(player.Driver.ResolveComboPieces([1, 2], null, []));
            int rivalDraws = rivalLibrary - rival.Player.Library.Length;

            Assert.True(rivalDraws == 0, $"Rhystic Study must draw no cards. Actual draws: {rivalDraws}.");
            Assert.Equal(casts + 2, player.SpellsCastThisTurn);
            Assert.Equal(new[] { 3 }, player.Hand.ToArray());
            Assert.Single(player.Board, p => p.Card == first);
            Assert.Single(player.Board, p => p.Card == second);
            Assert.Equal(extraIslands ? 2 : 0, player.Board.Count(p => p.Land && p.Card == Island && !p.Tapped));
            Assert.Equal(3, player.Board.Count(p => p.Land && p.Card != Island && !p.Tapped));
            Assert.Equal(40.0, pilot.Life);
            Assert.Null(pilot.Loss);
        });
    }
}
