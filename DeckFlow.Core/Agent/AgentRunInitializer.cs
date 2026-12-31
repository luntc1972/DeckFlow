using System.Collections.ObjectModel;
using DeckFlow.Core.Knowledge;

namespace DeckFlow.Core.Agent;

/// <summary>
/// Creates a user-authorized run seal. Commander legality, evidence and session accounting are separate concerns.
/// </summary>
public static class AgentRunInitializer
{
    /// <summary>Checks initialization authority, contract consistency, and any supplied role keys, then snapshots inputs.</summary>
    public static AgentRunInitResult Initialize(
        AgentRunInitRequest request,
        IAgentUserBudgetFiles budgetFiles,
        DateTimeOffset startedAt,
        Func<string?> readCommanderRulesetId,
        Func<AgentGameChangerList?>? readGameChangerList = null,
        IReadOnlySet<string>? roleCountSubjects = null)
    {
        if (request.Initiator != AgentAuthority.User)
        {
            return Reject(AgentErrorCode.UserAuthorizationRequired);
        }

        if (request.BudgetOverride is not null)
        {
            return Reject(AgentErrorCode.BudgetOverrideForbidden);
        }

        if (string.IsNullOrWhiteSpace(request.BudgetFilePath))
        {
            return Reject(AgentErrorCode.MissingUserBudgetFile);
        }

        var budgetFile = budgetFiles.Read(request.BudgetFilePath);
        if (budgetFile is null)
        {
            return Reject(AgentErrorCode.MissingUserBudgetFile);
        }

        var budget = budgetFile.Limits;
        startedAt = startedAt.ToUniversalTime();
        if (budget.Observations < 0 || budget.Proposals < 0 || budget.AcceptedRevisions < 0
            || budget.Duration <= TimeSpan.Zero || budget.Duration > DateTimeOffset.MaxValue - startedAt
            || string.IsNullOrWhiteSpace(budgetFile.ContentHash))
        {
            return Reject(AgentErrorCode.InvalidUserBudget);
        }

        if (!Enum.IsDefined(request.Mode) || string.IsNullOrWhiteSpace(request.InitialDeckHash)
            || !string.Equals(request.Format, "commander", StringComparison.OrdinalIgnoreCase)
            || request.ToolSettings?.HasValidAnalyzeLineageDepth(request.Mode) != true
            || (request.DeckName is { } deckName && !AgentDeckName.IsValid(deckName))
            || (request.ParentRun is { } parent && (!parent.HasValidSchema() || parent.RunId == Guid.Empty)))
        {
            return Reject(AgentErrorCode.InvalidRunInput);
        }

        if (HasInvalidQuantities(request.InitialDeck) || HasInvalidQuantities(request.ApprovedPool)
            || HasInvalidCandidateBoards(request)
            || request.Constraints.LockedCards.Any(entry => entry.Quantity <= 0)
            || request.Constraints.LockedCards.GroupBy(entry => (entry.CardId, entry.Zone))
                .Any(group => group.GroupBy(entry => entry.Quantity).Any(quantity => quantity.Count() > 1))
            || HasInvalidQuantities(request.Constraints.LegalQuantityExceptions)
            || request.Constraints.RequiredPackages.Any(package => HasInvalidQuantities(package.Cards))
            || request.Commanders.Count == 0
            || request.Commanders.Any(commander => commander.Slot is < 1 or > 2)
            || request.Commanders.GroupBy(commander => commander.Slot).Any(group => group.Count() > 1)
            || request.Commanders.GroupBy(commander => commander.CardId).Any(group => group.Count() > 1)
            || (request.Mode is AgentMode.Trim or AgentMode.Tune or AgentMode.Analyze
                && request.Commanders.Any(commander => !request.InitialDeck.Any(entry =>
                    entry.CardId == commander.CardId && entry.Zone == AgentZone.CommandZone))))
        {
            return Reject(AgentErrorCode.InvalidRunInput);
        }

        // Why: A construction run starts with the sealed command zone and room to add cards.
        if (request.Mode == AgentMode.Build
            && (request.InitialDeck.Sum(entry => (long)entry.Quantity) >= DeckLegality.CommanderDeckSize
                || request.InitialDeck.Count(entry => entry.Zone == AgentZone.CommandZone) != request.Commanders.Count
                || request.Commanders.Any(commander => !request.InitialDeck.Any(entry =>
                    entry.CardId == commander.CardId && entry.Zone == AgentZone.CommandZone && entry.Quantity == 1))))
        {
            return Reject(AgentErrorCode.InvalidRunInput);
        }

        if (request.Constraints.LockedCards.GroupBy(entry => (entry.CardId, entry.Zone))
            .Any(group => group.Select(entry => entry.Quantity).Distinct().Count() > 1))
        {
            return Reject(AgentErrorCode.ContradictoryConstraints);
        }

        if (request.KnowledgeSource is not (AgentProvider.Local or AgentProvider.ProductionCategories)
            || request.Providers.Any(permission => !IsSupported(permission))
            || (request.KnowledgeSource == AgentProvider.ProductionCategories
                && !request.Providers.Any(permission => permission.Provider == AgentProvider.ProductionCategories)))
        {
            return Reject(AgentErrorCode.UnsupportedProvider);
        }

        if (request.Constraints.RequiredPackages.Any(package => package.RequiresSpellbookEvidence)
            && !AgentRunAuthorization.AllowsSpellbookObservation(request.Providers))
        {
            return Reject(AgentErrorCode.UnsupportedHardCriterion);
        }

        foreach (var goal in request.Goals)
        {
            if (goal.IsHard && goal.Kind is AgentGoalKind.Bracket or AgentGoalKind.StrategicAssessment)
            {
                return Reject(AgentErrorCode.UnsupportedHardCriterion);
            }

            if (!IsSupported(goal))
            {
                return Reject(AgentErrorCode.UnsupportedGoal);
            }

            // Why: Build evaluates the finished deck on its own, so directional goals need a target bound.
            if (request.Mode == AgentMode.Build && AgentGoalKinds.IsProducerMeasured(goal.Kind)
                && goal.Direction is AgentGoalDirection.Increase or AgentGoalDirection.Decrease
                && goal.Floor is null && goal.Ceiling is null)
            {
                return Reject(AgentErrorCode.UnsupportedGoal);
            }

            // Why: Production knowledge has no identifiable snapshot, so RoleCount cannot be measured and would block apply.
            if (goal.Kind == AgentGoalKind.RoleCount && request.KnowledgeSource != AgentProvider.Local)
            {
                return Reject(AgentErrorCode.UnsupportedGoal);
            }

            if (goal.Kind == AgentGoalKind.RoleCount && roleCountSubjects is not null
                && (goal.Subject is null || !roleCountSubjects.Contains(goal.Subject)))
            {
                return Reject(AgentErrorCode.UnsupportedRoleCountSubject);
            }
        }

        if (request.CardIntents.Any(intent => intent.Authority != AgentAuthority.User))
        {
            return Reject(AgentErrorCode.UserAuthorizationRequired);
        }

        if (HasContradictions(request))
        {
            return Reject(AgentErrorCode.ContradictoryConstraints);
        }

        var poolMode = request.PoolMode ?? AgentPoolMode.OriginalOnly;
        if (!Enum.IsDefined(poolMode) || (request.Mode == AgentMode.Trim && poolMode != AgentPoolMode.OriginalOnly)
            || (request.Mode == AgentMode.Build && poolMode != AgentPoolMode.ApprovedList)
            || (poolMode == AgentPoolMode.ApprovedList && request.ApprovedPool.Count == 0)
            || (poolMode != AgentPoolMode.ApprovedList && request.ApprovedPool.Count != 0)
            || (poolMode != AgentPoolMode.AllLegal && request.ApproveAllLegal))
        {
            return Reject(AgentErrorCode.UnsupportedPool);
        }

        // Why: Seed cards in a construction draft use the same approved quantities as later additions.
        if (request.Mode == AgentMode.Build && request.InitialDeck.Any(entry => entry.Zone == AgentZone.MainDeck
            && !request.ApprovedPool.Any(approved => approved.CardId == entry.CardId
                && approved.Zone == entry.Zone && approved.Quantity >= entry.Quantity)))
        {
            return Reject(AgentErrorCode.UnsupportedPool);
        }

        if (poolMode == AgentPoolMode.AllLegal && !request.ApproveAllLegal)
        {
            return Reject(AgentErrorCode.UserAuthorizationRequired);
        }

        var limits = request.BatchLimits ?? (request.Mode switch
        {
            AgentMode.Trim => new AgentBatchLimits { Removes = 15 },
            AgentMode.Build => new AgentBatchLimits { Adds = 25 },
            AgentMode.Tune or AgentMode.Analyze => new AgentBatchLimits { Adds = 5, Removes = 5 },
            _ => throw new ArgumentOutOfRangeException(nameof(request))
        });
        if (limits.Adds < 0 || limits.Removes < 0 || (request.Mode == AgentMode.Trim && limits.Adds != 0))
        {
            return Reject(AgentErrorCode.ContradictoryConstraints);
        }

        var original = Freeze(request.InitialDeck);
        var pool = new AgentPoolSeal
        {
            Mode = poolMode,
            RemovalsOnly = request.Mode == AgentMode.Trim,
            ExplicitUserApproval = request.PoolMode.HasValue,
            OriginalEntries = original,
            Entries = poolMode switch
            {
                AgentPoolMode.OriginalOnly => original,
                AgentPoolMode.ApprovedList => Freeze(request.ApprovedPool),
                _ => Array.Empty<AgentCardQuantity>()
            }
        };

        AgentGameChangerList? gameChangerList = null;
        if (request.Constraints.GameChangerCap.HasValue)
        {
            gameChangerList = readGameChangerList?.Invoke();
            if (!AgentGameChangerCap.IsUsable(gameChangerList))
            {
                return Reject(AgentErrorCode.GameChangerCapUnknown);
            }
        }

        var commanderRulesetId = readCommanderRulesetId();
        if (string.IsNullOrWhiteSpace(commanderRulesetId))
        {
            return Reject(AgentErrorCode.GameChangerCapUnknown);
        }

        var runId = Guid.NewGuid();
        return new AgentRunInitResult
        {
            Spec = new AgentRunSpec
            {
                SchemaVersion = request.DeckName is null ? 1 : 2,
                DeckName = request.DeckName,
                RunId = runId,
                ParentRunId = request.ParentRun?.RunId,
                Mode = request.Mode,
                Format = request.Format,
                Commanders = Freeze(request.Commanders),
                InitialDeckHash = request.InitialDeckHash,
                InitialStrategy = request.InitialStrategy,
                Goals = Freeze(request.Goals),
                Constraints = Freeze(request.Constraints),
                CardIntents = Freeze(request.CardIntents.Select(intent => intent with
                {
                    Roles = Freeze(intent.Roles),
                    EvidenceIds = Freeze(intent.EvidenceIds)
                })),
                CandidateBoards = request.CandidateBoards is { } boards
                    ? Freeze(boards.Select(board => board with { CardIds = Freeze(board.CardIds) }))
                    : null,
                ToolSettings = request.ToolSettings with
                {
                    FeatureFlags = Freeze(request.ToolSettings.FeatureFlags),
                    Parameters = Freeze(request.ToolSettings.Parameters),
                    CommanderRulesetId = commanderRulesetId,
                    GameChangerCatalogSha256 = gameChangerList?.Sha256,
                    GameChangerCatalogEffectiveDate = gameChangerList is null
                        ? null
                        : AgentGameChangerCap.FormatDate(gameChangerList.EffectiveDate)
                },
                Pool = pool,
                Authorization = new AgentRunAuthorization
                {
                    RunFamilyId = runId,
                    AuthorizedBy = AgentAuthority.User,
                    InputHash = request.InitialDeckHash,
                    Mode = request.Mode,
                    Pool = pool,
                    Budget = new AgentBudgetSeal
                    {
                        Limits = budget,
                        FilePath = request.BudgetFilePath,
                        ContentHash = budgetFile.ContentHash,
                        StartedAt = startedAt,
                        Deadline = startedAt.Add(budget.Duration)
                    },
                    KnowledgeSource = request.KnowledgeSource,
                    Providers = Freeze(request.Providers.Select(permission => permission with
                    {
                        AllowedData = Freeze(permission.AllowedData),
                        ApprovedLocalPaths = Freeze(permission.ApprovedLocalPaths)
                    })),
                    BatchLimits = limits
                }
            }
        };
    }

