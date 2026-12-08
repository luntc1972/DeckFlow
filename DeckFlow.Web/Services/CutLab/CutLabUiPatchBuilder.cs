using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.Api;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.FeatureFlags;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Builds a server-authored Cut Lab live UI patch from authoritative session state.</summary>
public interface ICutLabUiPatchBuilder
{
    /// <summary>Projects the provided Cut Lab session state into the live UI patch contract.</summary>
    /// <param name="state">Current authoritative Cut Lab state.</param>
    /// <param name="playExperience">Resolved play-experience label for the current state.</param>
    /// <param name="commanderNames">Resolved commander names for the current state.</param>
    /// <param name="twinsEnabled">Functional-twins flag value captured for this request.</param>
    /// <param name="preResolvedCards">Optional resolved card payloads that can seed analysis.</param>
    /// <param name="poolKey">Optional precomputed pool key for the derived working list.</param>
    /// <param name="floorWarnings">Optional current-proposal floor warnings that should be preserved as-is.</param>
    /// <param name="planAffinities">Optional plan affinities already computed for the current state.</param>
    /// <param name="checkedCommanderThemesAvailable">Whether checked commander theme data was available.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The server-authored live UI patch for the provided state, including computed resolved floor rows.</returns>
    Task<CutLabUiPatchDto> BuildAsync(
        CutLabState state,
        string playExperience,
        IReadOnlyList<string> commanderNames,
        bool twinsEnabled,
        IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
        string? poolKey = null,
        IReadOnlyList<CutLabDecideFloorWarningDto>? floorWarnings = null,
        IReadOnlyDictionary<string, CutLabPlanAffinity>? planAffinities = null,
        bool checkedCommanderThemesAvailable = false,
        CancellationToken cancellationToken = default);

    /// <summary>Projects a quantity adjustment into the live UI patch contract.</summary>
    Task<CutLabUiPatchDto> BuildAdjustPatchAsync(CutLabState state, IReadOnlyList<string> commanderNames, CancellationToken cancellationToken = default);
}

/// <summary>Builds shared role warnings, labels, and EDHREC theme results for Cut Lab UI patches.</summary>
internal static class CutLabSharedHelpers
{
    internal static IReadOnlyDictionary<string, string> BuildSoftKeepRoundLabels(
        IReadOnlyList<CutLabDecision>? decisions,
        bool checkedCommanderThemesAvailable)
        => BuildSoftKeepRoundLabels(checkedCommanderThemesAvailable, CutLabWorkingList.LatestDecisionsByCard(decisions ?? []));

    internal static IReadOnlyDictionary<string, string> BuildSoftKeepRoundLabels(
        bool checkedCommanderThemesAvailable,
        IReadOnlyDictionary<string, CutLabDecision> latestDecisions)
        => latestDecisions.Values
            .Where(decision => decision.Kind is CutLabDecisionKind.Rejected or CutLabDecisionKind.Deferred)
            .ToDictionary(decision => decision.CardName,
                decision => CutLabCutRoundEngine.LabelFor(decision, checkedCommanderThemesAvailable),
                StringComparer.OrdinalIgnoreCase);

    internal static string RoleLabelFor(
        string cardName,
        IReadOnlyDictionary<string, IReadOnlyList<string>> roleAssignmentsByCardName)
        => roleAssignmentsByCardName.TryGetValue(cardName, out IReadOnlyList<string>? roles)
            ? string.Join(" · ", roles.Select(CutLabRoleAssigner.DisplayLabelFor))
            : string.Empty;

    internal static IReadOnlyList<string> BuildAddableBasics(IEnumerable<string> names)
    {
        HashSet<string> presentBasicNames = names
            .Select(name => CutLabCardNames.Normalize(name))
            .ToHashSet(CutLabCardNames.Comparer);

        return CutLabBasicLands.Names
            .Where(name => !presentBasicNames.Contains(CutLabCardNames.Normalize(name)))
            .ToArray();
    }

    internal static IReadOnlyList<string> BuildWhatifCardOutOptions(IReadOnlyList<CutLabPoolCard> workingList)
        => workingList
            .Where(card => !card.IsLocked && !card.IsCommander)
            .Select(card => card.Name)
            .DistinctAndOrderNames()
            .ToArray();

