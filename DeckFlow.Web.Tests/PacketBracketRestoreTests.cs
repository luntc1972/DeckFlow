using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using DeckFlow.Web.Controllers;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using DeckFlow.Core.Analysis.Comparison;
using DeckFlow.Core.Analysis.Primer;
using DeckFlow.Core.Analysis.Packets;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Tests;

/// <summary>Covers bracket resolution and notices through the packet upload actions.</summary>
public sealed class PacketBracketRestoreTests
{

    /// <summary>Resolves stored analysis names before the build and surfaces the restore notice.</summary>
    [Theory]
    [InlineData("Optimized", "High-Power", 4, "old bracket name \"Optimized\"")]
    [InlineData("cEDH", "Unlimited", 5, "old cEDH target is now Unlimited")]
    [InlineData("Unknown bracket", "", null, "could not be matched")]
    public async Task DeckAnalysisUpload_StoredBracket_ResolvesBeforeBuildAndRendersNotice(
        string storedName, string currentName, int? tier, string notice)
    {
        var service = new FakeDeckAnalysisPacketService();
        var result = await UploadAnalysis(storedName, service);
        var model = Assert.IsType<DeckAnalysisViewModel>(result.Model);

        Assert.Null(model.ErrorMessage);
        Assert.Same(model.Request, service.LastRequest);
        Assert.Equal(currentName, model.Request.TargetCommanderBracket);
        Assert.Equal(tier, model.Request.TargetCommanderBracketTier);
        Assert.Contains(notice, model.ImportWarning);
        Assert.Contains(notice, WebUtility.HtmlDecode(await RenderAsync(result)));
    }

    /// <summary>Resolves each deck independently when a partial packet contains mixed bracket names.</summary>
    [Fact]
    public async Task DeckComparisonUpload_MixedStoredBrackets_ResolvesBothAndRendersLegacyNotice()
    {
        var result = UploadComparison("deck_a_bracket: cEDH\ndeck_b_bracket: Clash\n");
        var model = Assert.IsType<DeckComparisonViewModel>(result.Model);

        Assert.Null(model.ErrorMessage);
        Assert.Null(model.ComparisonResponse);
        Assert.Equal("Unlimited", model.Request.DeckABracket);
        Assert.Equal(5, model.Request.DeckABracketTier);
        Assert.Equal("Clash", model.Request.DeckBBracket);
        Assert.Equal(3, model.Request.DeckBBracketTier);
        Assert.Contains("old cEDH target is now Unlimited", model.BracketRestoreNotice);
        Assert.DoesNotContain("Clash", model.BracketRestoreNotice!);
        Assert.Contains(model.BracketRestoreNotice!, WebUtility.HtmlDecode(await RenderAsync(result)));
    }

    /// <summary>Prefers the request context over the response bracket label.</summary>
    [Fact]
    public void DeckComparisonUpload_ContextTierAndLegacyAiLabel_KeepsContextTier()
    {
        var result = UploadComparison("deck_a_bracket_tier: 2\ndeck_a_bracket: Core\n", "Bracket 4: Optimized");
        var model = Assert.IsType<DeckComparisonViewModel>(result.Model);

        Assert.Null(model.ErrorMessage);
        Assert.Equal("Bracket 4: Optimized", model.ComparisonResponse?.DeckABracket);
        Assert.Equal("Battlecruiser", model.Request.DeckABracket);
        Assert.Equal(2, model.Request.DeckABracketTier);
        Assert.Null(model.BracketRestoreNotice);
    }

    /// <summary>Uses the AI bracket number when the context carries no bracket for the deck.</summary>
    [Fact]
    public void DeckComparisonUpload_NumberedAiLabelWithoutContext_RestoresCurrentTier()
    {
        var result = UploadComparison("deck_b_bracket: Clash\n", "Bracket 4: Optimized");
        var model = Assert.IsType<DeckComparisonViewModel>(result.Model);

        Assert.Null(model.ErrorMessage);
        Assert.Equal("High-Power", model.Request.DeckABracket);
        Assert.Equal(4, model.Request.DeckABracketTier);
        Assert.Equal("Clash", model.Request.DeckBBracket);
        Assert.Equal(3, model.Request.DeckBBracketTier);
        Assert.Null(model.BracketRestoreNotice);
    }

