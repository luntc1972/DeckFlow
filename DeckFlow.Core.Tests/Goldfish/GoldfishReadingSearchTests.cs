using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies exact library search readings through validation, profiling, and play.</summary>
public sealed class GoldfishReadingSearchTests
{
    private const string Name = "Example Tutor";
    private const string Line = "Choose a color.";
    private const string SecondLine = "Choose a number.";
    private const string SpacecraftTier = "8+ | Choose a color.";
    private const string SpacecraftOracle = "Station\n" + SpacecraftTier;
    private const string SpacecraftType = "Artifact — Spacecraft";
    private const string SearchLine = "Search your library for an artifact card with mana value 3 or less, reveal it, put it into your hand, then shuffle.";
    private const string Search = """{"kind":"search","trigger":"resolution","types":["artifact"],"maxManaValue":3,"to":"hand"}""";
    private const string Draw = """{"kind":"draw","trigger":"resolution","amount":1}""";
    private const string Loss = """{"kind":"lifeLoss","trigger":"resolution","amount":1}""";

    /// <summary>Reads the example and retains the other effect on the same line.</summary>
    [Fact]
    public void SearchCanShareALineWithLifeLoss()
    {
        GoldfishReading reading = Assert.Single(Read(Entry(Search + "," + Loss, SearchLine)).Readings);

        Assert.Equal(new Tutor(CardType.Artifact, 3, Destination.Hand), reading.Search);
        Assert.Equal(EffectKind.LifeLoss, Assert.Single(reading.Effects).Kind);
        Assert.Equal(2, reading.EffectCount);
    }

    /// <summary>Supports unrestricted searches and all permitted type names at either mana value boundary.</summary>
    [Theory]
    [InlineData("", CardType.None, null)]
    [InlineData(""" "maxManaValue":0, """, CardType.None, 0)]
    [InlineData(""" "maxManaValue":20,"types":["artifact","creature","enchantment","instant","sorcery","land","spacecraft","aura","equipment"], """,
        CardType.Artifact | CardType.Creature | CardType.Enchantment | CardType.Instant | CardType.Sorcery
            | CardType.Land | CardType.Spacecraft | CardType.Aura | CardType.Equipment, 20)]
    public void SearchAcceptsOptionalFilters(string fields, CardType types, int? manaValue)
    {
        string effect = $$"""{"kind":"search","trigger":"resolution",{{fields}}"to":"hand"}""";
        Assert.Equal(new Tutor(types, manaValue, Destination.Hand), Assert.Single(Read(Entry(effect)).Readings).Search);
    }

