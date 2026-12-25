using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishReadingTests
{
    private const string MixedLine = "Draw a card. Choose a color.";
    private const string FullLine = "You gain 2 life.";
    private const string DrawEffect = """[{"kind":"draw","trigger":"resolution","amount":1}]""";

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

    [Fact]
    public void ReadingCannotRemoveManaPermissionsOnTheLine()
    {
        const string line = "You may play an additional land on each of your turns. Choose a color.";
        GoldfishDeck deck = Profile(Card("Extra Land", "Enchantment", line));
        var applied = Apply(deck, Reading("Extra Land", line, "no effect that matters"));
        Assert.Contains("protected mana", Assert.Single(applied.Warnings));
        Assert.Same(deck, applied.Deck);
    }

    [Fact]
    public void CannotBeExpressedKeepsCodeEffectsAndStatus()
    {
        GoldfishDeck original = MixedDeck();
        var applied = Apply(original, Reading("Fixture", MixedLine, "cannot be expressed"));
        Assert.Same(original, applied.Deck);
        Assert.Empty(applied.Warnings);
        Assert.Empty(applied.AppliedReadings);
    }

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
        Assert.Empty(applied.Warnings);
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

    private static GoldfishDeck MixedDeck() => Profile(Card("Fixture", "Sorcery", MixedLine + "\n" + FullLine));

    private static GoldfishCard Find(GoldfishDeck deck, string name) => Assert.Single(deck.Library, card => card.Name == name);

    private static GoldfishReadingApplication Apply(GoldfishDeck deck, string json)
    {
        GoldfishReadingResult result = GoldfishReadingReader.Read(json);
        Assert.Empty(result.Errors);
        return GoldfishReadingApplicator.Apply(deck, result);
    }

    private static string Reading(string card, string line, string outcome, string? effects = null) =>
        effects is null
            ? $$"""[{"card":"{{card}}","line":"{{line}}","outcome":"{{outcome}}"}]"""
            : $$"""[{"card":"{{card}}","line":"{{line}}","outcome":"{{outcome}}","effects":{{effects}}}]""";

    private static GoldfishPlayer Open(GoldfishDeck deck)
    {
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        GoldfishPlayer player = new GoldfishGame(deck, null, 1, 0, null, script).Player!;
        player.Open();
        return player;
    }

    private static void Resolve(GoldfishPlayer player, string name) =>
        player.Resolve(Enumerable.Range(0, player.Cards.Count).Single(index => player.Card(index).Name == name));
}
