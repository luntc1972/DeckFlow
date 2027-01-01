using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishActivationAndSearchTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks that modeled library searches notify opponents and respect game state.</summary>
public sealed class GoldfishSearchCallerTests
{
    private static GoldfishCard Artifact => Spell("Fixture artifact", 0) with
    {
        IsPermanent = true,
        Types = CardType.Artifact,
    };

    /// <summary>The Seriema finds a legendary creature and rewards the opposing Archivist once.</summary>
    [Fact]
    public void SearchWithCrew_TheSeriemaEnters_TriggersArchivistOnce()
    {
        GoldfishCard seriema = Profile(Card("The Seriema", "Legendary Artifact — Spacecraft",
            "When The Seriema enters, search your library for a legendary creature card, reveal it, put it into your hand, then shuffle.\nStation",
            "{1}{W}{W}", 3)).Library[0] with
        {
            Search = null,
        };
        GoldfishCard legend = Creature("Fixture legend", 2) with
        {
            IsLegendary = true,
        };

        AssertSearch([seriema], legend, (seat, target) =>
        {
            PutIntoPlay(seat.Player, 1);

            Assert.Contains(target, seat.Player.Hand);
        });
    }

    /// <summary>Urza's Saga puts its chapter III artifact onto the battlefield and rewards the Archivist once.</summary>
    [Fact]
    public void UpkeepLandModels_UrzasSagaChapterThree_TriggersArchivistOnce()
    {
        var saga = Card("Urza's Saga", "Enchantment Land — Urza's Saga",
            "I — Urza's Saga gains \"{T}: Add {C}.\"\n"
            + "II — Urza's Saga gains \"{2}, {T}: Create a 0/0 colorless Construct artifact creature token with 'This token gets +1/+1 for each artifact you control.'\"\n"
            + "III — Search your library for an artifact card with mana cost {0} or {1}, put it onto the battlefield, then shuffle.")
            with
        {
            ProducedMana = ["C"],
        };

        AssertSearch([Profile(saga).Library[0]], Artifact, (seat, target) =>
        {
            Assert.True(seat.Player.Hand.Remove(1));
            seat.Player.EnterLand(1);
            seat.OwnTurns += 2;
            seat.Player.UpkeepLandModels();

            Assert.Contains(seat.Player.Board, permanent => permanent.Id == target);
            Assert.DoesNotContain(seat.Player.Board, permanent => permanent.Id == 1);
        });
    }

    /// <summary>Inventors' Fair finds an artifact and rewards the opposing Archivist once.</summary>
    [Fact]
    public void ActivateLandModels_InventorsFairSearch_TriggersArchivistOnce()
    {
        var fair = Card("Inventors' Fair", "Legendary Land",
            "At the beginning of your upkeep, if you control three or more artifacts, you gain 1 life.\n"
            + "{T}: Add {C}.\n"
            + "{4}, {T}, Sacrifice Inventors' Fair: Search your library for an artifact card, reveal it, put it into your hand, then shuffle. Activate only if you control three or more artifacts.")
            with
        {
            ProducedMana = ["C"],
        };

        AssertSearch([Profile(fair).Library[0], Artifact, Artifact, Artifact], Artifact, (seat, target) =>
        {
            GoldfishPlayer player = seat.Player;
            Assert.True(player.Hand.Remove(1));
            player.EnterLand(1);
            for (int id = 2; id <= 4; id++)
            {
                PutIntoPlay(player, id);
            }
            player.Mana.Float(new Mana(ManaColor.Colorless, 4));
            player.ActivateLandModels();

            Assert.Contains(target, player.Hand);
            Assert.DoesNotContain(player.Board, permanent => permanent.Id == 1);
        });
    }

    /// <summary>Transmute trades Drift of Phantasms for a three-drop and rewards the Archivist once.</summary>
    [Fact]
    public void Transmute_DriftOfPhantasmsSearch_TriggersArchivistOnce()
    {
        GoldfishCard drift = Profile(Card("Drift of Phantasms", "Creature — Spirit",
            "Defender\nFlying\nTransmute {1}{U}{U}", "{2}{U}", 3)).Library[0];

        AssertSearch([drift], Spell("Fixture three-drop", 3), (seat, target) =>
        {
            GoldfishPlayer player = seat.Player;
            player.Mana.Float(new Mana(ManaColor.Blue, 3));
            player.ActivateDoctor();

            Assert.DoesNotContain(1, player.Hand);
            Assert.Contains(target, player.Hand);
        });
    }