    /// <summary>Leaves a bracket blank when the fallback response label has no number.</summary>
    [Fact]
    public async Task DeckComparisonUpload_UnnumberedAiLabelWithoutContext_LeavesBracketEmptyAndRendersNotice()
    {
        var result = UploadComparison(string.Empty, "Optimized");
        var model = Assert.IsType<DeckComparisonViewModel>(result.Model);

        Assert.Null(model.ErrorMessage);
        Assert.Empty(model.Request.DeckABracket);
        Assert.Null(model.Request.DeckABracketTier);
        Assert.Contains("A leading bracket number is required.", model.BracketRestoreNotice);
        var html = await RenderAsync(result);
        Assert.Contains(model.BracketRestoreNotice!, WebUtility.HtmlDecode(html));
        Assert.DoesNotContain(" selected", SelectOptions(html, "DeckABracket"));
    }

    /// <summary>Keeps an unknown stored bracket empty and surfaces the stored-name notice.</summary>
    [Fact]
    public void DeckComparisonUpload_UnknownContextBracket_DoesNotUseAiLabel()
    {
        var result = UploadComparison("deck_a_bracket: Unknown bracket\n", "Bracket 4: Optimized");
        var model = Assert.IsType<DeckComparisonViewModel>(result.Model);

        Assert.Null(model.ErrorMessage);
        Assert.Empty(model.Request.DeckABracket);
        Assert.Null(model.Request.DeckABracketTier);
        Assert.Contains("The stored bracket \"Unknown bracket\" could not be matched.", model.BracketRestoreNotice);
    }

    /// <summary>Preserves both bracket notices when the archived comparison response is truncated.</summary>
    [Fact]
    public async Task DeckComparisonUpload_TruncatedResponse_ReturnsBothBracketNoticesWithError()
    {
        using var stream = new MemoryStream();
        var upload = CreateUpload(stream, new Dictionary<string, string>
        {
            ["01-request-context.txt"] = "deck_a_bracket: Optimized\ndeck_b_bracket: cEDH\n",
            ["40-deck-comparison-response.json"] = """{"deck_comparison":{"deck_a_name":"Atraxa Blink","deck_b_name":"Partn""",
        });
        var controller = CreatePacketController(new StubDeckAnalysisPacketService());
        var result = Assert.IsType<ViewResult>(controller.DeckComparisonUpload(upload));
        var model = Assert.IsType<DeckComparisonViewModel>(result.Model);

        Assert.Equal("The uploaded zip contains an incomplete response payload. Re-export from the originating session or paste a fresh response.", model.ErrorMessage);
        Assert.Null(model.ComparisonResponse);
        Assert.Contains("old bracket name \"Optimized\"", model.BracketRestoreNotice);
        Assert.Contains("old cEDH target is now Unlimited", model.BracketRestoreNotice);
        Assert.Contains(model.BracketRestoreNotice!, WebUtility.HtmlDecode(await RenderAsync(result)));
    }

    /// <summary>Restores the renamed tier with either Primer flag setting and rebuilds only with the flag off.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeckPrimerUpload_LegacyBracketWithEitherStaleFlag_ResolvesBeforeUseAndRendersNotice(bool staleFlag)
    {
        var service = new CapturingPrimerService();
        var result = await UploadPrimer(service, staleFlag);
        var model = Assert.IsType<DeckPrimerViewModel>(result.Model);

        Assert.Null(model.ErrorMessage);
        Assert.Equal(staleFlag, model.StaleDetectionEnabled);
        Assert.Equal("High-Power", model.Request.TargetCommanderBracket);
        Assert.Equal(4, model.Request.TargetCommanderBracketTier);
        if (staleFlag)
        {
            Assert.Null(service.BracketAtBuild);
            Assert.Equal("Saved primer prompt", model.PrimerPromptText);
        }
        else
        {
            Assert.Equal("High-Power", service.BracketAtBuild);
            Assert.Equal("Rebuilt primer prompt", model.PrimerPromptText);
        }

        Assert.Contains("old bracket name \"Optimized\"", model.ImportWarning);
        Assert.Contains("Bracket 4 \"High-Power\"", model.ImportWarning);
        Assert.Contains(model.ImportWarning!, WebUtility.HtmlDecode(await RenderAsync(result)));
    }

