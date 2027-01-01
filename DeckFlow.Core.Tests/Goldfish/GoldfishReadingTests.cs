using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises applying, describing, and simulating supplied Oracle readings.</summary>
public sealed class GoldfishReadingTests
{
    private const string MixedLine = "Draw a card. Choose a color.";
    private const string FullLine = "You gain 2 life.";
    private const string DrawEffect = """[{"kind":"draw","trigger":"resolution","amount":1}]""";

    /// <summary>Replaces the matching line's effects without duplicating its draw.</summary>
    [Fact]
    public void AReadingReplacesOnlyThatLinesEffectsAndDrawsOnce()
    {
        GoldfishDeck original = MixedDeck();
        GoldfishCard before = Find(original, "Fixture");
        Assert.Equal(GoldfishLineStatus.PartlyRead, before.Lines[0].Status);
        Assert.Equal(new[] { 0, 1 }, before.EffectLineIndexes);

        var applied = Apply(original, Reading("Fixture", "Draw   a card. Choose a color.", "effects", DrawEffect));
        Assert.Empty(applied.Warnings);
        Assert.Single(applied.AppliedReadings);
        GoldfishCard after = Find(applied.Deck, "Fixture");
        Assert.Equal(GoldfishLineStatus.AiRead, after.Lines[0].Status);
        Assert.Equal(before.Lines[1], after.Lines[1]);
        Assert.Equal(before.Effects[1], after.Effects[1]);
        Assert.Equal(before.EffectLineIndexes, after.EffectLineIndexes);
        Assert.Equal(GoldfishCardStatus.Full, after.ReadingStatus);
        Assert.Equal(1, applied.Deck.Coverage.AiReadLineCopies);
        Assert.Equal(0, original.Coverage.AiReadLineCopies);
        Assert.Equal(GoldfishLineStatus.PartlyRead, before.Lines[0].Status);

        GoldfishPlayer player = Open(applied.Deck);
        double life = ((GoldfishGame)player.Driver).Life;
        int hand = player.Hand.Count;
        Resolve(player, "Fixture");
        Assert.Equal(hand + 1, player.Hand.Count);
        Assert.Equal(life + 2, ((GoldfishGame)player.Driver).Life);
    }

    /// <summary>Reports readings for unknown cards and lines the reader cannot replace.</summary>
    [Theory]
    [InlineData("Fixture", FullLine, "Found 0")]
    [InlineData("Fixture", "Stale line.", "Found 0")]
    [InlineData("Missing", MixedLine, "card is not in the deck")]
    public void IneligibleLinesAndUnknownCardsWarn(string card, string line, string warning)
    {
        GoldfishDeck original = MixedDeck();
        var applied = Apply(original, Reading(card, line, "effects", DrawEffect));
        Assert.Contains(warning, Assert.Single(applied.Warnings));
        Assert.Empty(applied.AppliedReadings);
        Assert.Same(original, applied.Deck);
    }

    [Theory]
    [InlineData("-3: Draw three cards, then discard two cards.")]
    [InlineData("−3: Draw three cards, then discard two cards.")]
    [InlineData("−X: Draw X cards.")]
    [InlineData("-X: Draw X cards.")]
    public void Apply_DisabledLoyalty_CannotSubstituteCostlessReading(string line)
    {
        const string Name = "Ral, Crackling Wit";
        var rules = GoldfishMerchantTests.LocalRules("""{"card":"Ral, Crackling Wit","enabled":false}""");
        var card = Card(Name, "Legendary Planeswalker — Ral", line, "{2}{U}{R}", 4);
        var entries = new DeckFlow.Core.Manabase.DeckCardEntry[]
        {
            new() { Card = card, Quantity = 1, IsCommander = true },
            new() { Card = Card("Island", "Basic Land — Island", ""), Quantity = 60 },
        };
        var deck = GoldfishCardProfiler.Profile(entries, cardRules: rules);
        var applied = Apply(deck, Reading(Name, line, "effects", DrawEffect));
        Assert.Empty(applied.AppliedReadings);
        Assert.Contains("loyalty", Assert.Single(applied.Warnings));
        Assert.Same(deck, applied.Deck);
    }

