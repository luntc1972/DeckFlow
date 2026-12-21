using DeckFlow.Core.Commander;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Composes the typed analyzer with the current Web or CLI scope's providers.</summary>
internal static class CutLabAnalysisComposition
{
    internal static ICutLabSimulationService FallbackSimulationService => NoOpCutLabSimulationService.Instance;

    internal static CutLabAnalysisService Create(IServiceProvider services) => Create(
        services.GetRequiredService<IScryfallCardResolver>(),
        services.GetRequiredService<ICommanderBanListService>(),
        services.GetService<IManabaseBaselineProvider>(),
        services.GetService<ICedhLandBaselineProvider>(),
        services.GetService<IRoleFloorBaselineProvider>(),
        services.GetService<ICutLabAnalysisContextBuilder>(),
        services.GetService<ICutLabSimulationService>(),
        services.GetService<ILogger<CutLabPageService>>(),
        services.GetService<IFeatureFlagCache>(),
        services.GetService<ICutLabFloorResolver>(),
        services.GetService<ICutLabPlanAffinityFactory>(),
        services.GetService<IEdhrecCommanderThemeService>(),
        services.GetService<ICutLabSimMode>(),
        services.GetService<ICutLabSimRolesProvider>(),
        services.GetService<ICutLabAnalysisDiagnostics>());

    internal static CutLabAnalysisService Create(
        IScryfallCardResolver cardResolver,
        ICommanderBanListService banListService,
        IManabaseBaselineProvider? manabaseBaseline = null,
        ICedhLandBaselineProvider? cedhBaseline = null,
        IRoleFloorBaselineProvider? roleFloorBaseline = null,
        ICutLabAnalysisContextBuilder? analysisContextBuilder = null,
        ICutLabSimulationService? simulationService = null,
        ILogger<CutLabPageService>? logger = null,
        IFeatureFlagCache? featureFlags = null,
        ICutLabFloorResolver? floorResolver = null,
        ICutLabPlanAffinityFactory? planAffinityFactory = null,
        IEdhrecCommanderThemeService? themeService = null,
        ICutLabSimMode? simMode = null,
        ICutLabSimRolesProvider? simRolesProvider = null,
        ICutLabAnalysisDiagnostics? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(cardResolver);
        ArgumentNullException.ThrowIfNull(banListService);

        // Direct construction uses private resolution caches. Scoped DI supplies its shared builder.
        analysisContextBuilder ??= new CutLabAnalysisContextBuilder(
            cardResolver,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(cardResolver, new ScryfallCollectionCardCache()),
            simMode: simMode);

        return new CutLabAnalysisService(
            banListService,
            analysisContextBuilder,
            simulationService ?? FallbackSimulationService,
            new CutLabAnalysisFeatureFlags(featureFlags),
            floorResolver ?? new CutLabFloorResolver(manabaseBaseline, cedhBaseline, roleFloorBaseline, featureFlags),
            planAffinityFactory ?? NullCutLabPlanAffinityFactory.Instance,
            themeService ?? NullEdhrecCommanderThemeService.Instance,
            simRolesProvider ?? new CutLabSimRolesProvider(analysisContextBuilder),
            logger ?? NullLogger<CutLabPageService>.Instance,
            simMode,
            diagnostics ?? CutLabAnalysisDiagnostics.Instance);
    }

    /// <summary>Supplies empty simulation results when Cut Lab simulation is not configured.</summary>
    private sealed class NoOpCutLabSimulationService : ICutLabSimulationService
    {
        public static NoOpCutLabSimulationService Instance { get; } = new();

        public Task<CutLabSimulationResult> BuildSnapshotResult(
            IReadOnlyList<CutLabPoolCard> workingList,
            string? playExperience,
            int? trialsOverride = ICutLabSimulationService.InLoopTrials,
            string? poolKey = null,
            CutLabGoalSettings? goals = null,
            IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
            CutLabSimRoles? simRoles = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new CutLabSimulationResult());

        public Task<CutLabMetricSnapshot> BuildSnapshot(
            IReadOnlyList<CutLabPoolCard> workingList,
            string? playExperience,
            int? trialsOverride = ICutLabSimulationService.InLoopTrials,
            string? poolKey = null,
            CutLabGoalSettings? goals = null,
            IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
            CutLabSimRoles? simRoles = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new CutLabMetricSnapshot());

        public Task<CutLabProposalDeltas> ComputeProposalDeltas(
            IReadOnlyList<CutLabPoolCard> currentWorkingList,
            string candidateCardName,
            string? playExperience,
            int? trialsOverride = ICutLabSimulationService.InLoopTrials,
            string? poolKey = null,
            CutLabGoalSettings? goals = null,
            IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
            CutLabSimRoles? simRoles = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new CutLabProposalDeltas
            {
                CardName = candidateCardName,
            });
    }
}
