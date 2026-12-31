using System.Text.Json;
using System.Text.RegularExpressions;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using Xunit;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks shipped rule loading, replacement, and simulator behavior.</summary>
public sealed class GoldfishShippedRuleTests
{
    private const string CardName = "Card Rule Fixture";
    private const string Sheoldred = "Sheoldred, the Apocalypse";
    private const string Unknown = "Choose a color.";
    private const string Draw = """[{"kind":"draw","trigger":"resolution","amount":1}]""";
    private const string GainLife = """[{"kind":"lifeGain","trigger":"resolution","amount":2}]""";
    private const string Activate = """{"kind":"draw","trigger":"activation","amount":1,"manaCost":1,"taps":false}""";

    private static readonly string CombosSource = Path.Combine("DeckFlow.Core", "Goldfish", "GoldfishCombos.cs");
    private static readonly string TriggerQueueSource = Path.Combine("DeckFlow.Core", "Goldfish", "GoldfishTriggerQueue.cs");
    private static readonly Lazy<ILookup<string, string>> CardLiterals = new(ReadCardLiterals);
    private static readonly Lazy<Dictionary<string, ScryfallCardData>> StoredCards = new(ReadStoredCards);

    /// <summary>Runs a shipped rule through profiling and resolution.</summary>
    [Fact]
    public void ShippedRuleReadsTheLineAndDraws()
    {
        const string partlyRead = "Draw a card. Choose a color.";
        const string shippedDraw = """[{"kind":"draw","trigger":"resolution","amount":2}]""";
        GoldfishDeck deck = ProfileRules(Card(CardName, "Sorcery", partlyRead), Reading(CardName, partlyRead, shippedDraw));
        GoldfishOracleLine line = Assert.Single(Find(deck).Lines);
        Assert.Equal(GoldfishLineStatus.Read, line.Status);
        Assert.True(line.FromCardRule);
        string json = JsonSerializer.Serialize(line);
        Assert.DoesNotContain(nameof(GoldfishOracleLine.FromCardRule), json);
        Assert.DoesNotContain(nameof(GoldfishOracleLine.BackFace), json);

        GoldfishPlayer player = Open(deck);
        int hand = player.Hand.Count;
        player.Resolve(player.CommanderCount);
        Assert.Equal(hand + 2, player.Hand.Count);
    }

    /// <summary>Replaces the shipped effect with either kind of user interpretation.</summary>
    [Theory]
    [InlineData("effects", GoldfishLineStatus.AiRead)]
    [InlineData("approximate", GoldfishLineStatus.Approximate)]
    public void UserReadingReplacesShippedEffects(string outcome, GoldfishLineStatus status)
    {
        GoldfishDeck original = ProfileRules(Card(CardName, "Sorcery", Unknown), Reading(CardName, Unknown, Draw));
        GoldfishReadingApplication application = ApplyUser(original, Reading(CardName, Unknown, GainLife, outcome));
        Assert.Empty(application.Warnings);
        var card = Find(application.Deck);
        Assert.Equal(EffectKind.LifeGain, Assert.Single(card.Effects).Kind);
        GoldfishOracleLine line = Assert.Single(card.Lines);
        Assert.Equal(status, line.Status);
        Assert.False(line.FromCardRule);

        GoldfishPlayer player = Open(application.Deck);
        int hand = player.Hand.Count;
        double life = ((GoldfishGame)player.Driver).Life;
        player.Resolve(player.CommanderCount);
        Assert.Equal(hand, player.Hand.Count);
        Assert.Equal(life + 2, ((GoldfishGame)player.Driver).Life);
    }

    /// <summary>Preserves the shipped interpretation when the user reports no expressible replacement.</summary>
    [Fact]
    public void CannotBeExpressedLeavesTheShippedEffectWorking()
    {
        GoldfishDeck original = ProfileRules(Card(CardName, "Sorcery", Unknown), Reading(CardName, Unknown, Draw));
        GoldfishReadingApplication application = ApplyUser(original, Reading(CardName, Unknown, outcome: "cannot be expressed"));
        Assert.Same(original, application.Deck);
        Assert.Single(application.AcceptedReadings);
        Assert.Empty(application.Warnings);

        GoldfishPlayer player = Open(application.Deck);
        int hand = player.Hand.Count;
        player.Resolve(player.CommanderCount);
        Assert.Equal(hand + 1, player.Hand.Count);
    }

    /// <summary>Ignores stale rules and rules for cards outside the deck.</summary>
    [Theory]
    [InlineData(CardName, "An old line.")]
    [InlineData("Absent Card", Unknown)]
    public void UnmatchedShippedRulesLeaveTheDeckAlone(string card, string text)
    {
        string rules = Reading(card, text, Draw);
        GoldfishDeck native = ProfileRules(Card(CardName, "Sorcery", Unknown));
        GoldfishReadingApplication application = ApplyShipped(native, rules);
        Assert.Same(native, application.Deck);
        Assert.Empty(application.Warnings);
        Assert.Equal(GoldfishLineStatus.Unread, Assert.Single(Find(application.Deck).Lines).Status);
    }

