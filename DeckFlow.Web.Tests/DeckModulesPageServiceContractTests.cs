using DeckFlow.Core.Commander;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Modular;
using DeckFlow.Web.Models.DeckModules;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Modular;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class DeckModulesPageServiceContractTests
{
    [Fact]
    public void IDeckModulesPageService_EveryMethod_IsAbstract()
    {
        Assert.All(typeof(IDeckModulesPageService).GetMethods(), method =>
            Assert.True(method.IsAbstract, $"{method.Name} must not have a default interface implementation."));
    }

    [Fact]
    public void IDeckModulesPageService_EveryImplementer_DeclaresCompileAsync()
    {
        var interfaceType = typeof(IDeckModulesPageService);
        var testAssembly = typeof(DeckModulesPageServiceContractTests).Assembly;
        var implementers = typeof(DeckModulesPageService).Assembly.GetTypes()
            .Concat(testAssembly.GetTypes())
            .Where(type => interfaceType.IsAssignableFrom(type) && type.IsClass && !type.IsAbstract)
            .ToArray();

        Assert.Contains(typeof(DeckModulesPageService), implementers);
        Assert.Contains(implementers, type => type.Assembly == testAssembly);

        Assert.All(implementers, type =>
        {
            var map = type.GetInterfaceMap(interfaceType);
            var index = Array.FindIndex(map.InterfaceMethods, method => method.Name == nameof(IDeckModulesPageService.CompileAsync));
            Assert.True(index >= 0, $"{type.FullName} must map CompileAsync.");
            Assert.True(map.TargetMethods[index].DeclaringType == type, $"{type.FullName} must declare its own CompileAsync.");
        });
    }

    [Fact]
    public async Task ConfigurationAnalysisService_Analyze_UsesSynchronousCompileOnly()
    {
        var commander = new DeckEntry { Name = "Commander", NormalizedName = "commander", Quantity = 1, Board = "commander" };
        var card = new DeckEntry { Name = "Ordinary Card", NormalizedName = "ordinary card", Quantity = 1, Board = "mainboard" };
        var compilation = new DeckModulesCompilationViewModel
        {
            IsStructurallyValid = true,
            IsVerifiedLegal = false,
            Diagnostics = [],
            SelectedStrategyId = "strategy",
            SelectedStrategyName = "Strategy",
            SelectedManaSupportModuleName = "",
            CommandZoneEntries = [commander],
            MainboardEntries = [card],
            Entries = [commander, card],
            TotalCardCount = 2,
            SwapPlan = new ModularDeckSwapPlan { ToAdd = [], ToRemove = [], ToReset = [] },
        };
        var pageService = new CountingDeckModulesPageService(compilation);
        var service = new ConfigurationAnalysisService(pageService, new StubManabaseAnalysisService(), NullLogger<ConfigurationAnalysisService>.Instance, new EmbeddedCommanderRulesetProvider());
        var request = new ConfigurationAnalysisRequest
        {
            Configuration = new DeckModulesCompilationRequest
            {
                BaselineToken = "token",
                CommandZone = [],
                BaselineMainboardEntries = [],
                CoreEntries = [],
                SelectedAlternativeId = "strategy",
                Alternatives = [new DeckModulesAlternativeInput { Id = "strategy", Name = "Strategy", Profile = DeckModulesProfile.Casual, PlayPlan = "Plan", MainboardEntries = [card] }],
            },
        };

        var result = await service.AnalyzeAsync(request);

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Equal(1, pageService.CompileCallCount);
        Assert.Equal(0, pageService.CompileAsyncCallCount);
    }

    private sealed class CountingDeckModulesPageService(DeckModulesCompilationViewModel compilation) : IDeckModulesPageService
    {
        public int CompileCallCount { get; private set; }

        public int CompileAsyncCallCount { get; private set; }

        public DeckModulesServiceResult<DeckModulesCompilationViewModel> Compile(DeckModulesCompilationRequest request)
        {
            CompileCallCount++;
            return DeckModulesServiceResult<DeckModulesCompilationViewModel>.Success(compilation);
        }

        // Why: Analysis is not a legality verdict; reaching the lookup path is a test failure.
        public Task<DeckModulesServiceResult<DeckModulesCompilationViewModel>> CompileAsync(
            DeckModulesCompilationRequest request,
            CancellationToken cancellationToken = default)
        {
            CompileAsyncCallCount++;
            throw new InvalidOperationException("Analysis must not use legality lookup");
        }

        public Task<DeckModulesServiceResult<DeckModulesViewModel>> ImportAsync(DeckModulesImportRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubManabaseAnalysisService : IManabaseAnalysisService
    {
        public Task<ManabaseAnalysisResult> AnalyzeLoadedDeckAsync(DeckSourceLoadResult loadedDeck, string? deckName,
            ManabaseAnalysisOptions? options = null, ManabaseStageTracker? stageTracker = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ManabaseAnalysisResult> AnalyzeAsync(string deckSource, string? deckName, ManabaseAnalysisOptions? options = null, CancellationToken cancellationToken = default)
        {
            var report = new ManabaseReport { ActualLands = 36, TargetLands = 36, ColorFindings = [], Summary = "" };
            return Task.FromResult(new ManabaseAnalysisResult(report, "", [], null, "", [], null, null, false) { AnalyzedSpells = [] });
        }

        public Task<ManabaseLoadResult> LoadAsync(string deckSource, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
