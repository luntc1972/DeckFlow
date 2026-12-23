using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using DeckFlow.Core.Analysis;
using DeckFlow.Core.Analysis.Packets;
using DeckFlow.Core.Bracket;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed partial class DeckAnalysisPacketServiceTests
{
    [Theory]
    [InlineData("empty", false, AnalysisComboDataCoverage.Complete, 0)]
    [InlineData("empty", true, AnalysisComboDataCoverage.Complete, 0)]
    [InlineData("outage", false, AnalysisComboDataCoverage.Unavailable, 0)]
    [InlineData("missing", false, AnalysisComboDataCoverage.Unknown, 0)]
    [InlineData("capped", false, AnalysisComboDataCoverage.Complete, 21)]
    [InlineData("malformed-before-cap", false, AnalysisComboDataCoverage.Unavailable, 0)]
    [InlineData("malformed-past-cap", false, AnalysisComboDataCoverage.Incomplete, 21)]
    [InlineData("missing-uses-past-cap", false, AnalysisComboDataCoverage.Incomplete, 21)]
    [InlineData("missing-produces-past-cap", false, AnalysisComboDataCoverage.Incomplete, 21)]
    public async Task BuildAsync_ScoreInputCoverage_ReflectsActualLookupResults(
        string response, bool unresolvedCard, AnalysisComboDataCoverage comboData, int twoCardComboCount)
    {
        const string variant = """
            {"uses":[{"card":{"name":"Sol Ring"}},{"card":{"name":"Arcane Signet"}}],
             "produces":[{"feature":{"name":"Fixture provider text"}}]}
            """;
        const string missingProduces = """
            {"uses":[{"card":{"name":"Sol Ring"}},{"card":{"name":"Arcane Signet"}}]}
            """;
        var variantsAtCap = string.Join(",", Enumerable.Repeat(variant, 20));
        var included = response switch
        {
            "capped" => $"{variantsAtCap},{variant}",
            "malformed-before-cap" => $"null,{variantsAtCap},{variant}",
            "malformed-past-cap" => $"{variantsAtCap},null,{variant}",
            "missing-uses-past-cap" => $"{variantsAtCap},{{}},{variant}",
            "missing-produces-past-cap" => $"{variantsAtCap},{missingProduces},{variant}",
            _ => "",
        };
        var spellbookJson = response switch
        {
            "outage" => null,
            "missing" => """{"results":{"almostIncluded":[]}}""",
            _ => $$$"""{"results":{"included":[{{{included}}}],"almostIncluded":[]}}""",
        };
        if (response == "malformed-before-cap")
        {
            Assert.NotNull(spellbookJson);
            Assert.Throws<InvalidOperationException>(() =>
                CommanderSpellbookService.ParseResponse(spellbookJson, ["Sol Ring", "Arcane Signet"]));
        }
        else if (twoCardComboCount > 0)
        {
            Assert.NotNull(spellbookJson);
            var parsed = CommanderSpellbookService.ParseResponse(
                spellbookJson, ["Sol Ring", "Arcane Signet"], includeAgentDetail: true);
            Assert.NotNull(parsed);
            Assert.Equal(20, parsed.IncludedCombos.Count);
            Assert.True(parsed.Truncation?.IncludedTruncated);
            Assert.Equal(twoCardComboCount, SpellbookTwoCardCombos.Select(parsed)?.Count);
        }

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var spellbook = TestServiceFactory.CreateCommanderSpellbookService(
            new FakeHttpClientFactory(new Dictionary<string, HttpMessageHandler>()), cache,
            postJsonAsync: (_, _) => Task.FromResult(spellbookJson));
        var service = CreateService(flagCache: ScoreFlag(true), spellbookService: spellbook);

        var result = await service.BuildAsync(new DeckAnalysisRequest
        {
            WorkflowStep = 2,
            DeckInputSource = DeckInputSource.PasteText,
            DeckSource = "Commander\n1 Atraxa, Praetors' Voice\n\n1 Sol Ring\n2 Arcane Signet"
                + (unresolvedCard ? "\n3 Uncatalogued Fixture" : ""),
            TargetCommanderBracket = "Clash",
            SelectedAnalysisQuestions = ["combo-in-deck"],
        });

        var score = Assert.IsType<DeckMultiAxisScore>(result.Score);
        Assert.All(new[] { score.PowerBand, score.SpeedBand, score.ControlBand, score.ConsistencyBand },
            band => Assert.InRange(band, 0, 5));
        Assert.Equal(new AnalysisScoreInputCoverage(comboData, 4, unresolvedCard ? 7 : 4),
            result.ScoreInputCoverage);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result));
        Assert.False(json.RootElement.TryGetProperty(nameof(result.ScoreInputCoverage), out _));
    }
}