    private static bool IsSupported(AgentProviderPermission permission) =>
        Enum.IsDefined(permission.Provider)
        && permission.AllowedData.All(data => Enum.IsDefined(data)
            && (permission.Provider != AgentProvider.Edhrec || data == AgentProviderData.CommanderName)
            && (data != AgentProviderData.CardId
                || permission.Provider is AgentProvider.Local or AgentProvider.Scryfall or AgentProvider.Spellbook))
        && (permission.Provider == AgentProvider.Local || permission.ApprovedLocalPaths.Count == 0);

    private static bool IsSupported(AgentGoal goal)
    {
        if (!Enum.IsDefined(goal.Direction) || goal.MinimumImprovement < 0 || goal.RegressionTolerance < 0)
        {
            return false;
        }

        return goal.Kind switch
        {
            AgentGoalKind.Bracket => goal.Unit == AgentGoalUnit.Count && goal.Subject is null
                && IsBracketTier(goal.Floor) && IsBracketTier(goal.Ceiling),
            AgentGoalKind.Castability => goal.Unit == AgentGoalUnit.PercentagePoints,
            AgentGoalKind.RoleCount or AgentGoalKind.DeckCount => goal.Unit == AgentGoalUnit.Count,
            AgentGoalKind.RequiredPackage or AgentGoalKind.StrategicAssessment => goal.Unit == AgentGoalUnit.None
                && goal.Floor is null && goal.Ceiling is null && goal.MinimumImprovement is null && goal.RegressionTolerance is null,
            _ => false
        };
    }

