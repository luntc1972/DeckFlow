using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using DeckFlow.Core.Commander;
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
using DeckFlow.Core.Analysis.Primer;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Tests;

public sealed class StoredPromptRulesetUploadTests
{
    private const string EarlierRulesetId = "earlier-commander-ruleset";
    private const string BannerId = "id=\"stale-prompt-ruleset\"";
    private const string StoredPrimerPrompt = "Archived primer prompt";
    private static readonly ICommanderRulesetProvider RulesetProvider = new EmbeddedCommanderRulesetProvider();

    public static TheoryData<string?, bool> StoredRulesets => new()
    {
        { null, true },
        { " ", true },
        { EarlierRulesetId, true },
        { RulesetProvider.Ruleset.RulesetId, false },
    };

    [Theory]
    [MemberData(nameof(StoredRulesets))]
    public void DeckComparisonUpload_StoredRulesetVaries_SetsBannerForStalePrompt(string? storedId, bool isStale)
    {
        var model = Assert.IsType<DeckComparisonViewModel>(UploadComparison(storedId).Model);

        Assert.Null(model.ErrorMessage);
        Assert.Equal("Archived comparison prompt", model.ComparisonPromptText);
        AssertRulesetState(model.StalePromptRuleset, storedId, isStale);
    }

    [Theory]
    [MemberData(nameof(StoredRulesets))]
    public async Task DeckPrimerUpload_FlagOnAndStoredRulesetVaries_SetsBannerForStalePrompt(string? storedId, bool isStale)
    {
        var result = await UploadPrimerAsync(storedId, staleDetectionEnabled: true);
        var model = Assert.IsType<DeckPrimerViewModel>(result.Model);

        Assert.Null(model.ErrorMessage);
        Assert.Equal(StoredPrimerPrompt, model.PrimerPromptText);
        AssertRulesetState(model.StalePromptRuleset, storedId, isStale);
    }

    [Fact]
    public async Task DeckPrimerUpload_FlagOffAndStoredRulesetDiffers_ReturnsRebuiltPromptWithoutBanner()
    {
        var result = await UploadPrimerAsync(EarlierRulesetId, staleDetectionEnabled: false);
        var model = Assert.IsType<DeckPrimerViewModel>(result.Model);

        Assert.Null(model.ErrorMessage);
        Assert.False(string.IsNullOrWhiteSpace(model.PrimerPromptText));
        Assert.NotEqual(StoredPrimerPrompt, model.PrimerPromptText);
        Assert.Null(model.StalePromptRuleset);
    }

    [Fact]
    public async Task DeckComparisonView_StaleStoredPrompt_DisablesOnlyStoredPromptCopies()
    {
        var result = UploadComparison(EarlierRulesetId);
        var html = await RenderAsync(result.Model, result.ViewName!);

        Assert.Contains(BannerId, html);
        Assert.Contains(EarlierRulesetId, WebUtility.HtmlDecode(html));
        Assert.Contains(RulesetProvider.Ruleset.RulesetId, WebUtility.HtmlDecode(html));
        AssertCopyDisabled(html, "comparison-context-output");
        AssertCopyDisabled(html, "comparison-prompt-output");
        AssertCopyDisabled(html, "comparison-schema-output");
        AssertCopyDisabled(html, "comparison-follow-up-prompt-output");
        Assert.DoesNotContain("disabled", Button(html, "data-copy-target", "comparison-preset-header"));
        Assert.DoesNotContain("disabled", Button(html, "data-copy-target", "comparison-deck-a-list"));
        Assert.DoesNotContain("disabled", Button(html, "data-copy-target", "comparison-deck-a-combos"));
        Assert.DoesNotContain("disabled", Button(html, "data-expand-target", "comparison-prompt-output"));
    }

    [Fact]
    public async Task DeckPrimerView_StaleStoredPrompt_DisablesOnlyStoredPromptCopy()
    {
        var model = new DeckPrimerViewModel
        {
            StaleDetectionEnabled = true,
            StalePromptRuleset = StalePromptRuleset.Detect(null, RulesetProvider.Ruleset.RulesetId),
            PrimerPromptText = StoredPrimerPrompt,
            SuggestedChatTitle = "Primer chat title",
        };

        var html = await RenderAsync(model, "DeckPrimer");

        Assert.Contains(BannerId, html);
        Assert.Contains("predates rulesets", html);
        Assert.Contains(RulesetProvider.Ruleset.RulesetId, WebUtility.HtmlDecode(html));
        AssertCopyDisabled(html, "primer-output");
        Assert.DoesNotContain("disabled", Button(html, "data-copy-target", "primer-chat-title"));
        Assert.DoesNotContain("disabled", Button(html, "data-expand-target", "primer-output"));
    }

