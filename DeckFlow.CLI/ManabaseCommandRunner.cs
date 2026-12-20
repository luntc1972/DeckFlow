using System.CommandLine;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.Bracket;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Http;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace DeckFlow.CLI;

/// <summary>Runs the shared mana-base analysis pipeline for CLI callers.</summary>
internal static class ManabaseCommandRunner
{
    /// <summary>Analyzes a public deck and prints its mana-base report.</summary>
    public static async Task<int> RunAsync(string? archidektUrl, string? moxfieldUrl, string mode = "casual", bool includeSwapPrompt = false, int? bracket = null)
    {
        if (!TryBuildAnalysisInput(archidektUrl, moxfieldUrl, mode, bracket, out string source, out var options, out string? error))
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        try
        {
            await using var provider = CreateManabaseServices().BuildServiceProvider();
            await CliFeatureFlagServices.InitializeFeatureFlagsAsync(provider, CancellationToken.None);
            if (provider.GetRequiredService<FeatureFlagCache>().Snapshot().Count == 0)
            {
                Console.Error.WriteLine("Warning: the feature flag store returned no flags; every manabase flag reads OFF, so results may differ from the web app.");
            }
            await using var scope = provider.CreateAsyncScope();
            options = await ResolveBracketAsync(options, scope.ServiceProvider.GetRequiredService<IBracketClassificationService>(), source,
                // Why: the category string keeps the logger category the runner logged under before it moved to Core.
                scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(ManabaseRunComposition.LoggerCategory));
            string? focusedTierNote = FocusedTierNote(options.Mode, scope.ServiceProvider.GetRequiredService<IManabaseRunService>().IsFocusedTierEnabled());
            if (focusedTierNote is not null)
            {
                Console.Error.WriteLine(focusedTierNote);
            }
            var rulesetDate = scope.ServiceProvider.GetRequiredService<ICommanderRulesetProvider>().Ruleset.EffectiveDate;
            int code = await ExecuteAsync(scope.ServiceProvider.GetRequiredService<IManabaseAnalysisService>(), source, options, includeSwapPrompt, Console.Out, Console.Error, rulesetDate);
            ScryfallCacheStatisticsReporter.Report(provider.GetRequiredService<ScryfallCollectionCardCache>());
            return code;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    internal static Option<int?> CreateBracketOption() =>
        new("--bracket")
        {
            Description = $"Community baseline bracket: {AgentToolOptions.DescribeBracketRange(2, 5)} (omitted: auto-classified from the deck, falling back to --mode if classification fails).",
        };

    internal static bool TryBuildAnalysisInput(string? archidektUrl, string? moxfieldUrl, string? mode, int? bracket, out string deckSource, [NotNullWhen(true)] out ManabaseAnalysisOptions? options, [NotNullWhen(false)] out string? error)
    {
        deckSource = "";
        options = null;
        error = null;
        bool archidekt = !string.IsNullOrWhiteSpace(archidektUrl);
        if (archidekt == !string.IsNullOrWhiteSpace(moxfieldUrl))
        {
            error = "Specify exactly one of --archidekt-url or --moxfield-url.";
            return false;
        }
        if (!Enum.TryParse(mode?.Trim(), true, out ManabaseMode parsed) || !Enum.IsDefined(parsed))
        {
            error = "--mode must be 'casual', 'focused', or 'cedh'.";
            return false;
        }
        if (bracket is < 2 or > 5)
        {
            error = "--bracket must be 2, 3, 4, or 5.";
            return false;
        }
        deckSource = (archidekt ? archidektUrl : moxfieldUrl)!.Trim();
        if (!Uri.TryCreate(deckSource, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || !(archidekt
                ? DeckSourceHost.IsArchidekt(uri) && ArchidektApiUrl.TryGetDeckId(deckSource, out _)
                : DeckSourceHost.IsMoxfield(uri) && MoxfieldApiUrl.TryGetDeckId(deckSource, out _)))
        {
            error = $"{(archidekt ? "--archidekt-url" : "--moxfield-url")} must be a public {(archidekt ? "Archidekt" : "Moxfield")} deck URL.";
            return false;
        }

        options = new ManabaseAnalysisOptions { Mode = parsed, CommanderImportance = CommanderImportance.Standard, Bracket = bracket, BracketSource = bracket.HasValue ? ManabaseBracketSource.Override : null };
        return true;
    }

    internal static IServiceCollection CreateManabaseServices()
    {
        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddDeckFlowHttpClients();
        services.AddDeckFlowResiliencePipelines();
        services.AddCliFeatureFlags();
        services.AddDeckFlowScryfallServices();
        services.AddDeckFlowBundledDataProviders(AppContext.BaseDirectory);
        services.AddSingleton<IDeckEntryLoader>(_ => DeckCommandRunners.CreateDeckEntryLoader());
        services.AddDeckFlowPromptVariants();
        services.AddDeckFlowBracketClassification();
        services.AddDeckFlowManabaseServices();
        // Why: share the website's focused-tier flag decision without changing CLI analysis mode.
        services.AddDeckFlowManabaseRunService();
        services.RemoveAll<IFeatureFlagCache>();
        services.AddSingleton<IFeatureFlagCache>(sp => new CliBaselineFlagOverlay(sp.GetRequiredService<FeatureFlagCache>()));
        return services;
    }

    internal static async Task<ManabaseAnalysisOptions> ResolveBracketAsync(ManabaseAnalysisOptions options, IBracketClassificationService classifier, string deckSource, ILogger logger, CancellationToken cancellationToken = default)
    {
        if (options.Bracket.HasValue)
        {
            return options;
        }

        var (bracket, source) = await ManabaseRunService.AutoClassifyBracketAsync(
            new ManabaseBracketClassifier(classifier), deckSource, null, logger, cancellationToken);
        if (!bracket.HasValue)
        {
            return options;
        }

        return options with { Bracket = bracket, BracketSource = source };
    }

    internal const string WebsiteFocusedTierNote = "Note: the website would show Casual results for this deck because analysis.manabase.focused-tier is off; the CLI still runs --mode focused.";

    internal static string? FocusedTierNote(ManabaseMode mode, bool focusedTierEnabled) =>
        mode == ManabaseMode.Focused && !focusedTierEnabled
            ? WebsiteFocusedTierNote
            : null;

    internal static async Task<int> ExecuteAsync(IManabaseAnalysisService analysisService, string deckSource, ManabaseAnalysisOptions options, bool includeSwapPrompt, TextWriter output, TextWriter error, DateOnly rulesetDate, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await analysisService.AnalyzeAsync(deckSource, deckName: null, options, cancellationToken);
            if (result.CommanderSelectionRequired || result.Report is null)
            {
                error.WriteLine(result.CommanderChoices.Count > 0
                    ? $"No valid commander could be identified for this deck. Commander-eligible cards: {string.Join(", ", result.CommanderChoices)}."
                    : "No valid commander could be identified for this deck, and it has no commander-eligible cards.");
                return 2;
            }
            PrintReport(result, output, rulesetDate);
            if (includeSwapPrompt)
            {
                output.WriteLine();
                output.WriteLine("--- ChatGPT swap prompt ---");
                output.WriteLine(result.PromptSwapPrompt);
            }
            return 0;
        }
        catch (Exception exception)
        {
            error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static void PrintReport(ManabaseAnalysisResult result, TextWriter output, DateOnly rulesetDate)
    {
        ManabaseReport report = result.Report!; // ExecuteAsync has already checked for a report.
        output.WriteLine();
        output.WriteLine("=== Mana-base analysis (Karsten §6) ===");
        output.WriteLine();
        if (!string.IsNullOrWhiteSpace(result.InputSummary))
        {
            output.WriteLine($"Deck: {result.InputSummary}");
        }
        if (!string.IsNullOrWhiteSpace(result.ImportWarning))
        {
            output.WriteLine($"Note: {result.ImportWarning}");
        }
        WriteInvariant(output, $"Lands: {report.ActualLands}  vs target ~{report.TargetLands:F1}  (delta {report.LandDelta:+0.0;-0.0;0.0})");
        if (report.HasCedhMetaRange)
        {
            string month = string.IsNullOrWhiteSpace(report.BaselineMonth) ? "" : $", {report.BaselineMonth} sample";
            WriteInvariant(output, $"cEDH meta range ~{Math.Round(report.TargetLandsRangeLow!.Value):F0}–{Math.Round(report.TargetLandsRangeHigh!.Value):F0} lands ({report.BaselineDeckCount} cEDH tournament decks{month}; mean {report.BaselineLandsMean:F1} ±{report.BaselineLandsSd:F1}). Tournament data: TopDeck.gg (https://topdeck.gg/).");
        }
        if (result.CommunityBaseline is { } baseline)
        {
            string label = baseline.BracketLabel;
            string source = baseline.BracketSource switch
            {
                ManabaseBracketSource.Override => ", from --bracket",
                ManabaseBracketSource.Auto => $", {ManabaseWording.AutoDetected}",
                _ => ", from --mode"
            };
            if (baseline.CommanderDisplayName is null)
            {
                WriteInvariant(output, $"Community baseline · {label}{source} ({baseline.DeckCount:N0} decks): ~{baseline.AvgLands:F1} lands. Ruleset effective {rulesetDate:yyyy-MM-dd}.");
            }
            else
            {
                WriteInvariant(output, $"Community baseline · {label}{source}: EDHREC decks for {baseline.CommanderDisplayName} average ~{baseline.AvgLands:F1} lands ({baseline.DeckCount:N0} decks). Ruleset effective {rulesetDate:yyyy-MM-dd}.");
            }
            if (baseline.ValueSource is ManabaseBaselineSource.Commander or ManabaseBaselineSource.Blended)
            {
                output.WriteLine("  Data from EDHREC (https://edhrec.com).");
            }
        }
        WriteInvariant(output, $"Health: {(report.IsHealthy ? "OK" : "needs work")}");
        output.WriteLine();
        output.WriteLine("Color  Sources  Needed  Deficit  Driving spell");
        output.WriteLine("-----  -------  ------  -------  -------------");
        foreach (ColorSourceFinding f in report.ColorFindings)
        {
            WriteInvariant(output, $"{f.Color,-5}  {f.ActualSources,7:F1}  {f.RequiredSources,6}  {f.Deficit,7:+0.0;-0.0;0.0}  {f.DrivingSpell}");
        }

        output.WriteLine();
        output.WriteLine(report.Summary);

        if (result.Verdict is { } verdict)
        {
            output.WriteLine();
            output.WriteLine(verdict.Headline);
            if (verdict.HasIssues)
            {
                foreach (string line in verdict.Lines)
                {
                    output.WriteLine($"- {line}");
                }
            }
            else
            {
                output.WriteLine(verdict.NoIssueReason);
            }
        }

        if (result.Budget is { } budget)
        {
            output.WriteLine();
            WriteInvariant(output,
                $"Ramp/draw budget: {budget.RampCount:0.#} ramp / {budget.DrawCount:0.#} draw (target ~{budget.TargetRamp} ramp, {budget.TargetDrawMin}-{budget.TargetDrawMax} draw).");
            if (budget.IsRampLight)
            {
                WriteInvariant(output, $"  Ramp looks light — about {budget.RampShort} more ramp piece(s) suggested.");
            }
            else if (budget.IsRampHeavy)
            {
                output.WriteLine("  Ramp looks heavy for this curve.");
            }
            if (budget.IsDrawLight)
            {
                WriteInvariant(output, $"  {ManabaseWording.DrawLightLine(budget)}");
            }
            else if (budget.IsDrawHeavy)
            {
                WriteInvariant(output, $"  {ManabaseWording.DrawHeavyLine(budget)}");
            }
        }

        if (result.Unresolved.Count > 0)
        {
            output.WriteLine();
            WriteInvariant(output, $"Skipped {result.Unresolved.Count} unmatched entry/entries: {string.Join(", ", result.Unresolved)}");
        }
    }

    // Format invariantly so decimals render with a "." regardless of the writer or host culture.
    private static void WriteInvariant(TextWriter output, FormattableString line) =>
        output.WriteLine(line.ToString(CultureInfo.InvariantCulture));
}
