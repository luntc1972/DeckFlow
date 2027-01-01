using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises activation costs, library search triggers, and land entry payments.</summary>
public sealed class GoldfishActivationAndSearchTests
{
    private const string BastionOracle = "{T}: Add {C}.\n{4}, {T}: Proliferate. (Choose any number of permanents and/or players, then give each another counter of each kind already there.)";
    private const string ClaspOracle = "{4}, {T}: Proliferate.";
    private const string CreatureOracle = "{3}{U}: Proliferate.";

    /// <summary>Karn's Bastion ignores charge on a non-Spacecraft and power counters on a noncreature.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void WouldProliferateChangeAnything_OnlyUnsupportedCounters_PreservesManaAndLeavesBastionUntapped(
        int charge, int power)
    {
        TableGame table = ProliferationTable("Karn's Bastion", "Land", BastionOracle, 4);
        GoldfishPlayer player = table.Seats[0].Player;
        GoldfishPlayer.Permanent bastion = AssertProliferateReady(player, taps: true);
        GoldfishPlayer.Permanent artifact = Add(player, Spell("Fixture artifact", 0) with
        {
            IsPermanent = true,
            Types = CardType.Artifact,
        });
        artifact.Charge = charge;
        artifact.PowerCounters = power;
        int manaBefore = player.Mana.Available;

        player.Policy.Activate();

        Assert.Equal((false, manaBefore), (bastion.Tapped, player.Mana.Available));
        Assert.Equal((charge, power), (artifact.Charge, artifact.PowerCounters));
    }

    /// <summary>Proliferate grows a creature's power counter while leaving unsupported counters alone.</summary>
    [Fact]
    public void Proliferate_ValidAndUnsupportedCounters_OnlyGrowsValidCounter()
    {
        TableGame table = ProliferationTable("Karn's Bastion", "Land", BastionOracle, 4);
        GoldfishPlayer player = table.Seats[0].Player;
        GoldfishPlayer.Permanent artifact = Add(player, Spell("Fixture artifact", 0) with
        {
            IsPermanent = true,
            Types = CardType.Artifact,
        });
        artifact.Charge = 1;
        artifact.PowerCounters = 1;
        GoldfishPlayer.Permanent creature = Add(player, Spell("Fixture creature", 0) with
        {
            IsPermanent = true,
            IsCreature = true,
            Types = CardType.Creature,
            Power = 2,
            Toughness = 2,
        });
        creature.PowerCounters = 1;

        player.Proliferate();

        Assert.Equal((1, 1), (artifact.Charge, artifact.PowerCounters));
        Assert.Equal(2, creature.PowerCounters);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(9, true)]
    public void Activate_ProfiledBastion_PaysOnlyForLivePoison(int poison, bool activated)
    {
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var profiled = Profile(Card("Karn's Bastion", "Land", BastionOracle) with { ProducedMana = ["C"] });
        var decks = Create();
        decks[0] = Deck([Blank], [profiled.Library[0], Land, Land, Land, Land]);
        var table = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        table.Run(default, active =>
        {
            if (table.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            player.Hand.Clear();
            for (int id = 1; id <= 5; id++)
            {
                player.EnterLand(id);
            }
            table.Seats[1].Poison = poison;

            player.Policy.Activate();
            pilot.FinishModelAction();

            Assert.Equal(activated ? 0 : 5, player.Mana.Available);
            Assert.Equal(activated ? 10 : 0, table.Seats[1].Poison);
            Assert.Equal(activated, table.Seats[1].Loss?.Cause == TableLossCause.Poison);
        });
        Assert.True(table.Usable);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    /// <summary>Only a living rival's poison counts for the table pilot.</summary>
    [Theory]
    [InlineData(1, false, true)]
    [InlineData(1, true, false)]
    [InlineData(0, false, false)]
    public void HasPoisonedOpponent_TablePoisonLocation_RequiresLivingRival(
        int poisonedSeat, bool eliminated, bool expected)
    {
        TableGame table = new(Create(), 7, 0);
        table.Seats[poisonedSeat].Poison = 1;
        if (eliminated)
        {
            table.Seats[poisonedSeat].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        }

        Assert.Equal(expected, table.Seats[0].Player.Driver.HasPoisonedOpponent);
    }

    /// <summary>Only a living rival's poison counts in a one-deck pod.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void HasPoisonedOpponent_OneDeckPodPoisonedRival_RequiresLivingRival(int rivalLife, bool expected)
    {
        GoldfishGame game = new(Deck([Blank], []), PodProfile.ForBracket(3), 7, 0, null);
        game.Rivals[0].Poison = 1;
        game.Rivals[0].Life = rivalLife;

        Assert.Equal(expected, ((IGoldfishDriver)game).HasPoisonedOpponent);
    }

    /// <summary>Preserves mana and leaves the source untapped when no counter can grow.</summary>
    [Theory]
    [InlineData("Karn's Bastion", "Land", BastionOracle, 4, true)]
    [InlineData("Test Proliferation Clasp", "Artifact", ClaspOracle, 4, true)]
    [InlineData("Test Proliferation Adept", "Creature", CreatureOracle, 20, false)]
    public void Activate_ProliferateWithoutCounters_PreservesManaAndLeavesSourceUntapped(
        string name, string type, string oracle, int manaSources, bool taps)
    {
        TableGame table = ProliferationTable(name, type, oracle, manaSources);
        GoldfishPlayer player = table.Seats[0].Player;
        GoldfishPlayer.Permanent source = AssertProliferateReady(player, taps);
        int manaBefore = player.Mana.Available;
        Assert.Equal(manaSources + (source.Land ? 1 : 0), manaBefore);

        player.Policy.Activate();

        Assert.Equal((false, manaBefore), (source.Tapped, player.Mana.Available));
    }

    /// <summary>Spends mana on proliferation when any one supported counter can grow.</summary>
    [Theory]
    [InlineData(1, 0, 0, 0, 0)]
    [InlineData(0, 1, 0, 0, 0)]
    [InlineData(0, 0, 1, 0, 0)]
    [InlineData(0, 0, 0, 1, 0)]
    [InlineData(0, 0, 0, 0, 1)]
    public void Activate_ProliferateWithOneCounter_IncrementsThatCounter(int loyalty, int charge, int power,
        int foreshadow, int poison)
    {
        TableGame table = ProliferationTable("Test Proliferation Clasp", "Artifact", ClaspOracle, 4);
        GoldfishPlayer player = table.Seats[0].Player;
        GoldfishPlayer.Permanent source = AssertProliferateReady(player, taps: true);
        GoldfishPlayer.Permanent target = Add(player, Spell("Counter bearer", 0) with
        {
            IsPermanent = true,
            IsCreature = power > 0,
            Power = 2,
            Toughness = 2,
            Types = charge > 0 ? CardType.Artifact | CardType.Spacecraft : CardType.Creature,
        });
        target.LoyaltyCounters = loyalty;
        target.Charge = charge;
        target.PowerCounters = power;
        target.ForeshadowCounters = foreshadow;
        table.Seats[1].Poison = poison;

        player.Policy.Activate();

        Assert.Equal((true, 0), (source.Tapped, player.Mana.Available));
        Assert.Equal((2 * loyalty, 2 * charge, 2 * power, 2 * foreshadow, 2 * poison),
            (target.LoyaltyCounters, target.Charge, target.PowerCounters, target.ForeshadowCounters, table.Seats[1].Poison));
    }

    /// <summary>Urza's paid shuffle and exile ability does not reward an opposing Archivist.</summary>
    [Fact]
    public void Activate_UrzaShufflesWithoutSearching_DoesNotTriggerArchivist()
    {
        GoldfishCard urza = Profile(Card("Urza, Lord High Artificer", "Legendary Creature — Human Artificer",
            "{5}: Shuffle your library, then exile the top card. Until end of turn, you may play that card without paying its mana cost.",
            "{2}{U}{U}", 4)).Library[0];
        TableGame table = ArchivistTable([urza, .. Enumerable.Repeat(Land, 5)]);
        TableGame.Seat archivist = table.Seats[0];
        TableGame.Seat active = table.Seats[1];
        GoldfishPlayer player = active.Player;
        player.Open();
        Assert.True(player.Hand.Remove(1));
        Add(player, urza);
        for (int id = 2; id <= 6; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.EnterLand(id);
        }

        active.MainPhase = true;
        Assert.Equal(5, player.Mana.Available);
        int top = player.TopCard;
        Assert.True(top >= 0);
        var before = ArchivistTotals(archivist);

        player.Policy.Activate();

        Assert.Equal(0, player.Mana.Available);
        Assert.DoesNotContain(top, player.Library.ToArray());
        Assert.Equal(top, Assert.Single(player.PlayableExile));
        Assert.Equal(before, ArchivistTotals(archivist));
    }

    /// <summary>Chaos Warp's shuffle does not reward an Archivist opposing the affected owner.</summary>
    [Fact]
    public void WarpPermanent_OpponentShufflesWithoutSearching_DoesNotTriggerArchivist()
    {
        TableGame table = ArchivistTable([]);
        TableGame.Seat archivist = table.Seats[0];
        TableGame.Seat owner = table.Seats[1];
        owner.Player.Open();
        GoldfishPlayer.Permanent token = Add(owner.Player, Creature("Warp target", 2));
        owner.MainPhase = true;
        int top = owner.Player.TopCard;
        Assert.True(top >= 0);
        var before = ArchivistTotals(archivist);

        var removal = GoldfishRemovalProfileTests.Read("Chaos Warp", GoldfishRemovalProfileTests.Shuffle).TableInteraction;
        new TableRemoval.Target(owner, token, removal, archivist).Resolve();

        Assert.DoesNotContain(token, owner.Player.Board);
        Assert.Equal(top, owner.Player.TopCard);
        Assert.Equal(before, ArchivistTotals(archivist));
    }

    /// <summary>Only an opponent's tutor search rewards the Archivist, once for the entire search.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Resolve_TutorSearch_TriggersArchivistOnlyForAnOpponent(bool selfSearch, int triggers)
    {
        GoldfishCard tutor = Profile(Card("Demonic Tutor", "Sorcery",
            "Search your library for a card, put that card into your hand, then shuffle.", "{1}{B}", 2)).Library[0];
        Assert.NotNull(tutor.Search);
        TableGame table = selfSearch ? ArchivistTable([], observerCards: [tutor]) : ArchivistTable([tutor]);
        TableGame.Seat archivist = table.Seats[0];
        TableGame.Seat searching = table.Seats[selfSearch ? 0 : 1];
        GoldfishPlayer player = searching.Player;
        if (!selfSearch)
        {
            player.Open();
        }

        searching.MainPhase = true;
        int tutorId = Assert.Single(player.Hand, id => player.Card(id).Name == tutor.Name);
        Assert.True(player.Hand.Remove(tutorId));
        int libraryBefore = player.Library.Length;
        int handBefore = player.Hand.Count;
        var before = ArchivistTotals(archivist);

        player.Resolve(tutorId);

        Assert.Equal(libraryBefore - 1, player.Library.Length);
        Assert.Equal(handBefore + 1, player.Hand.Count);
        Assert.Equal((before.Life + triggers, before.Hand + (selfSearch ? 1 : triggers)), ArchivistTotals(archivist));
    }

    /// <summary>Entering a fetch land rewards an opposing Archivist once when the land search resolves.</summary>
    [Fact]
    public void EnterLand_FetchLandSearch_TriggersArchivistOnce()
    {
        GoldfishCard fetch = Profile(Card("Fabled Passage", "Land",
            "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle. Then if you control four or more lands, untap that land.")).Library[0];
        TableGame table = ArchivistTable([fetch, .. Enumerable.Repeat(Blank, 6), Land]);
        TableGame.Seat archivist = table.Seats[0];
        TableGame.Seat searching = table.Seats[1];
        GoldfishPlayer player = searching.Player;
        player.Open();
        searching.MainPhase = true;
        Assert.True(player.Hand.Remove(1));
        Assert.Contains(8, player.Library.ToArray());
        var before = ArchivistTotals(archivist);

        player.EnterLand(1);

        Assert.Equal(8, Assert.Single(player.Board).Id);
        Assert.Equal((before.Life + 1, before.Hand + 1), ArchivistTotals(archivist));
    }

    /// <summary>Resolving a land-search spell rewards an opposing Archivist once.</summary>
    [Fact]
    public void Resolve_LandSearchSpell_TriggersArchivistOnce()
    {
        GoldfishCard growth = Profile(Card("Rampant Growth", "Sorcery",
            "Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.", "{1}{G}", 2)).Library[0];
        Assert.Equal(1, growth.LandsToBattlefield);
        TableGame table = ArchivistTable([growth, .. Enumerable.Repeat(Blank, 6), Land]);
        TableGame.Seat archivist = table.Seats[0];
        TableGame.Seat searching = table.Seats[1];
        GoldfishPlayer player = searching.Player;
        player.Open();
        searching.MainPhase = true;
        Assert.True(player.Hand.Remove(1));
        Assert.Contains(8, player.Library.ToArray());
        var before = ArchivistTotals(archivist);

        player.Resolve(1);

        Assert.Equal(8, Assert.Single(player.Board).Id);
        Assert.Equal((before.Life + 1, before.Hand + 1), ArchivistTotals(archivist));
    }

    /// <summary>An opponent's replacement-land search triggers Archivist during another player's main phase.</summary>
    [Fact]
    public void ActivateLandModels_BoseijuMakesAnOpponentSearchOffTurn_TriggersArchivistOnce()
    {
        GoldfishDeck profiled = Profile(Card("Boseiju, Who Endures", "Legendary Land",
            "{T}: Add {G}.\nChannel — {1}{G}, Discard this card: Destroy target artifact, enchantment, or nonbasic land an opponent controls. That player may search their library for a land card with a basic land type, put it onto the battlefield, then shuffle. This ability costs {1} less to activate for each legendary creature you control."),
            Card("Forest", "Basic Land — Forest", "({T}: Add {G}.)") with { ProducedMana = ["G"] });
        GoldfishCard forest = profiled.Library[1];
        TableGame table = ArchivistTable([profiled.Library[0], forest, forest],
            thirdSeat: [Spell("Boseiju target", 2) with
            {
                IsPermanent = true,
                Types = CardType.Artifact,
            }, .. Enumerable.Repeat(Blank, 6), Land]);
        TableGame.Seat archivist = table.Seats[0];
        TableGame.Seat channeling = table.Seats[1];
        TableGame.Seat searching = table.Seats[2];
        channeling.Player.Open();
        searching.Player.Open();
        PutIntoPlay(searching.Player, 1);
        for (int id = 2; id <= 3; id++)
        {
            Assert.True(channeling.Player.Hand.Remove(id));
            channeling.Player.EnterLand(id);
        }

        channeling.MainPhase = true;
        Assert.False(searching.MainPhase);
        Assert.True(channeling.Player.Mana.Pay(new Cost { Generic = 1, Symbols = [new Symbol(ManaColor.Green)] }, spend: false));
        Assert.Contains(8, searching.Player.Library.ToArray());
        var before = ArchivistTotals(archivist);

        channeling.Player.ActivateLandModels();

        Assert.Contains(1, channeling.Player.Graveyard);
        Assert.Equal(8, Assert.Single(searching.Player.Board).Id);
        Assert.Equal((before.Life + 1, before.Hand + 1), ArchivistTotals(archivist));
    }

    /// <summary>Neither the initial shuffle nor repeated mulligan shuffles reward an opposing Archivist.</summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, PodRules.HandSize - PodRules.MinimumHand)]
    public void Open_OpeningHandOrMulliganShuffle_DoesNotTriggerArchivist(bool keepOpeningHand, int bottomed)
    {
        TableGame table = ArchivistTable([], keepOpeningHand: keepOpeningHand);
        TableGame.Seat archivist = table.Seats[0];
        TableGame.Seat opening = table.Seats[1];
        Assert.False(opening.MainPhase);
        var before = ArchivistTotals(archivist);

        opening.Player.Open();

        Assert.Equal(bottomed, opening.Player.MulliganBottomCount);
        Assert.Equal(PodRules.HandSize - bottomed, opening.Player.Hand.Count);
        Assert.Equal(before, ArchivistTotals(archivist));
    }

    /// <summary>A shock land waives its life payment only with an active Spelunking on the battlefield.</summary>
    [Theory]
    [InlineData("library", 20, 18)]
    [InlineData("hand", 20, 18)]
    [InlineData("battlefield", 20, 20)]
    [InlineData("battlefield", 8, 8)]
    public void EnterLand_SpelunkingInDifferentZones_WaivesPaymentOnlyOnBattlefield(string zone, int life, int remaining)
    {
        GoldfishDeck profiled = Profile(Card("Hallowed Fountain", "Land — Plains Island",
            "({T}: Add {W} or {U}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."),
            Card("Spelunking", "Enchantment",
                "When this enchantment enters, draw a card, then you may put a land card from your hand onto the battlefield. If you put a Cave onto the battlefield this way, you gain 4 life.\nLands you control enter untapped.",
                "{2}{G}", 3));
        GoldfishCard shock = profiled.Library[0];
        GoldfishCard spelunking = profiled.Library[1];
        Effect effect = Assert.Single(spelunking.Effects, effect => effect.Kind == EffectKind.UntappedLands);
        GoldfishPlayer player = zone == "library"
            ? Player([shock, .. Enumerable.Repeat(Blank, 6), spelunking])
            : Player(shock, spelunking);
        player.Open();
        Assert.True(player.Hand.Remove(1));
        if (zone == "library")
        {
            Assert.Contains(8, player.Library.ToArray());
            Assert.DoesNotContain(8, player.Hand);
        }
        else
        {
            Assert.Contains(2, player.Hand);
            if (zone == "battlefield")
            {
                PutIntoPlay(player, 2);
                Assert.True(Assert.Single(player.Board, permanent => permanent.Id == 2).IsActive(effect));
            }
        }

        ((GoldfishGame)player.Driver).Life = life;

        player.EnterLand(1);

        GoldfishPlayer.Permanent land = Assert.Single(player.Board, permanent => permanent.Id == 1);
        Assert.Equal((false, (double)remaining), (land.Tapped, player.Driver.Life));
    }

    /// <summary>Places an Archivist in the first seat and leaves other seats ready for deterministic setup.</summary>
    internal static TableGame ArchivistTable(GoldfishCard[] secondSeat, GoldfishCard[]? thirdSeat = null,
        GoldfishCard[]? observerCards = null, bool keepOpeningHand = true)
    {
        GoldfishCard archivist = Profile(Card("Archivist of Oghma", "Creature — Halfling Cleric",
            "Flash\nWhenever an opponent searches their library, you gain 1 life and draw a card.", "{1}{W}", 2)).Library[0];
        GoldfishDeck[] decks = Create();
        decks[0] = Deck([Blank], [archivist, Land, Land, Land, .. observerCards ?? []]);
        decks[1] = Deck([Blank], secondSeat);
        decks[2] = Deck([Blank], thirdSeat ?? []);
        TableGame table = new(decks, 7, 0, script: new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = keepOpeningHand,
        });
        GoldfishPlayer observer = table.Seats[0].Player;
        observer.Open();
        PutIntoPlay(observer, 1);

        return table;
    }

    /// <summary>Measures both rewards of an Archivist trigger.</summary>
    internal static (double Life, int Hand) ArchivistTotals(TableGame.Seat seat) => (seat.Life, seat.Player.Hand.Count);

    /// <summary>Resolves an opening-hand permanent without casting it.</summary>
    internal static void PutIntoPlay(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.Resolve(id);
    }

    /// <summary>Profiles the activation text and supplies a distinct Island for each available mana.</summary>
    private static TableGame ProliferationTable(string name, string type, string oracle, int manaSources)
    {
        var source = Card(name, type, oracle);
        if (type == "Land")
        {
            source = source with
            {
                ProducedMana = ["C"],
            };
        }
        if (type == "Creature")
        {
            source = source with
            {
                Power = "2",
                Toughness = "2",
            };
        }

        GoldfishDeck profiled = Profile(source,
            Card("Island", "Basic Land — Island", "({T}: Add {U}.)") with { ProducedMana = ["U"] });
        GoldfishCard activation = profiled.Library[0];
        GoldfishCard island = profiled.Library[1];
        GoldfishDeck[] decks = Create();
        decks[0] = Deck([Blank], [activation, .. Enumerable.Repeat(island, manaSources)]);
        TableGame table = new(decks, 7, 0);
        GoldfishPlayer player = table.Seats[0].Player;
        if (activation.IsLand)
        {
            player.EnterLand(1);
        }
        else
        {
            player.Resolve(1);
        }

        for (int id = 2; id <= manaSources + 1; id++)
        {
            player.EnterLand(id);
        }

        return table;
    }

    /// <summary>Verifies the activation was read and can be paid without spending the tap source.</summary>
    private static GoldfishPlayer.Permanent AssertProliferateReady(GoldfishPlayer player, bool taps)
    {
        GoldfishPlayer.Permanent source = Assert.Single(player.Board, permanent => permanent.Id == 1);
        Effect effect = Assert.Single(source.Card.Effects, effect => effect.Kind == EffectKind.Proliferate);
        Assert.True(player.HasActivations);
        Assert.False(source.Tapped);
        Assert.Equal(taps, effect.ActivationTaps);
        Cost cost = Assert.IsType<Cost>(effect.ActivationCost);
        Assert.Equal(taps ? 4 : 3, cost.Generic);
        Assert.True(player.Mana.Pay(cost, spend: false, unavailable: taps ? [source.Id] : []));

        return source;
    }
}
