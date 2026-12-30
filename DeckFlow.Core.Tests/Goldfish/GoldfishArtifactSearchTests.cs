using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises Arcum's artifact upgrade ability and its casting and targeting constraints.</summary>
public sealed class GoldfishArtifactSearchTests
{
    private const string Ability = "{T}: Target artifact creature's controller sacrifices it. "
        + "That player may search their library for a noncreature artifact card, put it onto the battlefield, then shuffle.";

    private static readonly GoldfishCard Arcum = ProfileArcum(Ability);
    private static readonly GoldfishScript Ordered = new() { KeepOpeningHand = true, KeepDeckOrder = true };

    /// <summary>Recognizes only the complete tap and sacrifice ability.</summary>
    [Fact]
    public void ReadsOnlyTheCompleteTapAbility()
    {
        Effect effect = Assert.Single(Arcum.Effects, effect => effect.Kind == EffectKind.ArtifactSearch);
        Assert.Equal(Trigger.Activation, effect.Trigger);
        Assert.True(effect.ActivationTaps);
        Cost cost = Assert.IsType<Cost>(effect.ActivationCost);
        Assert.Equal(0, cost.Generic);
        Assert.Equal(0, cost.Life);
        Assert.Empty(cost.Symbols);
        Assert.NotEmpty(Arcum.Lines);
        Assert.All(Arcum.Lines, line => Assert.Equal(GoldfishLineStatus.Read, line.Status));
        Assert.Equal(15, GoldfishPolicy.Threat(Arcum) - GoldfishPolicy.Threat(Arcum with { Effects = [] }));

        var nearMiss = ProfileArcum(Ability.Replace("a noncreature artifact card", "an artifact card", StringComparison.Ordinal));
        Assert.DoesNotContain(nearMiss.Effects, effect => effect.Kind == EffectKind.ArtifactSearch);
    }

    /// <summary>Chooses the highest mana value among eligible noncreature artifact upgrades.</summary>
    [Fact]
    public void TradesForTheHighestManaValueNoncreatureArtifact()
    {
        var cheap = Artifact("Cheap", 3) with { Effects = [new Effect(EffectKind.TeamPump, Trigger.Resolution, 4)] };
        var expensive = Artifact("Expensive", 6);
        var player = Open(WithLibrary(cheap, expensive));
        var arcum = Add(player, Arcum, id: 0);
        var fodder = Add(player, ArtifactCreature("Fodder", 2));
        int before = player.Library.Length;

        arcum.Tapped = true;
        player.Policy.Activate();
        Assert.False(fodder.Removed);
        Assert.Equal(before, player.Library.Length);

        arcum.Tapped = false;
        player.Policy.Activate();

        Assert.True(arcum.Tapped);
        Assert.True(fodder.Removed);
        Assert.Equal(new[] { Arcum.Name, expensive.Name }, player.Board.Select(permanent => permanent.Card.Name));
        Assert.Equal(before - 1, player.Library.Length);
        Assert.Contains(player.Library.ToArray(), id => player.Card(id).Name == cheap.Name);
    }

    /// <summary>Preserves Spacecraft entry charge and excludes artifact creature search results.</summary>
    [Fact]
    public void FetchesSpacecraftWithPrintedEntryChargeAndRejectsCreatureCards()
    {
        var ship = Assert.Single(Profile(Card("Test ship", "Artifact — Spacecraft",
            "Spacecraft you control enter with two additional charge counters.\nStation\n5+ | Flying",
            "{4}", 4) with
        { Power = "5" }).Library, card => card.Name == "Test ship");
        var creature = ArtifactCreature("Expensive creature", 9);
        var player = Open(WithLibrary(creature, ship));
        Add(player, Arcum, id: 0);
        Add(player, ArtifactCreature("Fodder", 2));

        player.Policy.Activate();

        var fetched = Assert.Single(player.Board, permanent => permanent.Card.Name == ship.Name);
        Assert.Equal(2, fetched.Charge);
        Assert.Contains(player.Library.ToArray(), id => player.Card(id).Name == creature.Name);
    }

