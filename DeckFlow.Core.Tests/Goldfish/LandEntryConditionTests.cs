using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises land entry conditions read by the card profiler.</summary>
public sealed class LandEntryConditionTests
{
    /// <summary>Checks both sides of each land count against the board before entry.</summary>
    [Theory]
    [InlineData("Glacial Fortress", "Land", "This land enters tapped unless you control a Plains or an Island.\n{T}: Add {W} or {U}.", "Island", 0, 1)]
    [InlineData("Castle Vantress", "Land", "This land enters tapped unless you control an Island.\n{T}: Add {U}.\n{2}{U}{U}, {T}: Scry 2.", "Island", 0, 1)]
    [InlineData("Deserted Beach", "Land", "This land enters tapped unless you control two or more other lands.\n{T}: Add {W} or {U}.", null, 1, 2)]
    [InlineData("Concealed Courtyard", "Land", "This land enters tapped unless you control two or fewer other lands.\n{T}: Add {W} or {B}.", null, 3, 2)]
    [InlineData("Canopy Vista", "Land — Forest Plains", "({T}: Add {G} or {W}.)\nThis land enters tapped unless you control two or more basic lands.", "Basic", 1, 2)]
    [InlineData("Abandoned Air Temple", "Land", "This land enters tapped unless you control a basic land.\n{T}: Add {W}.\n{3}{W}, {T}: Put a +1/+1 counter on each creature you control.", "Basic", 0, 1)]
    [InlineData("Mystic Sanctuary", "Land — Island", "({T}: Add {U}.)\nThis land enters tapped unless you control three or more other Islands.\nWhen this land enters untapped, you may put target instant or sorcery card from your graveyard on top of your library.", "Island", 2, 3)]
    [InlineData("Idyllic Grange", "Land — Plains", "({T}: Add {W}.)\nThis land enters tapped unless you control three or more other Plains.\nWhen this land enters untapped, put a +1/+1 counter on target creature you control.", "Plains", 2, 3)]
    [InlineData("Test Harbor", "Land", "This land enters tapped unless you control an Island or a Plains.\n{T}: Add {U} or {W}.", "Island", 0, 1)]
    public void EntersUsingLandsAlreadyOnBoard(string name, string type, string oracle, string? qualifier,
        int tappedCount, int untappedCount)
    {
        GoldfishCard card = Profile(Card(name, type, oracle)).Library[0];
        GoldfishCard matching = qualifier == "Island" ? Land with
        {
            Name = "Island",
            LandTypes = ManaColor.Blue,
        } : Land;

        Check(tappedCount, tapped: true);
        Check(untappedCount, tapped: false);

        void Check(int count, bool tapped)
        {
            GoldfishPlayer player = Player(card);
            if (qualifier is not null)
            {
                AddLands(player, Land with
                {
                    Name = "Nonbasic Forest",
                    IsBasicLand = false,
                    LandTypes = ManaColor.Green,
                }, 1);
            }

            AddLands(player, matching, count);
            player.EnterLand(1);
            Assert.Equal(tapped, player.Board[^1].Tapped);
        }
    }

    /// <summary>Checks that a matching land in hand can be revealed without leaving the hand.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EntersUsingLandRevealedFromHand(bool matchingType)
    {
        GoldfishCard card = Profile(Card("Port Town", "Land",
            "As this land enters, you may reveal a Plains or Island card from your hand. If you don't, this land enters tapped.\n{T}: Add {W} or {U}.")).Library[0];
        GoldfishCard handLand = Land with
        {
            LandTypes = matchingType ? ManaColor.White : ManaColor.Black,
        };
        GoldfishPlayer player = Player(card, handLand);
        player.Hand.Add(2);
        AddLands(player, Land, 1);

        player.EnterLand(1);

        Assert.Equal(!matchingType, player.Board[^1].Tapped);
        Assert.Contains(2, player.Hand);
    }

    /// <summary>Checks the number of living opponents rather than the size of the table.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void EntersUsingLivingOpponents(int opponents, bool tapped)
    {
        GoldfishCard card = Profile(Card("Sea of Clouds", "Land",
            "This land enters tapped unless you have two or more opponents.\n{T}: Add {W} or {U}.")).Library[0];
        TableGame game = Table(card);
        for (int i = opponents + 1; i < game.Seats.Length; i++)
        {
            game.Seats[i].Loss = new TableLoss(TableLossCause.OwnLifePayment, null, 1);
        }

        GoldfishPlayer player = game.Seats[0].Player;
        player.EnterLand(1);

        Assert.Equal(tapped, player.Board[^1].Tapped);
    }