    internal static IReadOnlyList<string> BuildWhatifCardInOptions(
        IReadOnlyList<CutLabPoolCard> pool,
        IReadOnlyList<CutLabDecision>? decisions)
    {
        IReadOnlySet<string> accepted = CutLabWorkingList.AcceptedCardNames(decisions ?? []);
        return pool
            .Where(card => accepted.Contains(card.Name))
            .Select(card => card.Name)
            .DistinctAndOrderNames()
            .ToArray();
    }

    internal static (ComboBadgeState State, string Context)? DescribeComboBadge(CutLabCardComboMembership membership)
    {
        if (membership.CompleteCombos.Count > 0)
        {
            return (ComboBadgeState.CompletePiece, CutLabCardNames.JoinCardNames(
                    membership.CompleteCombos
                        .SelectMany(combo => combo.Results)
                        .DistinctAndOrderNames()
                        .ToArray()));
        }

        if (membership.NearCombos.Count > 0)
        {
            return (ComboBadgeState.NeedsPartner, $"Combo option: add {CutLabCardNames.JoinCardNames(membership.NearCombos.Select(combo => combo.MissingCard).DistinctAndOrderNames().ToArray())}");
        }

        return null;
    }

    internal static CutLabDecideMetricDeltaDto MapMetricDelta(CutLabMetricDelta delta)
        => new()
        {
            Kind = delta.Kind,
            Label = delta.Label,
            Before = delta.Before,
            After = delta.After,
            Delta = delta.Delta,
            Unit = delta.Unit,
            Direction = delta.Direction,
            IsMeaningful = delta.IsMeaningful,
        };

    internal static IReadOnlyList<CutLabDecideFloorWarningDto> BuildFloorWarnings(
        IReadOnlyList<CutLabPoolCard> workingList,
        CutLabAnalysisContext context,
        IReadOnlyDictionary<string, int> floorByRole,
        string cardName)
    {
        if (!context.RolesByCardName.TryGetValue(cardName, out IReadOnlyList<string>? roles))
        {
            return [];
        }

        int quantity = workingList.FirstOrDefault(card => string.Equals(card.Name, cardName, StringComparison.OrdinalIgnoreCase))?.Quantity ?? 1;
        return CutLabFloorRules.Evaluate(context.RoleCounts, floorByRole, roles, cardName, quantity)
            .Select(warning => new CutLabDecideFloorWarningDto
            {
                Role = warning.Role,
                NewCount = warning.NewCount,
                Floor = warning.Floor,
                Message = warning.Message,
            })
            .ToArray();
    }

    internal static async Task<EdhrecThemeResult> FetchPlanThemeResultAsync(
        IEdhrecCommanderThemeService themeService,
        ILogger logger,
        IReadOnlyList<string> commanderNames,
        CancellationToken cancellationToken)
    {
        string? commanderName = commanderNames.Count > 0 ? commanderNames[0] : null;
        if (string.IsNullOrWhiteSpace(commanderName))
        {
            return new EdhrecThemeResult([], true);
        }

        try
        {
            return await themeService.GetCommanderThemesAsync(commanderName, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Cut Lab: plan EDHREC theme lookup failed; continuing unavailable.");
            return new EdhrecThemeResult([], true);
        }
    }
}

/// <summary>Default Cut Lab live-patch projection service.</summary>
public sealed class CutLabUiPatchBuilder : ICutLabUiPatchBuilder
{
    private readonly ICutLabAnalysisContextBuilder _analysisContextBuilder;
    private readonly ICutLabSimulationService _simulationService;
    private readonly ICutLabFloorResolver _floorResolver;
    private readonly ICutLabPlanAffinityFactory _planAffinityFactory;

    /// <summary>Creates the Cut Lab live-patch builder.</summary>
    /// <param name="analysisContextBuilder">Shared Cut Lab analysis-context builder.</param>
    /// <param name="simulationService">Shared Cut Lab simulation service.</param>
    /// <param name="floorResolver">Shared floor resolver reused across Cut Lab transports.</param>
    /// <param name="planAffinityFactory">Optional shared plan-affinity factory used to resolve the checked plan profile against the pool.</param>
    public CutLabUiPatchBuilder(
        ICutLabAnalysisContextBuilder analysisContextBuilder,
        ICutLabSimulationService simulationService,
        ICutLabFloorResolver floorResolver,
        ICutLabPlanAffinityFactory? planAffinityFactory = null)
    {
        _analysisContextBuilder = analysisContextBuilder ?? throw new ArgumentNullException(nameof(analysisContextBuilder));
        _simulationService = simulationService ?? throw new ArgumentNullException(nameof(simulationService));
        _floorResolver = floorResolver ?? throw new ArgumentNullException(nameof(floorResolver));
        _planAffinityFactory = planAffinityFactory ?? NullCutLabPlanAffinityFactory.Instance;
    }

