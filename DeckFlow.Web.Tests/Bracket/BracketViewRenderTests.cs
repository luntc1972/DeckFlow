using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Models;
using DeckFlow.Web.Controllers;
using DeckFlow.Web.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.ObjectPool;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Render-level guard for the flag-gated bracket result section on <c>Views/Deck/Bracket.cshtml</c>.
/// Renders the real Razor view through <see cref="IRazorViewEngine"/> so the OFF page invariant
/// (no <c>bracket-badge</c> markup) and the ON state are enforced in CI — a source-text
/// scan cannot distinguish the two states because the markup literal always exists in the .cshtml.
/// </summary>
public sealed class BracketViewRenderTests
{
    [Fact]
    public async Task OffState_AssessmentNull_RendersNoBracketBadge()
    {
        // No Classification → HasResult = false → result section must not render.
        var model = new BracketViewModel { Tiers = Ruleset.Tiers, RulesetEffectiveDate = Ruleset.EffectiveDate };

        string html = await RenderBracketViewAsync(model);

        Assert.DoesNotContain("bracket-badge", html, StringComparison.Ordinal);
        Assert.DoesNotContain("THIS DECK CLASSIFIES AS", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyState_RendersExpandedIntakeWithDefaultPublicUrlImportControl()
    {
        string html = await RenderBracketViewAsync(new BracketViewModel { Tiers = Ruleset.Tiers, RulesetEffectiveDate = Ruleset.EffectiveDate });

        Assert.Contains("<div class=\"cutlab-intake cutlab-intake--empty\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<div class=\"cutlab-intake cutlab-intake--empty\">\n    <summary", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">Details<", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-cut-lab-intake-summary", html, StringComparison.Ordinal);
        Assert.Contains("action=\"/bracket\"", html, StringComparison.Ordinal);
        Assert.Contains("data-cache-key=\"bracket\"", html, StringComparison.Ordinal);
        Assert.Contains("<option value=\"PublicUrl\" selected=\"selected\">Use public deck URL</option>", html, StringComparison.Ordinal);
        Assert.Contains("id=\"bracket-deck-url\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"bracket-deck-text\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"bracket-deck-name\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnState_B4Classification_RendersBracketBadgeWithB4Modifier()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Sol Ring"], CommanderComboEvidence.Unavailable, declaredExtraTurnPlan: true);

        var model = new BracketViewModel
        {
            Assessment = assessment,
            Tiers = Ruleset.Tiers,
            RulesetEffectiveDate = Ruleset.EffectiveDate,
            DeclaredExtraTurnPlan = true,
            Request = new BracketRequest
            {
                DeckInputSource = DeckInputSource.PasteText,
                DeckText = "1 Sol Ring",
            },
        };

        string html = await RenderBracketViewAsync(model);

        Assert.Contains("bracket-badge", html, StringComparison.Ordinal);
        Assert.Contains("bracket-badge--b4", html, StringComparison.Ordinal);
        Assert.Contains("High-Power", html, StringComparison.Ordinal);
        Assert.Contains("Declared multi-extra-turn plan", html, StringComparison.Ordinal);
        Assert.Contains("name=\"declaredExtraTurnPlan\"", html, StringComparison.Ordinal);
        Assert.Contains("THIS DECK CLASSIFIES AS", html, StringComparison.Ordinal);
        Assert.Contains("<details class=\"cutlab-intake\" data-cut-lab-intake-summary>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-cut-lab-intake-summary open", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"cutlab-intake-summary__commander\">Deck input</span>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"cutlab-intake-summary__change\">Edit</span>", html, StringComparison.Ordinal);
        Assert.Contains("<textarea id=\"bracket-deck-text\"", html, StringComparison.Ordinal);
        Assert.Contains(">1 Sol Ring</textarea>", html, StringComparison.Ordinal);
        Assert.Contains("<section class=\"result-panel\" id=\"results\" tabindex=\"-1\" aria-label=\"Results\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void BracketRequest_DefaultInputSource_IsPublicUrl()
    {
        Assert.Equal(DeckInputSource.PublicUrl, new BracketRequest().DeckInputSource);
    }

    [Fact]
    public async Task RenderBracketViewAsync_BalancerPrompt_ShowsCurrentGuidance()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Armageddon"], CommanderComboEvidence.CheckedNone, targetTier: 4);
        var model = new BracketViewModel
        {
            Assessment = assessment,
            Tiers = Ruleset.Tiers,
            RulesetEffectiveDate = Ruleset.EffectiveDate,
            TargetBracketNumber = 4,
            PromptArtifact = "Suggest legal swaps.",
        };

        string html = await RenderBracketViewAsync(model);

        Assert.Contains("check the result against the bracket", html, StringComparison.Ordinal);
        Assert.DoesNotContain("re-confirm", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("October 2025", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(new Regex(@"\bbelow\s+\d", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), html);
    }

    [Fact]
    public async Task RenderBracketViewAsync_FloorFiveWithMultipleCombos_NamesFloorReasonAndListsEachCut()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Armageddon", "Ravages of War", "Heliod, Sun-Crowned", "Walking Ballista", "Sanguine Bond", "Exquisite Blood"],
            CommanderComboEvidence.FromPairs(
            [
                new CommanderTwoCardCombo("Heliod, Sun-Crowned", "Walking Ballista"),
                new CommanderTwoCardCombo("Sanguine Bond", "Exquisite Blood"),
            ]),
            targetTier: 2);
        var model = new BracketViewModel
        {
            Assessment = assessment,
            Tiers = Ruleset.Tiers,
            RulesetEffectiveDate = Ruleset.EffectiveDate,
            TargetBracketNumber = 2,
        };

        string html = await RenderBracketViewAsync(model);

        Assert.Contains("<li>Tier 4 is ruled out by mass land denial.</li>", html, StringComparison.Ordinal);
        Assert.Contains("<li>Cut Heliod, Sun-Crowned or Walking Ballista: breaks a two-card win combo.</li>", html, StringComparison.Ordinal);
        Assert.Contains("<li>Cut Sanguine Bond or Exquisite Blood: breaks a two-card win combo.</li>", html, StringComparison.Ordinal);
        Assert.Contains("<li>Remove mass land denial: Armageddon; Ravages of War.</li>", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "Run no Game Changers.")]
    [InlineData("Demonic Tutor", "Keep at most 3 Game Changers, none of them Permanent Fast Mana.")]
    public async Task RenderBracketViewAsync_CurrentFloorWithZeroFastManaCap_UsesPlainLimits(string? gameChanger, string limits)
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            gameChanger is null ? [] : [gameChanger], CommanderComboEvidence.CheckedNone);
        var model = new BracketViewModel
        {
            Assessment = assessment,
            Tiers = Ruleset.Tiers,
            RulesetEffectiveDate = Ruleset.EffectiveDate,
        };

        string html = await RenderBracketViewAsync(model);

        Assert.Contains($"<li>{limits}</li>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("at most 0", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2, "Run no Game Changers.")]
    [InlineData(3, "Keep at most 3 Game Changers, none of them Permanent Fast Mana.")]
    public async Task RenderBracketViewAsync_ZeroFastManaCap_ShowsLimitsAndSingularCounts(int targetTier, string limits)
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Mana Vault"], CommanderComboEvidence.CheckedNone, targetTier: targetTier);
        var model = new BracketViewModel
        {
            Assessment = assessment,
            Tiers = Ruleset.Tiers,
            RulesetEffectiveDate = Ruleset.EffectiveDate,
            TargetBracketNumber = targetTier,
        };

        string html = await RenderBracketViewAsync(model);

        Assert.Contains($"<li>{limits}</li>", html, StringComparison.Ordinal);
        Assert.Contains("<li>1 Game Changer</li>", html, StringComparison.Ordinal);
        Assert.Contains("<li>1 Permanent Fast Mana Game Changer</li>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("1 Game Changers", html, StringComparison.Ordinal);
        Assert.DoesNotContain("1 Permanent Fast Mana Game Changers", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderBracketViewAsync_ZeroGameChangerCap_ShowsNoGameChangersInCut()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Mana Vault"], CommanderComboEvidence.CheckedNone, targetTier: 2);
        var model = new BracketViewModel
        {
            Assessment = assessment,
            Tiers = Ruleset.Tiers,
            RulesetEffectiveDate = Ruleset.EffectiveDate,
            TargetBracketNumber = 2,
        };

        string html = await RenderBracketViewAsync(model);

        Assert.Contains("B2 allows no Game Changers; you run 1.</li>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("B2 allows up to 0 Game Changers", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderBracketViewAsync_NonzeroGameChangerCap_ShowsAllowanceInCut()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Cyclonic Rift", "Rhystic Study", "Smothering Tithe", "The One Ring"],
            CommanderComboEvidence.CheckedNone, targetTier: 3);
        var model = new BracketViewModel
        {
            Assessment = assessment,
            Tiers = Ruleset.Tiers,
            RulesetEffectiveDate = Ruleset.EffectiveDate,
            TargetBracketNumber = 3,
        };

        string html = await RenderBracketViewAsync(model);

        Assert.Contains("B3 allows up to 3 Game Changers; you run 4.</li>", html, StringComparison.Ordinal);
    }

    private static CommanderRuleset Ruleset { get; } = new EmbeddedCommanderRulesetProvider().Ruleset;

    private static async Task<string> RenderBracketViewAsync(BracketViewModel model)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ObjectPoolProvider, DefaultObjectPoolProvider>();
        services.AddSingleton<DiagnosticListener>(_ => new DiagnosticListener("DeckFlow.Web.Tests"));
        services.AddSingleton<DiagnosticSource>(serviceProvider => serviceProvider.GetRequiredService<DiagnosticListener>());
        services.AddSingleton<IWebHostEnvironment>(CreateHostingEnvironment());
        services.AddSingleton<IHostEnvironment>(serviceProvider => serviceProvider.GetRequiredService<IWebHostEnvironment>());
        services.AddLogging();
        services.AddDataProtection();
        // The shared _DeckToolTabs partial (@inject) needs these two services to activate.
        services.AddSingleton<DeckFlow.Web.Services.Tools.IToolRegistry, DeckFlow.Web.Services.Tools.ToolRegistry>();
        services.AddSingleton<DeckFlow.Web.Services.FeatureFlags.IFeatureFlagCache>(new FakeFeatureFlagCache());
        services.AddControllersWithViews().AddApplicationPart(typeof(BracketController).Assembly);

        using var serviceProvider = services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext
        {
            RequestServices = serviceProvider,
        };

        var actionContext = new ActionContext(
            httpContext,
            new RouteData(new RouteValueDictionary(new Dictionary<string, object?> { ["controller"] = "Deck" })),
            new ActionDescriptor());
        var viewEngine = serviceProvider.GetRequiredService<IRazorViewEngine>();
        var viewResult = viewEngine.FindView(actionContext, "Bracket", isMainPage: false);
        Assert.True(viewResult.Success, $"View 'Bracket' was not found. Searched: {string.Join(", ", viewResult.SearchedLocations ?? Array.Empty<string>())}");

        var viewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary())
        {
            Model = model,
        };

        await using var writer = new StringWriter();
        var viewContext = new ViewContext(
            actionContext,
            viewResult.View!,
            viewData,
            new TempDataDictionary(httpContext, new StubTempDataProvider()),
            writer,
            new HtmlHelperOptions());

        await viewResult.View!.RenderAsync(viewContext);
        return writer.ToString();
    }

    private static IWebHostEnvironment CreateHostingEnvironment()
    {
        var contentRoot = AppContext.BaseDirectory;
        var fileProvider = new NullFileProvider();
        return new TestWebHostEnvironment
        {
            ApplicationName = typeof(BracketController).Assembly.GetName().Name ?? "DeckFlow.Web",
            ContentRootPath = contentRoot,
            ContentRootFileProvider = fileProvider,
            EnvironmentName = Environments.Development,
            WebRootPath = contentRoot,
            WebRootFileProvider = fileProvider,
        };
    }

    private sealed class StubTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
        public string ContentRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = null!;
        public string WebRootPath { get; set; } = string.Empty;
    }
}
