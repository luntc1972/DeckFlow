using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks observable Starfleet card actions using a fixed opening hand and library.</summary>
public sealed class SpockCardModelTests
{
    /// <summary>A device fetches a basic onto the battlefield and never puts it into hand.</summary>
    [Fact]
    public void Resolve_GenesisDevice_PutsTappedBasicIntoPlay()
    {
        Play(Artifact("Genesis Device"), Land, (game, pilot) =>
        {
            Assert.True(Assert.Single(pilot.Board, item => item.Land).Tapped);
            Assert.DoesNotContain(8, pilot.Hand);
        });
    }

    /// <summary>The crew search and station tutor each take an eligible card from the library.</summary>
    [Theory]
    [InlineData("The Seriema")]
    [InlineData("Rutherford, Upgraded Ensign")]
    public void Resolve_SearchAbility_TakesEligibleCard(string name)
    {
        var hit = Creature("Legendary android", 2) with { Types = CardType.Creature | CardType.Artifact, IsLegendary = true };
        Play(Artifact(name), hit, (game, pilot) =>
        {
            Assert.Contains(8, pilot.Hand);
            Assert.DoesNotContain(8, pilot.Library.ToArray());
            Assert.Equal(52, pilot.Library.Length);
        });
    }

    /// <summary>Data watches noncreature spells from every seat.</summary>
    [Fact]
    public void Cast_NoncreatureSpell_PutsCounterOnData()
    {
        Play(Creature("Lieutenant Commander Data", 2), Land, (game, pilot) =>
        {
            game.Seats[1].Player.TakeFromOrigin(0);
            Assert.Equal(1, pilot.Board[0].PowerCounters);
        });
    }

    /// <summary>Uthros waits for the printed charge threshold before drawing or adding counters.</summary>
    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    public void Cast_ArtifactSpell_UsesResearchTier(int charge, int draws)
    {
        Play(Artifact("Uthros Research Craft"), Land, (game, pilot) =>
        {
            pilot.Board[0].Charge = charge;
            int count = pilot.Hand.Count;
            pilot.TakeFromOrigin(2);
            Assert.Equal(count - 1 + draws, pilot.Hand.Count);
            Assert.Equal(charge + draws, pilot.Board[0].Charge);
        });
    }

    /// <summary>A tapped creature exposed to Enterprise-E dies, while an untapped one survives.</summary>
    [Fact]
    public void Resolve_EnterpriseE_OnlySweepsTappedCreatures()
    {
        Play(Artifact("U.S.S. Enterprise-E, Sovereign"), Land, (game, pilot) =>
        {
            Assert.Equal("Untapped", Assert.Single(game.Seats[0].Player.Board).Card.Name);
        });
    }

    /// <summary>The captain taps once to find a legendary card.</summary>
    [Fact]
    public void Activate_Sisay_FindsLegendaryCard()
    {
        Play(Creature("Captain Sisay", 2) with { HasHaste = true }, Land with { IsLegendary = true }, (game, pilot) =>
        {
            pilot.Policy.Activate();
            Assert.Contains(8, pilot.Hand);
            Assert.True(pilot.Board[0].Tapped);
        });
    }

    /// <summary>Builds a fixture artifact without other printed actions.</summary>
    private static GoldfishCard Artifact(string name) => Blank with { Name = name, Types = CardType.Artifact, IsPermanent = true };

    /// <summary>Runs the first main phase with a known library and two opposing creatures.</summary>
    private static void Play(GoldfishCard first, GoldfishCard hit, Action<TableGame, GoldfishPlayer> check)
    {
        var decks = Create();
        decks[2] = Deck([Blank], [first, Artifact("Test"), Blank, Blank, Blank, Blank, Blank, hit]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            AddCreature(game.Seats[0], Creature("Tapped", 2)).Tapped = true;
            AddCreature(game.Seats[0], Creature("Untapped", 2));
            seat.Player.Hand.Remove(1);
            seat.Player.Resolve(1);
            check(game, seat.Player);
            ran = true;
        });
        Assert.True(ran);
    }
}