    /// <summary>Rejects unsupported outcomes, triggers, filters, destinations, and fields.</summary>
    [Theory]
    [InlineData("""{"kind":"search","trigger":"resolution","to":"hand"}""", "requires an exact reading", "approximate")]
    [InlineData("""{"kind":"search","trigger":"activation","to":"hand"}""", "requires the resolution trigger")]
    [InlineData("""{"kind":"search","trigger":"continuous","to":"hand"}""", "requires the resolution trigger")]
    [InlineData("""{"kind":"search","trigger":"turnStart","to":"hand"}""", "requires the resolution trigger")]
    [InlineData("""{"kind":"search","trigger":"resolution","types":[],"to":"hand"}""", "nonempty array")]
    [InlineData("""{"kind":"search","trigger":"resolution","types":"artifact","to":"hand"}""", "nonempty array")]
    [InlineData("""{"kind":"search","trigger":"resolution","types":["artifact","artifact"],"to":"hand"}""", "duplicate card type")]
    [InlineData("""{"kind":"search","trigger":"resolution","types":["planeswalker"],"to":"hand"}""", "unknown card type")]
    [InlineData("""{"kind":"search","trigger":"resolution","types":[1],"to":"hand"}""", "unknown card type")]
    [InlineData("""{"kind":"search","trigger":"resolution","maxManaValue":-1,"to":"hand"}""", "integer from 0 to 20")]
    [InlineData("""{"kind":"search","trigger":"resolution","maxManaValue":21,"to":"hand"}""", "integer from 0 to 20")]
    [InlineData("""{"kind":"search","trigger":"resolution","maxManaValue":2.5,"to":"hand"}""", "integer from 0 to 20")]
    [InlineData("""{"kind":"search","trigger":"resolution","maxManaValue":"3","to":"hand"}""", "integer from 0 to 20")]
    [InlineData("""{"kind":"search","trigger":"resolution"}""", ".to")]
    [InlineData("""{"kind":"search","trigger":"resolution","to":"graveyard"}""", "expected hand, libraryTop or battlefield")]
    [InlineData("""{"kind":"search","trigger":"resolution","to":"hand","entersTapped":true}""", "only a battlefield search")]
    [InlineData("""{"kind":"search","trigger":"resolution","to":"libraryTop","entersTapped":false}""", "only a battlefield search")]
    [InlineData("""{"kind":"search","trigger":"resolution","to":"battlefield","entersTapped":1}""", "expected a boolean")]
    [InlineData("""{"kind":"search","trigger":"resolution","to":"hand","amount":1}""", ".amount")]
    [InlineData("""{"kind":"search","trigger":"resolution","to":"hand","colors":["blue"]}""", ".colors")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"types":["artifact"]}""", ".types")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"maxManaValue":3}""", ".maxManaValue")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"to":"hand"}""", ".to")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"entersTapped":false}""", ".entersTapped")]
    public void InvalidSearchReadingsAreRefused(string effect, string message, string outcome = "effects") =>
        Refused(Entry(effect, outcome: outcome), message);

    /// <summary>Allows only one search across line effects and card readings.</summary>
    [Fact]
    public void SecondSearchIsRefused()
    {
        Refused(Entry(Search + "," + Search), "only one search");
        Refused(Entry(Search) + "," + Entry(Search), "duplicate reading");
        Refused(Entry(Search) + "," + Entry(Search, SecondLine, card: "example tutor"), "only one search");
    }

    /// <summary>Includes the search in both effect limits.</summary>
    [Fact]
    public void SearchCountsTowardEffectLimits()
    {
        string threeEffects = Entry(Search + "," + Draw + "," + Loss);
        Assert.Single(Read(threeEffects).Readings);
        Assert.Equal(2, Read(threeEffects + "," + Entry(Draw, SecondLine)).Readings.Count);
        Refused(Entry(Search + "," + Draw + "," + Draw + "," + Loss), "one to three effects");
        Refused(threeEffects + "," + Entry(Draw + "," + Loss, SecondLine), "exceeds four effects");
    }

    /// <summary>Preserves the source when the profile is a land or already has a native search.</summary>
    [Theory]
    [InlineData("land", "search to a land")]
    [InlineData("tutor", "native search")]
    [InlineData("ramp", "native search")]
    [InlineData("hand", "native search")]
    [InlineData("x", "native search")]
    public void SearchCannotReplaceALandOrCoexistWithANativeSearch(string existing, string warning)
    {
        GoldfishCard card = Fixture() with
        {
            IsLand = existing == "land",
            Search = existing == "tutor" ? new Tutor(CardType.None, null, Destination.Hand) : null,
            LandsToBattlefield = existing == "ramp" ? 1 : 0,
            LandsToHand = existing == "hand" ? 1 : 0,
            SearchesXLands = existing == "x",
        };
        GoldfishDeck deck = Deck([Blank], [card]);

        GoldfishReadingApplication application = GoldfishReadingApplicator.Apply(deck, Read(Entry(Search)));

        Assert.Empty(application.AppliedReadings);
        Assert.Contains(warning, Assert.Single(application.Warnings));
        Assert.Same(deck, application.Deck);
    }

    /// <summary>Preserves a search already read on another line.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SearchCannotBeAddedOnADifferentLine(bool shipped)
    {
        string oracle = Line + "\n" + SecondLine;
        string reading = Entry(Search, SecondLine);
        GoldfishDeck deck = shipped
            ? ProfileRule(reading, oracle)
            : GoldfishReadingApplicator.Apply(Deck([Blank], [Fixture(oracle)]), Read(reading)).Deck;
        GoldfishCard source = FindTutor(deck);
        Assert.Equal(1, source.SearchLineIndex);
        Assert.NotNull(source.Search);
        Assert.Equal(0, source.Search.MinimumCharge);

        GoldfishReadingApplication application = GoldfishReadingApplicator.Apply(deck, Read(Entry(Search)));

        Assert.Empty(application.AppliedReadings);
        Assert.Contains("another line already has a search", Assert.Single(application.Warnings));
        Assert.Same(deck, application.Deck);
    }

    /// <summary>Replaces the shipped search with a user search, a draw, or an effectless reading.</summary>
    [Theory]
    [InlineData("search")]
    [InlineData("draw")]
    [InlineData("none")]
    public void UserReadingReplacesTheShippedSearchOnTheSameLine(string replacement)
    {
        GoldfishDeck deck = ProfileRule(Entry(Search));
        GoldfishCard original = FindTutor(deck);
        Assert.Equal(0, original.SearchLineIndex);
        Assert.True(original.SearchFromReading);
        Assert.True(original.Lines[0].FromCardRule);

        string reading = replacement switch
        {
            "search" => Entry("""{"kind":"search","trigger":"resolution","types":["creature"],"to":"libraryTop"}"""),
            "draw" => Entry(Draw),
            _ => $$"""{"card":"{{Name}}","line":"{{Line}}","outcome":"no effect that matters"}""",
        };
        GoldfishReadingApplication application = GoldfishReadingApplicator.Apply(deck, Read(reading));
        Assert.Empty(application.Warnings);
        GoldfishCard card = FindTutor(application.Deck);
        Assert.False(card.Lines[0].FromCardRule);

        Assert.Equal(replacement == "search" ? new Tutor(CardType.Creature, null, Destination.LibraryTop) : null, card.Search);
        Assert.Equal(replacement == "search" ? (int?)0 : null, card.SearchLineIndex);
        Assert.Equal(replacement == "search", card.SearchFromReading);
        Assert.Equal(replacement != "none", card.IsModelled);
        if (replacement == "draw")
        {
            Assert.Equal(EffectKind.Draw, Assert.Single(card.Effects).Kind);
        }
    }

    /// <summary>Requires the Spacecraft tier's charge before a user search can resolve.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void SpacecraftSearchRequiresTierCharge(int charge)
    {
        string reading = Entry(Search, line: SpacecraftTier);
        GoldfishReadingApplication application = GoldfishReadingApplicator.Apply(
            Deck([Blank], [Fixture(SpacecraftOracle, SpacecraftType)]), Read(reading));
        Assert.Empty(application.Warnings);
        GoldfishCard source = FindTutor(application.Deck);
        Assert.NotNull(source.Search);
        Assert.Equal(8, source.Search.MinimumCharge);
        Assert.False(source.Lines[1].FromCardRule);

        GoldfishCard target = Fixture(Line, "Artifact", "Eligible", 3);
        GoldfishPlayer player = Game(Deck([Blank], [source, target])).Player!;
        player.Open();
        player.Hand.Clear();
        int targetId = Id(player, target.Name);
        player.PutOnTop(targetId);

        player.Resolve(Id(player, Name), charge: charge);

        if (charge == 0)
        {
            Assert.Empty(player.Hand);
            Assert.Equal(targetId, player.TopCard);
        }
        else
        {
            Assert.Equal(targetId, Assert.Single(player.Hand));
        }
    }

    /// <summary>Refuses a shipped search on the Spacecraft tier line.</summary>
    [Fact]
    public void ShippedSearchCannotBeAddedOnASpacecraftTierLine()
    {
        string reading = Entry(Search, line: SpacecraftTier);
        GoldfishCard source = FindTutor(ProfileRule(reading, SpacecraftOracle, SpacecraftType));

        Assert.Null(source.Search);
        Assert.False(source.Lines[1].FromCardRule);
    }

    /// <summary>Finds the only eligible target and puts it into the requested zone.</summary>
    [Theory]
    [InlineData("hand", false)]
    [InlineData("libraryTop", false)]
    [InlineData("battlefield", false)]
    [InlineData("battlefield", true)]
    public void SearchResolvesWithNativeLimitsAndDestinations(string destination, bool tappedLand)
    {
        string fields = tappedLand ? """ ,"entersTapped":true """ : "";
        string type = tappedLand ? "land" : "artifact";
        string effect = $$"""{"kind":"search","trigger":"resolution","types":["{{type}}"],"maxManaValue":3,"to":"{{destination}}"{{fields}}}""";
        GoldfishCard source = Apply(Fixture(), effect);
        GoldfishCard target = tappedLand ? Land : Fixture("You gain 2 life.", "Artifact", "Eligible", 3);
        GoldfishCard wrongType = Spell("Wrong type", 2) with { Types = CardType.Sorcery };
        GoldfishCard tooExpensive = target with
        {
            Name = "Too expensive",
            ManaValue = 4,
        };
        GoldfishGame game = Game(Deck([Blank], [source, wrongType, tooExpensive, target]));
        GoldfishPlayer player = game.Player!;
        player.Open();
        player.Hand.Clear();
        int targetId = Id(player, target.Name);
        player.PutOnTop(targetId);
        player.PutOnTop(Id(player, tooExpensive.Name));
        player.PutOnTop(Id(player, wrongType.Name));
        double life = game.Life;

        player.Resolve(Id(player, Name));

        if (destination == "hand")
        {
            Assert.Equal(targetId, Assert.Single(player.Hand));
        }
        else if (destination == "libraryTop")
        {
            Assert.Equal(targetId, player.TopCard);
        }
        else
        {
            var permanent = Assert.Single(player.Board);
            Assert.Equal(targetId, permanent.Id);
            Assert.Equal(tappedLand, permanent.Land);
            Assert.Equal(tappedLand, permanent.Tapped);
            Assert.Equal(life + (tappedLand ? 0 : 2), game.Life);
        }

        Assert.Contains(Id(player, wrongType.Name), player.Library.ToArray());
        Assert.Contains(Id(player, tooExpensive.Name), player.Library.ToArray());
    }

    /// <summary>Leaves the library cards in the library when neither matches the restrictions.</summary>
    [Fact]
    public void SearchWithoutALegalTargetFindsNothing()
    {
        GoldfishCard source = Apply(Fixture(), Search);
        GoldfishCard wrongType = Spell("Wrong type", 2) with { Types = CardType.Creature };
        GoldfishCard tooExpensive = Fixture(Line, "Artifact", "Too expensive", 4);
        GoldfishPlayer player = Game(Deck([Blank], [source, wrongType, tooExpensive])).Player!;
        player.Open();
        player.Hand.Clear();
        player.PutOnTop(Id(player, wrongType.Name));
        player.PutOnTop(Id(player, tooExpensive.Name));
        int before = player.Library.Length;

        player.Resolve(Id(player, Name));

        Assert.Empty(player.Hand);
        Assert.Empty(player.Board);
        Assert.Equal(before, player.Library.Length);
    }

    /// <summary>Casts a search-only sorcery in the normal pilot loop using either reading source.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PilotCastsASearchOnlySorcery(bool shipped)
    {
        GoldfishCard source = shipped ? FindTutor(ProfileRule(Entry(Search))) : Apply(Fixture(), Search);
        GoldfishCard target = Fixture(Line, "Artifact", "Eligible", 3);
        GoldfishGame game = Game(Deck([Blank], [source, Land, .. Enumerable.Repeat(Blank, 45), target]));
        Assert.True(source.IsModelled);
        Assert.Empty(source.Effects);

        game.Play();

        GoldfishPlayer player = game.Player!;
        Assert.DoesNotContain(Id(player, Name), player.Hand);
        // The game never draws this deep, and the tutor target can be discarded to hand size.
        Assert.DoesNotContain(Id(player, target.Name), player.Library.ToArray());
    }

    /// <summary>Preserves a search from a reading when another line gets a new effect.</summary>
    [Fact]
    public void ReplacingADifferentLinePreservesAnExistingReadingSearch()
    {
        var original = ProfileRule(Entry(Draw, SecondLine), Line + "\n" + SecondLine);
        var deck = GoldfishReadingApplicator.Apply(original, Read(Entry(Search))).Deck;

        var replacement = GoldfishReadingApplicator.Apply(deck, Read(Entry(Loss, SecondLine)));

        Assert.Single(replacement.AppliedReadings);
        GoldfishCard card = FindTutor(replacement.Deck);
        Assert.True(card.SearchFromReading);
        Assert.Equal(FindTutor(deck).Search, card.Search);
        Assert.Equal(0, card.SearchLineIndex);
        Assert.Equal(EffectKind.LifeLoss, Assert.Single(card.Effects).Kind);
    }

    /// <summary>Restores the Sorcery baseline when a search-only reading replaces the Instant's removal effect.</summary>
    [Fact]
    public void SearchOnlyReadingRestoresNewRemovalBaseline()
    {
        const string oracle = "Return target creature to its owner's hand.\n" + Line;
        GoldfishCard card = Fixture(oracle, "Instant");
        GoldfishCard baseline = Fixture(oracle);
        Assert.True(card.IsTargetedRemoval);
        Assert.NotEqual(baseline.TableInteraction, card.TableInteraction);

        GoldfishCard updated = Apply(card, Search);

        Assert.False(updated.IsTargetedRemoval);
        Assert.Equal(baseline.TableInteraction, updated.TableInteraction);
        Assert.Empty(updated.Effects);
        Assert.NotNull(updated.Search);
    }

    /// <summary>Refuses a search-only reading when a noted card has no listed exception.</summary>
    [Theory]
    [InlineData(GoldfishLineStatus.Unread)]
    [InlineData(GoldfishLineStatus.Read)]
    public void SearchOnlyReadingIsRefusedForAnUnlistedNotedCard(GoldfishLineStatus status)
    {
        const string note = "Native simulation note.";
        GoldfishCard fixture = Fixture();
        GoldfishCard card = fixture with
        {
            SimulationNote = note,
            Lines = [fixture.Lines[0] with { Status = status }],
        };
        GoldfishDeck deck = Deck([Blank], [card]);

        GoldfishReadingApplication application = GoldfishReadingApplicator.Apply(deck, Read(Entry(Search)));

        Assert.Empty(GoldfishReadingBrief.LinesToRead(card));
        Assert.Empty(application.AppliedReadings);
        Assert.Contains($"the simulator already plays it: \"{note}\"", Assert.Single(application.Warnings));
        Assert.Same(deck, application.Deck);
    }

    /// <summary>Documents the search schema and describes an applied search.</summary>
    [Fact]
    public void BriefAndDescriptionExplainSearch()
    {
        string brief = GoldfishReadingBrief.Build(Deck([Blank], [Fixture()]), []);
        Assert.Contains("\"kind\":\"search\"", brief);
        Assert.Contains("Color filters and searches from activated abilities cannot be expressed", brief);

        string description = GoldfishReadingDescription.Describe(Assert.Single(Read(Entry(Search)).Readings));
        Assert.Contains("search your library for a card of type artifact with mana value 3 or less", description);
        Assert.Contains("into your hand when the spell resolves", description);
    }

    /// <summary>Describes a battlefield search as tapped only when the reading requests it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BattlefieldSearchDescriptionIncludesTappedOnlyWhenRequested(bool entersTapped)
    {
        string tapped = entersTapped ? "true" : "false";
        string search = $$"""{"kind":"search","trigger":"resolution","to":"battlefield","entersTapped":{{tapped}}}""";

        string description = GoldfishReadingDescription.Describe(Assert.Single(Read(Entry(search)).Readings));

        Assert.Contains("onto the battlefield", description);
        Assert.Equal(entersTapped, description.Contains("onto the battlefield tapped", StringComparison.Ordinal));
    }

    /// <summary>Builds one reading entry for the example card.</summary>
    private static string Entry(string effects, string line = Line, string card = Name, string outcome = "effects")
    {
        string reason = outcome == "approximate" ? """ ,"reason":"Estimated." """ : "";
        return $$"""{"card":"{{card}}","line":"{{line}}","outcome":"{{outcome}}"{{reason}},"effects":[{{effects}}]}""";
    }

    /// <summary>Reads the supplied entries and checks validation succeeded.</summary>
    private static GoldfishReadingResult Read(string entries)
    {
        GoldfishReadingResult result = GoldfishReadingReader.Read("[" + entries + "]");
        Assert.Empty(result.Errors);
        return result;
    }

    /// <summary>Checks that the reader refuses the supplied entries.</summary>
    private static void Refused(string entries, string message)
    {
        GoldfishReadingResult result = GoldfishReadingReader.Read("[" + entries + "]");
        Assert.Empty(result.Readings);
        Assert.Contains(message, Assert.Single(result.Errors));
    }

    /// <summary>Profiles one card for use in a game fixture.</summary>
    private static GoldfishCard Fixture(string line = Line, string type = "Sorcery", string name = Name, int manaValue = 1) =>
        Assert.Single(Profile(Card(name, type, line, "{1}", manaValue)).Library, card => card.Name == name);

    /// <summary>Applies a search to the fixture's user-readable line.</summary>
    private static GoldfishCard Apply(GoldfishCard card, string effect)
    {
        var application = GoldfishReadingApplicator.Apply(Deck([Blank], [card]), Read(Entry(effect)));
        Assert.Empty(application.Warnings);
        return FindTutor(application.Deck);
    }

    /// <summary>Profiles the example with rules supplied through the shipped-rule seam.</summary>
    private static GoldfishDeck ProfileRule(string entry, string line = Line, string type = "Sorcery") =>
        GoldfishCardProfiler.Profile(
            [
                new DeckCardEntry { Card = Card(Name, type, line, "{1}", 1), Quantity = 1 },
                new DeckCardEntry { Card = Card("Forest", "Basic Land — Forest", "({T}: Add {G}.)"), Quantity = 59 },
                new DeckCardEntry { Card = Card("Commander", "Legendary Creature — Dog", "", "{W}", 1), Quantity = 1, IsCommander = true },
            ],
            combos: null, ruleText: "[" + entry + "]");

    /// <summary>Finds the profile for the example card.</summary>
    private static GoldfishCard FindTutor(GoldfishDeck deck) => Assert.Single(deck.Library, card => card.Name == Name);

    /// <summary>Creates a game with a deterministic opening and draw order.</summary>
    private static GoldfishGame Game(GoldfishDeck deck) =>
        new(deck, null, 1, 0, null, new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });

    /// <summary>Finds the unique slot for the named card.</summary>
    private static int Id(GoldfishPlayer player, string name) =>
        Enumerable.Range(0, player.Cards.Count).Single(id => player.Card(id).Name == name);
}