    [Fact]
    public async Task DeckComparisonView_CurrentStoredPrompt_EnablesStoredPromptCopies()
    {
        var result = UploadComparison(RulesetProvider.Ruleset.RulesetId);
        var model = Assert.IsType<DeckComparisonViewModel>(result.Model);
        Assert.Null(model.StalePromptRuleset);

        var html = await RenderAsync(model, result.ViewName!);

        Assert.DoesNotContain(BannerId, html);
        AssertCopyEnabled(html, "comparison-context-output");
        AssertCopyEnabled(html, "comparison-prompt-output");
        AssertCopyEnabled(html, "comparison-schema-output");
        AssertCopyEnabled(html, "comparison-follow-up-prompt-output");
    }

    [Fact]
    public async Task DeckPrimerView_CurrentStoredPrompt_EnablesStoredPromptCopy()
    {
        var result = await UploadPrimerAsync(RulesetProvider.Ruleset.RulesetId, staleDetectionEnabled: true);
        var model = Assert.IsType<DeckPrimerViewModel>(result.Model);
        Assert.Null(model.StalePromptRuleset);

        var html = await RenderAsync(model, result.ViewName!);

        Assert.DoesNotContain(BannerId, html);
        AssertCopyEnabled(html, "primer-output");
    }

    private static void AssertCopyEnabled(string html, string target)
        => Assert.DoesNotMatch(@"(?i)\sdisabled(?=\s|=|>)", Button(html, "data-copy-target", target));

    [Fact]
    public async Task DeckComparisonUpload_WithoutStoredPrompts_OmitsStaleBanner()
    {
        var result = UploadComparison(storedId: null, includeStoredPrompts: false);
        var model = Assert.IsType<DeckComparisonViewModel>(result.Model);
        Assert.Null(model.ErrorMessage);
        Assert.Null(model.StalePromptRuleset);

        var html = await RenderAsync(model, result.ViewName!);

        Assert.DoesNotContain(BannerId, html);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(EarlierRulesetId)]
    public async Task DeckComparisonUpload_StaleFollowUpOnly_ShowsBannerAndDisablesFollowUpCopy(string? storedId)
    {
        var result = UploadComparison(storedId, includeStoredPrompts: false, includeFollowUpOnly: true);
        var model = Assert.IsType<DeckComparisonViewModel>(result.Model);
        Assert.Null(model.ErrorMessage);
        Assert.Equal("Archived follow-up prompt", model.FollowUpPromptText);
        AssertRulesetState(model.StalePromptRuleset, storedId, isStale: true);

        var html = await RenderAsync(model, result.ViewName!);

        Assert.Contains(BannerId, html);
        AssertCopyDisabled(html, "comparison-follow-up-prompt-output");
    }

    [Fact]
    public async Task DeckPrimerUpload_WithoutStoredPrompt_OmitsStaleBanner()
    {
        var result = await UploadPrimerAsync(storedId: null, staleDetectionEnabled: true, includeStoredPrompt: false);
        var model = Assert.IsType<DeckPrimerViewModel>(result.Model);
        Assert.Null(model.ErrorMessage);
        Assert.True(model.StaleDetectionEnabled);
        Assert.Null(model.StalePromptRuleset);

        var html = await RenderAsync(model, result.ViewName!);

        Assert.DoesNotContain(BannerId, html);
    }