    [Fact]
    public async Task DeckPrimerUpload_MissingStoredBracketWithStaleFlagOn_KeepsPostedBracket()
    {
        var service = new CapturingPrimerService();
        var request = new DeckPrimerRequest
        {
            TargetCommanderBracket = "Clash",
            TargetCommanderBracketTier = 3,
        };

        var result = await UploadPrimer(service, staleFlag: true, storedBracket: null, request: request);

        var model = Assert.IsType<DeckPrimerViewModel>(result.Model);
        Assert.Null(model.ErrorMessage);
        Assert.Null(model.ImportWarning);
        Assert.True(model.StaleDetectionEnabled);
        Assert.Equal("Clash", model.Request.TargetCommanderBracket);
        Assert.Equal(3, model.Request.TargetCommanderBracketTier);
        Assert.Equal("Saved primer prompt", model.PrimerPromptText);
        Assert.Null(service.BracketAtBuild);
    }

    /// <summary>Checks the selected option after restoring through each upload action.</summary>
    [Fact]
    public async Task PacketUploads_ResolvedBrackets_RenderCurrentSelectedOptions()
    {
        var analysis = await UploadAnalysis("Optimized", new FakeDeckAnalysisPacketService());
        var comparison = UploadComparison("deck_b_bracket: Core\n", "Bracket 4: Optimized");
        var primer = await UploadPrimer(new CapturingPrimerService(), staleFlag: true);

        AssertSelected(await RenderAsync(analysis), "TargetCommanderBracket", "High-Power");
        var comparisonHtml = await RenderAsync(comparison);
        AssertSelected(comparisonHtml, "DeckABracket", "High-Power");
        AssertSelected(comparisonHtml, "DeckBBracket", "Battlecruiser");
        AssertSelected(await RenderAsync(primer), "TargetCommanderBracket", "High-Power");
    }

    /// <summary>Checks the real flag-off Primer rebuild with a restored current bracket.</summary>
    [Fact]
    public async Task DeckPrimerUpload_LegacyBracketWithStaleFlagOff_RebuildsWithRealPrimerService()
    {
        var result = await UploadPrimer(PacketByteIdentityFixtures.CreatePrimerService(), staleFlag: false);
        var model = Assert.IsType<DeckPrimerViewModel>(result.Model);

        Assert.Null(model.ErrorMessage);
        Assert.False(string.IsNullOrWhiteSpace(model.PrimerPromptText));
        AssertSelected(await RenderAsync(result), "TargetCommanderBracket", "High-Power");
    }

    /// <summary>Returns the bracket notice without rebuilding when the archived bracket cannot be resolved.</summary>
    [Fact]
    public async Task DeckPrimerUpload_UnknownBracketWithStaleFlagOff_ReturnsNoticeWithoutRebuild()
    {
        var service = new CapturingPrimerService();
        var result = await UploadPrimer(service, staleFlag: false, storedBracket: "Unknown bracket");
        var model = Assert.IsType<DeckPrimerViewModel>(result.Model);

        Assert.Equal("DeckPrimer", result.ViewName);
        Assert.Null(model.ErrorMessage);
        Assert.Null(model.Request.TargetCommanderBracketTier);
        Assert.Contains("The stored bracket \"Unknown bracket\" could not be matched.", model.ImportWarning);
        Assert.Equal(0, service.BuildCallCount);
    }

    private static async Task<ViewResult> UploadAnalysis(string storedName, FakeDeckAnalysisPacketService service)
    {
        using var stream = new MemoryStream();
        var upload = CreateUpload(stream, new Dictionary<string, string>
        {
            ["01-request-context.txt"] = $"target_commander_bracket: {storedName}\n",
            ["10-deck-list.txt"] = "1 Sol Ring\n",
        });
        var controller = CreatePacketController(service);
        return Assert.IsType<ViewResult>(await controller.DeckAnalysisUpload(upload));
    }