    /// <summary>Finale's library branch puts a creature onto the battlefield and rewards the Archivist once.</summary>
    [Fact]
    public void TryDoctorSearch_FinaleFindsCreatureInLibrary_TriggersArchivistOnce()
    {
        GoldfishCard finale = Profile(Card("Finale of Devastation", "Sorcery",
            "Search your library and/or graveyard for a creature card with mana value X or less and put it onto the battlefield. If you search your library this way, shuffle.\n"
            + "If X is 10 or more, creatures you control get +X/+X and gain haste until end of turn.", "{X}{G}{G}", 2)).Library[0];

        AssertSearch([finale], Creature("Fixture zero-cost creature", 1), (seat, target) =>
        {
            Assert.True(seat.Player.Cast(1, free: true));

            Assert.Contains(seat.Player.Board, permanent => permanent.Id == target);
        });
    }

    /// <summary>Tezzeret's minus-three ability finds a cheap artifact and rewards the Archivist once.</summary>
    [Fact]
    public void ActivateTezzeret_MinusThreeSearch_TriggersArchivistOnce()
    {
        var tezzeret = Card("Tezzeret, Cruel Captain", "Legendary Planeswalker — Tezzeret",
            "−3: Search your library for an artifact card with mana value 1 or less, reveal it, put it into your hand, then shuffle.",
            "{3}", 3) with
        {
            Loyalty = "4",
        };

        AssertSearch([Profile(tezzeret).Library[0]], Artifact, (seat, target) =>
        {
            GoldfishPlayer player = seat.Player;
            player.StartOwnTurn();
            PutIntoPlay(player, 1);
            GoldfishPlayer.Permanent planeswalker = Assert.Single(player.Board);
            player.ActivateCardModels();

            Assert.Equal(1, planeswalker.LoyaltyCounters);
            Assert.Contains(target, player.Hand);
        });
    }

    /// <summary>Unbargained Beseech puts its target into hand and rewards the opposing Archivist once.</summary>
    [Fact]
    public void ResolveCounsel_BeseechTheMirrorSearch_TriggersArchivistOnce()
    {
        GoldfishCard beseech = Profile(Card("Beseech the Mirror", "Sorcery",
            "Bargain\nSearch your library for a card, exile it face down, then shuffle. If this spell was bargained, you may cast the exiled card without paying its mana cost if that spell's mana value is 4 or less. Put the exiled card into your hand if it wasn't cast this way.",
            "{1}{B}{B}{B}", 4)).Library[0] with
        {
            Search = null,
        };

        AssertSearch([beseech], Artifact, (seat, target) =>
        {
            GoldfishPlayer player = seat.Player;
            Assert.Equal(target, player.TopCard);
            while (player.Library.Length > 1)
            {
                player.SetAside(0);
            }

            Assert.True(player.Cast(1, free: true));

            Assert.Contains(target, player.Hand);
        });
    }

    [Fact]
    public void ForecastTutorLand_UntypedBattlefieldSearch_CountsEligibleLand()
    {
        var land = Land;
        var tutor = new Tutor(CardType.None, null, Destination.Battlefield);
        GoldfishCard[] cards = [.. Enumerable.Repeat(Blank, PodRules.HandSize), land];
        var player = ArchivistTable(cards).Seats[1].Player;
        player.Open();

        Assert.True(GoldfishSearch.MatchesTutor(tutor, land));
        Assert.Contains(PodRules.HandSize + 1, player.Library.ToArray());
        Assert.Equal(1, player.Policy.Search.ForecastTutorLand(tutor));
    }

    /// <summary>A tutor that finds no eligible card still rewards the opposing Archivist once.</summary>
    [Fact]
    public void Resolve_TutorWithoutEligibleCard_TriggersArchivistOnce()
    {
        GoldfishCard tutor = Profile(Card("Worldly Tutor", "Instant",
            "Search your library for a creature card, reveal it, then shuffle and put the card on top.", "{G}", 1)).Library[0];
        Assert.NotNull(tutor.Search);

        AssertSearch([tutor], null, (seat, _) =>
        {
            GoldfishPlayer player = seat.Player;
            int[] libraryBefore = player.Library.ToArray();
            int handBefore = player.Hand.Count;
            Assert.DoesNotContain(libraryBefore, id => player.Card(id).IsCreature);

            Assert.True(player.Cast(1, free: true));

            Assert.Equal(libraryBefore, player.Library.ToArray());
            Assert.Equal(handBefore - 1, player.Hand.Count);
            Assert.Empty(player.Board);
        });
    }

