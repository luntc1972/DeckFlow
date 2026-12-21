using System.Reflection;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckFlow.Core.Tests.Manabase;

/// <summary>Exercises the Core run service through its typed request, feature and bracket-classifier contracts only.</summary>
public sealed class ManabaseCoreRunServiceTests
{
    private const string Source = "https://archidekt.com/decks/1";

    [Fact]
    public async Task RunAsync_NormalizesTheSameRequestObjectBeforeTheFirstAwait()
    {
        var features = new FakeFeatures(ManabaseAnalysisFeature.Baseline);
        var request = new ManabaseRunRequest { DeckSource = Source, Mode = ManabaseMode.Focused, Bracket = 7 };
        // Why: a classifier that returns an incomplete task proves normalization is not deferred past the first real await.
        var floor = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = Create(features, new FakeClassifier(floor.Task), new FakeAnalysis());

        var pending = service.RunAsync(request, null);
        try
        {
            // Why: a Web form binds the same object the view re-renders, so normalization must not wait on the analysis.
            Assert.False(pending.IsCompleted);
            Assert.Equal(ManabaseMode.Casual, request.Mode);
            Assert.Null(request.Bracket);
            Assert.Equal([ManabaseAnalysisFeature.FocusedTier, ManabaseAnalysisFeature.Baseline], features.Reads);
        }
        finally
        {
            floor.SetResult(3);
        }

        await pending;
    }

    [Fact]
    public async Task RunAsync_AutoClassifiesFromExactSourceAndClampsFloor()
    {
        var classifier = new FakeClassifier(1);
        var analysis = new FakeAnalysis();
        var service = Create(new FakeFeatures(ManabaseAnalysisFeature.Baseline), classifier, analysis);

        var result = await service.RunAsync(new ManabaseRunRequest { DeckSource = Source, DeckName = "Deck" }, null);

        var call = Assert.Single(classifier.Calls);
        Assert.Equal(Source, call.Source);
        Assert.Equal("Deck", call.Name);
        Assert.Equal(2, result.RequestedBracket);
        Assert.Equal(ManabaseBracketSource.Auto, result.RequestedBracketSource);
        Assert.Equal(2, analysis.Options!.Bracket);
        Assert.Equal(Source, analysis.DeckSource);
    }

    [Fact]
    public async Task RunAsync_ExplicitBracketOrDisabledBaseline_NeverCallsClassifier()
    {
        var classifier = new FakeClassifier(4);

        var explicitResult = await Create(new FakeFeatures(ManabaseAnalysisFeature.Baseline), classifier, new FakeAnalysis())
            .RunAsync(new ManabaseRunRequest { DeckSource = Source, Bracket = 5 }, null);
        var disabledResult = await Create(new FakeFeatures(), classifier, new FakeAnalysis())
            .RunAsync(new ManabaseRunRequest { DeckSource = Source }, null);

        Assert.Empty(classifier.Calls);
        Assert.Equal(5, explicitResult.RequestedBracket);
        Assert.Equal(ManabaseBracketSource.Override, explicitResult.RequestedBracketSource);
        Assert.Null(disabledResult.RequestedBracket);
        Assert.Null(disabledResult.RequestedBracketSource);
    }

    [Fact]
    public async Task RunAsync_ClassifierFailure_FailsOpenButCancellationPropagates()
    {
        var failed = await Create(
                new FakeFeatures(ManabaseAnalysisFeature.Baseline), new FakeClassifier(new InvalidOperationException("boom")), new FakeAnalysis())
            .RunAsync(new ManabaseRunRequest { DeckSource = Source }, null);

        Assert.Null(failed.RequestedBracket);
        Assert.Null(failed.RequestedBracketSource);
        await Assert.ThrowsAsync<OperationCanceledException>(() => Create(
                new FakeFeatures(ManabaseAnalysisFeature.Baseline), new FakeClassifier(new OperationCanceledException()), new FakeAnalysis())
            .RunAsync(new ManabaseRunRequest { DeckSource = Source }, null));
    }

    [Fact]
    public async Task RunLoadedDeckAsync_AutoClassifiesTheSameLoadedPayloadAsAnalysis()
    {
        var classifier = new FakeClassifier(1);
        var analysis = new FakeAnalysis();
        var loaded = new DeckSourceLoadResult([], FallbackNotice: null);

        var result = await Create(new FakeFeatures(ManabaseAnalysisFeature.Baseline), classifier, analysis)
            .RunLoadedDeckAsync(new ManabaseRunRequest { DeckSource = "revision-id", DeckName = "Deck" }, loaded, null);

        var call = Assert.Single(classifier.LoadedCalls);
        Assert.Same(loaded, call.Deck);
        Assert.Equal("Deck", call.Name);
        Assert.Empty(classifier.Calls);
        Assert.Same(loaded, analysis.LoadedDeck);
        Assert.Null(analysis.DeckSource);
        Assert.Equal(2, result.RequestedBracket);
        Assert.Equal(ManabaseBracketSource.Auto, result.RequestedBracketSource);
    }

