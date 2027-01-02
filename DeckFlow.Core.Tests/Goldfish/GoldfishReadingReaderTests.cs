using DeckFlow.Core.Goldfish;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises validation of external Goldfisher readings and their effect payloads.</summary>
public sealed class GoldfishReadingReaderTests
{
    /// <summary>Rejects malformed reading documents and unsupported entry structures.</summary>
    [Theory]
    [InlineData(null, "$")]
    [InlineData("[", "$")]
    [InlineData("{}", "$")]
    [InlineData("null", "$")]
    [InlineData("[null]", "$[0]")]
    [InlineData("""[{"card":null,"line":"Line","outcome":"cannot be expressed"}]""", "$[0].card")]
    [InlineData("""[{"card":"A","outcome":"cannot be expressed"}]""", "$[0].line")]
    [InlineData("""[{"card":"A","card":"A","line":"Line","outcome":"no effect that matters"}]""", "$[0].card")]
    [InlineData("""[{"card":"A","line":"Line","outcome":"other"}]""", "$[0].outcome")]
    [InlineData("""[{"card":"A","line":"Line","outcome":"cannot be expressed","effects":[]}]""", "$[0].effects")]
    [InlineData("""[{"card":"A","line":"Line","outcome":"effects","effects":null}]""", "$[0].effects")]
    public void RejectsInvalidReadingJson(string? json, string path) => AssertError(json, path);

    /// <summary>Rejects an oversized input before attempting to parse it.</summary>
    [Fact]
    public void EnforcesTheCharacterLimitBeforeParsing()
    {
        string prefix = new(' ', 199_998);
        Assert.Empty(GoldfishReadingReader.Read(prefix + "[]").Errors);
        AssertError(prefix + "[] ", "$");
    }

    [Theory]
    [InlineData(GoldfishCard.Trigger.ClassLevel)]
    [InlineData(GoldfishCard.Trigger.PlayerSecondSpell)]
    [InlineData(GoldfishCard.Trigger.OwnSecondSpell)]
    public void Triggers_PrintedAbilityOnly_NotAdvertisedForReadings(GoldfishCard.Trigger trigger)
    {
        Assert.DoesNotContain(trigger, GoldfishReadingReader.Triggers.Values);
    }

    public static TheoryData<GoldfishCard.Trigger> AcceptedTriggers => new(GoldfishReadingReader.Triggers.Values);
    public static TheoryData<GoldfishCard.Trigger> AllTriggers => new(Enum.GetValues<GoldfishCard.Trigger>());

    [Theory]
    [MemberData(nameof(AcceptedTriggers))]
    public void Describe_AcceptedTrigger_DescribesReading(GoldfishCard.Trigger trigger)
    {
        var effect = DescribableDraw(trigger);
        var reading = new GoldfishReading("Fixture", "Read this line.", GoldfishReadingOutcome.Effects, [effect]);

        AssertDrawTiming(trigger, GoldfishReadingDescription.Describe(reading));
    }

    [Theory]
    [MemberData(nameof(AllTriggers))]
    public void DescribeEstimates_AnyTrigger_DescribesEstimate(GoldfishCard.Trigger trigger)
    {
        var effect = DescribableDraw(trigger);
        var card = new GoldfishCard
        {
            Name = "Fixture",
            Effects = [effect],
            EffectLineIndexes = [0],
            Lines = [new GoldfishOracleLine("Read this line.", GoldfishLineStatus.Approximate) { ApproximationReason = "Fixture estimate." }],
        };

        AssertDrawTiming(trigger, Assert.Single(GoldfishReadingDescription.DescribeEstimates(card)));
    }

    private static void AssertDrawTiming(GoldfishCard.Trigger trigger, string text)
    {
        Assert.Contains("draw", text);
        if (trigger == GoldfishCard.Trigger.HistoricCastOnceEachTurn)
        {
            Assert.Contains("when you cast a historic spell, once each turn", text);
        }
    }

    private static GoldfishCard.Effect DescribableDraw(GoldfishCard.Trigger trigger)
    {
        return new GoldfishCard.Effect(GoldfishCard.EffectKind.Draw, trigger, 1)
        {
            ActivationCost = trigger == GoldfishCard.Trigger.Activation ? new GoldfishCard.Cost { Generic = 1 } : null,
        };
    }