    /// <inheritdoc />
    public async Task<CutLabUiPatchDto> BuildAsync(
        CutLabState state,
        string playExperience,
        IReadOnlyList<string> commanderNames,
        bool twinsEnabled,
        IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
        string? poolKey = null,
        IReadOnlyList<CutLabDecideFloorWarningDto>? floorWarnings = null,
        IReadOnlyDictionary<string, CutLabPlanAffinity>? planAffinities = null,
        bool checkedCommanderThemesAvailable = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(playExperience);
        ArgumentNullException.ThrowIfNull(commanderNames);

        WorkingListProjection projection = BuildWorkingListProjection(state);
        IReadOnlyList<CutLabPoolCard> workingList = projection.WorkingList;
        string resolvedPoolKey = poolKey ?? CutLabResolvedCardCache.ComputePoolKey(workingList);
        CutLabAnalysisContext context = await _analysisContextBuilder.BuildAsync(
            workingList,
            playExperience,
            commanderNames,
            preResolvedCards,
            resolvedPoolKey,
            cancellationToken).ConfigureAwait(false);
        context = CutLabRoleOverrideApplier.Apply(context, state.RoleOverrides);
        IReadOnlyList<CutLabResolvedFloor> resolvedFloors = _floorResolver.Resolve(state, context.CommanderManaValue, commanderNames);
        IReadOnlyDictionary<string, int> floorByRole = resolvedFloors
            .ToDictionary(
                floor => floor.Role,
                floor => floor.Floor,
                StringComparer.OrdinalIgnoreCase);
        Task<CutLabSimulationResult>? snapshotResultTask = null;
        if (planAffinities is null)
        {
            Task<CutLabPlanAffinityFactoryResult> planAffinitiesTask = _planAffinityFactory.BuildAsync(
                state.Intent.PlanProfile,
                context.AnalyzedCards,
                commanderNames,
                cancellationToken);
            // Why: context must warm the resolved-pool cache first; EDHREC affinity and snapshot work then are independent.
            snapshotResultTask = _simulationService.BuildSnapshotResult(
                workingList,
                playExperience,
                trialsOverride: ICutLabSimulationService.InLoopTrials,
                poolKey: resolvedPoolKey,
                goals: state.Goals,
                roleOverrides: state.RoleOverrides,
                cancellationToken: cancellationToken);
            CutLabPlanAffinityFactoryResult planAffinityResult = await planAffinitiesTask.ConfigureAwait(false);
            planAffinities = planAffinityResult.Affinities;
            checkedCommanderThemesAvailable = planAffinityResult.CheckedCommanderThemesAvailable;
        }

        (CutLabStructuralFindingsResult findings, CutLabRoundPlan roundPlan) = CutLabCutRoundEngine.BuildFindingsAndRoundPlan(
            workingList,
            context,
            floorByRole,
            state.Decisions,
            twinsEnabled,
            planAffinities: planAffinities,
            checkedCommanderThemesAvailable: checkedCommanderThemesAvailable);
        snapshotResultTask ??= _simulationService.BuildSnapshotResult(
            workingList,
            playExperience,
            trialsOverride: ICutLabSimulationService.InLoopTrials,
            poolKey: resolvedPoolKey,
            goals: state.Goals,
            roleOverrides: state.RoleOverrides,
            cancellationToken: cancellationToken);
        CutLabSimulationResult snapshotResult = await snapshotResultTask.ConfigureAwait(false);
        state = state with
        {
            Pool = CutLabSimulationResult.ApplySimulationCardData(state.Pool, snapshotResult.CastabilityByCardName),
        };

        CutLabDecideProposalDeltasDto? proposalDeltas = null;
        if (roundPlan.NextProposal is not null)
        {
            CutLabProposalDeltas deltas = await _simulationService.ComputeProposalDeltas(
                workingList,
                roundPlan.NextProposal.CardName,
                playExperience,
                trialsOverride: ICutLabSimulationService.InLoopTrials,
                poolKey: resolvedPoolKey,
                goals: state.Goals,
                roleOverrides: state.RoleOverrides,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            proposalDeltas = BuildProposalDeltas(deltas);
        }

        IReadOnlyDictionary<string, CutLabDecision> latestDecisions = CutLabWorkingList.LatestDecisionsByCard(state.Decisions);
        var (keptDecisions, deferredDecisions) = CutLabWorkingList.GroupUnlockedLatestDecisions(state.Pool, latestDecisions);

        return new CutLabUiPatchDto
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
            RoleKeysByCardName = new Dictionary<string, IReadOnlyList<string>>(context.RolesByCardName, StringComparer.OrdinalIgnoreCase),
            CurrentCount = projection.CurrentCount,
            CardsRemaining = projection.CardsRemaining,
            ActualLands = snapshotResult.ActualLands,
            TargetLands = snapshotResult.TargetLands,
            LandsSummary = CutLabViewModel.FormatLandsSummary(snapshotResult.ActualLands, snapshotResult.TargetLands, projection.CurrentCount),
            CanBuildExport = projection.CanBuildExport,
            CardTextByCardName = BuildPopupCardTextPatch(state.Pool),
            NextProposal = AddProposalGlance(BuildNextProposal(roundPlan, findings), proposalDeltas),
            ProposalDeltas = proposalDeltas,
            ResolvedFloors = CutLabResolvedFloorDto.Create(resolvedFloors, context.RoleCounts, playExperience,
                CutLabResolvedFloorDto.CountLockedRoles(state.Pool, context.RolesByCardName)),
            FloorWarnings = floorWarnings ?? BuildFloorWarningsForNextProposal(workingList, context, floorByRole, roundPlan),
            CutsMade = BuildCutsMade(state.Decisions, roundPlan.CheckedCommanderThemesAvailable),
            Kept = ProjectDecisionRows(keptDecisions, roundPlan.CheckedCommanderThemesAvailable),
            Deferred = ProjectDecisionRows(deferredDecisions, roundPlan.CheckedCommanderThemesAvailable),
            SoftKeepRoundLabels = CutLabSharedHelpers.BuildSoftKeepRoundLabels(roundPlan.CheckedCommanderThemesAvailable, latestDecisions),
            StructuralFindings = BuildStructuralFindings(findings),
            LockedOvershootAdvisory = BuildLockedOvershootAdvisory(roundPlan.LockedOvershootAdvisory),
            ComboBadgeByCardName = BuildComboBadgeByCardName(state.Pool, context.Classification.CardComboMembership),
            ComboDataAvailable = findings.ComboDataAvailable,
            CategoryDataAvailable = findings.CategoryDataAvailable,
            WhatifCardOutOptions = projection.WhatifCardOutOptions,
            WhatifCardInOptions = projection.WhatifCardInOptions,
            QuantityTuners = BuildQuantityTuners(projection.WorkingList, projection.OriginalPoolNames, context.RolesByCardName),
            AddableBasics = projection.AddableBasics,
        };
    }