    [Fact]
    public void Apply_TransformingCreature_CannotReadBackFaceLoyaltyAsFreeEffect()
    {
        const string Name = "Apprentice // Teacher";
        const string Line = "+1: Draw a card.";
        var card = Card(Name, "Creature // Planeswalker", "", "{U}", 1) with
        {
            Layout = "transform",
            CardFaces =
            [
                new() { Name = "Apprentice", TypeLine = "Creature", OracleText = "Flying", Power = "1" },
                new() { Name = "Teacher", TypeLine = "Planeswalker", OracleText = Line, Loyalty = "3" },
            ],
        };
        var deck = Profile(card);
        Assert.False(Find(deck, Name).IsPlaneswalker);
        Assert.Contains(Find(deck, Name).Lines, line => line.Text == Line && line.NeedsReading);
        var applied = Apply(deck, Reading(Name, Line, "effects", DrawEffect));
        Assert.Empty(applied.AppliedReadings);
        Assert.Contains("loyalty", Assert.Single(applied.Warnings));
    }

    /// <summary>Protects native mana permissions when applying a supplied reading.</summary>
    [Fact]
    public void ReadingCannotRemoveManaPermissionsOnTheLine()
    {
        const string line = "You may play an additional land on each of your turns. Choose a color.";
        GoldfishDeck deck = Profile(Card("Extra Land", "Enchantment", line));
        var applied = Apply(deck, Reading("Extra Land", line, "no effect that matters"));
        Assert.Contains("protected mana", Assert.Single(applied.Warnings));
        Assert.Same(deck, applied.Deck);
    }

    /// <summary>Preserves native effects and coverage when a line is marked unexpressible.</summary>
    [Fact]
    public void CannotBeExpressedKeepsCodeEffectsAndStatus()
    {
        GoldfishDeck original = MixedDeck();
        var applied = Apply(original, Reading("Fixture", MixedLine, "cannot be expressed"));
        Assert.Same(original, applied.Deck);
        Assert.Empty(applied.Warnings);
        Assert.Empty(applied.AppliedReadings);
    }

    /// <summary>Removes the replaced effects and counts a line explicitly marked inert as read.</summary>
    [Fact]
    public void NoEffectThatMattersRemovesCodeEffectsAndCountsAsRead()
    {
        var applied = Apply(MixedDeck(), Reading("Fixture", MixedLine, "no effect that matters"));
        GoldfishCard card = Find(applied.Deck, "Fixture");
        Assert.Empty(applied.Warnings);
        Assert.Equal(EffectKind.LifeGain, Assert.Single(card.Effects).Kind);
        Assert.Equal(1, Assert.Single(card.EffectLineIndexes));
        Assert.Equal(GoldfishLineStatus.AiRead, card.Lines[0].Status);
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
    }

    /// <summary>Blocks recursive re-entry of a reading and bounds its events.</summary>
    [Fact]
    public void SelfFeedingAiEffectCannotReenterAndStopsAtTheEventLimit()
    {
        const string line = "Whenever you gain life, you gain 1 life. Choose a color.";
        const string effect = """[{"kind":"lifeGain","trigger":"lifeGained","amount":1}]""";
        var applied = Apply(Profile(Card("Loop fixture", "Enchantment", line)), Reading("Loop fixture", line, "effects", effect));
        Assert.Empty(applied.Warnings);
        GoldfishPlayer player = Open(applied.Deck);
        Resolve(player, "Loop fixture");
        player.BeginTriggerTurn();
        double life = ((GoldfishGame)player.Driver).Life;
        player.GainLife(1);
        Assert.Equal(life + 2, ((GoldfishGame)player.Driver).Life);

        for (int i = 0; i < 500; i++)
        {
            player.GainLife(1);
        }

        // The first 500 calls each raise two events. Only the original gain survives the cap on call 501.
        Assert.Equal(life + 1_001, ((GoldfishGame)player.Driver).Life);
    }