    /// <summary>Reports the filename and reason when a shipped reading uses a forbidden outcome.</summary>
    [Theory]
    [InlineData("approximate")]
    [InlineData("cannot be expressed")]
    [InlineData("no effect that matters")]
    public void ShippedFileRequiresExactEffects(string outcome)
    {
        string? effects = outcome == "approximate" ? Draw : null;
        RejectFile(Reading(CardName, Unknown, effects, outcome), "exact 'effects' outcome");
    }

    /// <summary>Reports the filename and reason for invalid data or a forbidden shipped rule.</summary>
    [Fact]
    public void ShippedFilesNameTheFileAndReasonForEachRefusal()
    {
        RejectFile("{", "invalid JSON");
        RejectFile(Reading(CardName, Unknown, $"[{Activate},{Activate}]"), "at most one activated effect");
        RejectFile(Reading("Mystic Sanctuary", Unknown, Draw), GoldfishPlayer.ModelFor("Mystic Sanctuary")!);
    }

    /// <summary>Refuses activation restrictions that the simulator cannot enforce for shipped rules.</summary>
    [Theory]
    [InlineData("Activate only")]
    [InlineData("Activate this ability only")]
    public void ShippedRulesRefuseActivationRestrictions(string wording)
    {
        RejectFile(Reading(CardName, $"{{1}}: Choose a color. {wording} as a sorcery.", $"[{Activate}]"),
            "shipped rules cannot model 'Activate only' restrictions");
    }

    /// <summary>Refuses the approximation even when the reader picks the exact reading for the same line.</summary>
    [Fact]
    public void ShippedFileRefusesAnApproximationAlongsideAnExactReading()
    {
        string exact = Reading(CardName, Unknown, Draw);
        string approximate = Reading(CardName, Unknown, Draw, "approximate");
        RejectFile($"[{exact[1..^1]},{approximate[1..^1]}]", "exact 'effects' outcome");
    }