    /// <summary>Builds a light UI patch for quantity nudges without re-running analysis or simulation.</summary>
    /// <param name="state">Current authoritative Cut Lab state.</param>
    /// <param name="commanderNames">Resolved commander names for the current state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The server-authored live UI patch for the provided adjustment.</returns>
    public async Task<CutLabUiPatchDto> BuildAdjustPatchAsync(
        CutLabState state,
        IReadOnlyList<string> commanderNames,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(commanderNames);

        WorkingListProjection projection = BuildWorkingListProjection(state);
        string landsSummary;
        try
        {
            (int actualLands, double targetLands) = await _simulationService.GetLandCountsAsync(
                projection.WorkingList, state.Intent.PlayExperience, cancellationToken).ConfigureAwait(false);
            landsSummary = CutLabViewModel.FormatLandsSummary(actualLands, targetLands, projection.CurrentCount);
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or Polly.Timeout.TimeoutRejectedException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // The adjustment is valid even when the optional estimate cannot be refreshed.
            landsSummary = "Lands summary unavailable.";
        }
        IReadOnlyDictionary<string, IReadOnlyList<string>> roleAssignmentsByCardName = BuildAdjustRoleAssignments(projection.WorkingList, state.RoleOverrides);

        IReadOnlyDictionary<string, CutLabDecision> latestDecisions = CutLabWorkingList.LatestDecisionsByCard(state.Decisions);
        var (keptDecisions, deferredDecisions) = CutLabWorkingList.GroupUnlockedLatestDecisions(state.Pool, latestDecisions);

        return new CutLabUiPatchDto
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
            CurrentCount = projection.CurrentCount,
            CardsRemaining = projection.CardsRemaining,
            CanBuildExport = projection.CanBuildExport,
            LandsSummary = landsSummary,
            CardTextByCardName = BuildPopupCardTextPatch(state.Pool),
            NextProposal = AddProposalGlance(projection.CanBuildExport
                ? new CutLabDecideNextProposalDto
                {
                    IsTerminal = true,
                    IsAtTarget = true,
                }
                : null, null),
            ProposalDeltas = null,
            FloorWarnings = [],
            CutsMade = BuildCutsMade(state.Decisions, false),
            Kept = ProjectDecisionRows(keptDecisions, false),
            Deferred = ProjectDecisionRows(deferredDecisions, false),
            SoftKeepRoundLabels = CutLabSharedHelpers.BuildSoftKeepRoundLabels(false, latestDecisions),
            StructuralFindings = [],
            LockedOvershootAdvisory = null,
            ComboBadgeByCardName = new Dictionary<string, CutLabDecideComboBadgeDto>(StringComparer.Ordinal),
            ComboDataAvailable = false,
            CategoryDataAvailable = false,
            WhatifCardOutOptions = projection.WhatifCardOutOptions,
            WhatifCardInOptions = projection.WhatifCardInOptions,
            QuantityTuners = BuildQuantityTuners(projection.WorkingList, projection.OriginalPoolNames, roleAssignmentsByCardName),
            AddableBasics = projection.AddableBasics,
        };
    }

