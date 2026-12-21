using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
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
using DeckFlow.Core.Analysis.Comparison;

namespace DeckFlow.Web.Tests;

/// <summary>Render-level coverage for the comparison stats table.</summary>
public sealed class DeckComparisonStatsTableViewTests
{
    private const string StatsHook = "data-deck-comparison-stats";
    private const string ManabaseLink = "href=\"/manabase\"";

    [Fact]
    public async Task DeckComparisonView_WithStatTable_RendersStatsTableWithDeltaColumn()
    {
        string html = System.Net.WebUtility.HtmlDecode(await RenderAsync(CreateModel()));
        Assert.Contains(StatsHook, html);
        var table = System.Text.RegularExpressions.Regex.Match(html, @"<table\b[^>]*data-deck-comparison-stats[^>]*>([\s\S]*?)</table>");
        Assert.True(table.Success, "Stats table absent.");
        Assert.Contains("<th scope=\"col\">Deck A<br />Baseline</th>", table.Value);
        Assert.Contains("<th scope=\"col\">Deck B<br />Comparison</th>", table.Value);
        Assert.Contains("Δ (B − A)", html);
        Assert.Contains("Creatures", html);
        Assert.Contains("+2", html);
    }

    [Fact]
    public async Task DeckComparisonView_WithStatTable_BodyCellsCarryMobileDataLabels()
    {
        string html = await RenderAsync(CreateModel());
        var table = System.Text.RegularExpressions.Regex.Match(html, @"<table\b[^>]*data-deck-comparison-stats[^>]*>([\s\S]*?)</table>");
        Assert.True(table.Success, "Stats table absent.");
        var body = System.Text.RegularExpressions.Regex.Match(table.Value, @"<tbody>([\s\S]*?)</tbody>");
        var rows = System.Text.RegularExpressions.Regex.Matches(body.Value, @"<tr>([\s\S]*?)</tr>");
        Assert.Equal(2, rows.Count);
        foreach (System.Text.RegularExpressions.Match row in rows)
        {
            var cells = System.Text.RegularExpressions.Regex.Matches(row.Value, "<td\\b[^>]*data-label=\"([^\"]+)\"");
            Assert.Equal(new[] { "Metric", "Deck A", "Deck B", "Delta" }, cells.Select(cell => cell.Groups[1].Value));
        }
    }

    [Fact]
    public async Task DeckComparisonView_WithStatTable_KeepsDeckSummaryPre()
    {
        string html = await RenderAsync(CreateModel());
        const string summary = "<pre class=\"deck-summary-pre\" spellcheck=\"false\">Summary</pre>";
        var table = System.Text.RegularExpressions.Regex.Match(html, @"<table\b[^>]*data-deck-comparison-stats[^>]*>([\s\S]*?)</table>");
        Assert.True(table.Success, "Stats table absent.");
        Assert.Contains(summary, html);
        Assert.True(table.Index + table.Length <= html.IndexOf(summary, StringComparison.Ordinal),
            "Stats table must appear before the deck summary.");
    }

    [Fact]
    public async Task DeckComparisonView_WithoutStatTable_OmitsStatsTable()
    {
        Assert.DoesNotContain(StatsHook, await RenderAsync(CreateModel(false)));
    }

    [Fact]
    public async Task DeckComparisonView_ManabaseFlagDisabled_OmitsManabaseLink()
    {
        Assert.DoesNotContain(ManabaseLink, await RenderAsync(CreateModel(), false));
    }

    [Fact]
    public async Task DeckComparisonView_ManabaseFlagEnabled_RendersManabaseLink()
    {
        string html = await RenderAsync(CreateModel());
        Assert.Contains(ManabaseLink, html);
        Assert.Contains("Check each deck's mana base in the Mana Base tool", System.Net.WebUtility.HtmlDecode(html));
    }

    private static DeckComparisonViewModel CreateModel(bool withStats = true) => new()
    {
        ActiveTab = DeckPageTab.DeckComparison,
        Request = new DeckComparisonRequest { WorkflowStep = 2 },
        InputSummary = "Summary",
        StatTable = withStats ? new DeckComparisonStatTable("Baseline", "Comparison", new[]
        {
            new DeckComparisonStatRow("Creatures", "10", "12", "+2"),
            new DeckComparisonStatRow("Lands", "30", "29", "-1"),
        }) : null,
    };

    private static async Task<string> RenderAsync(DeckComparisonViewModel model, bool manabaseEnabled = true)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ObjectPoolProvider, DefaultObjectPoolProvider>();
        services.AddSingleton<DiagnosticListener>(_ => new DiagnosticListener("DeckFlow.Web.Tests"));
        services.AddSingleton<DiagnosticSource>(sp => sp.GetRequiredService<DiagnosticListener>());
        services.AddSingleton<IWebHostEnvironment>(CreateHostingEnvironment());
        services.AddSingleton<IHostEnvironment>(sp => sp.GetRequiredService<IWebHostEnvironment>());
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<DeckFlow.Web.Services.Tools.IToolRegistry, DeckFlow.Web.Services.Tools.ToolRegistry>();
        services.AddSingleton<DeckFlow.Web.Services.FeatureFlags.IFeatureFlagCache>(new FakeFeatureFlagCache(new Dictionary<string, bool> { ["tool.manabase.enabled"] = manabaseEnabled }));
        services.AddControllersWithViews().AddApplicationPart(typeof(DeckPacketController).Assembly);

        using var serviceProvider = services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = serviceProvider };

        var actionContext = new ActionContext(
            httpContext,
            new RouteData(new RouteValueDictionary(new Dictionary<string, object?> { ["controller"] = "Deck" })),
            new ActionDescriptor());
        var viewEngine = serviceProvider.GetRequiredService<IRazorViewEngine>();
        var viewResult = viewEngine.FindView(actionContext, "DeckComparison", isMainPage: false);
        Assert.True(viewResult.Success, $"View 'DeckComparison' was not found. Searched: {string.Join(", ", viewResult.SearchedLocations ?? Array.Empty<string>())}");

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
            ApplicationName = typeof(DeckPacketController).Assembly.GetName().Name ?? "DeckFlow.Web",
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