    private static ViewResult UploadComparison(string requestContext, string? deckALabel = null)
    {
        using var stream = new MemoryStream();
        var entries = new Dictionary<string, string>
        {
            ["01-request-context.txt"] = requestContext,
            ["10-deck-a-list.txt"] = "1 Sol Ring\n",
            ["11-deck-b-list.txt"] = "1 Arcane Signet\n",
        };
        if (deckALabel is not null)
        {
            entries["40-deck-comparison-response.json"] = JsonSerializer.Serialize(new DeckComparisonResponse
            {
                DeckAName = "Deck A",
                DeckBName = "Deck B",
                DeckABracket = deckALabel,
            });
        }

        var controller = CreatePacketController(new StubDeckAnalysisPacketService());
        return Assert.IsType<ViewResult>(controller.DeckComparisonUpload(CreateUpload(stream, entries)));
    }

    private static async Task<ViewResult> UploadPrimer(
        IDeckPrimerPacketService service,
        bool staleFlag,
        string? storedBracket = "Optimized",
        DeckPrimerRequest? request = null)
    {
        using var stream = new MemoryStream();
        var upload = CreateUpload(stream, new Dictionary<string, string>
        {
            ["01-primer-request-context.txt"] = storedBracket is null
                ? "target_ai_platform: ChatGPT\n"
                : $"target_commander_bracket: {storedBracket}\n",
            ["10-primer-deck-list.txt"] = "Commander\n1 Kraum, Ludevic's Opus\n\n1 Sol Ring\n1 Arcane Signet\n1 Command Tower\n",
            ["30-primer-chatgpt-prompt.txt"] = "Saved primer prompt",
        });
        var controller = new DeckPrimerController(
            service,
            new PacketSessionCache(),
            NullLogger<DeckPrimerController>.Instance,
            new FakeFeatureFlagCache(new Dictionary<string, bool> { [DeckPrimerPacketService.StaleFlag] = staleFlag }))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        return Assert.IsType<ViewResult>(await controller.DeckPrimerUpload(upload, request ?? new DeckPrimerRequest()));
    }

    private static DeckPacketController CreatePacketController(IDeckAnalysisPacketService analysis)
        => new(
            analysis,
            new FakeDeckComparisonService(),
            new StubMetaGapService(),
            new PacketSessionCache(),
            NullLogger<DeckPacketController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    private static FormFile CreateUpload(MemoryStream stream, IReadOnlyDictionary<string, string> entries)
    {
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(content);
            }
        }

        stream.Position = 0;
        return new FormFile(stream, 0, stream.Length, "zipFile", "packet.zip");
    }

    private static Task<string> RenderAsync(ViewResult result)
        => RazorViewRenderer.RenderAsync(
            result.Model,
            typeof(DeckPacketController),
            "Deck",
            viewName: result.ViewName!,
            configureServices: services =>
            {
                services.AddSingleton<IFeatureFlagCache>(new FakeFeatureFlagCache());
                services.AddSingleton<IToolRegistry, ToolRegistry>();
            });

    private static void AssertSelected(string html, string field, string value)
        => Assert.Matches($@"<option value=""{Regex.Escape(value)}""\s+[^>]*\bselected=""selected""", SelectOptions(html, field));

    private static string SelectOptions(string html, string field)
    {
        var select = Regex.Match(html, $@"<select\b[^>]*\bname=""{Regex.Escape(field)}""[^>]*>([\s\S]*?)</select>");
        Assert.True(select.Success, $"Could not find the {field} select.");
        return select.Groups[1].Value;
    }

    private sealed class CapturingPrimerService : IDeckPrimerPacketService
    {
        /// <summary>Gets the bracket the rebuild received.</summary>
        public string? BracketAtBuild { get; private set; }

        /// <summary>Gets the number of rebuild attempts.</summary>
        public int BuildCallCount { get; private set; }

        /// <summary>Captures the resolved request and returns a fake rebuilt prompt.</summary>
        public Task<DeckPrimerPacketResult> BuildAsync(DeckPrimerRequest request, CancellationToken cancellationToken = default)
        {
            BuildCallCount++;
            BracketAtBuild = request.TargetCommanderBracket;
            return Task.FromResult(new DeckPrimerPacketResult(
                "Primer summary", "Primer title", "",
                new Dictionary<string, string> { [request.TargetAiPlatform] = "Rebuilt primer prompt" }, null));
        }

        /// <summary>Returns no cache key for the fake service.</summary>
        public Task<string?> TryComputeCacheKeyAsync(DeckPrimerRequest request, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }
}