    private static IReadOnlyDictionary<string, CutLabCardTextView> BuildPopupCardTextPatch(IReadOnlyList<CutLabPoolCard> pool)
    {
        Dictionary<string, CutLabCardTextView> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (CutLabPoolCard card in pool)
        {
            if (card.LastKnownCmc is null && card.LastKnownCastPercent is null)
            {
                continue;
            }

            result[card.Name] = new CutLabCardTextView
            {
                Cmc = card.LastKnownCmc,
                CastPercent = card.LastKnownCastPercent,
            };
        }

        return result;
    }

    private static CutLabLockedOvershootAdvisoryDto? BuildLockedOvershootAdvisory(CutLabLockedOvershootAdvisory? advisory)
    {
        if (advisory is null)
        {
            return null;
        }

        IReadOnlyList<CutLabLockedOvershootGroupProjection> groups = CutLabRoleAssigner.BuildLockedOvershootGroups(advisory.Groups);

        return new CutLabLockedOvershootAdvisoryDto
        {
            CardsOverTarget = advisory.CardsOverTarget,
            HiddenCount = advisory.HiddenCount,
            Groups = groups
                .Select(group => new CutLabLockedOvershootGroupDto
                {
                    RoleLabel = group.RoleLabel,
                    CardNames = group.CardNames,
                })
                .ToArray(),
        };
    }

    private static IReadOnlyList<CutLabDecideFloorWarningDto> BuildFloorWarningsForNextProposal(
        IReadOnlyList<CutLabPoolCard> workingList,
        CutLabAnalysisContext context,
        IReadOnlyDictionary<string, int> floorByRole,
        CutLabRoundPlan roundPlan)
    {
        if (roundPlan.NextProposal is null)
        {
            return [];
        }

        return CutLabSharedHelpers.BuildFloorWarnings(workingList, context, floorByRole, roundPlan.NextProposal.CardName);
    }

    private static CutLabDecideNextProposalDto? AddProposalGlance(
        CutLabDecideNextProposalDto? proposal,
        CutLabDecideProposalDeltasDto? deltas)
        // Why: Every patch producer must supply the same glance, including terminal fallback copy.
        => proposal is null
            ? null
            : proposal with
            {
                GlanceLine = CutLabViewModel.ComposeProposalGlance(
                deltas is null
                    ? null
                    : new CutLabProposalDeltas
                    {
                        ChangedFamilyCount = deltas.ChangedFamilyCount,
                        Deltas = deltas.Deltas.Select(delta => new CutLabMetricDelta
                        {
                            Label = delta.Label,
                            Delta = delta.Delta,
                            Unit = delta.Unit,
                            IsMeaningful = delta.IsMeaningful,
                        }).ToArray(),
                    },
                CutLabMessages.NoChangeMessage),
            };

