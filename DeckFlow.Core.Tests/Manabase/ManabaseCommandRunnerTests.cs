using System.Globalization;
using DeckFlow.CLI;
using DeckFlow.Core.Bracket;
using DeckFlow.Web.Services.Bracket;
using Microsoft.Extensions.Logging.Abstractions;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Manabase;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace DeckFlow.Core.Tests.Manabase;

public sealed class ManabaseCommandRunnerTests
{
    private const string Url = "https://moxfield.com/decks/example";

    [Theory]
    [InlineData(null, " https://moxfield.com/decks/example ", "focused", 4, ManabaseMode.Focused)]
    [InlineData("https://archidekt.com/decks/123", null, "casual", 2, ManabaseMode.Casual)]
    [InlineData("https://archidekt.com/decks/123", null, "focused", 3, ManabaseMode.Focused)]
    [InlineData("https://archidekt.com/decks/123", null, "cedh", 5, ManabaseMode.Cedh)]
    public void TryBuildAnalysisInput_ValidModesAndBrackets_PreservesOptions(string? archidekt, string? moxfield, string mode, int bracket, ManabaseMode expectedMode)
    {
        Assert.True(ManabaseCommandRunner.TryBuildAnalysisInput(archidekt, moxfield, mode, bracket, out var source, out var options, out var error));
        Assert.Equal((archidekt ?? moxfield)!.Trim(), source);
        Assert.Null(error);
        Assert.Equal(expectedMode, options.Mode);
        Assert.Equal(bracket, options.Bracket);
        Assert.Equal(ManabaseBracketSource.Override, options.BracketSource);
        Assert.Equal(CommanderImportance.Standard, options.CommanderImportance);
        Assert.Null(options.CostOverrides);
    }

    [Fact]
    public void TryBuildAnalysisInput_BracketOmitted_LeavesBracketForModeFallback()
    {
        Assert.True(ManabaseCommandRunner.TryBuildAnalysisInput(null, Url, "casual", null, out _, out var options, out _));
        Assert.Null(options.Bracket);
        Assert.Null(options.BracketSource);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(7)]
    public void TryBuildAnalysisInput_BracketOutOfRange_ReturnsBracketError(int bracket)
    {
        Assert.False(ManabaseCommandRunner.TryBuildAnalysisInput(null, "x", "casual", bracket, out _, out _, out var error));
        Assert.Equal("--bracket must be 2, 3, 4, or 5.", error);
    }

    [Theory]
    [InlineData(null, null, "casual", "Specify exactly one of --archidekt-url or --moxfield-url.")]
    [InlineData(Url, Url, "casual", "Specify exactly one of --archidekt-url or --moxfield-url.")]
    [InlineData(null, Url, "unknown", "--mode must be 'casual', 'focused', or 'cedh'.")]
    public void TryBuildAnalysisInput_InvalidArguments_ReturnsError(string? archidekt, string? moxfield, string mode, string expected)
    {
        Assert.False(ManabaseCommandRunner.TryBuildAnalysisInput(archidekt, moxfield, mode, null, out _, out _, out var error));
        Assert.Equal(expected, error);
    }

    [Theory]
    [InlineData(null, "https://archidekt.com/decks/123")]
    [InlineData(Url, null)]
    [InlineData(null, "1 Sol Ring")]
    [InlineData(null, "https://moxfield.com.evil.test/decks/123")]
    public void TryBuildAnalysisInput_WrongPlatformOrDecklist_ReturnsUrlError(string? archidekt, string? moxfield)
    {
        Assert.False(ManabaseCommandRunner.TryBuildAnalysisInput(archidekt, moxfield, "casual", null, out _, out _, out var error));
        Assert.Contains(archidekt is null ? "--moxfield-url" : "--archidekt-url", error);
    }

    [Fact]
    public async Task ExecuteAsync_GlobalBaseline_PrintsBaselineAndPassesArguments()
    {
        var options = new ManabaseAnalysisOptions();
        var fake = new FakeService(Result() with { CommunityBaseline = Baseline() });
        var (code, output, _) = await Execute(fake, options: options);
        Assert.Equal(0, code);
        Assert.Equal(Url, fake.Source);
        Assert.Same(options, fake.Options);
        Assert.Null(fake.Name);
        Assert.Equal(1, fake.Calls);
        Assert.Contains("Community baseline · B4 Optimized, from --bracket (72,399 decks): ~34.5 lands.", output);
        Assert.DoesNotContain("Data from EDHREC", output);
    }