    private static bool IsBracketTier(decimal? value) =>
        value is null || (value is >= 1 and <= 5 && value == decimal.Truncate(value.Value));

    private static bool HasInvalidCandidateBoards(AgentRunInitRequest request)
    {
        if (request.CandidateBoards is not { Count: > 0 } boards)
        {
            return false;
        }

        var canonicalIds = request.CanonicalCardIds.ToHashSet();
        var commanderIds = request.Commanders.Select(commander => commander.CardId).ToHashSet();
        var kinds = new HashSet<AgentCandidateBoardKind>();
        var remaining = AgentCostTable.MaxCandidateBoardCards;
        foreach (var board in boards)
        {
            if (board is null || !Enum.IsDefined(board.Kind) || !kinds.Add(board.Kind)
                || board.CardIds is null || board.CardIds.Count > remaining
                || board.CardIds.Distinct().Count() != board.CardIds.Count
                || board.CardIds.Any(id => !canonicalIds.Contains(id) || commanderIds.Contains(id)))
            {
                return true;
            }

            remaining -= board.CardIds.Count;
        }

        return false;
    }

    private static bool HasInvalidQuantities(IReadOnlyList<AgentCardQuantity> entries) =>
        entries.Any(entry => entry.Quantity <= 0)
        || entries.GroupBy(entry => (entry.CardId, entry.Zone)).Any(group => group.Count() > 1);