    /// <summary>Parses, applies, and exercises each worked reading example.</summary>
    [Fact]
    public void AllWorkedExamplesParseApplyAndPlay()
    {
        GoldfishDeck deck = Profile(
            Card("Field Notes", "Sorcery", MixedLine),
            Card("Herbal Tonic", "Sorcery", FullLine + " Choose a color."),
            Card("Coin Press", "Artifact", "{T}: Create a Treasure token. Choose a color."),
            Card("Night Toll", "Sorcery", "Each opponent loses 2 life. Choose a color."),
            Card("Seed Plot", "Sorcery", "Create two 1/1 creature tokens. Choose a color."),
            Card("Rally Call", "Sorcery", "Creatures you control get +2/+2 until end of turn. Choose a color."));
        string brief = GoldfishReadingBrief.Build(deck,
            [new("Fixture", "1a", "Invented definition.", true), new("Fixture", "2b", "Invented background.", false)]);
        Assert.Contains("Partly read: " + MixedLine, brief);
        Assert.Contains("1a) — defining rule", brief);
        Assert.Contains("2b) — background; defining rule missing", brief);
        Assert.Contains("Field Notes", GoldfishReadingBrief.Build(deck, []));
        string examples = brief.Split("```json", StringSplitOptions.None)[1].Split("```", StringSplitOptions.None)[0];

        GoldfishReadingResult readings = GoldfishReadingReader.Read(examples);
        Assert.Empty(readings.Errors);
        GoldfishReadingApplication applied = GoldfishReadingApplicator.Apply(deck, readings);
        Assert.All(applied.Warnings, warning => Assert.EndsWith(": card is not in the deck.", warning));
        Assert.Equal(6, applied.AppliedReadings.Count);
        Assert.Equal("Field Notes: you draw 1 when the spell resolves or the permanent enters.",
            GoldfishReadingDescription.Describe(applied.AppliedReadings[0]));

        GoldfishPlayer player = Open(applied.Deck);
        int hand = player.Hand.Count;
        double life = ((GoldfishGame)player.Driver).Life;
        double rivalLife = ((GoldfishGame)player.Driver).Rivals[0].Life;
        Resolve(player, "Field Notes");
        Assert.Equal(hand + 1, player.Hand.Count);
        Resolve(player, "Herbal Tonic");
        Assert.Equal(life + 2, ((GoldfishGame)player.Driver).Life);
        Resolve(player, "Coin Press");
        player.Policy.Activate();
        Assert.Equal(1, player.Mana.Treasure);
        Assert.True(Assert.Single(player.Board).Tapped);
        Resolve(player, "Night Toll");
        Assert.All(((GoldfishGame)player.Driver).Rivals, rival => Assert.Equal(rivalLife - 2, rival.Life));
        Resolve(player, "Seed Plot");
        Assert.Equal(2, player.CreatureCount);
        Resolve(player, "Rally Call");
        Assert.All(player.Board.Where(permanent => permanent.Creature), permanent =>
        {
            Assert.Equal(1, permanent.Power);
            Assert.Equal(2, permanent.TemporaryPower);
        });
    }

    /// <summary>Applies readings only when the Spacecraft has reached the matching tier.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(16, 7)]
    public void ReadingsRespectSpacecraftChargeTiers(int charge, int treasure)
    {
        const string first = "Note the first signal.";
        const string tier = "16+ | Note the second signal.";
        const string continuation = "Note the third signal.";
        GoldfishDeck deck = Profile(Card("Signal Ship", "Artifact — Spacecraft",
            $"Station\n{first}\n{tier}\n{continuation}"));
        string readings = "[" + string.Join(",", new[] { first, tier, continuation }.Select((line, index) =>
            Reading("Signal Ship", line, "effects",
                $$"""[{"kind":"treasure","trigger":"lifeGained","amount":{{1 << index}}}]""")[1..^1])) + "]";
        var applied = Apply(deck, readings);
        Assert.Empty(applied.Warnings);
        Assert.Equal(3, applied.AppliedReadings.Count);

        GoldfishPlayer player = Open(applied.Deck);
        Resolve(player, "Signal Ship");
        Assert.Single(player.Board).Charge = charge;
        player.BeginTriggerTurn();
        player.GainLife(1);
        Assert.Equal(treasure, player.Mana.Treasure);
    }

    /// <summary>Creates one Treasure for the first-charge reading without granting exile play.</summary>
    [Fact]
    public void FirstChargeReadingCreatesTreasureOncePerTurnWithoutPlayExiledTop()
    {
        const string line = "Note the first signal.";
        GoldfishDeck deck = Profile(Card("Signal Ship", "Artifact — Spacecraft", $"Station\n{line}"));
        var applied = Apply(deck, Reading("Signal Ship", line, "effects",
            """[{"kind":"treasure","trigger":"firstCharge","amount":1}]"""));
        Assert.Empty(applied.Warnings);
        Assert.Single(applied.AppliedReadings);

        GoldfishPlayer player = Open(applied.Deck);
        Resolve(player, "Signal Ship");
        var ship = Assert.Single(player.Board);
        player.BeginTriggerTurn();

        player.AddCharge(ship, 1);
        Assert.Equal(1, player.Mana.Treasure);

        player.AddCharge(ship, 1);
        Assert.Equal(1, player.Mana.Treasure);

        player.BeginTriggerTurn();
        player.AddCharge(ship, 1);
        Assert.Equal(2, player.Mana.Treasure);
    }