    [Theory]
    [InlineData(ManabaseBaselineSource.Commander)]
    [InlineData(ManabaseBaselineSource.Blended)]
    public async Task ExecuteAsync_CommanderBaseline_PrintsCommanderAndAttribution(ManabaseBaselineSource source)
    {
        var result = Result() with { CommunityBaseline = Baseline() with { Bracket = 2, AvgLands = 37.2, DeckCount = 1500, BracketSource = ManabaseBracketSource.Fallback, ValueSource = source, CommanderDisplayName = "The Ur-Dragon" } };
        var (code, output, _) = await Execute(result);
        Assert.Equal(0, code);
        Assert.Contains("Community baseline · B2 Core, from --mode: EDHREC decks for The Ur-Dragon average ~37.2 lands (1,500 decks).", output);
        Assert.Contains("  Data from EDHREC (https://edhrec.com).", output);
    }

    [Fact]
    public async Task ExecuteAsync_MetaRangeAndImportDetails_PrintsContractLines()
    {
        var result = Result() with { InputSummary = "Example deck", ImportWarning = "Import note", Report = Report() with { TargetLandsRangeLow = 27.6, TargetLandsRangeHigh = 31.4, BaselineDeckCount = 120, BaselineLandsMean = 29.5, BaselineLandsSd = 1.9, BaselineMonth = "2026-07" } };
        var (_, output, _) = await Execute(result);
        Assert.Contains("Deck: Example deck", output);
        Assert.Contains("Note: Import note", output);
        Assert.Contains("cEDH meta range ~28–31 lands (120 cEDH tournament decks, 2026-07 sample; mean 29.5 ±1.9). Tournament data: TopDeck.gg (https://topdeck.gg/).", output);
    }