    [Fact]
    public async Task RunLoadedDeckAsync_ExplicitBracketOrDisabledBaseline_NeverClassifies()
    {
        var classifier = new FakeClassifier(4);
        var loaded = new DeckSourceLoadResult([], FallbackNotice: null);

        await Create(new FakeFeatures(ManabaseAnalysisFeature.Baseline), classifier, new FakeAnalysis())
            .RunLoadedDeckAsync(new ManabaseRunRequest { DeckSource = Source, Bracket = 5 }, loaded, null);
        await Create(new FakeFeatures(), classifier, new FakeAnalysis())
            .RunLoadedDeckAsync(new ManabaseRunRequest { DeckSource = Source }, loaded, null);

        Assert.Empty(classifier.LoadedCalls);
        Assert.Empty(classifier.Calls);
    }

    [Fact]
    public async Task RunLoadedDeckAsync_ClassifierFailure_FailsOpenButCancellationPropagates()
    {
        var loaded = new DeckSourceLoadResult([], FallbackNotice: null);

        var failed = await Create(
                new FakeFeatures(ManabaseAnalysisFeature.Baseline), new FakeClassifier(new InvalidOperationException("boom")), new FakeAnalysis())
            .RunLoadedDeckAsync(new ManabaseRunRequest { DeckSource = Source }, loaded, null);

        Assert.Null(failed.RequestedBracket);
        await Assert.ThrowsAsync<OperationCanceledException>(() => Create(
                new FakeFeatures(ManabaseAnalysisFeature.Baseline), new FakeClassifier(new OperationCanceledException()), new FakeAnalysis())
            .RunLoadedDeckAsync(new ManabaseRunRequest { DeckSource = Source }, loaded, null));
    }

    [Fact]
    public void CoreAssembly_HostsTheRunnerWithoutReferencingWeb()
    {
        Assembly core = typeof(ManabaseRunService).Assembly;

        Assert.Same(typeof(IManabaseAnalysisService).Assembly, core);
        Assert.DoesNotContain(core.GetReferencedAssemblies(), name => name.Name == "DeckFlow.Web");
    }

    private static ManabaseRunService Create(IManabaseAnalysisFeatures features, IManabaseBracketClassifier classifier, IManabaseAnalysisService analysis)
        => new(analysis, features, classifier, NullLogger.Instance);

    private sealed class FakeFeatures(params ManabaseAnalysisFeature[] enabled) : IManabaseAnalysisFeatures
    {
        public List<ManabaseAnalysisFeature> Reads { get; } = [];

        public bool IsEnabled(ManabaseAnalysisFeature feature)
        {
            Reads.Add(feature);
            return enabled.Contains(feature);
        }
    }

    private sealed class FakeClassifier : IManabaseBracketClassifier
    {
        private readonly int _floor;
        private readonly Exception? _failure;
        private readonly Task<int>? _pending;

        public FakeClassifier(int floor) => _floor = floor;

        public FakeClassifier(Exception failure) => _failure = failure;

        public FakeClassifier(Task<int> pending) => _pending = pending;

        public List<(string Source, string? Name)> Calls { get; } = [];

        public List<(DeckSourceLoadResult Deck, string? Name)> LoadedCalls { get; } = [];

        public Task<int> ClassifyFloorAsync(string deckSource, string? deckName, CancellationToken cancellationToken)
        {
            Calls.Add((deckSource, deckName));
            return Result();
        }

        public Task<int> ClassifyLoadedDeckFloorAsync(DeckSourceLoadResult loadedDeck, string? deckName, CancellationToken cancellationToken)
        {
            LoadedCalls.Add((loadedDeck, deckName));
            return Result();
        }

        private Task<int> Result()
        {
            if (_pending is not null)
            {
                return _pending;
            }

            return _failure is null ? Task.FromResult(_floor) : Task.FromException<int>(_failure);
        }
    }

    private sealed class FakeAnalysis : IManabaseAnalysisService
    {
        public string? DeckSource { get; private set; }

        public DeckSourceLoadResult? LoadedDeck { get; private set; }

        public ManabaseAnalysisOptions? Options { get; private set; }

        public Task<ManabaseAnalysisResult> AnalyzeAsync(string deckSource, string? deckName, ManabaseAnalysisOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            DeckSource = deckSource;
            Options = options;
            return Task.FromResult(Result());
        }

        public Task<ManabaseAnalysisResult> AnalyzeLoadedDeckAsync(DeckSourceLoadResult loadedDeck, string? deckName,
            ManabaseAnalysisOptions? options = null, ManabaseStageTracker? stageTracker = null, CancellationToken cancellationToken = default)
        {
            LoadedDeck = loadedDeck;
            Options = options;
            return Task.FromResult(Result());
        }

        public Task<ManabaseLoadResult> LoadAsync(string deckSource, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        private static ManabaseAnalysisResult Result()
            => new(null, "summary", ["unresolved card"], "import notice", "swap packet", [], null, null, false);
    }
}
