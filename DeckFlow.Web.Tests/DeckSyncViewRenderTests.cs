using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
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

public sealed class DeckSyncViewRenderTests
{
    [Fact]
    public async Task EmptyState_RendersExpandedIntakeWithoutSummary()
    {
        string html = await RenderAsync(new DeckDiffViewModel());

        Assert.Contains("<div class=\"cutlab-intake cutlab-intake--empty\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("cutlab-intake-summary", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-cut-lab-intake-summary", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResultState_RendersCollapsedIntakeSummary()
    {
        string html = await RenderAsync(new DeckDiffViewModel
        {
            Diff = new DeckDiff([], [], [], []),
        });

        Assert.Contains("<details class=\"cutlab-intake\" data-cut-lab-intake-summary>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<details class=\"cutlab-intake\" data-cut-lab-intake-summary open", html, StringComparison.Ordinal);
        Assert.Contains("Deck sync ready", html, StringComparison.Ordinal);
        Assert.Contains(">Edit<", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResultState_WithSwapChecklist_RendersOneChecklistOutsideNoscript()
    {
        const string checklist = "Swap the printing of Shared Card";
        const string outputId = "id=\"swap-output\"";
        string html = await RenderAsync(new DeckDiffViewModel
        {
            Diff = new DeckDiff([], [], [], []),
            SwapChecklistText = checklist,
        });
        string scriptEnabledHtml = Regex.Replace(html, @"<noscript\b[^>]*>.*?</noscript>", "",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);

        Assert.Contains(outputId, scriptEnabledHtml, StringComparison.Ordinal);
        Assert.Contains(checklist, scriptEnabledHtml, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(html, outputId));
    }

    [Fact]
    public async Task ResultState_WithoutSwapChecklist_OmitsChecklistOutput()
    {
        string html = await RenderAsync(new DeckDiffViewModel
        {
            Diff = new DeckDiff([], [], [], []),
            SwapChecklistText = null,
        });

        Assert.DoesNotContain("id=\"swap-output\"", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SyncDirection.MoxfieldToArchidekt, "Archidekt", "Archidekt", "Moxfield")]
    [InlineData(SyncDirection.ArchidektToMoxfield, "Moxfield", "Moxfield", "Archidekt")]
    [InlineData(SyncDirection.MoxfieldToMoxfield, "Moxfield", "Moxfield (target)", "Moxfield (source)")]
    [InlineData(SyncDirection.ArchidektToArchidekt, "Archidekt", "Archidekt (target)", "Archidekt (source)")]
    public async Task PrintingConflicts_RenderTargetPrintingBeforeSourcePrinting(
        SyncDirection direction, string targetSystem, string targetLabel, string sourceLabel)
    {
        var source = new DeckEntry
        {
            Name = "Sol Ring",
            NormalizedName = "sol ring",
            Quantity = 1,
            Board = "mainboard",
            SetCode = "CMM",
            CollectorNumber = "396",
        };
        var target = source with { SetCode = "C21", CollectorNumber = "263" };
        var conflict = new PrintingConflict
        {
            CardName = source.Name,
            ArchidektVersion = target,
            MoxfieldVersion = source,
        };
        string html = await RenderAsync(new DeckDiffViewModel
        {
            Request = new DeckDiffRequest { Direction = direction },
            Diff = new DeckDiff([], [], [], [conflict]),
        });

        var row = Regex.Match(html,
            @"<tbody id=""deck-sync-conflicts-body"">\s*<tr>\s*<td>Sol Ring</td>\s*<td>([^<]*)</td>\s*<td>([^<]*)</td>");
        Assert.True(row.Success, "Expected a Sol Ring conflict row with two printing cells.");
        Assert.Equal(new[] { "(C21) 263", "(CMM) 396" }, new[] { row.Groups[1].Value, row.Groups[2].Value });

        Assert.Contains($"""id="deck-sync-conflict-target"><span data-sync-result="target-label">{targetLabel}</span></th>""", html);
        Assert.Contains($"""id="deck-sync-conflict-source"><span data-sync-result="source-label">{sourceLabel}</span></th>""", html);
        Assert.Contains($"""data-select-all-choice="KeepArchidekt">Select All <span data-sync-result="target-label">{targetLabel}</span></button>""", html);
        Assert.Contains($"""data-select-all-choice="UseMoxfield">Select All <span data-sync-result="source-label">{sourceLabel}</span></button>""", html);
        Assert.Contains($"""value="KeepArchidekt" checked /> {targetLabel}</label>""", html);
        Assert.Contains($"""value="UseMoxfield" /> {sourceLabel}</label>""", html);
        Assert.Contains($"""Paste this into <span data-sync-result="target-system">{targetSystem}</span> to add only the cards that are missing from the target deck.""", html);
        Assert.Contains($"""<span data-sync-result="target-system">{targetSystem}</span> printings stay in place unless you generate a manual checklist for swapping them afterward.""", html);
    }

    private static async Task<string> RenderAsync(DeckDiffViewModel model)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ObjectPoolProvider, DefaultObjectPoolProvider>();
        services.AddSingleton<DiagnosticListener>(_ => new DiagnosticListener("DeckFlow.Web.Tests"));
        services.AddSingleton<DiagnosticSource>(serviceProvider => serviceProvider.GetRequiredService<DiagnosticListener>());
        services.AddSingleton<IWebHostEnvironment>(CreateHostingEnvironment());
        services.AddSingleton<IHostEnvironment>(serviceProvider => serviceProvider.GetRequiredService<IWebHostEnvironment>());
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<DeckFlow.Web.Services.Tools.IToolRegistry, DeckFlow.Web.Services.Tools.ToolRegistry>();
        services.AddSingleton<DeckFlow.Core.Integration.IFeatureFlagCache>(new FakeFeatureFlagCache());
        services.AddControllersWithViews().AddApplicationPart(typeof(DeckSyncController).Assembly);

        using var serviceProvider = services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = serviceProvider };
        var actionContext = new ActionContext(httpContext, new RouteData(new RouteValueDictionary(new Dictionary<string, object?> { ["controller"] = "Deck" })), new ActionDescriptor());
        var viewResult = serviceProvider.GetRequiredService<IRazorViewEngine>().FindView(actionContext, "DeckSync", isMainPage: false);
        Assert.True(viewResult.Success, $"View 'DeckSync' was not found. Searched: {string.Join(", ", viewResult.SearchedLocations ?? Array.Empty<string>())}");
        var viewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = model };
        await using var writer = new StringWriter();
        var viewContext = new ViewContext(actionContext, viewResult.View!, viewData, new TempDataDictionary(httpContext, new StubTempDataProvider()), writer, new HtmlHelperOptions());
        await viewResult.View!.RenderAsync(viewContext);
        return writer.ToString();
    }

    private static IWebHostEnvironment CreateHostingEnvironment()
    {
        var contentRoot = AppContext.BaseDirectory;
        var fileProvider = new NullFileProvider();
        return new TestWebHostEnvironment
        {
            ApplicationName = typeof(DeckSyncController).Assembly.GetName().Name ?? "DeckFlow.Web",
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