    /// <summary>Lets Arcum station normally when no eligible upgrade is available.</summary>
    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 1)]
    [InlineData(false, 6)]
    public void WithoutAnUpgradeArcumCanStillStation(bool artifactCreature, int manaValue)
    {
        var player = Open(WithLibrary(Artifact("Target", manaValue)));
        var arcum = Add(player, Arcum, id: 0);
        var ship = Add(player, GoldfishStationTests.Ship());
        var fodder = artifactCreature ? Add(player, ArtifactCreature("Fodder", 2) with { Power = 0 }) : null;
        int before = player.Library.Length;

        player.Policy.Activate();

        Assert.False(arcum.Tapped);
        Assert.Equal(before, player.Library.Length);
        if (fodder is not null)
        {
            Assert.False(fodder.Removed);
        }

        GoldfishStation.Play(player, beforeCombat: false);

        Assert.True(arcum.Tapped);
        Assert.Equal(Arcum.Power, ship.Charge);
    }

    /// <summary>Chooses a low-value sacrifice, preferring a tapped creature when otherwise tied.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChoosesCheapestEligibleCreatureThenTappedThenCompare(bool tapLaterName)
    {
        var commander = ArtifactCreature("Commander", 0);
        var piece = ArtifactCreature("Combo piece", 0);
        var firstCard = ArtifactCreature("First", 2);
        var lastCard = ArtifactCreature("Last", 2);
        var player = Open(Deck([Arcum, commander],
            [piece, lastCard, firstCard, .. Enumerable.Repeat(Blank, 4), Artifact("Upgrade", 6)],
            new GoldfishCombo([piece.Name, "Other piece"])));
        Add(player, Arcum, id: 0);
        var protectedCommander = Add(player, commander, id: 1);
        var protectedPiece = Add(player, piece, id: 2);
        var chargedShip = Add(player, GoldfishStationTests.Ship());
        chargedShip.Charge = 5;
        var expensive = Add(player, ArtifactCreature("Expensive", 3));
        var last = Add(player, lastCard, id: 3);
        var first = Add(player, firstCard, id: 4);
        expensive.Tapped = true;
        last.Tapped = tapLaterName;

        player.Policy.Activate();

        Assert.True((tapLaterName ? last : first).Removed);
        Assert.False((tapLaterName ? first : last).Removed);
        Assert.All(new[] { protectedCommander, protectedPiece, chargedShip, expensive }, permanent => Assert.False(permanent.Removed));
    }

    /// <summary>Prevents same-turn activation from a summoning-sick Arcum.</summary>
    [Fact]
    public void SummoningSickArcumCanActivateOnTheNextTurn()
    {
        var game = Table(WithLibrary(Artifact("Upgrade", 4)));
        GoldfishPlayer.Permanent? arcum = null;
        GoldfishPlayer.Permanent? fodder = null;
        bool activatedNextTurn = false;

        game.Run(default, seat =>
        {
            if (seat != game.Seats[0])
            {
                return;
            }

            var player = seat.Player;
            if (seat.OwnTurns == 1)
            {
                player.Resolve(0);
                arcum = Assert.Single(player.Board);
                fodder = Add(player, ArtifactCreature("Fodder", 2));
                player.Policy.Activate();
                Assert.False(arcum.Tapped);
                Assert.False(fodder.Removed);
            }
            else if (seat.OwnTurns == 2)
            {
                player.Policy.Activate();
                Assert.True(arcum!.Tapped);
                Assert.True(fodder!.Removed);
                activatedNextTurn = true;
            }
        });

        Assert.True(activatedNextTurn);
    }

    /// <summary>Fires death triggers for the sacrifice and entry triggers for the fetched artifact.</summary>
    [Fact]
    public void FiresSacrificedCreaturesDeathAndFetchedArtifactsEntersEffects()
    {
        var dying = ArtifactCreature("Afterlife", 2) with
        {
            Effects = [new Effect(EffectKind.Afterlife, Trigger.CreatureDies, 1)],
        };
        var upgrade = Artifact("Upgrade", 5) with { Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)] };
        var drawn = Spell("Drawn on entry", 1);
        var player = Open(WithLibrary(upgrade, drawn, dying));
        Add(player, Arcum, id: 0);
        var fodder = Add(player, dying);
        int before = player.Hand.Count;

        player.Policy.Activate();

        Assert.True(fodder.Removed);
        Assert.Single(player.Board, permanent => permanent.Id < 0 && permanent.Creature);
        Assert.Contains(player.Board, permanent => permanent.Card.Name == upgrade.Name);
        Assert.Equal(before + 1, player.Hand.Count);
        Assert.Contains(player.Hand, id => player.Card(id).Name == drawn.Name);
    }

    /// <summary>Favors the required combo artifact over a higher mana value upgrade.</summary>
    [Fact]
    public void PrefersComboPieceOverHigherManaValue()
    {
        var piece = Artifact("Combo piece", 3);
        var expensive = Artifact("Expensive", 8);
        var player = Open(Deck([Arcum], [.. Enumerable.Repeat(Blank, 7), expensive, piece],
            new GoldfishCombo([piece.Name, "Other piece"])));
        Add(player, Arcum, id: 0);
        Add(player, ArtifactCreature("Fodder", 2));

        player.Policy.Activate();

        Assert.Contains(player.Board, permanent => permanent.Card.Name == piece.Name);
        Assert.Contains(player.Library.ToArray(), id => player.Card(id).Name == expensive.Name);
    }

    /// <summary>Allows an unread artifact upgrade when it fills the missing combo slot.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FetchesAnUnreadArtifactOnlyWhenItIsAMissingComboPiece(bool hasCombo)
    {
        var unread = Artifact("Unread", hasCombo ? 3 : 9) with { IsModelled = false };
        var expensive = Artifact("Expensive", 8);
        var deck = hasCombo
            ? Deck([Arcum], [.. Enumerable.Repeat(Blank, 7), expensive, unread],
                new GoldfishCombo([Arcum.Name, unread.Name]))
            : WithLibrary(expensive, unread);
        var player = Open(deck);
        var arcum = Add(player, Arcum, id: 0);
        var fodder = Add(player, ArtifactCreature("Fodder", 2));
        var expected = hasCombo ? unread : expensive;
        var remaining = hasCombo ? expensive : unread;

        player.Policy.Activate();

        Assert.True(arcum.Tapped);
        Assert.True(fodder.Removed);
        Assert.Equal(new[] { Arcum.Name, expected.Name }, player.Board.Select(permanent => permanent.Card.Name));
        Assert.Contains(player.Library.ToArray(), id => player.Card(id).Name == remaining.Name);
    }

    /// <summary>Skips an unread upgrade outside a combo.</summary>
    [Fact]
    public void DoesNotTradeForAnUnreadArtifactOutsideACombo()
    {
        var unread = Artifact("Unread", 3) with { IsModelled = false };
        var player = Open(WithLibrary(unread));
        var arcum = Add(player, Arcum, id: 0);
        var fodder = Add(player, ArtifactCreature("Fodder", 2));

        player.Policy.Activate();

        Assert.False(arcum.Tapped);
        Assert.False(fodder.Removed);
        Assert.Contains(player.Library.ToArray(), id => player.Card(id).Name == unread.Name);
    }

    /// <summary>Allows the first-tap untap effect to pay for a second upgrade.</summary>
    [Fact]
    public void FirstTapUntapAllowsTwoTradesInOneTurn()
    {
        var untapper = Spell("Untapper", 0) with { IsPermanent = true, UntapsFirstTap = true };
        var first = Artifact("First upgrade", 4);
        var second = Artifact("Second upgrade", 5);
        var player = Open(WithLibrary(first, second, untapper));
        var arcum = Add(player, Arcum, id: 0);
        Add(player, untapper);
        var one = Add(player, ArtifactCreature("One", 2));
        var two = Add(player, ArtifactCreature("Two", 2));
        int before = player.Library.Length;

        player.Policy.Activate();

        Assert.True(arcum.Tapped);
        Assert.True(one.Removed);
        Assert.True(two.Removed);
        Assert.Contains(player.Board, permanent => permanent.Card.Name == first.Name);
        Assert.Contains(player.Board, permanent => permanent.Card.Name == second.Name);
        Assert.Equal(before - 2, player.Library.Length);
    }

    /// <summary>Restricts the sacrifice and search to the active controller's battlefield and library.</summary>
    [Fact]
    public void FourDeckGameTradesOnlyFromTheActivePlayersBoardAndLibrary()
    {
        var upgrade = Artifact("Own upgrade", 4);
        var rivalDeck = Deck([Blank], [.. Enumerable.Repeat(Blank, 7), Artifact("Rival upgrade", 9)]);
        var game = Table(WithLibrary(upgrade), rivalDeck);
        bool traded = false;

        game.Run(default, seat =>
        {
            if (seat != game.Seats[0] || seat.OwnTurns != 1)
            {
                return;
            }

            var opponents = game.Seats.Skip(1).Select(rival => rival.Player).ToArray();
            var theirLibraries = opponents.Select(player => player.Library.ToArray()).ToArray();
            var theirCreatures = opponents.Select(player => Add(player, ArtifactCreature("Rival fodder", 0))).ToArray();
            var player = seat.Player;
            var arcum = Add(player, Arcum, id: 0);

            player.Policy.Activate();
            Assert.False(arcum.Tapped);

            var fodder = Add(player, ArtifactCreature("Own fodder", 2));
            int before = player.Library.Length;
            player.Policy.Activate();

            Assert.True(fodder.Removed);
            Assert.True(arcum.Tapped);
            Assert.Contains(player.Board, permanent => permanent.Card.Name == upgrade.Name);
            Assert.Equal(before - 1, player.Library.Length);
            for (int i = 0; i < opponents.Length; i++)
            {
                Assert.Same(theirCreatures[i], Assert.Single(opponents[i].Board));
                Assert.False(theirCreatures[i].Tapped);
                Assert.Equal(theirLibraries[i], opponents[i].Library.ToArray());
            }

            traded = true;
        });

        Assert.True(traded);
    }

    /// <summary>Handles a death-trigger draw that removes the planned search result.</summary>
    [Fact]
    public void DeathDrawCanTakeTheChosenCardBeforeTheSearchResolves()
    {
        var dying = ArtifactCreature("Death draw", 2) with
        {
            Effects = [new Effect(EffectKind.Draw, Trigger.CreatureDies, 1)],
        };
        var chosen = Artifact("Chosen", 7);
        var fallback = Artifact("Fallback", 6);
        var player = Open(WithLibrary(chosen, fallback, dying));
        var arcum = Add(player, Arcum, id: 0);
        var fodder = Add(player, dying);
        int before = player.Library.Length;
        int chosenId = player.TopCard;
        Assert.Equal(chosen.Name, player.Card(chosenId).Name);

        player.Policy.Activate();

        Assert.True(fodder.Removed);
        Assert.True(arcum.Tapped);
        Assert.Same(arcum, Assert.Single(player.Board));
        Assert.Contains(chosenId, player.Hand);
        Assert.Contains(player.Library.ToArray(), id => player.Card(id).Name == fallback.Name);
        Assert.Equal(before - 1, player.Library.Length);
    }

    /// <summary>Builds an Arcum profile from the supplied Oracle text.</summary>
    private static GoldfishCard ProfileArcum(string oracle) =>
        Assert.Single(Profile(Card("Arcum Dagsson", "Legendary Creature — Human Artificer", oracle, "{3}{U}", 4)
            with
        { Power = "2", Toughness = "2" }).Library, card => card.Name == "Arcum Dagsson");

    /// <summary>Creates a noncreature artifact fixture with the named cost.</summary>
    private static GoldfishCard Artifact(string name, int manaValue) =>
        Spell(name, manaValue) with { IsPermanent = true, Types = CardType.Artifact };

    /// <summary>Creates an artifact creature fixture with the named cost.</summary>
    private static GoldfishCard ArtifactCreature(string name, int manaValue) =>
        Artifact(name, manaValue) with { IsCreature = true, Types = CardType.Artifact | CardType.Creature, Power = 2 };

    /// <summary>Builds a fixture deck containing the specified library cards.</summary>
    private static GoldfishDeck WithLibrary(params GoldfishCard[] cards) =>
        Deck([Arcum], [.. Enumerable.Repeat(Blank, 7), .. cards]);

    /// <summary>Opens the simulation with the supplied artifact search fixture.</summary>
    private static GoldfishPlayer Open(GoldfishDeck deck)
    {
        var player = new GoldfishGame(deck, null, 1, 0, null, Ordered).Player!;
        player.Open();
        player.StartOwnTurn();
        return player;
    }

    /// <summary>Builds a table seeded for artifact upgrading.</summary>
    private static TableGame Table(GoldfishDeck ownDeck, GoldfishDeck? rivalDeck = null)
    {
        rivalDeck ??= Deck([Blank], []);
        return new TableGame([ownDeck, rivalDeck, rivalDeck, rivalDeck], 1, 0, [0, 1, 2, 3], Ordered);
    }

    /// <summary>Places an artifact or creature fixture on the battlefield.</summary>
    private static GoldfishPlayer.Permanent Add(GoldfishPlayer player, GoldfishCard card, int id = -1)
    {
        var permanent = new GoldfishPlayer.Permanent(card, id, -1, false, false, card.Power);
        player.Board.Add(permanent);
        return permanent;
    }
}