    private static bool HasContradictions(AgentRunInitRequest request)
    {
        var constraints = request.Constraints;
        var prohibited = constraints.ProhibitedCards.ToHashSet();
        if (constraints.GameChangerCap < 0
            || constraints.LockedCards.Any(card => prohibited.Contains(card.CardId))
            || constraints.RequiredPackages.Any(package => package.Cards.Any(card => prohibited.Contains(card.CardId)))
            || constraints.LockedCards.Concat(constraints.RequiredPackages.SelectMany(package => package.Cards))
                .GroupBy(entry => (entry.CardId, entry.Zone))
                .Any(group => group.Select(entry => entry.Quantity).Distinct().Count() > 1)
            || request.CardIntents.Any(intent => intent.Authority == AgentAuthority.User && intent.Required
                && prohibited.Contains(intent.CardId) && !constraints.RemovableRequiredIntentCards.Contains(intent.CardId))
            || request.Goals.Any(goal => goal.Floor > goal.Ceiling))
        {
            return true;
        }

        return request.Goals.Where(goal => goal.IsHard)
            .GroupBy(goal => (goal.Kind, goal.Subject, goal.Unit))
            .Any(group => group.Max(goal => goal.Floor) > group.Min(goal => goal.Ceiling));
    }

    private static AgentConstraints Freeze(AgentConstraints constraints) => constraints with
    {
        LockedCards = Freeze(constraints.LockedCards),
        ProhibitedCards = Freeze(constraints.ProhibitedCards),
        RequiredPackages = Freeze(constraints.RequiredPackages.Select(package => package with
        {
            Cards = Freeze(package.Cards),
            RequiredConditions = Freeze(package.RequiredConditions)
        })),
        LegalQuantityExceptions = Freeze(constraints.LegalQuantityExceptions),
        RemovableRequiredIntentCards = Freeze(constraints.RemovableRequiredIntentCards)
    };

    private static IReadOnlyList<T> Freeze<T>(IEnumerable<T> items) => Array.AsReadOnly(items.ToArray());

    private static IReadOnlyDictionary<string, T> Freeze<T>(IReadOnlyDictionary<string, T> items) =>
        new ReadOnlyDictionary<string, T>(new Dictionary<string, T>(items, StringComparer.Ordinal));

    private static AgentRunInitResult Reject(AgentErrorCode error) => new() { Error = error };
}
