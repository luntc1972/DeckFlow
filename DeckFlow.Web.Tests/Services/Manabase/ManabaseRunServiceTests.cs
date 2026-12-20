using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Controllers;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Manabase;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class ManabaseRunServiceTests
{
    [Theory]
    [InlineData(4, false, false, 4, ManabaseBracketSource.Override, false)]
    [InlineData(4, false, false, 4, ManabaseBracketSource.Override, true)]
    [InlineData(1, false, false, null, null, false)]
    [InlineData(1, false, false, null, null, true)]
    [InlineData(null, false, false, null, null, false)]
    [InlineData(null, false, false, null, null, true)]
    [InlineData(null, true, false, 2, ManabaseBracketSource.Auto, false)]
    [InlineData(null, true, false, 2, ManabaseBracketSource.Auto, true)]
    [InlineData(null, true, true, null, null, false)]
    [InlineData(null, true, true, null, null, true)]
    public async Task Manabase_BracketResolution_PreservesOptions(
        int? bracket, bool baseline, bool throws, int? expected, ManabaseBracketSource? source, bool direct)
    {
        var analysis = new CapturingAnalysis();
        var classifier = new FakeBracketClassificationService
        {
            Result = FakeBracketClassificationService.CreateResult(1),
            Exception = throws ? new InvalidOperationException("classification failed") : null,
        };
        var flags = new FakeFeatureFlagCache(new Dictionary<string, bool>
        {
            [ManabaseAnalysisFlagKeys.BaselineFlagKey] = baseline,
        });
        var controller = new ManabaseController(analysis, new StubCardSearchService(),
            ManabaseRunComposition.Create(analysis, flags, classifier, NullLogger<ManabaseRunService>.Instance), NullLogger<ManabaseController>.Instance, new PacketSessionCache())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var request = new ManabaseRequest
        {
            DeckUrl = "1 Island",
            DeckName = "Example",
            Bracket = bracket,
            Mode = ManabaseMode.Focused,
            CommanderImportance = (CommanderImportance)999,
            CompanionName = "Companion",
            SelectedCommander = "Commander",
            CostOverridesText = "Counterspell: U\nbroken",
        };

        IReadOnlyList<string> notApplied;
        if (direct)
        {
            var service = ManabaseRunComposition.Create(analysis, flags, classifier, NullLogger<ManabaseRunService>.Instance);
            var run = await service.RunAsync(request, null);
            notApplied = run.NotAppliedOverrides;
            Assert.Equal(expected, run.RequestedBracket);
            Assert.Equal(source, run.RequestedBracketSource);
            Assert.Equal(baseline, run.BaselineEnabled);
        }
        else
        {
            var view = Assert.IsType<ViewResult>(await controller.Manabase(request));
            notApplied = Assert.IsType<ManabaseViewModel>(view.Model).NotAppliedOverrides;
        }
        Assert.Equal(expected, analysis.Options!.Bracket);
        Assert.Equal(source, analysis.Options.BracketSource);
        Assert.Equal(ManabaseMode.Casual, request.Mode);
        Assert.Equal(CommanderImportance.Standard, request.CommanderImportance);
        Assert.Equal("1 Island", analysis.DeckSource);
        Assert.Equal("Example", analysis.DeckName);
        Assert.Equal("Companion", analysis.Options.CompanionDesignator);
        Assert.Equal("Commander", analysis.Options.SelectedCommander);
        Assert.Equal("{U}", analysis.Options.CostOverrides!["Counterspell"]);
        Assert.Equal(new[] { "broken", "Unknown spell" }, notApplied);
        Assert.Equal(bracket is null or 1 && baseline ? 1 : 0, classifier.CallCount);
    }

    [Theory]
    [InlineData(4, false, false, 4, ManabaseBracketSource.Override)]
    [InlineData(null, true, false, 2, ManabaseBracketSource.Auto)]
    [InlineData(null, true, true, null, null)]
    [InlineData(null, false, false, null, null)]
    public async Task RunLoadedDeckAsync_BracketResolution_ReachesTypedAnalysis(
        int? bracket, bool baseline, bool throws, int? expected, ManabaseBracketSource? source)
    {
        var analysis = new CapturingAnalysis();
        var classifier = new FakeBracketClassificationService
        {
            Result = FakeBracketClassificationService.CreateResult(1),
            Exception = throws ? new InvalidOperationException("classification failed") : null,
        };
        var flags = new FakeFeatureFlagCache(new Dictionary<string, bool>
        {
            [ManabaseAnalysisFlagKeys.BaselineFlagKey] = baseline,
        });
        var service = ManabaseRunComposition.Create(analysis, flags, classifier, NullLogger<ManabaseRunService>.Instance);
        var request = new ManabaseRequest
        {
            DeckUrl = "1 Island",
            DeckName = "Example",
            Bracket = bracket,
            Mode = ManabaseMode.Focused,
            CommanderImportance = (CommanderImportance)999,
            CompanionName = "Companion",
            SelectedCommander = "Commander",
            CostOverridesText = "Counterspell: U\nbroken",
        };
        var loaded = new DeckSourceLoadResult([], FallbackNotice: null);
        using var cts = new CancellationTokenSource();

        var run = await service.RunLoadedDeckAsync(request, loaded, new ManabaseStageTracker(), cts.Token);

        Assert.Equal(1, analysis.LoadedCalls);
        Assert.Equal(0, analysis.SourceCalls);
        Assert.Same(loaded, analysis.LoadedDeck);
        Assert.True(analysis.LoadedUsedTracker);
        Assert.Equal(cts.Token, analysis.LoadedToken);
        Assert.Equal(expected, analysis.Options!.Bracket);
        Assert.Equal(source, analysis.Options.BracketSource);
        Assert.Equal(expected, run.RequestedBracket);
        Assert.Equal(source, run.RequestedBracketSource);
        Assert.Equal(ManabaseMode.Casual, analysis.Options.Mode);
        Assert.Equal(CommanderImportance.Standard, analysis.Options.CommanderImportance);
        Assert.Equal("Example", analysis.DeckName);
        Assert.Equal("Companion", analysis.Options.CompanionDesignator);
        Assert.Equal("Commander", analysis.Options.SelectedCommander);
        Assert.Equal("{U}", analysis.Options.CostOverrides!["Counterspell"]);
        Assert.Equal(new[] { "broken", "Unknown spell" }, run.NotAppliedOverrides);
        Assert.Equal(bracket is null && baseline ? 1 : 0, classifier.LoadedCallCount);
        // Why: a loaded run classifies the identical payload analysis receives; it never falls back to the source.
        Assert.Equal(0, classifier.CallCount);
        if (classifier.LoadedCallCount == 1)
        {
            Assert.Same(loaded, classifier.LastLoadedDeck);
            Assert.Equal("Example", classifier.LastLoadedDeckName);
        }
    }

    [Fact]
    public async Task RunAsync_SourceDeck_DoesNotUseLoadedDeckRoute()
    {
        var analysis = new CapturingAnalysis();
        var service = ManabaseRunComposition.Create(analysis, new FakeFeatureFlagCache(),
            new FakeBracketClassificationService(), NullLogger<ManabaseRunService>.Instance);

        await service.RunAsync(new ManabaseRequest { DeckUrl = "1 Island", Bracket = 4 }, null);

        Assert.Equal(1, analysis.SourceCalls);
        Assert.Equal(0, analysis.LoadedCalls);
        Assert.Equal("1 Island", analysis.DeckSource);
    }

    [Fact]
    public async Task RunAsync_SourceDeckAutoBracket_ClassifiesTheSourceNotATypedPayload()
    {
        var classifier = new FakeBracketClassificationService { Result = FakeBracketClassificationService.CreateResult(4) };
        var flags = new FakeFeatureFlagCache(new Dictionary<string, bool>
        {
            [ManabaseAnalysisFlagKeys.BaselineFlagKey] = true,
        });
        var service = ManabaseRunComposition.Create(new CapturingAnalysis(), flags, classifier, NullLogger<ManabaseRunService>.Instance);

        var run = await service.RunAsync(new ManabaseRequest { DeckUrl = "1 Island", DeckName = "Example" }, null);

        Assert.Equal(1, classifier.CallCount);
        Assert.Equal("1 Island", classifier.LastDeckSource);
        Assert.Equal("Example", classifier.LastDeckName);
        Assert.Equal(0, classifier.LoadedCallCount);
        Assert.Equal(4, run.RequestedBracket);
        Assert.Equal(ManabaseBracketSource.Auto, run.RequestedBracketSource);
    }

    [Fact]
    public async Task RunLoadedDeckAsync_ClassificationCanceled_PropagatesCancellation()
    {
        var classifier = new FakeBracketClassificationService { Exception = new OperationCanceledException() };
        var flags = new FakeFeatureFlagCache(new Dictionary<string, bool>
        {
            [ManabaseAnalysisFlagKeys.BaselineFlagKey] = true,
        });
        var analysis = new CapturingAnalysis();
        var service = ManabaseRunComposition.Create(analysis, flags, classifier, NullLogger<ManabaseRunService>.Instance);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.RunLoadedDeckAsync(new ManabaseRequest(), new DeckSourceLoadResult([], FallbackNotice: null), null));
        Assert.Equal(0, analysis.LoadedCalls);
        Assert.Equal(1, classifier.LoadedCallCount);
    }

    [Theory]
    [InlineData(999)]
    [InlineData((int)ManabaseMode.Focused)]
    public async Task Manabase_InvalidOrDisabledMode_NormalizesRequest(int mode)
    {
        var analysis = new CapturingAnalysis();
        var controller = new ManabaseController(analysis, new StubCardSearchService(), ManabaseRunComposition.Create(analysis, new FakeFeatureFlagCache(), new FakeBracketClassificationService(), NullLogger<ManabaseRunService>.Instance),
            NullLogger<ManabaseController>.Instance, new PacketSessionCache())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var request = new ManabaseRequest { DeckUrl = "1 Island", Mode = (ManabaseMode)mode };
        await controller.Manabase(request);
        Assert.Equal(ManabaseMode.Casual, request.Mode);
        Assert.Equal(request.Mode, analysis.Options!.Mode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_WithOrWithoutStageTracker_UsesTrackedOverload(bool tracked)
    {
        var analysis = new CapturingAnalysis();
        var service = ManabaseRunComposition.Create(analysis, new FakeFeatureFlagCache(),
            new FakeBracketClassificationService(), NullLogger<ManabaseRunService>.Instance);
        var result = await service.RunAsync(new ManabaseRequest
        {
            Bracket = 4,
            Mode = ManabaseMode.Focused,
            CostOverridesText = "Counterspell: U\nbroken",
        }, tracked ? new ManabaseStageTracker() : null);
        Assert.True(analysis.UsedTracker);
        Assert.Equal(4, result.RequestedBracket);
        Assert.Equal(ManabaseBracketSource.Override, result.RequestedBracketSource);
        Assert.False(result.BaselineEnabled);
        Assert.False(result.FocusedTierEnabled);
        Assert.Equal(ManabaseMode.Casual, result.EffectiveMode);
        Assert.Equal(new[] { "broken", "Unknown spell" }, result.NotAppliedOverrides);
    }

    [Fact]
    public async Task RunAsync_ExplicitBracketBaselineOff_ReportsOverride()
    {
        var service = ManabaseRunComposition.Create(new CapturingAnalysis(), new FakeFeatureFlagCache(),
            new FakeBracketClassificationService(), NullLogger<ManabaseRunService>.Instance);
        var result = await service.RunAsync(new ManabaseRequest { Bracket = 4 }, null);
        Assert.Equal(4, result.RequestedBracket);
        Assert.Equal(ManabaseBracketSource.Override, result.RequestedBracketSource);
    }

    [Fact]
    public async Task RunAsync_ClassificationCanceled_PropagatesCancellation()
    {
        var classifier = new FakeBracketClassificationService { Exception = new OperationCanceledException() };
        var flags = new FakeFeatureFlagCache(new Dictionary<string, bool>
        {
            [ManabaseAnalysisFlagKeys.BaselineFlagKey] = true,
        });
        var service = ManabaseRunComposition.Create(new CapturingAnalysis(), flags, classifier,
            NullLogger<ManabaseRunService>.Instance);
        await Assert.ThrowsAsync<OperationCanceledException>(() => service.RunAsync(new ManabaseRequest(), null));
    }

    [Fact]
    public async Task RunAsync_FocusedEnabled_PreservesModeAndFlags()
    {
        var flags = new FakeFeatureFlagCache(new Dictionary<string, bool>
        {
            [ManabaseAnalysisFlagKeys.FocusedTierFlagKey] = true,
            [ManabaseAnalysisFlagKeys.BaselineFlagKey] = true,
        });
        var request = new ManabaseRequest { Mode = ManabaseMode.Focused, Bracket = 5 };
        var service = ManabaseRunComposition.Create(new CapturingAnalysis(), flags,
            new FakeBracketClassificationService(), NullLogger<ManabaseRunService>.Instance);
        var result = await service.RunAsync(request, null);
        Assert.Equal(ManabaseMode.Focused, request.Mode);
        Assert.True(result.FocusedTierEnabled);
        Assert.Equal(ManabaseMode.Focused, result.EffectiveMode);
        Assert.True(result.BaselineEnabled);
    }

    [Fact]
    public async Task Manabase_RunFlagsDifferFromInitialFlags_UsesRunFlagsAndPolicy()
    {
        var analysis = new CapturingAnalysis();
        var runFlags = new FakeFeatureFlagCache(new Dictionary<string, bool>
        {
            [ManabaseAnalysisFlagKeys.FocusedTierFlagKey] = true,
            [ManabaseAnalysisFlagKeys.BaselineFlagKey] = true,
        });
        var controller = new ManabaseController(analysis, new StubCardSearchService(), ManabaseRunComposition.Create(analysis, runFlags,
                new FakeBracketClassificationService(), NullLogger<ManabaseRunService>.Instance),
            NullLogger<ManabaseController>.Instance, new PacketSessionCache())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var request = new ManabaseRequest { DeckUrl = "1 Island", Mode = ManabaseMode.Focused };

        var view = Assert.IsType<ViewResult>(await controller.Manabase(request));
        var model = Assert.IsType<ManabaseViewModel>(view.Model);

        Assert.Equal(ManabaseMode.Focused, analysis.Options!.Mode);
        Assert.True(model.ShowFocusedTier);
        Assert.True(model.ShowCommunityBaseline);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Manabase_PolicyMembers_ApplyAvailabilityAndNormalizeKnobs(bool enabled)
    {
        IManabaseRunService service = ManabaseRunComposition.Create(new CapturingAnalysis(),
            new FakeFeatureFlagCache(new Dictionary<string, bool>
            {
                [ManabaseAnalysisFlagKeys.FocusedTierFlagKey] = enabled,
                [ManabaseAnalysisFlagKeys.BaselineFlagKey] = enabled,
            }), new FakeBracketClassificationService(), NullLogger<ManabaseRunService>.Instance);
        Assert.Equal(enabled, service.IsFocusedTierEnabled());
        Assert.Equal(enabled, service.IsBaselineFlagEnabled());
        for (int bracket = 1; bracket <= 6; bracket++)
        {
            Assert.Equal(bracket is >= 2 and <= 5, service.IsValidBracket(bracket));
        }

        var request = new ManabaseRequest
        {
            Mode = ManabaseMode.Focused,
            CommanderImportance = (CommanderImportance)999,
            Bracket = 1,
        };
        service.NormalizeKnobs(request, enabled);
        Assert.Equal(enabled ? ManabaseMode.Focused : ManabaseMode.Casual, request.Mode);
        Assert.Equal(CommanderImportance.Standard, request.CommanderImportance);
        Assert.Null(request.Bracket);
        request.Mode = (ManabaseMode)999;
        request.Bracket = 5;
        service.NormalizeKnobs(request, enabled);
        Assert.Equal(ManabaseMode.Casual, request.Mode);
        Assert.Equal(5, request.Bracket);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Manabase_ErrorUsesRequestStartFlags_WhenDownloadRenderingFails(bool download)
    {
        var flags = new ChangingFlags();
        var analysis = new CapturingAnalysis();
        var context = new DefaultHttpContext();
        if (download)
        {
            // Force download rendering to fail after the run has completed.
            context.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>(
                new Microsoft.AspNetCore.Http.Features.HttpResponseFeature { Headers = null! });
        }

        var controller = new ManabaseController(analysis, new StubCardSearchService(), ManabaseRunComposition.Create(analysis, flags, new FakeBracketClassificationService(),
                NullLogger<ManabaseRunService>.Instance), NullLogger<ManabaseController>.Instance,
            new PacketSessionCache())
        {
            ControllerContext = new ControllerContext { HttpContext = context },
        };
        var request = new ManabaseRequest { DeckUrl = "1 Island" };
        var action = download ? await controller.Download(request) : await controller.Manabase(request);
        var model = Assert.IsType<ManabaseViewModel>(Assert.IsType<ViewResult>(action).Model);
        Assert.Equal(download, model.ShowFocusedTier);
        Assert.Equal(download, model.ShowCommunityBaseline);
        // Controller snapshots each flag once; the run independently reads its flags.
        Assert.Equal(4, flags.SnapshotCalls);
        if (download)
        {
            Assert.False(string.IsNullOrWhiteSpace(model.ErrorMessage));
        }
    }

    [Fact]
    public async Task Load_ErrorReadsEachFlagOnce_AndRendersManabaseView()
    {
        var flags = new ChangingFlags();
        var analysis = new CapturingAnalysis();
        var controller = new ManabaseController(analysis, new StubCardSearchService(),
            ManabaseRunComposition.Create(analysis, flags, new FakeBracketClassificationService(),
                NullLogger<ManabaseRunService>.Instance), NullLogger<ManabaseController>.Instance,
            new PacketSessionCache())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        // CapturingAnalysis.LoadAsync throws, exercising the guarded error path.
        var view = Assert.IsType<ViewResult>(await controller.Load(new ManabaseRequest { DeckUrl = "1 Island" }));
        var model = Assert.IsType<ManabaseViewModel>(view.Model);
        Assert.Equal("Manabase", view.ViewName);
        Assert.Equal("Something went wrong loading that deck. Please try again.", model.ErrorMessage);
        Assert.True(model.ShowFocusedTier);
        Assert.True(model.ShowCommunityBaseline);
        Assert.Equal(2, flags.SnapshotCalls);
    }

    private sealed class ChangingFlags : DeckFlow.Web.Services.FeatureFlags.IFeatureFlagCache
    {
        public int SnapshotCalls { get; private set; }
        public Task ReloadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public bool IsEnabled(string key) => true;
        public IReadOnlyDictionary<string, bool> Snapshot()
        {
            bool enabled = ++SnapshotCalls <= 2;
            return new Dictionary<string, bool>
            {
                [ManabaseAnalysisFlagKeys.FocusedTierFlagKey] = enabled,
                [ManabaseAnalysisFlagKeys.BaselineFlagKey] = enabled,
            };
        }
    }

    private sealed class CapturingAnalysis : IManabaseAnalysisService
    {
        public ManabaseAnalysisOptions? Options { get; private set; }
        public string? DeckSource { get; private set; }
        public string? DeckName { get; private set; }
        public bool UsedTracker { get; private set; }
        public int SourceCalls { get; private set; }
        public int LoadedCalls { get; private set; }
        public DeckSourceLoadResult? LoadedDeck { get; private set; }
        public bool LoadedUsedTracker { get; private set; }
        public CancellationToken LoadedToken { get; private set; }

        public Task<ManabaseAnalysisResult> AnalyzeAsync(string deckSource, string? deckName,
            ManabaseAnalysisOptions? options = null, CancellationToken cancellationToken = default)
        {
            SourceCalls++;
            DeckSource = deckSource;
            DeckName = deckName;
            Options = options;
            return Task.FromResult(CreateResult());
        }

        public Task<ManabaseAnalysisResult> AnalyzeLoadedDeckAsync(DeckSourceLoadResult loadedDeck, string? deckName,
            ManabaseAnalysisOptions? options = null, ManabaseStageTracker? stageTracker = null,
            CancellationToken cancellationToken = default)
        {
            LoadedCalls++;
            LoadedDeck = loadedDeck;
            DeckName = deckName;
            Options = options;
            LoadedUsedTracker = stageTracker is not null;
            LoadedToken = cancellationToken;
            return Task.FromResult(CreateResult());
        }

        private static ManabaseAnalysisResult CreateResult() => new(
            new ManabaseReport
            {
                ActualLands = 1,
                TargetLands = 37,
                ColorFindings = [],
                Castability = [],
                Summary = "ok",
            }, "summary", [], null, "prompt", [], null, null, false)
        {
            UnmatchedOverrideNames = ["Unknown spell"],
        };

        public Task<ManabaseAnalysisResult> AnalyzeAsync(string deckSource, string? deckName,
            ManabaseAnalysisOptions? options, ManabaseStageTracker stageTracker,
            CancellationToken cancellationToken = default)
        {
            UsedTracker = true;
            return AnalyzeAsync(deckSource, deckName, options, cancellationToken);
        }

        public Task<ManabaseLoadResult> LoadAsync(string deckSource, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