    /// <summary>Counts lands across living opponents and uses the profiled fallback in solo games.</summary>
    [Theory]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public void EntersUsingOpponentLandsOnlyAtTable(int count, bool tapped)
    {
        GoldfishCard card = Profile(Card("Turbulent Moor", "Land — Plains Swamp",
            "({T}: Add {W} or {B}.)\nThis land enters tapped unless your opponents control eight or more lands.")).Library[0];
        TableGame game = Table(card);
        game.Seats[3].Loss = new TableLoss(TableLossCause.OwnLifePayment, null, 1);
        AddLands(game.Seats[3].Player, Land, 1);
        AddLands(game.Seats[1].Player, Land, 4);
        AddLands(game.Seats[2].Player, Land, count - 4);
        GoldfishPlayer player = game.Seats[0].Player;
        AddLands(player, Land, 1);

        player.EnterLand(1);

        Assert.Equal(tapped, player.Board[^1].Tapped);
        GoldfishPlayer solo = Player(card);
        solo.EnterLand(1);
        Assert.Equal(!card.EntersUntapped, solo.Board[^1].Tapped);
    }

    /// <summary>Checks the named land's condition against creatures already in play.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EntersUsingLegendaryCreature(bool legendary)
    {
        GoldfishCard card = Profile(Card("Minas Tirith", "Legendary Land",
            "Minas Tirith enters tapped unless you control a legendary creature.\n{T}: Add {W}.\n"
            + "{1}{W}, {T}: Draw a card. Activate only if you attacked with two or more creatures this turn.")).Library[0];
        GoldfishPlayer player = Player(card);
        Add(player, Creature("Helper", 1) with
        {
            IsLegendary = legendary,
        });

        player.EnterLand(1);

        Assert.Equal(!legendary, player.Board[^1].Tapped);
    }

