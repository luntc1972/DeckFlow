using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks observable Starfleet card actions using a fixed opening hand and library.</summary>
public sealed class SpockCardModelTests
{
    internal static GoldfishCard Seriema => GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("The Seriema", "Legendary Artifact — Spacecraft", """
            When The Seriema enters, search your library for a legendary creature card, reveal it, put it into your hand, then shuffle.
            Station (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. Station only as a sorcery. It's an artifact creature at 7+.)
            7+ | Flying
            Other tapped legendary creatures you control have indestructible.
            """, "{1}{W}{W}", 3) with { Power = "5", Toughness = "5" }).Library[0];

    internal static GoldfishCard Rutherford => GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("Rutherford, Upgraded Ensign", "Legendary Creature — Human Artificer", """
            When Rutherford enters, look at the top six cards of your library. You may reveal an artifact card from among them and put it into your hand. Put the rest on the bottom of your library in a random order.
            Whenever you cast a Spacecraft spell, put a +1/+1 counter on target creature.
            """, "{2}{W}", 3) with { Power = "2", Toughness = "2" }).Library[0];

    internal static GoldfishCard Genesis => GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("Genesis Device", "Legendary Artifact", """
            When Genesis Device enters, search your library for a basic land card or Planet card, put it onto the battlefield tapped, then shuffle.
            {3}{G}{G}, {T}, Sacrifice Genesis Device: Sacrifice any number of lands you control, then search your library for up to that many land cards, put them onto the battlefield tapped, then shuffle. Activate only as a sorcery.
            """, "{2}{G}", 3)).Library[0];

    /// <summary>Protection starts at the printed tier and applies only to eligible creatures.</summary>
    [Theory]
    [InlineData(6, true, true, false)]
    [InlineData(7, true, true, true)]
    [InlineData(8, true, true, true)]
    [InlineData(7, false, true, false)]
    [InlineData(7, true, false, false)]
    public void Protection_SeriemaTier_RequiresTappedLegendaryCreature(int charge, bool tapped, bool legendary, bool protectedTarget)
    {
        Play(Seriema, Land, (game, pilot) =>
        {
            pilot.Board[0].Charge = charge;
            var target = AddCreature(game.Seats[2], Creature("Target", 2) with { IsLegendary = legendary });
            target.Tapped = tapped;
            Assert.Equal(protectedTarget, TableProtection.IsIndestructible(pilot, target));
            var destroy = new TableRemoval.Interaction(TableRemoval.Kind.Targeted, TableRemoval.Victims.Creature);
            new TableRemoval.Target(game.Seats[2], target, destroy, game.Seats[0]).Resolve();
            Assert.Equal(protectedTarget, pilot.Board.Contains(target));
        });
    }

    /// <summary>Each charged copy can protect the other but never itself.</summary>
    [Fact]
    public void Protection_TwoSeriemas_ExcludesOnlyPhysicalSource()
    {
        Play(Seriema, Land, (game, pilot) =>
        {
            var first = pilot.Board[0];
            first.Charge = 7;
            first.Tapped = true;
            Assert.False(TableProtection.IsIndestructible(pilot, first));
            var second = AddCreature(game.Seats[2], first.Card);
            second.Charge = 7;
            second.Tapped = true;
            Assert.True(TableProtection.IsIndestructible(pilot, first));
            Assert.True(TableProtection.IsIndestructible(pilot, second));
        });
    }

    /// <summary>A device fetches a basic onto the battlefield and never puts it into hand.</summary>
    [Fact]
    public void Resolve_GenesisDevice_PutsTappedBasicIntoPlay()
    {
        Play(Genesis, Land, (game, pilot) =>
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
        Play(name == "The Seriema" ? Seriema : Rutherford, hit, (game, pilot) =>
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
        const string line = "{T}: Search your library for a legendary card, reveal that card, put it into your hand, then shuffle.";
        var printed = GoldfishCardProfilerTests.Card("Captain Sisay", "Legendary Creature — Human Soldier", line, "{2}{G}{W}", 4);
        var sisay = GoldfishCardProfilerTests.Profile(printed).Library[0];
        Play(sisay with { HasHaste = true }, Land with { IsLegendary = true }, (game, pilot) =>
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