    /// <summary>Rejects effect kinds, arguments, and trigger combinations outside the schema.</summary>
    [Theory]
    [InlineData("null", "")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":null}""", ".amount")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"amount":1}""", ".amount")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1,"power":1}""", ".power")]
    [InlineData("""{"kind":"discard","trigger":"resolution","amount":1}""", ".kind")]
    [InlineData("""{"kind":"draw","trigger":"1","amount":1}""", ".trigger")]
    [InlineData("""{"kind":"draw","trigger":"continuous","amount":1}""", ".trigger")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":11}""", ".amount")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":-1}""", ".amount")]
    [InlineData("""{"kind":"draw","trigger":"resolution","amount":1.5}""", ".amount")]
    [InlineData("""{"kind":"tokens","trigger":"resolution","count":11,"power":1}""", ".count")]
    [InlineData("""{"kind":"tokens","trigger":"resolution","count":1,"power":11}""", ".power")]
    [InlineData("""{"kind":"drain","trigger":"resolution","amount":2,"opponents":"some"}""", ".opponents")]
    [InlineData("""{"kind":"teamPump","trigger":"resolution","amount":1,"duration":"forever","excludesSource":true}""", ".duration")]
    [InlineData("""{"kind":"draw","trigger":"activation","amount":1,"manaCost":0,"taps":false}""", ".manaCost")]
    [InlineData("""{"kind":"draw","trigger":"activation","amount":1,"manaCost":21,"taps":true}""", ".manaCost")]
    [InlineData("""{"kind":"draw","trigger":"activation","amount":1,"manaCost":1}""", ".taps")]
    [InlineData("""{"kind":"draw","trigger":"turnStart","amount":1,"manaCost":1,"taps":true}""", ".manaCost")]
    public void RejectsInvalidEffectJson(string effect, string path) => AssertError($"[{Entry("First line", effect)}]", "$[0].effects[0]" + path);

    /// <summary>Rejects conflicting normalized line readings without returning partial input.</summary>
    [Fact]
    public void RejectsDuplicateNormalizedLinesAndReturnsNoPartialReadings()
    {
        const string draw = """{"kind":"draw","trigger":"resolution","amount":0}""";
        AssertError($"[{Entry("A line", draw)}, {Entry("A    line", draw, "fixture")}]", "$[1].line");
        AssertError($"[{Entry("A line", draw)}, null]", "$[1]");
    }

    /// <summary>Enforces effect and cumulative drain limits on both Oracle lines and cards.</summary>
    [Fact]
    public void EnforcesEffectCountsAndTotalDrainPerLineAndCard()
    {
        const string draw = """{"kind":"draw","trigger":"resolution","amount":1}""";
        const string drain = """{"kind":"drain","trigger":"resolution","amount":3,"opponents":"one"}""";
        const string smallDrain = """{"kind":"drain","trigger":"resolution","amount":2,"opponents":"each"}""";
        string twoDraws = $"{draw},{draw}";
        AssertError($"[{Entry("A line", $"{twoDraws},{twoDraws}")}]", "$[0].effects");
        AssertError($"[{Entry("A line", $"{twoDraws},{draw}")}, {Entry("Another line", twoDraws)}]", "$[1].effects");
        AssertError($"[{Entry("A line", $"{drain},{drain}")}]", "$[0].effects");
        AssertError($"[{Entry("A line", drain)}, {Entry("Another line", drain, "fixture")}]", "$[1].effects");
        var valid = GoldfishReadingReader.Read($"[{Entry("A line", $"{drain},{draw}")}, {Entry("Another line", $"{smallDrain},{draw}")}]");
        Assert.Empty(valid.Errors);
        Assert.Equal(4, valid.Readings.Sum(reading => reading.Effects.Count));
    }

    /// <summary>Builds a single reading entry around the supplied test fields.</summary>
    private static string Entry(string line, string effects, string card = "Fixture") =>
        $$"""{"card":"{{card}}","line":"{{line}}","outcome":"effects","effects":[{{effects}}]}""";

    /// <summary>Checks the returned validation error for the expected reason.</summary>
    private static void AssertError(string? json, string path)
    {
        GoldfishReadingResult result = GoldfishReadingReader.Read(json);
        Assert.Empty(result.Readings);
        Assert.Contains(result.Errors, error => error.StartsWith(path + ":", StringComparison.Ordinal));
    }
}