    /// <summary>A charged Spacecraft search deploys the chosen card and rewards the Archivist once.</summary>
    [Fact]
    public void PutChargedSpacecraft_DeploysLibrarySpacecraft_TriggersArchivistOnce()
    {
        GoldfishCard spacecraft = Artifact with
        {
            Types = CardType.Artifact | CardType.Spacecraft,
            Station = new StationProfile([5], 5),
        };

        AssertSearch([], spacecraft, (seat, target) =>
        {
            GoldfishPlayer player = seat.Player;
            int index = player.Library.IndexOf(target);
            player.Policy.Search.PutChargedSpacecraft(index, charge: 3);

            GoldfishPlayer.Permanent deployed = Assert.Single(player.Board);
            Assert.Equal((target, 3), (deployed.Id, deployed.Charge));
        });
    }

    /// <summary>An artifact upgrade deploys the chosen card and rewards the Archivist once.</summary>
    [Fact]
    public void PutArtifactUpgrade_DeploysLibraryArtifact_TriggersArchivistOnce()
    {
        AssertSearch([], Artifact, (seat, target) =>
        {
            seat.Player.Policy.Search.PutArtifactUpgrade(target);

            Assert.Contains(seat.Player.Board, permanent => permanent.Id == target);
        });
    }

    /// <summary>An eliminated searcher cannot reward an Archivist in a table that is still playing.</summary>
    [Fact]
    public void Shuffle_SearchingDriverFinished_DoesNotTriggerArchivist()
    {
        TableGame table = ArchivistTable([]);
        TableGame.Seat archivist = table.Seats[0];
        TableGame.Seat searching = table.Seats[1];
        searching.Player.Open();
        searching.Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        Assert.True(searching.Player.Driver.Finished);
        Assert.False(table.Finished);
        var before = ArchivistTotals(archivist);

        searching.Player.Shuffle(searchedLibrary: true);

        Assert.Equal(before, ArchivistTotals(archivist));
    }

    /// <summary>The first Archivist draws before the drain ends the game and skips the second Archivist.</summary>
    [Fact]
    public void Shuffle_FirstArchivistFinishesGame_SkipsSecondArchivist()
    {
        GoldfishCard priest = Profile(Card("Marauding Blight-Priest", "Creature — Vampire Cleric",
            "Whenever you gain life, each opponent loses 1 life.", "{2}{B}", 3)).Library[0];
        TableGame table = ArchivistTable([], [GoldfishShippedRuleTests.ShippedCard("Archivist of Oghma")], [priest]);
        TableGame.Seat first = table.Seats[0];
        TableGame.Seat searching = table.Seats[1];
        TableGame.Seat second = table.Seats[2];
        searching.Player.Open();
        second.Player.Open();
        GoldfishCard archivist = Assert.Single(first.Player.Board).Card;
        Add(second.Player, archivist);
        PutIntoPlay(first.Player, 5);
        searching.Life = 1;
        second.Life = 1;
        table.Seats[3].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        Assert.False(searching.Player.Driver.Finished);
        var firstBefore = ArchivistTotals(first);
        var secondBefore = ArchivistTotals(second);

        searching.Player.Shuffle(searchedLibrary: true);

        Assert.Equal((firstBefore.Life + 1, firstBefore.Hand + 1), ArchivistTotals(first));
        Assert.Equal(TableLossCause.Drain, Assert.IsType<TableLoss>(searching.Loss).Cause);
        Assert.Equal(TableLossCause.Drain, Assert.IsType<TableLoss>(second.Loss).Cause);
        Assert.True(table.Finished);
        Assert.Same(first, table.Winner);
        Assert.Equal((secondBefore.Life - 1, secondBefore.Hand), ArchivistTotals(second));
    }

    /// <summary>An empty-library loss during the first Archivist's draw leaves the second Archivist free to trigger.</summary>
    [Fact]
    public void Shuffle_FirstArchivistRunsOutOfCards_StillTriggersSecond()
    {
        GoldfishCard priest = Profile(Card("Marauding Blight-Priest", "Creature — Vampire Cleric",
            "Whenever you gain life, each opponent loses 1 life.", "{2}{B}", 3)).Library[0];
        TableGame table = ArchivistTable([], [GoldfishShippedRuleTests.ShippedCard("Archivist of Oghma")], [priest]);
        TableGame.Seat first = table.Seats[0];
        TableGame.Seat searching = table.Seats[1];
        TableGame.Seat second = table.Seats[2];
        searching.Player.Open();
        second.Player.Open();
        GoldfishCard archivist = Assert.Single(first.Player.Board).Card;
        Add(second.Player, archivist);
        PutIntoPlay(first.Player, 5);
        searching.Life = 1;
        table.Seats[3].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        while (first.Player.Library.Length > 0)
        {
            first.Player.SetAside(first.Player.Library.Length - 1);
        }
        Assert.False(searching.Player.Driver.Finished);
        var secondBefore = ArchivistTotals(second);

        searching.Player.Shuffle(searchedLibrary: true);

        Assert.Equal(TableLossCause.EmptyLibrary, Assert.IsType<TableLoss>(first.Loss).Cause);
        Assert.Null(searching.Loss);
        Assert.False(table.Finished);
        Assert.Equal((secondBefore.Life + 1, secondBefore.Hand + 1), ArchivistTotals(second));
    }