    private static CutLabDecideNextProposalDto BuildNextProposal(CutLabRoundPlan roundPlan, CutLabStructuralFindingsResult findings)
        => CutLabNextProposalBuilder.Build(roundPlan, findings);

    private static CutLabDecideProposalDeltasDto BuildProposalDeltas(CutLabProposalDeltas proposalDeltas)
        => new()
        {
            CardName = proposalDeltas.CardName,
            ChangedFamilyCount = proposalDeltas.ChangedFamilyCount,
            Deltas = proposalDeltas.Deltas
                .Select(CutLabSharedHelpers.MapMetricDelta)
                .ToArray(),
        };

    private static IReadOnlyList<CutLabDecideCutRecordDto> BuildCutsMade(IReadOnlyList<CutLabDecision> decisions, bool checkedCommanderThemesAvailable)
        => decisions
            .Where(decision => decision.Kind == CutLabDecisionKind.Accepted)
            .OrderByDescending(decision => decision.Ordinal)
            .Select(decision => new CutLabDecideCutRecordDto
            {
                CardName = decision.CardName,
                RoundKey = decision.Round,
                RoundLabel = CutLabCutRoundEngine.LabelFor(decision, checkedCommanderThemesAvailable),
                Ordinal = decision.Ordinal,
            })
            .ToArray();

    private static IReadOnlyList<CutLabDecideCutRecordDto> ProjectDecisionRows(IReadOnlyList<CutLabDecision> decisions, bool checkedCommanderThemesAvailable)
        => decisions
            .Select(decision => new CutLabDecideCutRecordDto
            {
                CardName = decision.CardName,
                RoundKey = decision.Round,
                RoundLabel = CutLabCutRoundEngine.LabelFor(decision, checkedCommanderThemesAvailable),
                Ordinal = decision.Ordinal,
            })
            .ToArray();

    private static IReadOnlyList<CutLabDecideFindingGroupDto> BuildStructuralFindings(CutLabStructuralFindingsResult findings)
        => CutLabFindingPresenter.BuildFindingGroups(CutLabFindingPresenter.BuildFindings(findings.Findings))
            .Select(group => new CutLabDecideFindingGroupDto
            {
                Kind = group.Kind,
                Heading = group.Heading,
                Items = group.Items
                    .Select(item => new CutLabDecideFindingDto
                    {
                        Kind = item.Kind,
                        Heading = item.Heading,
                        Lead = item.Lead,
                        Evidence = item.Evidence,
                        Roles = item.Roles,
                    })
                    .ToArray(),
            })
            .ToArray();

    // Why: D-24. The JavaScript consumer looks badges up by the raw rendered pool name and property
    // lookup there is case-sensitive, so the normalized membership map is re-keyed once here, onto
    // every raw pool spelling, under StringComparer.Ordinal. Several raw names — a DFC's long and
    // short forms, or two spellings differing only by case — can share one normalized identity, and
    // each of them gets its own entry.
    private static IReadOnlyDictionary<string, CutLabDecideComboBadgeDto> BuildComboBadgeByCardName(
        IReadOnlyList<CutLabPoolCard> pool,
        IReadOnlyDictionary<string, CutLabCardComboMembership> cardComboMembership)
    {
        Dictionary<string, CutLabDecideComboBadgeDto> comboBadgeByCardName = new(StringComparer.Ordinal);

        foreach (CutLabPoolCard card in pool)
        {
            if (comboBadgeByCardName.ContainsKey(card.Name)
                || !cardComboMembership.TryGetValue(CutLabCardNames.Normalize(card.Name), out CutLabCardComboMembership? membership))
            {
                continue;
            }

            CutLabDecideComboBadgeDto? badge = BuildComboBadge(membership);
            if (badge is not null)
            {
                comboBadgeByCardName[card.Name] = badge;
            }
        }

        return comboBadgeByCardName;
    }

    private static CutLabDecideComboBadgeDto? BuildComboBadge(CutLabCardComboMembership membership)
        => CutLabSharedHelpers.DescribeComboBadge(membership) is { } badge
            ? new CutLabDecideComboBadgeDto { BadgeState = badge.State, Context = badge.Context }
            : null;