    /// <summary>Preserves native removal until the user reading resets it and keeps the shipped line marked.</summary>
    [Fact]
    public void ShippedRulePreservesNativeRemovalAndSurvivesAUserReset()
    {
        const string shippedLine = "That creature's controller draws a card.";
        const string userLine = "That creature's controller gains 2 life.";
        var source = Card(CardName, "Instant", $"Destroy up to one target creature.\n{shippedLine}\n{userLine}", "{1}", 1);
        GoldfishDeck original = ProfileRules(source, Reading(CardName, shippedLine, Draw));
        GoldfishCard spell = Find(original);
        Assert.True(spell.IsTargetedRemoval);
        Assert.Equal(TableRemoval.Kind.Targeted, spell.TableInteraction.Kind);
        Assert.NotNull(spell.WithoutNewRemoval);

        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[2] = Deck([Blank], [spell, Land]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });
        var target = new GoldfishPlayer.Permanent(new GoldfishCard
        {
            Name = "Removal target",
            IsPermanent = true,
            IsCreature = true,
            Types = CardType.Creature,
            Power = 2,
        }, -1, -1, false, false, 2);
        game.Seats[0].Player.Board.Add(target);
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                seat.Player.Hand.Clear();
                seat.Player.Hand.Add(1);
                seat.Player.EnterLand(2);
                Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());
            }
        });
        Assert.True(target.Removed);

        var application = ApplyUser(original, Reading(CardName, userLine, GainLife));
        GoldfishCard updated = Find(application.Deck);
        Assert.Single(application.AppliedReadings);
        Assert.False(updated.IsTargetedRemoval);
        Assert.Null(updated.WithoutNewRemoval);
        Assert.Equal(GoldfishLineStatus.Read, updated.Lines[1].Status);
        Assert.True(updated.Lines[1].FromCardRule);
        Assert.Contains(updated.Effects, effect => effect.Kind == EffectKind.Draw);
    }

    /// <summary>Matches only the front face for shipped rules and warns when a user reads the back face.</summary>
    [Fact]
    public void ShippedRulesMatchOnlyFrontFacesAndUserBackFaceReadingsWarn()
    {
        string rules = Reading(CardName, Unknown, Draw);
        GoldfishDeck backOnly = ProfileRules(TwoFaces("Flying", Unknown), rules);
        GoldfishOracleLine backLine = Assert.Single(Find(backOnly).Lines, line => line.BackFace);
        Assert.Equal(GoldfishLineStatus.Unread, backLine.Status);
        Assert.Empty(Find(backOnly).Effects);

        var user = ApplyUser(backOnly, rules);
        Assert.Contains("was applied to the front face", Assert.Single(user.Warnings));
        Assert.Single(user.AppliedReadings);

        GoldfishDeck identical = ProfileRules(TwoFaces(Unknown, Unknown), rules);
        GoldfishCard card = Find(identical);
        Assert.True(Assert.Single(card.Lines, line => !line.BackFace).FromCardRule);
        Assert.False(Assert.Single(card.Lines, line => line.BackFace).FromCardRule);
        Assert.Single(card.Effects);
    }

    /// <summary>Uses the shipped front-face line when both faces have the same Oracle text.</summary>
    [Fact]
    public void UserReadingReplacesShippedEffectOnIdenticalFaces()
    {
        GoldfishDeck deck = ProfileRules(TwoFaces(Unknown, Unknown), Reading(CardName, Unknown, Draw));
        GoldfishReadingApplication application = ApplyUser(deck, Reading(CardName, Unknown, GainLife));
        Assert.Single(application.AppliedReadings);
        Assert.Empty(application.Warnings);
        GoldfishCard card = Find(application.Deck);
        Assert.Equal(EffectKind.LifeGain, Assert.Single(card.Effects).Kind);
        Assert.Equal(GoldfishLineStatus.Unread, Assert.Single(card.Lines, line => line.BackFace).Status);
    }

    /// <summary>Keeps identical faces ambiguous when neither has a shipped rule.</summary>
    [Fact]
    public void UserReadingRefusesIdenticalFacesWithoutShippedRule()
    {
        GoldfishDeck deck = ProfileRules(TwoFaces(Unknown, Unknown));
        GoldfishReadingApplication application = ApplyUser(deck, Reading(CardName, Unknown, GainLife));
        Assert.Empty(application.AppliedReadings);
        Assert.Contains("Found 2.", Assert.Single(application.Warnings));
    }

    /// <summary>Checks each trigger whose behavior differs on a land.</summary>
    [Theory]
    [InlineData("resolution", false, false)]
    [InlineData("entersOrAttacks", false, true)]
    [InlineData("entersAndUpkeep", false, true)]
    [InlineData("landfall", true, true)]
    [InlineData("landEnters", true, true)]
    [InlineData("magecraft", true, true)]
    [InlineData("activation", true, true)]
    public void LandReadingsRespectTheirSupportedTriggers(string trigger, bool shippedAllowed, bool userAllowed)
    {
        var source = Card(CardName, "Land", Unknown);
        GoldfishDeck native = ProfileRules(source);
        string effects = trigger == "activation" ? $"[{Activate}]" : Draw.Replace("resolution", trigger, StringComparison.Ordinal);
        string rules = Reading(CardName, Unknown, effects);
        AssertLandResult(ApplyShipped(native, rules), shippedAllowed);
        var user = ApplyUser(native, rules);
        AssertLandResult(user, userAllowed);

        if (trigger == "entersOrAttacks")
        {
            GoldfishPlayer player = Open(user.Deck);
            player.Board.Add(new GoldfishPlayer.Permanent(Find(user.Deck), player.CommanderCount, -1, true, false, 0)
            {
                AnimatedBasePower = 2,
            });
            int hand = player.Hand.Count;
            GoldfishCombat.Attack(player);
            Assert.Equal(hand + 1, player.Hand.Count);
        }
    }

    /// <summary>Protects a native tutor or land ramp from replacement and checks that it runs once.</summary>
    [Theory]
    [InlineData("into your hand", false)]
    [InlineData("onto the battlefield tapped", true)]
    public void NativeSearchLineRefusesDrawReadingsAndSearchesOnce(string destination, bool toBattlefield)
    {
        string search = $"Search your library for a basic land card, put that card {destination}, then shuffle. Choose a color.";
        GoldfishDeck native = ProfileRules(Card(CardName, "Sorcery", search));
        Assert.Equal(0, Find(native).SearchLineIndex);
        string rules = Reading(CardName, search, Draw);
        foreach (var application in new[] { ApplyUser(native, rules), ApplyShipped(native, rules) })
        {
            Assert.Contains("has a protected mana or search effect", Assert.Single(application.Warnings));
            Assert.Empty(application.AppliedReadings);
            GoldfishPlayer player = Open(application.Deck);
            int hand = player.Hand.Count;
            int library = player.Library.Length;
            player.Resolve(player.CommanderCount);
            Assert.Equal(toBattlefield ? hand : hand + 1, player.Hand.Count);
            Assert.Equal(library - 1, player.Library.Length);
            Assert.Equal(toBattlefield ? 1 : 0, player.Board.Count);
        }
    }

    /// <summary>Accepts an effectless reading on a native search line and keeps the search running once.</summary>
    [Fact]
    public void EffectlessUserReadingPreservesNativeSearch()
    {
        const string search = "Search your library for a basic land card, put that card into your hand, then shuffle. Choose a color.";
        GoldfishDeck deck = ProfileRules(Card(CardName, "Sorcery", search));
        GoldfishReadingApplication application = ApplyUser(deck, Reading(CardName, search, outcome: "no effect that matters"));
        Assert.Single(application.AppliedReadings);
        Assert.Empty(application.Warnings);

        GoldfishPlayer player = Open(application.Deck);
        int hand = player.Hand.Count;
        int library = player.Library.Length;
        player.Resolve(player.CommanderCount);
        Assert.Equal(hand + 1, player.Hand.Count);
        Assert.Equal(library - 1, player.Library.Length);
    }

    /// <summary>Allows user effects when an X-land search has no native tutor or land movement.</summary>
    [Fact]
    public void XLandSearchWithoutNativeEffectAcceptsUserDraw()
    {
        const string search = "Search your library for X basic land cards, reveal them, put them into your hand, then shuffle.";
        GoldfishDeck deck = ProfileRules(Card(CardName, "Sorcery", search, "{X}{G}", 1));
        GoldfishCard card = Find(deck);
        Assert.True(card.SearchesXLands);
        Assert.Null(card.SearchLineIndex);
        Assert.Equal(0, card.LandsToBattlefield);
        Assert.Equal(0, card.LandsToHand);

        GoldfishReadingApplication application = ApplyUser(deck, Reading(CardName, search, Draw));
        Assert.Single(application.AppliedReadings);
        Assert.Empty(application.Warnings);
        Assert.Equal(EffectKind.Draw, Assert.Single(Find(application.Deck).Effects).Kind);
    }

    /// <summary>Refuses effect readings on a played line and preserves effectless outcomes.</summary>
    [Fact]
    public void PlayedLinesRefuseEffectsAndPreserveEffectlessOutcomes()
    {
        const string name = "Mystic Sanctuary";
        GoldfishDeck deck = ProfileRules(Card(name, "Land", Unknown));
        string note = Assert.IsType<string>(Find(deck, name).SimulationNote);
        string effects = Draw.Replace("resolution", "landfall", StringComparison.Ordinal);
        var applied = ApplyUser(deck, Reading(name, Unknown, effects));
        Assert.Empty(applied.AppliedReadings);
        Assert.Contains(note, Assert.Single(applied.Warnings));

        var effectless = ApplyUser(deck, Reading(name, Unknown, outcome: "no effect that matters"));
        Assert.Single(effectless.AppliedReadings);
        Assert.Empty(effectless.Warnings);

        var cannotExpress = ApplyUser(deck, Reading(name, Unknown, outcome: "cannot be expressed"));
        Assert.Single(cannotExpress.AcceptedReadings);
        Assert.Empty(cannotExpress.AppliedReadings);
        Assert.Empty(cannotExpress.Warnings);
        Assert.Same(deck, cannotExpress.Deck);
    }

    /// <summary>Refuses a shipped rule on a noted card even when the rule bypasses shipped file validation.</summary>
    [Fact]
    public void ShippedApplicatorRefusesCardWithSimulationNote()
    {
        const string name = "Mystic Sanctuary";
        GoldfishDeck deck = ProfileRules(Card(name, "Land", Unknown));
        string note = Assert.IsType<string>(Find(deck, name).SimulationNote);
        string effects = Draw.Replace("resolution", "landfall", StringComparison.Ordinal);
        GoldfishReadingResult result = GoldfishReadingReader.Read(Reading(name, Unknown, effects));
        Assert.Empty(result.Errors);

        var application = GoldfishReadingApplicator.ApplyShipped(deck,
            result.Readings.ToLookup(reading => reading.Card, StringComparer.OrdinalIgnoreCase));
        Assert.Empty(application.AppliedReadings);
        Assert.Same(deck, application.Deck);
        Assert.Contains($"was refused because of the simulation note: {note}", Assert.Single(application.Warnings));
    }

    /// <summary>Finds a literal card name already handled by a simulator source file.</summary>
    [Fact]
    public void LiteralScanRejectsSwanSongAndNamesTheRuleAndSourceFiles()
    {
        var error = Assert.Throws<InvalidDataException>(() => CheckLiterals("fixture.json", "Swan Song"));
        Assert.Contains("fixture.json", error.Message);
        Assert.Contains("Swan Song", error.Message);
        Assert.Contains("TableCounterspell.cs", error.Message);
    }

    /// <summary>Finds both front-face and back-face names used as source literals.</summary>
    [Theory]
    [InlineData("Casal, Lurkwood Pathfinder // Casal, Pathbreaker Owlbear", "GoldfishCasal.cs")]
    [InlineData("Casal, Lurkwood Pathfinder // Fixture Back", "GoldfishCasal.cs")]
    [InlineData("Fixture Front // Casal, Pathbreaker Owlbear", "GoldfishCasal.cs")]
    [InlineData("Revival", "GoldfishPlayer.Counsel.cs")]
    [InlineData("Revenge", "GoldfishPlayer.Counsel.cs")]
    [InlineData("Revival // Revenge", "GoldfishPlayer.Counsel.cs")]
    public void LiteralScanRejectsMatchingFaceNames(string card, string source)
    {
        var error = Assert.Throws<InvalidDataException>(() => CheckLiterals("fixture.json", card));
        Assert.Contains("fixture.json", error.Message);
        Assert.Contains(card, error.Message);
        Assert.Contains(source, error.Message);
    }

    /// <summary>Rejects a Sheoldred literal at a different source path, even with the same file name.</summary>
    [Fact]
    public void LiteralScanRejectsSheoldredInAnotherSourceFile()
    {
        string otherSource = Path.Combine("DeckFlow.Core", "Goldfish", "Fixtures", "GoldfishCombos.cs");
        var error = Assert.Throws<InvalidDataException>(() =>
            CheckLiterals("fixture.json", Sheoldred, [otherSource, TriggerQueueSource, TriggerQueueSource]));
        Assert.Contains("fixture.json", error.Message);
        Assert.Contains(Sheoldred, error.Message);
        Assert.Contains(otherSource, error.Message);
    }

    /// <summary>Rejects another card even when its source paths and counts match the Sheoldred exception.</summary>
    [Fact]
    public void LiteralScanRejectsAnotherCardInSheoldredSourceFiles()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            CheckLiterals("fixture.json", CardName, [CombosSource, TriggerQueueSource, TriggerQueueSource]));
        Assert.Contains("fixture.json", error.Message);
        Assert.Contains(CardName, error.Message);
        Assert.Contains(CombosSource, error.Message);
        Assert.Contains(TriggerQueueSource, error.Message);
    }

    /// <summary>Requires the expected number of Sheoldred literals in each source file.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 2)]
    [InlineData(2, 2)]
    [InlineData(1, 1)]
    [InlineData(1, 3)]
    [InlineData(2, 1)]
    public void LiteralScanRejectsChangedSheoldredLiteralCounts(int comboCount, int triggerCount)
    {
        string[] sources =
        [
            .. Enumerable.Repeat(CombosSource, comboCount),
            .. Enumerable.Repeat(TriggerQueueSource, triggerCount)
        ];
        var error = Assert.Throws<InvalidDataException>(() => CheckLiterals("fixture.json", Sheoldred, sources));
        Assert.Contains("fixture.json", error.Message);
        Assert.Contains(Sheoldred, error.Message);
        Assert.Contains($"1 literal in {CombosSource} and 2 in {TriggerQueueSource}", error.Message);
    }

    /// <summary>Refuses different rules for the same card in separate files, even with different name casing.</summary>
    [Fact]
    public void ShippedRulesRefuseSameCardAcrossFiles()
    {
        var error = Assert.Throws<InvalidDataException>(() => GoldfishShippedRules.Load(
        [
            ("first.json", Reading(CardName, Unknown, Draw)),
            ("second.json", Reading(CardName.ToUpperInvariant(), "Choose a creature type.", GainLife)),
        ]));
        Assert.Contains(CardName, error.Message);
        Assert.Contains("first.json", error.Message);
        Assert.Contains("second.json", error.Message);
    }

    /// <summary>Loads and indexes unrelated card rules from separate files.</summary>
    [Fact]
    public void ShippedRulesLoadDifferentCardsFromSeparateFiles()
    {
        const string otherCard = "Other Card Rule Fixture";
        var (readings, byCard) = GoldfishShippedRules.Load(
        [
            ("first.json", Reading(CardName, Unknown, Draw)),
            ("second.json", Reading(otherCard, Unknown, GainLife)),
        ]);
        Assert.Collection(readings,
            entry => Assert.Equal("first.json", entry.File),
            entry => Assert.Equal("second.json", entry.File));
        Assert.Equal(CardName, Assert.Single(byCard[CardName.ToUpperInvariant()]).Card);
        Assert.Equal(otherCard, Assert.Single(byCard[otherCard]).Card);
    }

    /// <summary>Loads every embedded rule file and checks its cards against the simulator source.</summary>
    [Fact]
    public void AllShippedFilesLoadWithoutLiteralConflicts()
    {
        foreach (var (file, reading) in GoldfishShippedRules.Readings)
        {
            CheckLiterals(file, reading.Card);
        }
    }

    /// <summary>Checks embedded rule coverage against the stored card data and the public profiler.</summary>
    [Fact]
    public void EmbeddedRulesFullyReadEveryStoredCardWithoutWarnings()
    {
        var shipped = GoldfishShippedRules.Readings;
        Assert.NotEmpty(shipped);
        foreach (var (file, reading) in shipped)
        {
            string context = $"{file}: {reading.Card}, \"{reading.Line}\"";
            Assert.True(StoredCards.Value.TryGetValue(reading.Card, out var card), $"{context}: No exact card name in stored data.");

            var profile = GoldfishCardProfiler.Profile(FixtureEntries(card!)).Library[0];
            Assert.True(profile.Name == reading.Card, $"{context}: Profile has the name {profile.Name}.");
            string normalized = GoldfishReadingReader.NormalizeLine(reading.Line);
            Assert.True(profile.Lines.Any(line => !line.BackFace && line.FromCardRule && line.Status == GoldfishLineStatus.Read
                && GoldfishReadingReader.NormalizeLine(line.Text) == normalized), $"{context}: No matching line read by a shipped rule.");

            string[] unread = profile.Lines.Where(line => line.NeedsReading).Select(line => line.Text).ToArray();
            string[] expectedGaps = reading.Card switch
            {
                "Gleaming Splendor" => ["{2}{W}: Two target players each draw a card."],
                "Storm-Kiln Artist" => ["This creature gets +1/+0 for each artifact you control."],
                "The Grey Havens" => ["{T}: Add one mana of any color among legendary creature cards in your graveyard."],
                "Wan Shi Tong, Librarian" => ["When Wan Shi Tong enters, put X +1/+1 counters on him. Then draw half X cards, rounded down."],
                _ => [],
            };
            Assert.True(unread.SequenceEqual(expectedGaps), $"{context}: Unexpected coverage gaps: {string.Join("; ", unread)}.");

            var application = GoldfishReadingApplicator.ApplyShipped(ProfileRules(card!), GoldfishShippedRules.ByCard);
            Assert.True(application.Warnings.Count == 0, $"{context}: {string.Join(" ", application.Warnings)}");
        }

        var ruleNames = shipped.Select(entry => entry.Reading.Card).ToHashSet(StringComparer.Ordinal);
        foreach (string name in StoredCards.Value.Keys)
        {
            Assert.True(ruleNames.Contains(name), $"Stored card {name} has no embedded rule.");
        }
    }

    /// <summary>Runs the shipped upkeep effects on a permanent.</summary>
    [Fact]
    public void PhyrexianArenaDrawsAndCostsLifeAtUpkeep()
    {
        var player = Open(GoldfishCardProfiler.Profile(FixtureEntries(StoredCards.Value["Phyrexian Arena"])));
        Assert.True(player.Cast(player.CommanderCount));
        int hand = player.Hand.Count;
        double life = player.Driver.Life;

        player.StartOwnTurn();

        Assert.Equal(hand + 1, player.Hand.Count);
        Assert.Equal(life - 1, player.Driver.Life);
    }

    /// <summary>Runs the shipped activation and checks that it consumes the source.</summary>
    [Fact]
    public void FountainportBellSacrificesItselfToDraw()
    {
        var player = Open(GoldfishCardProfiler.Profile(FixtureEntries(StoredCards.Value["Fountainport Bell"])));
        int bell = player.CommanderCount;
        Assert.True(player.Cast(bell));
        int hand = player.Hand.Count;
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));

        player.Policy.Activate();

        Assert.Equal(hand + 1, player.Hand.Count);
        Assert.Contains(bell, player.Graveyard);
        Assert.DoesNotContain(player.Board, permanent => permanent.Id == bell);
    }

    /// <summary>Runs the shipped continuous boost against matching and nonmatching creatures.</summary>
    [Fact]
    public void CrucibleOfFireBoostsOnlyDragons()
    {
        var dragon = Card("Fixture Dragon", "Creature — Dragon", "") with { Power = "2" };
        var dog = Card("Fixture Dog", "Creature — Dog", "") with { Power = "2" };
        var player = Open(GoldfishCardProfiler.Profile(
        [
            new DeckCardEntry { Card = dragon, Quantity = 1 },
            new DeckCardEntry { Card = dog, Quantity = 1 },
            .. FixtureEntries(StoredCards.Value["Crucible of Fire"]),
        ]));
        Assert.True(player.Cast(player.CommanderCount));
        Assert.True(player.Cast(player.CommanderCount + 1));
        Assert.True(player.Cast(player.CommanderCount + 2));

        Assert.Equal(5, GoldfishEffects.Power(player, Assert.Single(player.Board, permanent => permanent.Card.Name == dragon.Name)));
        Assert.Equal(2, GoldfishEffects.Power(player, Assert.Single(player.Board, permanent => permanent.Card.Name == dog.Name)));
    }

    /// <summary>Runs the shipped search with its creature target still in the library.</summary>
    [Fact]
    public void DinasGuidanceFindsACreatureAndPutsItInHand()
    {
        var player = Open(GoldfishCardProfiler.Profile(
        [
            .. FixtureEntries(StoredCards.Value["Dina's Guidance"]),
            new DeckCardEntry { Card = StoredCards.Value["Faerie Seer"], Quantity = 1 },
        ]));
        int target = Assert.Single(player.Library.ToArray(), id => player.Card(id).Name == "Faerie Seer");

        Assert.True(player.Cast(player.CommanderCount));

        Assert.Contains(target, player.Hand);
        Assert.DoesNotContain(target, player.Library.ToArray());
    }

    /// <summary>Prevents a shipped reading from duplicating a native card-property effect.</summary>
    [Fact]
    public void ShippedRuleRefusesPartlyReadLineWithoutIndexedEffects()
    {
        const string restriction = "During your turn, your opponents can't cast spells or activate abilities of artifacts, creatures, or enchantments.";
        GoldfishDeck native = ProfileRules(Card(CardName, "Enchantment", restriction));
        GoldfishCard card = Find(native);
        Assert.Equal(GoldfishLineStatus.PartlyRead, Assert.Single(card.Lines).Status);
        Assert.Empty(card.EffectLineIndexes);
        var application = ApplyShipped(native, Reading(CardName, restriction, Draw));
        Assert.Contains("has a native effect", Assert.Single(application.Warnings));
        Assert.Same(native, application.Deck);
    }

    /// <summary>Loads the stored Scryfall cards and indexes their exact names.</summary>
    private static Dictionary<string, ScryfallCardData> ReadStoredCards()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "TestData", "goldfish-card-rules-cards.json");
        using var stream = File.OpenRead(path);
        var cards = JsonSerializer.Deserialize<ScryfallCardData[]>(stream)
            ?? throw new InvalidDataException($"{path}: Expected an array of cards.");
        return cards.ToDictionary(card => card.Name, StringComparer.Ordinal);
    }

    /// <summary>Profiles a shipped card from its stored Oracle text and embedded rule.</summary>
    internal static GoldfishCard ShippedCard(string name) =>
        Assert.Single(GoldfishCardProfiler.Profile(FixtureEntries(StoredCards.Value[name])).Library, card => card.Name == name);

    /// <summary>Profiles a fixture without the embedded rules so tests can apply readings separately.</summary>
    private static GoldfishDeck ProfileRules(ScryfallCardData card, string rules = "[]") =>
        GoldfishCardProfiler.Profile(FixtureEntries(card), combos: null, ruleText: rules);

    /// <summary>Places the card under test before enough basic lands to exercise draws and searches.</summary>
    private static DeckCardEntry[] FixtureEntries(ScryfallCardData card) =>
        [
            new DeckCardEntry { Card = card, Quantity = 1 },
            new DeckCardEntry { Card = Card("Forest", "Basic Land — Forest", "({T}: Add {G}.)") with { ProducedMana = ["G"] }, Quantity = 59 },
            new DeckCardEntry
            {
                Card = Card("Fixture Commander", "Legendary Creature — Dog", "", "{W}", 1) with { Power = "2" },
                Quantity = 1,
                IsCommander = true,
            },
        ];

    /// <summary>Builds a double-faced card whose two Oracle texts are controlled independently.</summary>
    private static ScryfallCardData TwoFaces(string front, string back) =>
        Card(CardName, "Creature // Creature", "", "{1}", 1) with
        {
            Layout = "transform",
            CardFaces =
            [
                new ScryfallFaceData { Name = CardName, TypeLine = "Creature", ManaCost = "{1}", OracleText = front },
                new ScryfallFaceData { Name = "Back Face", TypeLine = "Creature", OracleText = back },
            ],
        };

    /// <summary>Gets the profiled library card under test.</summary>
    private static GoldfishCard Find(GoldfishDeck deck, string name = CardName) =>
        Assert.Single(deck.Library, card => card.Name == name);

    /// <summary>Starts a solo simulation with the fixture card at the first library index.</summary>
    private static GoldfishPlayer Open(GoldfishDeck deck)
    {
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        GoldfishPlayer player = new GoldfishGame(deck, null, 1, 0, null, script).Player!;
        player.Open();
        return player;
    }

    /// <summary>Serializes one reading using the public input format.</summary>
    private static string Reading(string card, string line, string? effects = null, string outcome = "effects")
    {
        var entry = new Dictionary<string, object> { ["card"] = card, ["line"] = line, ["outcome"] = outcome };
        if (effects is not null)
        {
            entry.Add("effects", JsonSerializer.Deserialize<JsonElement>(effects));
        }

        if (outcome == "approximate")
        {
            entry.Add("reason", "Estimated value.");
        }

        return JsonSerializer.Serialize(new[] { entry });
    }

    /// <summary>Applies a user reading after confirming the existing reader accepts it.</summary>
    private static GoldfishReadingApplication ApplyUser(GoldfishDeck deck, string json)
    {
        var result = GoldfishReadingReader.Read(json);
        Assert.Empty(result.Errors);
        return GoldfishReadingApplicator.Apply(deck, result);
    }

    /// <summary>Returns the shipped application result so tests can check its diagnostics.</summary>
    private static GoldfishReadingApplication ApplyShipped(GoldfishDeck deck, string json) =>
        GoldfishReadingApplicator.ApplyShipped(deck, GoldfishShippedRules.Read("fixture.json", json)
            .ToLookup(reading => reading.Card, StringComparer.OrdinalIgnoreCase));

    /// <summary>Checks that a bad file names both the file and the reason it was refused.</summary>
    private static void RejectFile(string json, string reason)
    {
        var error = Assert.Throws<InvalidDataException>(() => GoldfishShippedRules.Read("fixture.json", json));
        Assert.Contains("fixture.json", error.Message);
        Assert.Contains(reason, error.Message);
    }

    /// <summary>Checks the result and diagnostics of applying a reading to a land.</summary>
    private static void AssertLandResult(GoldfishReadingApplication application, bool allowed)
    {
        if (allowed)
        {
            Assert.Single(Find(application.Deck).Effects);
            Assert.Single(application.AppliedReadings);
            Assert.Empty(application.Warnings);
        }
        else
        {
            Assert.Empty(Find(application.Deck).Effects);
            Assert.Empty(application.AppliedReadings);
            Assert.Contains("cannot run when a land enters", Assert.Single(application.Warnings));
        }
    }

    /// <summary>Reports source literals that require an explicit exception for a shipped card.</summary>
    private static void CheckLiterals(string file, string card) =>
        CheckLiterals(file, card, card.Split(" // ").Append(card).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(name => CardLiterals.Value[name]).ToArray());

    private static void CheckLiterals(string file, string card, string[] sources)
    {
        if (card.Equals(Sheoldred, StringComparison.OrdinalIgnoreCase))
        {
            // The Niv-Mizzet, Ghost Counsel combination uses Sheoldred's life gain when her controller draws.
            if (sources.Length == 3 && sources.Count(source => source == CombosSource) == 1
                && sources.Count(source => source == TriggerQueueSource) == 2)
            {
                return;
            }

            throw new InvalidDataException($"{file}: {card} requires 1 literal in {CombosSource} and 2 in {TriggerQueueSource}. "
                + $"Found {string.Join(", ", sources.DefaultIfEmpty("(none)"))}.");
        }

        string[] files = sources.Distinct().ToArray();
        if (files.Length > 0)
        {
            throw new InvalidDataException($"{file}: {card} already appears as a string literal in {string.Join(", ", files)}.");
        }
    }

    /// <summary>Indexes C# string literals while skipping comments and character literals.</summary>
    private static ILookup<string, string> ReadCardLiterals()
    {
        const string tokenPattern = """"
            //[^\r\n]*|/\*[\s\S]*?\*/|'(?:\\.|[^'\\\r\n])*'|(?<quotes>"{3,})(?<raw>[\s\S]*?)\k<quotes>|@"(?<verbatim>(?:""|[^"])*)"|"(?<regular>(?:\\.|[^"\\\r\n])*)"
            """";
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !(File.Exists(Path.Combine(directory.FullName, ".editorconfig"))
            && File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln"))))
        {
            directory = directory.Parent;
        }

        string root = directory?.FullName ?? throw new InvalidOperationException("Could not locate the repository root.");
        string source = Path.Combine(root, "DeckFlow.Core", "Goldfish");
        return Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), tokenPattern).Select(match =>
                (Card: LiteralValue(match), File: Path.GetRelativePath(root, file))))
            .Where(entry => entry.Card.Length > 0)
            .SelectMany(entry => entry.Card.Split(" // ").Append(entry.Card).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(name => (Card: name, entry.File)))
            .ToLookup(entry => entry.Card, entry => entry.File, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Decodes the literal spellings relevant to case-insensitive card-name matching.</summary>
    private static string LiteralValue(Match match)
    {
        if (match.Groups["raw"].Success)
        {
            return match.Groups["raw"].Value.Trim();
        }

        if (match.Groups["verbatim"].Success)
        {
            return match.Groups["verbatim"].Value.Replace("\"\"", "\"", StringComparison.Ordinal);
        }

        return Regex.Replace(match.Groups["regular"].Value,
            """\\(?:u(?<hex>[a-fA-F0-9]{4})|U(?<hex>[a-fA-F0-9]{8})|x(?<hex>[a-fA-F0-9]{1,4})|(?<escaped>["\\]))""",
            escape =>
            {
                string hex = escape.Groups["hex"].Value;
                if (hex.Length == 0)
                {
                    return escape.Groups["escaped"].Value;
                }

                int codePoint = Convert.ToInt32(hex, 16);
                return hex.Length == 8 ? char.ConvertFromUtf32(codePoint) : ((char)codePoint).ToString();
            });
    }
}