    /// <summary>Pays the profiled life cost only when the player is above eight life.</summary>
    [Theory]
    [InlineData("Hallowed Fountain", 8, true, 8)]
    [InlineData("Hallowed Fountain", 9, false, 7)]
    [InlineData("Test Fountain", 9, false, 7)]
    public void EntersUsingLifePayment(string name, int life, bool tapped, int remaining)
    {
        const string entry = "As this land enters, you may pay 2 life. If you don't, it enters tapped.";
        GoldfishDeck deck = Profile(Card(name, "Land — Plains Island", "({T}: Add {W} or {U}.)\n" + entry));
        GoldfishCard card = deck.Library[0];
        GoldfishPlayer player = Player(card);
        ((GoldfishGame)player.Driver).Life = life;

        player.EnterLand(1);

        Assert.Null(card.SimulationNote);
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(card.Lines, line => line.Text == entry).Status);
        Assert.True(new GoldfishDeckFacts(deck).HasLandModels);
        Assert.Equal(1, GoldfishPolicy.Threat(card));
        Assert.Equal(tapped, player.Board[^1].Tapped);
        Assert.Equal((double)remaining, player.Driver.Life);
    }

    /// <summary>Reports the recognized entry line as covered in both reading modes.</summary>
    [Theory]
    [InlineData("Blood Crypt", "Land — Swamp Mountain",
        "As this land enters, you may pay 2 life. If you don't, it enters tapped.", "({T}: Add {B} or {R}.)")]
    [InlineData("Choked Estuary", "Land",
        "As this land enters, you may reveal an Island or Swamp card from your hand. If you don't, this land enters tapped.",
        "{T}: Add {U} or {B}.")]
    [InlineData("The Black Gate", "Legendary Land — Gate",
        "As The Black Gate enters, you may pay 3 life. If you don't, it enters tapped.", "{T}: Add {B}.")]
    public void FrontLandEntryDoesNotAcceptReadings(string name, string type, string entry, string mana)
    {
        GoldfishDeck deck = Profile(Card(name, type, entry + "\n" + mana));
        AssertEntryIsRead(deck, entry, backFace: false);
    }

    /// <summary>Protects the land-face payment while leaving the spell face available to its own readers.</summary>
    [Fact]
    public void ModalLandEntryDoesNotAcceptReadings()
    {
        const string entry = "As this land enters, you may pay 3 life. If you don't, it enters tapped.";
        GoldfishDeck deck = Profile(Card("Agadeem's Awakening // Agadeem, the Undercrypt", "Sorcery // Land", "", "{X}{B}{B}{B}", 3) with
        {
            Layout = "modal_dfc",
            CardFaces =
            [
                new ScryfallFaceData
                {
                    Name = "Agadeem's Awakening",
                    TypeLine = "Sorcery",
                    ManaCost = "{X}{B}{B}{B}",
                    OracleText = "Return from your graveyard to the battlefield any number of target creature cards that each have a different mana value X or less.",
                },
                new ScryfallFaceData
                {
                    Name = "Agadeem, the Undercrypt",
                    TypeLine = "Land",
                    OracleText = entry + "\n{T}: Add {B}.",
                },
            ],
        });
        AssertEntryIsRead(deck, entry, backFace: true);
        GoldfishCard card = deck.Library[0];
        Assert.NotEqual(GoldfishLandEntryKind.None, card.LandEntry.Kind);
        Assert.Equal(GoldfishPolicy.Threat(card with { LandEntry = default }), GoldfishPolicy.Threat(card));
    }

    /// <summary>Gives a land without an entry rule no threat from land entry.</summary>
    [Fact]
    public void LandWithoutEntryRuleHasNoThreat()
    {
        GoldfishCard card = Profile(Card("Test Grove", "Land", "{T}: Add {G}.")).Library[0];

        Assert.Equal(0, GoldfishPolicy.Threat(card));
    }

    /// <summary>Leaves the unsupported Elemental reveal line eligible for a reading.</summary>
    [Fact]
    public void FlamekinVillageEntryStaysPartlyRead()
    {
        const string entry = "As this land enters, you may reveal an Elemental card from your hand. If you don't, this land enters tapped.";
        GoldfishDeck deck = Profile(Card("Flamekin Village", "Land", entry
            + "\n{T}: Add {R}.\n{R}, {T}: Target creature gains haste until end of turn."));
        GoldfishOracleLine line = Assert.Single(deck.Library[0].Lines, line => line.Text == entry);

        Assert.Equal(GoldfishLineStatus.PartlyRead, line.Status);
        Assert.Contains(entry, GoldfishReadingBrief.Build(deck, []));
    }

    private static void AssertEntryIsRead(GoldfishDeck deck, string entry, bool backFace)
    {
        GoldfishCard card = deck.Library[0];
        GoldfishOracleLine line = Assert.Single(card.Lines, line => line.Text == entry);
        Assert.Equal(GoldfishLineStatus.Read, line.Status);
        Assert.Equal(backFace, line.BackFace);
        Assert.Null(card.SimulationNote);

        var effect = new GoldfishCard.Effect(GoldfishCard.EffectKind.LifeGain, GoldfishCard.Trigger.EntersOrAttacks, 2);
        var reading = new GoldfishReading(card.Name, entry, GoldfishReadingOutcome.Approximate, [effect]);
        var result = new GoldfishReadingResult([reading], []);
        foreach (bool table in new[] { false, true })
        {
            Assert.DoesNotContain("read: " + entry, GoldfishReadingBrief.Build(deck, [], table), StringComparison.Ordinal);
            GoldfishReadingApplication applied = GoldfishReadingApplicator.Apply(deck, result, table);
            Assert.Empty(applied.AppliedReadings);
            Assert.Equal($"{card.Name}: expected one partly read or unread line matching \"{entry}\". Found 0.",
                Assert.Single(applied.Warnings));
        }
    }

    /// <summary>Reads the back face's payment even if the front has a conflicting entry sentence.</summary>
    [Theory]
    [InlineData("As this land enters, you may pay 3 life. If you don't, it enters tapped.")]
    [InlineData("As Boggart Bog enters, you may pay 3 life. If you don't, this land enters tapped.")]
    public void ModalLandUsesOnlyItsLandFace(string entry)
    {
        GoldfishCard card = Profile(Card("Boggart Trawler // Boggart Bog", "Creature — Goblin // Land", "", "{2}{B}", 3) with
        {
            Layout = "modal_dfc",
            CardFaces =
            [
                new ScryfallFaceData
                {
                    Name = "Boggart Trawler",
                    TypeLine = "Creature — Goblin",
                    ManaCost = "{2}{B}",
                    Power = "3",
                    Toughness = "1",
                    OracleText = "When this creature enters, exile target player's graveyard.\n"
                        + "As this land enters, you may pay 2 life. If you don't, it enters tapped.",
                },
                new ScryfallFaceData
                {
                    Name = "Boggart Bog",
                    TypeLine = "Land",
                    OracleText = entry + "\n{T}: Add {B}.",
                },
            ],
        }).Library[0];
        GoldfishPlayer player = Player(card);
        ((GoldfishGame)player.Driver).Life = 9;

        player.EnterLand(1);

        Assert.True(card.HasLandFace);
        Assert.False(card.IsLand);
        Assert.NotNull(card.SimulationNote);
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(card.Lines, line => line.BackFace && line.Text == entry).Status);
        Assert.NotEqual(GoldfishLineStatus.Read, Assert.Single(card.Lines, line => !line.BackFace && line.Text.StartsWith("As this land enters,")).Status);
        Assert.False(player.Board[^1].Tapped);
        Assert.Equal(6.0, player.Driver.Life);
    }

    /// <summary>Applies the modal land's life payment threshold in a deck without land models.</summary>
    [Theory]
    [InlineData(9, false, 6)]
    [InlineData(8, true, 8)]
    public void EnterLand_ModalLifePaymentWithoutLandModels_PaysOnlyAboveEightLife(int life, bool tapped, int remaining)
    {
        const string entry = "As this land enters, you may pay 3 life. If you don't, it enters tapped.";
        GoldfishDeck deck = Profile(Card("Agadeem's Awakening // Agadeem, the Undercrypt", "Sorcery // Land", "", "{X}{B}{B}{B}", 3) with
        {
            Layout = "modal_dfc",
            CardFaces =
            [
                new ScryfallFaceData
                {
                    Name = "Agadeem's Awakening",
                    TypeLine = "Sorcery",
                    ManaCost = "{X}{B}{B}{B}",
                    OracleText = "Return from your graveyard to the battlefield any number of target creature cards that each have a different mana value X or less.",
                },
                new ScryfallFaceData
                {
                    Name = "Agadeem, the Undercrypt",
                    TypeLine = "Land",
                    OracleText = entry + "\n{T}: Add {B}.",
                },
            ],
        });
        Assert.False(new GoldfishDeckFacts(deck).HasLandModels);
        GoldfishPlayer player = Player(deck.Library[0]);
        ((GoldfishGame)player.Driver).Life = life;

        player.EnterLand(1);

        Assert.Equal(tapped, player.Board[^1].Tapped);
        Assert.Equal((double)remaining, player.Driver.Life);
    }

    /// <summary>Uses the existing tap decision for an unsupported entry sentence.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnknownEntryUsesProfiledFallback(bool entersUntapped)
    {
        GoldfishCard card = Profile(Card("Gilt-Leaf Palace", "Land",
            "As this land enters, you may reveal an Elf card from your hand. If you don't, this land enters tapped.\n{T}: Add {B} or {G}.")).Library[0] with
        {
            EntersUntapped = entersUntapped,
        };
        GoldfishPlayer player = Player(card);

        player.EnterLand(1);

        Assert.Equal(!entersUntapped, player.Board[^1].Tapped);
    }

    /// <summary>Creates a fixed table with the land under test in the first seat's deck.</summary>
    private static TableGame Table(GoldfishCard card)
    {
        GoldfishDeck[] decks = Create();
        decks[0] = Deck([Blank], [card]);
        return new TableGame(decks, 7, 0);
    }

    /// <summary>Sets up lands already on the battlefield without firing their entry effects.</summary>
    private static void AddLands(GoldfishPlayer player, GoldfishCard land, int count)
    {
        for (int i = 0; i < count; i++)
        {
            player.Board.Add(new GoldfishPlayer.Permanent(land, -1, 0, true, false, 0));
        }
    }
}