    /// <summary>The Archivist's ability resolves in full before the life-gain trigger drains the last opponent.</summary>
    [Fact]
    public void Shuffle_ArchivistLifeGainWinsGame_DrawsBeforeTheDrain()
    {
        GoldfishCard priest = Profile(Card("Marauding Blight-Priest", "Creature — Vampire Cleric",
            "Whenever you gain life, each opponent loses 1 life.", "{2}{B}", 3)).Library[0];
        TableGame table = ArchivistTable([], observerCards: [priest]);
        TableGame.Seat archivist = table.Seats[0];
        TableGame.Seat searching = table.Seats[1];
        searching.Player.Open();
        PutIntoPlay(archivist.Player, 5);
        searching.Life = 1;
        table.Seats[2].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        table.Seats[3].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        var before = ArchivistTotals(archivist);
        Assert.True(archivist.Player.Library.Length > 0);

        searching.Player.Shuffle(searchedLibrary: true);

        Assert.Equal((before.Life + 1, before.Hand + 1), ArchivistTotals(archivist));
        Assert.Equal(TableLossCause.Drain, searching.Loss?.Cause);
        Assert.Same(archivist, table.Winner);
    }

    /// <summary>Only an active Spacecraft effect untaps a tapped land and waives the shock land payment.</summary>
    [Theory]
    [InlineData(2, true, 2)]
    [InlineData(3, false, 0)]
    public void LandsEnterUntapped_ChargeGatedEffect_RequiresMinimumCharge(int charge, bool tapped, int lifePaid)
    {
        GoldfishCard ship = Artifact with
        {
            Types = CardType.Artifact | CardType.Spacecraft,
            Effects = [new Effect(EffectKind.UntappedLands, Trigger.Resolution, 0) { MinimumCharge = 3 }],
        };
        var cove = Card("Tranquil Cove", "Land",
            "This land enters tapped.\nWhen this land enters, you gain 1 life.\n{T}: Add {W} or {U}.") with
        {
            ProducedMana = ["W", "U"],
        };
        var fountain = Card("Hallowed Fountain", "Land — Plains Island",
            "({T}: Add {W} or {U}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.") with
        {
            ProducedMana = ["W", "U"],
        };
        GoldfishDeck lands = Profile(cove, fountain);
        GoldfishPlayer player = Player(ship, lands.Library[0], lands.Library[1]);
        player.Open();
        Assert.True(player.Hand.Remove(1));
        player.Resolve(1, charge: charge);

        Assert.True(player.Hand.Remove(2));
        player.EnterLand(2);
        double lifeBeforeShock = player.Driver.Life;
        Assert.True(player.Hand.Remove(3));
        player.EnterLand(3);

        Assert.Equal(tapped, Assert.Single(player.Board, permanent => permanent.Id == 2).Tapped);
        Assert.False(Assert.Single(player.Board, permanent => permanent.Id == 3).Tapped);
        Assert.Equal(lifeBeforeShock - lifePaid, player.Driver.Life);
    }

    /// <summary>Opens the searcher's hand and checks the reward from one search.</summary>
    private static void AssertSearch(GoldfishCard[] opening, GoldfishCard? target, Action<TableGame.Seat, int> search)
    {
        GoldfishCard[] cards = [.. opening, .. Enumerable.Repeat(Blank, PodRules.HandSize - opening.Length)];
        if (target is not null)
        {
            cards = [.. cards, target];
        }
        TableGame table = ArchivistTable(cards);
        TableGame.Seat archivist = table.Seats[0];
        TableGame.Seat searching = table.Seats[1];
        searching.Player.Open();
        searching.MainPhase = true;
        int targetId = PodRules.HandSize + 1;
        if (target is not null)
        {
            Assert.Contains(targetId, searching.Player.Library.ToArray());
        }
        var before = ArchivistTotals(archivist);

        search(searching, targetId);

        if (target is not null)
        {
            Assert.DoesNotContain(targetId, searching.Player.Library.ToArray());
        }
        Assert.Equal((before.Life + 1, before.Hand + 1), ArchivistTotals(archivist));
    }
}
