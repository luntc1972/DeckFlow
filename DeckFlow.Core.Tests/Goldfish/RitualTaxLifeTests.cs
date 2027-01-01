using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.CastLifeBudgetTests;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.ForecastGapTests;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Requires ritual tax payments to preserve enough mana and life to cast the payoff.</summary>
public sealed class RitualTaxLifeTests
{
    private static readonly GoldfishCard Krrik = Read("K'rrik, Son of Yawgmoth", "Legendary Creature — Phyrexian Horror",
        "({B/P} can be paid with either {B} or 2 life.)\nLifelink\n"
        + "For each {B} in a cost, you may pay 2 life rather than pay that mana.\n"
        + "Whenever you cast a black spell, put a +1/+1 counter on K'rrik.",
        "{4}{B/P}{B/P}{B/P}", 7, 2, 2);

    private static readonly GoldfishCard Study = Read("Rhystic Study", "Enchantment",
        "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.", "{2}{U}", 3);

    /// <summary>Preserves the payoff when Kambal's trigger reduces the life available after Desperate Ritual.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void CastNext_DesperateRitualWithKambal_PreservesPayoff(bool hasKambal, bool hasStudy)
    {
        var ritual = Read("Desperate Ritual", "Instant — Arcane", "Add {R}{R}{R}.", "{1}{R}", 2);
        var payoff = Read("Test Brute", "Creature — Beast", "", "{4}{B}", 5, 5, 5);
        var artist = Read("Storm-Kiln Artist", "Creature — Dwarf Shaman",
            "Storm-Kiln Artist gets +1/+0 for each artifact you control.\n"
            + "Magecraft — Whenever you cast or copy an instant or sorcery spell, create a Treasure token.",
            "{3}{R}", 4, 2, 2);
        var rivalCard = hasKambal
            ? Read("Kambal, Consul of Allocation", "Legendary Creature — Human Advisor",
                "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.",
                "{1}{W}{B}", 3, 2, 3)
            : Study;

        RunScenario([ritual, payoff], [Swamp, Mountain, Swamp], [Krrik, artist], rivalCard, (pilot, rival) =>
        {
            // Kambal must be in the rival's deck to enable its trigger. Study's tax checks the board.
            if (hasKambal && hasStudy)
            {
                rival.Player.Board.Add(new GoldfishPlayer.Permanent(Study, -1, pilot.Game.Turn,
                    land: false, tapped: false, power: Study.Power));
            }

            pilot.Life = 7;
            int rivalCards = rival.Player.Library.Length;
            AssertCastsBoth(pilot, payoff);
            Assert.Equal(5d, pilot.Life);
            if (hasKambal && hasStudy)
            {
                Assert.True(rival.Player.Library.Length < rivalCards, "Rhystic Study should draw at least one card.");
            }
        });
    }

    /// <summary>Preserves the payoff when Treacherous Blessing reduces the life available after Cabal Ritual.</summary>
    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    public void CastNext_CabalRitualWithTreacherousBlessing_PreservesPayoff(int startingLife)
    {
        var ritual = Read("Cabal Ritual", "Instant",
            "Add {B}{B}{B}.\nThreshold — Add {B}{B}{B}{B}{B} instead if seven or more cards are in your graveyard.",
            "{1}{B}", 2);
        var payoff = Read("Victim", "Creature", "", "{3}{B}", 4, 4, 4);
        var rainbowLand = Read("Test Land", "Land", "{T}: Add one mana of any color.") with
        {
            LandMana = new Mana(ManaColor.White | ManaColor.Blue | ManaColor.Black | ManaColor.Red | ManaColor.Green, 1),
        };

        RunScenario([ritual, payoff], [Forest, rainbowLand], [Krrik, Blessing], Study, (pilot, rival) =>
        {
            // Remove the filler cards drawn when the fixture put Blessing on the board.
            pilot.Player.Hand.RemoveAll(id => id > 2);
            pilot.Life = startingLife;
            int rivalCards = rival.Player.Library.Length;

            AssertCastsBoth(pilot, payoff);
            Assert.True(pilot.Life > 0);
            if (startingLife == 9)
            {
                Assert.True(rival.Player.Library.Length < rivalCards, "Rhystic Study should draw at least one card.");
            }
            else
            {
                Assert.Equal(4d, pilot.Life);
            }
        });
    }

    private static void AssertCastsBoth(TableGame.Seat pilot, GoldfishCard payoff)
    {
        var player = pilot.Player;
        int casts = player.SpellsCastThisTurn;

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.Equal(casts + 2, player.SpellsCastThisTurn);
        Assert.Contains(player.Board, permanent => permanent.Card == payoff);
        Assert.Empty(player.Hand);
        Assert.Null(pilot.Loss);
    }
}
