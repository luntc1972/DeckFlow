using DeckFlow.Core.Commander;
using DeckFlow.Web.Controllers;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using DeckFlow.Core.Analysis.Comparison;
using DeckFlow.Core.Analysis.Packets;

namespace DeckFlow.Web.Tests;

public sealed class LiveBracketValidationTests
{
    internal const string ValidBracketValues =
        "Valid values: 1 (Exhibition), 2 (Battlecruiser), 3 (Clash), 4 (High-Power), 5 (Unlimited).";

    [Theory]
    [InlineData("4", "High-Power")]
    [InlineData("hIgH-pOwEr", "High-Power")]
    [InlineData("", "")]
    [InlineData(" ", " ")]
    [InlineData("unknown", "unknown")]
    public void Normalize_AllowedOrUnrecognizedReference_PreservesBehavior(string bracket, string expected)
    {
        var ruleset = new EmbeddedCommanderRulesetProvider().Ruleset;

        Assert.Equal(expected, LiveBracketValidator.Normalize(bracket, ruleset));
    }

    [Theory]
    [InlineData("Core", "2 (Battlecruiser)")]
    [InlineData("Upgraded", "3 (Clash)")]
    [InlineData("Optimized", "4 (High-Power)")]
    [InlineData("cedh", "5 (Unlimited)")]
    [InlineData("  oPtiMized  ", "4 (High-Power)")]
    public void Normalize_LegacyName_IdentifiesReplacement(string bracket, string replacement)
    {
        var ruleset = new EmbeddedCommanderRulesetProvider().Ruleset;

        var error = Assert.Throws<InvalidOperationException>(() => LiveBracketValidator.Normalize(bracket, ruleset));

        Assert.Equal($"'{bracket.Trim()}' is a retired bracket name; use {replacement}. {ValidBracketValues}", error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeckAnalysis_LegacyBracket_ShowsValidationError(bool download)
    {
        var service = new FakeDeckAnalysisPacketService();
        var controller = CreatePacketController(service);
        var request = new DeckAnalysisRequest { TargetCommanderBracket = "Optimized" };

        var result = download ? await controller.DeckAnalysisDownload(request) : await controller.DeckAnalysis(request);

        var model = Assert.IsType<DeckAnalysisViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal($"'Optimized' is a retired bracket name; use 4 (High-Power). {ValidBracketValues}", model.ErrorMessage);
        Assert.Null(service.LastRequest);
    }

    [Theory]
    [InlineData("High-Power")]
    [InlineData("4")]
    public async Task DeckAnalysis_CurrentBracket_BuildsAnalysisWithCanonicalName(string bracket)
    {
        var service = new FakeDeckAnalysisPacketService();
        var controller = CreatePacketController(service);

        var result = await controller.DeckAnalysis(new DeckAnalysisRequest { TargetCommanderBracket = bracket });

        var model = Assert.IsType<DeckAnalysisViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Null(model.ErrorMessage);
        Assert.Equal("analysis", model.AnalysisPromptText);
        Assert.Equal("High-Power", Assert.IsType<DeckAnalysisRequest>(service.LastRequest).TargetCommanderBracket);
    }

    /// <summary>Verifies that invalid comparison form values take precedence over retired bracket names.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeckComparison_InvalidModelState_TakesPrecedenceOverLegacyBracket(bool download)
    {
        var controller = CreatePacketController(new StubDeckAnalysisPacketService());
        controller.ModelState.AddModelError(nameof(DeckComparisonRequest.DeckABracketTier), "Invalid tier.");
        var request = new DeckComparisonRequest { DeckABracket = "Optimized" };

        var result = download ? await controller.DeckComparisonDownload(request) : await controller.DeckComparison(request);

        var model = Assert.IsType<DeckComparisonViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("The comparison form contains invalid values. Review the highlighted fields and try again.", model.ErrorMessage);
    }

    [Theory]
    [InlineData("Core", "Clash", false)]
    [InlineData("Battlecruiser", "Upgraded", false)]
    [InlineData("Core", "Clash", true)]
    [InlineData("Battlecruiser", "Upgraded", true)]
    public async Task DeckComparison_LegacyBracketOnEitherDeck_ShowsValidationError(string deckA, string deckB, bool download)
    {
        var controller = CreatePacketController(new StubDeckAnalysisPacketService());
        var request = new DeckComparisonRequest { DeckABracket = deckA, DeckBBracket = deckB };

        var result = download ? await controller.DeckComparisonDownload(request) : await controller.DeckComparison(request);

        var model = Assert.IsType<DeckComparisonViewModel>(Assert.IsType<ViewResult>(result).Model);
        var replacementMessage = deckA == "Core"
            ? "'Core' is a retired bracket name; use 2 (Battlecruiser)."
            : "'Upgraded' is a retired bracket name; use 3 (Clash).";
        Assert.Equal($"{replacementMessage} {ValidBracketValues}", model.ErrorMessage);
        Assert.Null(model.ComparisonPromptText);
    }

    [Theory]
    [InlineData("Battlecruiser", "Clash")]
    [InlineData("2", "3")]
    public async Task DeckComparison_CurrentBrackets_BuildsComparisonWithCanonicalNames(string deckA, string deckB)
    {
        var controller = CreatePacketController(new StubDeckAnalysisPacketService());

        var result = await controller.DeckComparison(new DeckComparisonRequest { DeckABracket = deckA, DeckBBracket = deckB });

        var model = Assert.IsType<DeckComparisonViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Null(model.ErrorMessage);
        Assert.Equal("comparison prompt", model.ComparisonPromptText);
        Assert.Equal("Battlecruiser", model.Request.DeckABracket);
        Assert.Equal("Clash", model.Request.DeckBBracket);
    }

    private static DeckPacketController CreatePacketController(IDeckAnalysisPacketService service)
        => new(
            service,
            new FakeDeckComparisonService(),
            new StubMetaGapService(),
            new PacketSessionCache(),
            NullLogger<DeckPacketController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
}