    private static ViewResult UploadComparison(
        string? storedId,
        bool includeStoredPrompts = true,
        bool includeFollowUpOnly = false)
    {
        var controller = new DeckPacketController(
            new StubDeckAnalysisPacketService(),
            new FakeDeckComparisonService(),
            new StubMetaGapService(),
            new PacketSessionCache(),
            NullLogger<DeckPacketController>.Instance,
            rulesetProvider: RulesetProvider)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        using var stream = new MemoryStream();
        var entries = new Dictionary<string, string>
        {
            ["01-request-context.txt"] = RulesetContextLine(storedId),
            ["10-deck-a-list.txt"] = "1 Sol Ring",
            ["11-deck-b-list.txt"] = "1 Arcane Signet",
            ["12-deck-a-combos.txt"] = "Archived combo report",
        };
        if (includeStoredPrompts)
        {
            entries["20-comparison-context.txt"] = "Archived comparison context";
            entries["30-comparison-prompt.txt"] = "Archived comparison prompt";
            entries["31-comparison-schema.json"] = "{}";
        }

        if (includeStoredPrompts || includeFollowUpOnly)
        {
            entries["32-comparison-follow-up-prompt.txt"] = "Archived follow-up prompt";
        }

        var upload = CreateUpload(stream, entries);

        return Assert.IsType<ViewResult>(controller.DeckComparisonUpload(upload));
    }

    private static async Task<ViewResult> UploadPrimerAsync(
        string? storedId,
        bool staleDetectionEnabled,
        bool includeStoredPrompt = true)
    {
        var controller = new DeckPrimerController(
            PacketByteIdentityFixtures.CreatePrimerService(),
            new PacketSessionCache(),
            NullLogger<DeckPrimerController>.Instance,
            new FakeFeatureFlagCache(new Dictionary<string, bool>
            {
                [DeckPrimerPacketService.StaleFlag] = staleDetectionEnabled,
            }),
            rulesetProvider: RulesetProvider)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        using var stream = new MemoryStream();
        var entries = new Dictionary<string, string>
        {
            ["01-primer-request-context.txt"] = $"target_commander_bracket: Optimized\n{RulesetContextLine(storedId)}",
            ["10-primer-deck-list.txt"] = "Commander\n1 Kraum, Ludevic's Opus\n\n1 Sol Ring\n1 Arcane Signet\n1 Command Tower\n",
        };
        if (includeStoredPrompt)
        {
            entries["30-primer-chatgpt-prompt.txt"] = StoredPrimerPrompt;
        }

        var upload = CreateUpload(stream, entries);

        return Assert.IsType<ViewResult>(await controller.DeckPrimerUpload(upload, new DeckPrimerRequest()));
    }

    private static string RulesetContextLine(string? storedId)
        => storedId is null ? string.Empty : $"commander_ruleset: {storedId}\n";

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

    private static void AssertRulesetState(StalePromptRuleset? state, string? storedId, bool isStale)
    {
        if (!isStale)
        {
            Assert.Null(state);
            return;
        }

        var mismatch = Assert.IsType<StalePromptRuleset>(state);
        var currentId = RulesetProvider.Ruleset.RulesetId;
        Assert.Equal(currentId, mismatch.CurrentRulesetId);
        Assert.Contains($"The current ruleset is {currentId}.", mismatch.Message);
        if (string.IsNullOrWhiteSpace(storedId))
        {
            Assert.Null(mismatch.StoredRulesetId);
            Assert.Contains("predates rulesets", mismatch.Message);
        }
        else
        {
            Assert.Equal(storedId, mismatch.StoredRulesetId);
            Assert.Contains($"uses ruleset {storedId}.", mismatch.Message);
        }
    }

    private static Task<string> RenderAsync(object? model, string viewName)
        => RazorViewRenderer.RenderAsync(
            model,
            typeof(DeckPacketController),
            "Deck",
            viewName: viewName,
            configureServices: services =>
            {
                services.AddSingleton<IFeatureFlagCache>(new FakeFeatureFlagCache());
                services.AddSingleton<IToolRegistry, ToolRegistry>();
            });

    private static void AssertCopyDisabled(string html, string target)
    {
        var button = Button(html, "data-copy-target", target);
        Assert.Contains("disabled=\"disabled\"", button);
        Assert.Contains("title=\"Regenerate before copying the prompt.\"", button);
        Assert.Contains("aria-describedby=\"stale-prompt-ruleset\"", button);
    }

    private static string Button(string html, string attribute, string target)
    {
        var button = Regex.Match(html, $"""<button\b[^>]*\b{attribute}="{Regex.Escape(target)}"[^>]*>""");
        Assert.True(button.Success, $"Could not find button with {attribute}={target}.");
        return button.Value;
    }
}