    private static WorkingListProjection BuildWorkingListProjection(CutLabState state)
    {
        IReadOnlyList<CutLabPoolCard> workingList = CutLabWorkingList.Derive(state.Pool, state.Decisions, state.QuantityAdjustments);
        IReadOnlySet<string> originalPoolNames = state.Pool
            .Select(card => CutLabCardNames.Normalize(card.Name))
            .ToHashSet(CutLabCardNames.Comparer);
        IReadOnlyList<string> whatifCardOutOptions = CutLabSharedHelpers.BuildWhatifCardOutOptions(workingList);
        IReadOnlyList<string> whatifCardInOptions = CutLabSharedHelpers.BuildWhatifCardInOptions(state.Pool, state.Decisions);
        int currentCount = workingList.Sum(card => card.Quantity);
        IReadOnlyList<string> addableBasics = CutLabSharedHelpers.BuildAddableBasics(workingList.Select(card => card.Name));

        return new WorkingListProjection(
            workingList,
            originalPoolNames,
            currentCount,
            Math.Max(currentCount - CutLabCutRoundEngine.TargetDeckSize, 0),
            currentCount == CutLabCutRoundEngine.TargetDeckSize,
            whatifCardOutOptions,
            whatifCardInOptions,
            addableBasics);
    }

    private static IReadOnlyList<CutLabQuantityTunerRowDto> BuildQuantityTuners(
        IReadOnlyList<CutLabPoolCard> workingList,
        IReadOnlySet<string> originalPoolNames,
        IReadOnlyDictionary<string, IReadOnlyList<string>> roleAssignmentsByCardName)
    {
        return workingList
            .Select(card =>
            {
                bool isLegalMultiple = CutLabLegality.IsLegalMultiple(card.Name);
                int legalMax = CutLabLegality.LegalMax(card.Name);
                bool isLockedOrCommander = card.IsLocked || card.IsCommander;
                bool isAddedBasic = CutLabBasicLands.Contains(card.Name)
                    && !originalPoolNames.Contains(CutLabCardNames.Normalize(card.Name));

                return new CutLabQuantityTunerRowDto
                {
                    CardName = card.Name,
                    CurrentQuantity = card.Quantity,
                    LegalMax = legalMax,
                    RemoveDisabled = card.Quantity == 0 || isLockedOrCommander,
                    AddDisabled = card.Quantity >= legalMax || isLockedOrCommander,
                    IsLockedOrCommander = isLockedOrCommander,
                    IsVisible = true,
                    RoleLabel = CutLabSharedHelpers.RoleLabelFor(card.Name, roleAssignmentsByCardName),
                    IsLegalMultiple = isLegalMultiple,
                    IsAddedBasic = isAddedBasic,
                };
            })
            .ToArray();
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> BuildAdjustRoleAssignments(
        IReadOnlyList<CutLabPoolCard> workingList,
        IReadOnlyList<CutLabRoleOverride> overrides)
    {
        Dictionary<string, IReadOnlyList<string>> result = new(StringComparer.OrdinalIgnoreCase);
        var overridesByName = CutLabRoleOverrideRules.BuildLookup(overrides);
        foreach (CutLabPoolCard card in workingList)
        {
            if (CutLabBasicLands.Contains(card.Name)
                || card.TypeLine.Contains("Land", StringComparison.OrdinalIgnoreCase))
            {
                // Why: this bypass skips the analysis context, so it applies overrides itself to land rows.
                // Nonland rows stay blank for the I-8 client carry-forward (D-02).
                result[card.Name] = CutLabRoleOverrideRules.ApplyToRoles(["lands"], overridesByName.GetValueOrDefault(CutLabCardNames.Normalize(card.Name)));
                continue;
            }

            result[card.Name] = [];
        }

        return result;
    }

    /// <summary>Collects derived deck counts and card options needed to render a Cut Lab working-list patch.</summary>
    private sealed record WorkingListProjection(
        IReadOnlyList<CutLabPoolCard> WorkingList,
        IReadOnlySet<string> OriginalPoolNames,
        int CurrentCount,
        int CardsRemaining,
        bool CanBuildExport,
        IReadOnlyList<string> WhatifCardOutOptions,
        IReadOnlyList<string> WhatifCardInOptions,
        IReadOnlyList<string> AddableBasics);
}