    [Fact]
    public async Task ExecuteAsync_AbsentOptionalData_OmitsOptionalLines()
    {
        var (_, output, _) = await Execute(Result());
        Assert.DoesNotContain("Community baseline", output);
        Assert.DoesNotContain("cEDH meta range", output);
        Assert.DoesNotContain("Deck:", output);
        Assert.DoesNotContain("Note:", output);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_CommanderSelectionRequired_ReturnsTwoWithChoices(bool choices)
    {
        var result = Result() with { Report = null, CommanderSelectionRequired = true, CommanderChoices = choices ? ["Tymna the Weaver", "Kraum, Ludevic's Opus"] : [] };
        var (code, output, error) = await Execute(result);
        Assert.Equal(2, code);
        Assert.DoesNotContain("=== Mana-base analysis", output);
        Assert.Equal(choices ? "No valid commander could be identified for this deck. Commander-eligible cards: Tymna the Weaver, Kraum, Ludevic's Opus." : "No valid commander could be identified for this deck, and it has no commander-eligible cards.", error.Trim());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_SwapPromptRequested_PrintsOnlyWhenRequested(bool requested)
    {
        var (_, output, _) = await Execute(Result() with { PromptSwapPrompt = "SWAP-PROMPT-SENTINEL", Unresolved = ["Missing card"] }, requested);
        Assert.Equal(requested, output.Contains("--- ChatGPT swap prompt ---"));
        Assert.Equal(requested, output.Contains("SWAP-PROMPT-SENTINEL"));
        Assert.Contains("Skipped 1 unmatched entry/entries: Missing card", output);
    }

    [Fact]
    public async Task ExecuteAsync_ServiceThrows_ReturnsOneAndWritesMessage()
    {
        var (code, _, error) = await Execute(new FakeService(Result()) { Failure = new InvalidOperationException("boom") });
        Assert.Equal(1, code);
        Assert.Equal("boom", error.Trim());
    }

    [Fact]
    public async Task CreateManabaseServices_IsolatedCache_ResolvesRealServiceAndProviders()
    {
        var services = ManabaseCommandRunner.CreateManabaseServices();
        Assert.Single(services, x => x.ServiceType == typeof(IFeatureFlagCache));
        services.RemoveAll<IFeatureFlagCache>();
        services.AddSingleton<IFeatureFlagCache>(new CliBaselineFlagOverlay(new CliBaselineFlagOverlayTests.FakeCache()));
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        Assert.IsType<ManabaseAnalysisService>(scope.ServiceProvider.GetRequiredService<IManabaseAnalysisService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IBracketClassificationService>());
        Assert.NotNull(provider.GetRequiredService<ICedhLandBaselineProvider>());
        Assert.NotNull(provider.GetRequiredService<IManabaseBaselineProvider>().TryGetBracketBaseline(4));
        Assert.DoesNotContain(services, x => x.ServiceType == typeof(IWebHostEnvironment));
    }

    [Fact]
    public async Task ExecuteAsync_FallbackBaselineAndUndatedMetaRange_UsesInvariantCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var result = Result() with
            {
                CommunityBaseline = Baseline() with { BracketSource = ManabaseBracketSource.Fallback },
                Report = Report() with { TargetLandsRangeLow = 27.6, TargetLandsRangeHigh = 31.4, BaselineDeckCount = 120, BaselineLandsMean = 29.5, BaselineLandsSd = 1.9 },
            };
            var (_, output, _) = await Execute(result);
            Assert.Contains("Community baseline · B4 Optimized, from --mode (72,399 decks): ~34.5 lands.", output);
            Assert.Contains("cEDH meta range ~28–31 lands (120 cEDH tournament decks; mean 29.5 ±1.9).", output);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task ExecuteAsync_ServiceVerdict_PrintsServiceWording()
    {
        var result = Result() with { Verdict = new ManabaseVerdict { HasIssues = true, Lines = ["Service issue"], NoIssueReason = "", Headline = "Service headline" } };
        var (_, output, _) = await Execute(result);
        Assert.Contains("Service headline", output);
        Assert.Contains("- Service issue", output);
    }

    private static ManabaseCommunityBaseline Baseline() => new() { Bracket = 4, AvgLands = 34.5, DeckCount = 72399, Source = null, BracketSource = ManabaseBracketSource.Override, ValueSource = ManabaseBaselineSource.Global };
    private static ManabaseReport Report() => new() { ActualLands = 35, TargetLands = 35, ColorFindings = [], Summary = "Summary sentinel" };
    private static ManabaseAnalysisResult Result() => new(Report(), "", [], null, "", [], null, null, false);

    private static Task<(int Code, string Output, string Error)> Execute(ManabaseAnalysisResult result, bool prompt = false) =>
        Execute(new FakeService(result), prompt);

    private static async Task<(int Code, string Output, string Error)> Execute(FakeService service, bool prompt = false, ManabaseAnalysisOptions? options = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int code = await ManabaseCommandRunner.ExecuteAsync(service, Url, options ?? new(), prompt, output, error);
        return (code, output.ToString(), error.ToString());
    }

    [Theory]
    [InlineData(4, 3, 4, ManabaseBracketSource.Override, 0)]
    [InlineData(null, 3, 3, ManabaseBracketSource.Auto, 1)]
    [InlineData(null, 1, 2, ManabaseBracketSource.Auto, 1)]
    public async Task ResolveBracketAsync_UsesOverrideOrClassifier(int? selected, int classified, int expected, ManabaseBracketSource source, int calls)
    {
        var options = new ManabaseAnalysisOptions
        {
            Bracket = selected,
            BracketSource = selected.HasValue ? ManabaseBracketSource.Override : null,
            Mode = ManabaseMode.Focused,
            CommanderImportance = CommanderImportance.Central
        };
        var classifier = new FakeBracketClassifier(classified);
        var result = await ManabaseCommandRunner.ResolveBracketAsync(options, classifier, Url, NullLogger.Instance);
        Assert.Equal(expected, result.Bracket);
        Assert.Equal(source, result.BracketSource);
        Assert.Equal(options.Mode, result.Mode);
        Assert.Equal(options.CommanderImportance, result.CommanderImportance);
        Assert.Equal(calls, classifier.Calls);
        if (calls > 0)
        {
            Assert.Equal(Url, classifier.DeckSource);
            Assert.Null(classifier.TargetBracket);
            Assert.Equal("manabase", classifier.Platform);
        }
    }

    [Fact]
    public async Task ResolveBracketAsync_FailureFallsBackButCancellationPropagates()
    {
        var options = new ManabaseAnalysisOptions();
        var classifier = new FakeBracketClassifier(3) { Failure = new InvalidOperationException() };
        var result = await ManabaseCommandRunner.ResolveBracketAsync(options, classifier, Url, NullLogger.Instance);
        Assert.Null(result.Bracket);
        Assert.Null(result.BracketSource);
        classifier.Failure = new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => ManabaseCommandRunner.ResolveBracketAsync(options, classifier, Url, NullLogger.Instance));
    }

    [Theory]
    [InlineData(ManabaseBaselineSource.Global, "Community baseline · B3 Upgraded, auto-detected (72,399 decks): ~34.5 lands.")]
    [InlineData(ManabaseBaselineSource.Commander, "Community baseline · B3 Upgraded, auto-detected: EDHREC decks for The Ur-Dragon average ~34.5 lands (72,399 decks).")]
    public async Task ExecuteAsync_AutoBaseline_PrintsSource(ManabaseBaselineSource source, string expected)
    {
        var result = Result() with
        {
            CommunityBaseline = Baseline() with { Bracket = 3, BracketSource = ManabaseBracketSource.Auto, ValueSource = source, CommanderDisplayName = source == ManabaseBaselineSource.Global ? null : "The Ur-Dragon" }
        };
        var (code, output, _) = await Execute(result);
        Assert.Equal(0, code);
        Assert.Contains(expected, output);
    }

    private const string ExpectedFocusedTierNote = "Note: the website would show Casual results for this deck because analysis.manabase.focused-tier is off; the CLI still runs --mode focused.";

    [Theory]
    [InlineData(ManabaseMode.Focused, false, true)]
    [InlineData(ManabaseMode.Focused, true, false)]
    [InlineData(ManabaseMode.Focused, null, true)]
    [InlineData(ManabaseMode.Casual, false, false)]
    [InlineData(ManabaseMode.Cedh, false, false)]
    public void FocusedTierNote_MatchesWebsiteFlag(ManabaseMode mode, bool? enabled, bool expected)
    {
        var flags = new CliBaselineFlagOverlayTests.FakeCache();
        if (enabled.HasValue)
        {
            flags.Flags[ManabaseAnalysisService.FocusedTierFlagKey] = enabled.Value;
        }

        Assert.Equal(expected ? ExpectedFocusedTierNote : null, ManabaseCommandRunner.FocusedTierNote(mode, new CliBaselineFlagOverlay(flags)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_FocusedTierNote_OnlyWritesErrorAndPreservesMode(bool enabled)
    {
        var flags = new CliBaselineFlagOverlayTests.FakeCache();
        flags.Flags[ManabaseAnalysisService.FocusedTierFlagKey] = enabled;
        var options = new ManabaseAnalysisOptions { Mode = ManabaseMode.Focused };
        var fake = new FakeService(Result());
        using var output = new StringWriter();
        using var error = new StringWriter();
        var note = ManabaseCommandRunner.FocusedTierNote(options.Mode, new CliBaselineFlagOverlay(flags));
        int code = await ManabaseCommandRunner.ExecuteAsync(fake, Url, options, false, output, error, focusedTierNote: note);
        Assert.Equal(0, code);
        Assert.Equal(enabled ? string.Empty : ExpectedFocusedTierNote + Environment.NewLine, error.ToString());
        Assert.DoesNotContain(ExpectedFocusedTierNote, output.ToString());
        Assert.Equal(ManabaseMode.Focused, fake.Options!.Mode);
    }

    private sealed class FakeBracketClassifier(int bracket) : IBracketClassificationService
    {
        public int Calls { get; private set; }
        public string? DeckSource { get; private set; }
        public int? TargetBracket { get; private set; }
        public string? Platform { get; private set; }
        public Exception? Failure { get; set; }

        public Task<BracketClassificationResult> ClassifyAsync(string deckSource, int? targetBracketNumber, string platform, string? deckName, CancellationToken cancellationToken = default)
        {
            Calls++;
            DeckSource = deckSource;
            TargetBracket = targetBracketNumber;
            Platform = platform;
            if (Failure is not null)
            {
                throw Failure;
            }
            return Task.FromResult(new BracketClassificationResult(new BracketClassification(bracket, [], [], [], null, false, ""), [], "", null, null));
        }
    }

    private sealed class FakeService(ManabaseAnalysisResult result) : IManabaseAnalysisService
    {
        public string? Source { get; private set; }
        public string? Name { get; private set; }
        public ManabaseAnalysisOptions? Options { get; private set; }
        public int Calls { get; private set; }
        public Exception? Failure { get; init; }
        public Task<ManabaseAnalysisResult> AnalyzeAsync(string deckSource, string? deckName, ManabaseAnalysisOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            Source = deckSource;
            Name = deckName;
            Options = options;
            return Failure is null ? Task.FromResult(result) : Task.FromException<ManabaseAnalysisResult>(Failure);
        }
        public Task<ManabaseLoadResult> LoadAsync(string deckSource, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