    /// <summary>Reproduces the same report at the same seed with a reading applied.</summary>
    [Fact]
    public void AppliedDeckProducesTheSameReportAtTheSameSeed()
    {
        GoldfishDeck deck = MixedDeck();
        var applied = Apply(deck, Reading("Fixture", MixedLine, "effects", DrawEffect));
        Assert.Single(applied.AppliedReadings);
        var options = new GoldfishOptions { Brackets = [3], Games = 100, Seed = 123 };
        var first = GoldfishSimulator.RunWithReadings(deck, applied, options);
        var second = GoldfishSimulator.RunWithReadings(deck, applied, options);
        Assert.Equal(GoldfishReportText.Format(first, []), GoldfishReportText.Format(second, []));
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(first), System.Text.Json.JsonSerializer.Serialize(second));
        var baseline = GoldfishSimulator.Run(deck, options);
        Assert.Equal(Assert.Single(baseline.Pods).Archetypes.Select(row => (row.Archetype, row.SeatShare, row.GamesPresent)),
            Assert.Single(first.Pods).Archetypes.Select(row => (row.Archetype, row.SeatShare, row.GamesPresent)));
        Assert.Equal(baseline.Solo.WinRate, first.ReadingComparison!.SoloWinRateWithoutReadings);
        Assert.Equal(Assert.Single(baseline.Pods).WinRate, Assert.Single(first.ReadingComparison.PodWinRatesWithoutReadings));
    }

    /// <summary>Prefers an exact reading and retains the matching source line index.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactBeatsApproximateAndRetainsTheSourceIndex(bool exactFirst)
    {
        string exact = Reading("Fixture", MixedLine, "effects", DrawEffect).Trim('[', ']');
        string approximate = Approximate("Fixture", MixedLine, DrawEffect).Trim('[', ']');
        var parsed = GoldfishReadingReader.Read(exactFirst ? $"[{exact},{approximate}]" : $"[{approximate},{exact}]");
        Assert.Empty(parsed.Errors);
        Assert.Single(parsed.Warnings);
        Assert.Equal(exactFirst ? 0 : 1, Assert.Single(parsed.Readings).EntryIndex);
        Assert.NotEmpty(GoldfishReadingReader.Read($"[{approximate},{exact},{approximate}]").Errors);
    }

    /// <summary>Rejects approximate effects outside the supported validation rules.</summary>
    [Theory]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"input":"unknown","perInput":1}""")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"input":["lands","artifacts"],"perInput":1}""")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"input":"lands"}""")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"perInput":1}""")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"chance":1.1}""")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"low":2,"high":1}""")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"low":0}""")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":10.1}""")]
    [InlineData("""{"kind":"teamPump","trigger":"continuous","amount":1.5,"duration":"lasting","excludesSource":false}""")]
    [InlineData("""{"kind":"teamPump","trigger":"continuous","amount":1,"duration":"lasting","excludesSource":false,"chance":1}""")]
    [InlineData("""{"kind":"teamPump","trigger":"continuous","amount":1,"duration":"lasting","excludesSource":false,"input":"lands","perInput":1}""")]
    public void InvalidApproximateEffectsAreRefused(string effect) =>
        Assert.NotEmpty(GoldfishReadingReader.Read(Approximate("Fixture", MixedLine, $"[{effect}]")).Errors);

    /// <summary>Requires justification for approximate entries and rejects estimate fields on exact ones.</summary>
    [Fact]
    public void ApproximateNeedsAReasonAndExactRefusesNewFields()
    {
        Assert.NotEmpty(GoldfishReadingReader.Read(Reading("Fixture", MixedLine, "approximate", DrawEffect)).Errors);
        Assert.NotEmpty(GoldfishReadingReader.Read(Reading("Fixture", MixedLine, "effects",
            """[{"kind":"draw","trigger":"resolution","amount":1,"chance":1}]""")).Errors);
    }

    /// <summary>Checks only the retained reading and budgets the largest whole drain.</summary>
    [Fact]
    public void LimitsUseTheKeptReadingAndTheMaximumWholeDrain()
    {
        const string drain = """{"kind":"drain","trigger":"resolution","amount":2.1,"opponents":"each"}""";
        string approximate = Approximate("Fixture", MixedLine, $"[{drain},{drain}]").Trim('[', ']');
        string exact = Reading("Fixture", MixedLine, "effects", DrawEffect).Trim('[', ']');
        Assert.NotEmpty(GoldfishReadingReader.Read($"[{approximate}]").Errors);
        Assert.Empty(GoldfishReadingReader.Read($"[{approximate},{exact}]").Errors);

        string ignored = Reading("Fixture", MixedLine, "cannot be expressed").Trim('[', ']');
        string draw = Approximate("Fixture", MixedLine, DrawEffect).Trim('[', ']');
        var reading = GoldfishReadingReader.Read($"[{ignored},{draw}]");
        Assert.Empty(reading.Errors);
        Assert.Equal(GoldfishReadingOutcome.Approximate, Assert.Single(reading.Readings).Outcome);
    }

    /// <summary>Explains how the saved estimate scales with its specified input.</summary>
    [Theory]
    [InlineData("artifacts", 0, 1, "0.5 Treasure for each artifact you control", null, null)]
    [InlineData("artifacts", 1, 1, "1 Treasure plus 0.5 for each artifact you control", null, null)]
    [InlineData("artifacts", 2, 0.5, "1 Treasure plus 0.25 for each artifact you control", null, null)]
    [InlineData("creatures", 0, 1, "0.5 Treasure for each creature you control", null, null)]
    [InlineData("lands", 0, 1, "0.5 Treasure for each land you control", null, null)]
    [InlineData("turnsInPlay", 0, 1, "0.5 Treasure", "turn", "battlefield")]
    [InlineData("spellsCastThisTurn", 0, 1, "0.5 Treasure", "spell", "this turn")]
    [InlineData("livingOpponents", 0, 1, "0.5 Treasure", "opponent", "for each")]
    public void Review08EstimateDescribesHowItsAmountGrows(string input, int amount, double chance,
        string expected, string? firstDetail, string? secondDetail)
    {
        string chanceText = FormattableString.Invariant($"{chance}");
        string effect = $$"""[{"kind":"treasure","trigger":"turnStart","amount":{{amount}},"input":"{{input}}","perInput":0.5,"chance":{{chanceText}}}]""";
        var deck = Profile(Card("Fixture", "Artifact", MixedLine));
        var applied = Apply(deck, Approximate("Fixture", MixedLine, effect));

        string estimate = Assert.Single(GoldfishReadingDescription.DescribeEstimates(Find(applied.Deck, "Fixture")));
        string start = $"Estimate for Fixture: “{MixedLine}” is counted as: you create {expected}";
        const string end = " at your upkeep. Estimated value.";
        if (firstDetail is null)
        {
            Assert.Equal(start + end, estimate);
        }
        else
        {
            Assert.StartsWith(start, estimate);
            Assert.EndsWith(end, estimate);
            Assert.Contains(firstDetail, estimate);
            Assert.Contains(secondDetail!, estimate);
        }
    }

    /// <summary>Preserves the saved base description when the effect is not an estimate.</summary>
    [Fact]
    public void NonEstimateDescriptionKeepsTheSavedBaseWording()
    {
        const string effect = """[{"kind":"food","trigger":"turnStart","amount":2,"input":"artifacts","perInput":0.5,"chance":0.5}]""";
        var reading = Assert.Single(GoldfishReadingReader.Read(Approximate("Fixture", MixedLine, effect)).Readings);

        Assert.Equal($"Fixture: “{MixedLine}” is approximate. Estimated value. you create 2 Food at your upkeep.",
            GoldfishReadingDescription.Describe(reading));
    }

    /// <summary>Describes the expected amounts and the effects represented by the estimate.</summary>
    [Fact]
    public void DescribeEstimatesShowsExpectedAmountAndEveryEffectOnTheEstimatedLine()
    {
        const string treasure = """{"kind":"treasure","trigger":"turnStart","amount":1,"chance":0.6}""";
        const string draw = """{"kind":"draw","trigger":"turnStart","amount":1}""";
        const string exactLine = "You gain 2 life. Choose a color.";
        var deck = Profile(Card("Fixture", "Artifact", MixedLine + "\n" + exactLine));
        string exact = Reading("Fixture", exactLine, "effects", DrawEffect).Trim('[', ']');
        string approximate = Approximate("Fixture", MixedLine, $"[{treasure},{draw}]").Trim('[', ']');
        var applied = Apply(deck, $"[{exact},{approximate}]");
        Assert.Equal(2, applied.AppliedReadings.Count);

        var card = Find(applied.Deck, "Fixture");
        Assert.Equal(
            $"Estimate for Fixture: “{MixedLine}” is counted as: you create 0.6 Treasure at your upkeep; you draw 1 at your upkeep. Estimated value.",
            Assert.Single(GoldfishReadingDescription.DescribeEstimates(card)));

        var exactOnly = Apply(deck, $"[{exact}]");
        Assert.Empty(GoldfishReadingDescription.DescribeEstimates(Find(exactOnly.Deck, "Fixture")));
    }

    /// <summary>Handles an estimated line whose effects are missing from the source mapping.</summary>
    [Fact]
    public void DescribeEstimatesHandlesAnEstimatedLineWithoutMappedEffects()
    {
        var card = new GoldfishCard
        {
            Name = "Fixture",
            Lines = [new(MixedLine, GoldfishLineStatus.Approximate) { ApproximationReason = "Estimated value." }],
            Effects = [new(EffectKind.Draw, Trigger.Resolution, 1)]
        };

        Assert.Equal($"Estimate for Fixture: “{MixedLine}” has no counted effect. Estimated value.",
            Assert.Single(GoldfishReadingDescription.DescribeEstimates(card)));
    }

    /// <summary>Keeps approximately read cards out of exact coverage.</summary>
    [Fact]
    public void ApproximateCardsStayOutsideExactCoverage()
    {
        var applied = Apply(MixedDeck(), Approximate("Fixture", MixedLine, DrawEffect));
        GoldfishCard card = Find(applied.Deck, "Fixture");
        Assert.Equal(GoldfishLineStatus.Approximate, card.Lines[0].Status);
        Assert.Equal("Estimated value.", card.Lines[0].ApproximationReason);
        Assert.Equal(GoldfishCardStatus.Partial, card.ReadingStatus);
        Assert.Equal(1, applied.Deck.Coverage.ApproximateCopies.GetValueOrDefault());
        Assert.Equal(1, applied.Deck.Coverage.FullCopies);
        Assert.Equal(0.5d, applied.Deck.Coverage.Share);
        var result = GoldfishSimulator.RunWithReadings(MixedDeck(), applied, new() { Games = GoldfishOptions.MinimumGames, Brackets = [3], Seed = 1 });
        Assert.Equal(1, result.ReadingComparison!.AiApproximateCopies.GetValueOrDefault());
        Assert.Empty(result.ReadingComparison!.AiReadCards);
        string text = GoldfishReportText.Format(result, []);
        Assert.Contains("Win rates are not reliable", text);
        Assert.Contains("1 (50.0%) exact, 1 (50.0%) approximate (0 checked, 1 unchecked), 0 (0.0%) partly read, 0 (0.0%) not read.", text);
    }

    /// <summary>Measures scaling inputs from the actual player and source permanent.</summary>
    [Fact]
    public void InputsUseTheCurrentPlayerAndTheSourcePermanent()
    {
        var game = new GoldfishGame(MixedDeck(), PodProfile.ForBracket(3), 1, 0, null);
        GoldfishPlayer player = game.Player!;
        GoldfishCard card = Find(MixedDeck(), "Fixture");
        var artifact = new GoldfishPlayer.Permanent(card with { Types = CardType.Artifact }, 0, 0, false, false, 0);
        var creature = new GoldfishPlayer.Permanent(card with { IsCreature = true }, 1, -3, false, false, 1);
        var land = new GoldfishPlayer.Permanent(card, 2, 0, true, false, 0);
        player.Board.AddRange([artifact, creature, land]);
        player.Mana.Treasure = 2;
        player.Clues = 2;
        int spell = Enumerable.Range(0, player.Cards.Count).Single(index => player.Card(index).Name == "Fixture");
        player.TakeFromOrigin(spell);
        player.TakeFromOrigin(spell);

        // Returns the observed amount for the reading's input fixture.
        int Amount(GoldfishApproximationInput input, GoldfishPlayer.Permanent? source = null) =>
            player.ResolveAmount(new(1, input, 2, 1, null, null), source);

        Assert.Equal(1, Amount(GoldfishApproximationInput.TurnsInPlay, artifact));
        Assert.Equal(7, Amount(GoldfishApproximationInput.TurnsInPlay, creature));
        Assert.Equal(1, Amount(GoldfishApproximationInput.TurnsInPlay));
        Assert.Equal(3, Amount(GoldfishApproximationInput.Artifacts));
        Assert.Equal(3, Amount(GoldfishApproximationInput.Creatures));
        Assert.Equal(3, Amount(GoldfishApproximationInput.Lands));
        Assert.Equal(5, Amount(GoldfishApproximationInput.SpellsCastThisTurn));
        Assert.Equal(7, Amount(GoldfishApproximationInput.LivingOpponents));
        Assert.Equal(0, Open(MixedDeck()).Driver.LivingOpponents);

        GoldfishDeck deck = MixedDeck();
        var table = new TableGame([deck, deck, deck, deck], 1, 0);
        var living = new GoldfishApproximation(1, GoldfishApproximationInput.LivingOpponents, 2, 1, null, null);
        Assert.Equal(7, table.Seats[0].Player.ResolveAmount(living, null));
        table.Seats[1].Life = 0;
        table.Seats[1].Loss = new TableLoss(TableLossCause.Combat, 0, 1);
        Assert.Equal(5, table.Seats[0].Player.ResolveAmount(living, null));
    }

    /// <summary>Checks fractional estimates against the expected mean without altering the shuffle.</summary>
    [Fact]
    public void FractionalAmountHasTheExpectedMeanAndPreservesShuffle()
    {
        GoldfishDeck deck = MixedDeck();
        GoldfishPlayer player = new GoldfishGame(deck, null, 293, 0, null).Player!;
        GoldfishPlayer twin = new GoldfishGame(deck, null, 293, 0, null).Player!;
        GoldfishPlayer control = new GoldfishGame(deck, null, 293, 0, null).Player!;
        var approximate = new GoldfishApproximation(1.3m, null, 0, 1, null, null);
        int total = 0;
        for (int i = 0; i < 20_000; i++)
        {
            int amount = player.ResolveAmount(approximate, null);
            Assert.Equal(amount, twin.ResolveAmount(approximate, null));
            total += amount;
        }

        Assert.InRange(total / 20_000d, 1.28, 1.32);
        player.Open();
        control.Open();
        Assert.Equal(control.Hand.ToArray(), player.Hand.ToArray());
    }

    /// <summary>Keeps approximate drain effects out of combo payoff selection.</summary>
    [Fact]
    public void ApproximateDrainIsNeverAComboPayoff()
    {
        GoldfishCard card = Find(MixedDeck(), "Fixture");
        var combo = new GoldfishCombo(["Other"], GoldfishComboResult.CreatureDies);
        var drain = new Effect(EffectKind.OpponentLifeLoss, Trigger.CreatureDies, 1);
        Assert.Single(combo.Payoffs([card with { IsPermanent = true, Effects = [drain] }]));
        Assert.Empty(combo.Payoffs([card with
        {
            IsPermanent = true,
            Effects = [drain with { Approximation = new(1, null, 0, 1, null, null) }],
        }]));
    }

    /// <summary>Uses the maximum estimated life cost in casting affordability.</summary>
    [Theory]
    [InlineData("Sorcery", 0, true, "resolution")]
    [InlineData("Artifact", 1, false, "resolution")]
    [InlineData("Artifact", 1, false, "entersAndUpkeep")]
    [InlineData("Creature", 1, false, "creatureEnters")]
    public void ApproximateLifeLossUsesItsMaximumForCastAffordability(string type, int chance, bool cast, string trigger)
    {
        var deck = Profile(Card("Fixture", type, MixedLine));
        var applied = Apply(deck, Approximate("Fixture", MixedLine,
            $$"""[{"kind":"lifeLoss","trigger":"{{trigger}}","amount":3,"chance":{{chance}}}]"""));
        GoldfishPlayer player = Open(applied.Deck);
        var game = (GoldfishGame)player.Driver;
        game.Life = 2;
        int id = Enumerable.Range(0, player.Cards.Count).Single(index => player.Card(index).Name == "Fixture");
        Assert.Equal(cast, player.Cast(id));
        Assert.Equal(2d, game.Life);
    }

    /// <summary>Constructs an approximate effect for the supplied test settings.</summary>
    private static string Approximate(string card, string line, string effects) =>
        $$"""[{"card":"{{card}}","line":"{{line}}","outcome":"approximate","reason":"Estimated value.","effects":{{effects}}}]""";

    /// <summary>Rejects approximate kind and trigger pairs that failed validation.</summary>
    [Theory]
    [InlineData("draw", "landfall", true)]
    [InlineData("selfCounters", "landfall", false)]
    [InlineData("draw", "entersAndUpkeep", true)]
    [InlineData("tokens", "entersAndUpkeep", true)]
    [InlineData("treasure", "entersAndUpkeep", true)]
    [InlineData("draw", "entersOrAttacks", true)]
    [InlineData("treasure", "entersOrAttacks", true)]
    public void FailedPairsAreRefusedForApproximations(string kind, string trigger, bool exactAllowed)
    {
        string amount = kind == "tokens" ? "\"count\":1,\"power\":1" : "\"amount\":1";
        string effects = $$"""[{"kind":"{{kind}}","trigger":"{{trigger}}",{{amount}}}]""";

        var approximate = GoldfishReadingReader.Read(Approximate("Fixture", MixedLine, effects));
        Assert.Contains("failed the accuracy check", Assert.Single(approximate.Errors));

        var exact = GoldfishReadingReader.Read(Reading("Fixture", MixedLine, "effects", effects));
        Assert.Equal(exactAllowed, exact.Errors.Count == 0);
    }

    /// <summary>Provides the estimate combinations with completed accuracy checks.</summary>
    [Theory]
    [InlineData(EffectKind.TeamPump, Trigger.Continuous)]
    [InlineData(EffectKind.Tokens, Trigger.Activation)]
    [InlineData(EffectKind.Tokens, Trigger.Resolution)]
    [InlineData(EffectKind.SourceCounter, Trigger.TurnStart)]
    [InlineData(EffectKind.Draw, Trigger.TurnStart)]
    [InlineData(EffectKind.Draw, Trigger.Activation)]
    [InlineData(EffectKind.Draw, Trigger.CombatDamage)]
    [InlineData(EffectKind.LifeGain, Trigger.SelfAttack)]
    public void AccuracyCheckedPairs(EffectKind kind, Trigger trigger) =>
        Assert.Equal(GoldfishApproximationAccuracy.Status.Checked, GoldfishApproximationAccuracy.Classify(kind, trigger));

    /// <summary>Provides the estimate combinations without completed accuracy checks.</summary>
    [Theory]
    [InlineData(EffectKind.Draw, Trigger.Resolution)]
    [InlineData(EffectKind.Draw, Trigger.OpponentCastsSpell)]
    [InlineData(EffectKind.Food, Trigger.TokenMade)]
    public void AccuracyUncheckedPairs(EffectKind kind, Trigger trigger) =>
        Assert.Equal(GoldfishApproximationAccuracy.Status.Unchecked, GoldfishApproximationAccuracy.Classify(kind, trigger));

    /// <summary>Applies the new token effects while retaining their approximate status.</summary>
    [Theory]
    [InlineData("clue", EffectKind.Investigate)]
    [InlineData("food", EffectKind.Food)]
    [InlineData("blood", EffectKind.Blood)]
    public void NewTokenEffectsApplyAndCountAsApproximate(string kind, EffectKind expected)
    {
        var applied = Apply(MixedDeck(), Approximate("Fixture", MixedLine,
            $$"""[{"kind":"{{kind}}","trigger":"resolution","amount":1}]"""));

        Assert.Empty(applied.Warnings);
        var card = Find(applied.Deck, "Fixture");
        Assert.Equal(expected, card.Effects[0].Kind);
        Assert.Equal(GoldfishLineStatus.Approximate, card.Lines[0].Status);
        Assert.Equal(1, applied.Deck.Coverage.ApproximateCopies);
    }

    /// <summary>Explains the solo behavior of an opponent-cast trigger.</summary>
    [Fact]
    public void OpponentCastDescriptionExplainsSoloBehavior()
    {
        var applied = Apply(MixedDeck(), Approximate("Fixture", MixedLine,
            """[{"kind":"lifeLoss","trigger":"opponentCastsSpell","amount":1}]"""));

        Assert.Empty(applied.Warnings);
        string description = GoldfishReadingDescription.Describe(Assert.Single(applied.AppliedReadings));
        Assert.Contains("you lose 1 life", description);
        Assert.Contains("inactive without opposition", description);
    }

    /// <summary>Builds a mixed reading fixture with both supported and incomplete cards.</summary>
    private static GoldfishDeck MixedDeck() => Profile(Card("Fixture", "Sorcery", MixedLine + "\n" + FullLine));

    /// <summary>Locates the fixture card by name in the deck.</summary>
    private static GoldfishCard Find(GoldfishDeck deck, string name) => Assert.Single(deck.Library, card => card.Name == name);

    /// <summary>Applies supplied reading entries to the test deck.</summary>
    private static GoldfishReadingApplication Apply(GoldfishDeck deck, string json)
    {
        GoldfishReadingResult result = GoldfishReadingReader.Read(json);
        Assert.Empty(result.Errors);
        return GoldfishReadingApplicator.Apply(deck, result);
    }

    /// <summary>Constructs a reading using the supplied card, line, and effects.</summary>
    private static string Reading(string card, string line, string outcome, string? effects = null) =>
        effects is null
            ? $$"""[{"card":"{{card}}","line":"{{line}}","outcome":"{{outcome}}"}]"""
            : $$"""[{"card":"{{card}}","line":"{{line}}","outcome":"{{outcome}}","effects":{{effects}}}]""";

    /// <summary>Starts a player with the fixture deck and optional opponent settings.</summary>
    private static GoldfishPlayer Open(GoldfishDeck deck)
    {
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        GoldfishPlayer player = new GoldfishGame(deck, null, 1, 0, null, script).Player!;
        player.Open();
        return player;
    }

    /// <summary>Resolves the named card so the test can observe its effects.</summary>
    private static void Resolve(GoldfishPlayer player, string name) =>
        player.Resolve(Enumerable.Range(0, player.Cards.Count).Single(index => player.Card(index).Name == name));
}
