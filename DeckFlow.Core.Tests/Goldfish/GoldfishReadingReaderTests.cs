using DeckFlow.Core.Goldfish;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishReadingReaderTests
{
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

    [Fact]
    public void EnforcesTheCharacterLimitBeforeParsing()
    {
        string prefix = new(' ', 199_998);
        Assert.Empty(GoldfishReadingReader.Read(prefix + "[]").Errors);
        AssertError(prefix + "[] ", "$");
    }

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

    [Fact]
    public void RejectsDuplicateNormalizedLinesAndReturnsNoPartialReadings()
    {
        const string draw = """{"kind":"draw","trigger":"resolution","amount":0}""";
        AssertError($"[{Entry("A line", draw)}, {Entry("A    line", draw, "fixture")}]", "$[1].line");
        AssertError($"[{Entry("A line", draw)}, null]", "$[1]");
    }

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

    private static string Entry(string line, string effects, string card = "Fixture") =>
        $$"""{"card":"{{card}}","line":"{{line}}","outcome":"effects","effects":[{{effects}}]}""";

    private static void AssertError(string? json, string path)
    {
        GoldfishReadingResult result = GoldfishReadingReader.Read(json);
        Assert.Empty(result.Readings);
        Assert.Contains(result.Errors, error => error.StartsWith(path + ":", StringComparison.Ordinal));
    }
}
