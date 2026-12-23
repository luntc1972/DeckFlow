using DeckFlow.Core.Models;

namespace DeckFlow.Core.Agent;

/// <summary>Projects a run snapshot into the allowlisted agent status context.</summary>
public static class AgentRunContextProjector
{
    /// <summary>Builds context from the sealed run, its current deck revision, and stored catalog names.</summary>
    /// <param name="state">Run snapshot supplying the sealed objective.</param>
    /// <param name="revision">Current deck revision of the snapshot.</param>
    /// <param name="names">Stored catalog names keyed by card identifier.</param>
    /// <returns>The sealed objective and revision-specific context.</returns>
    public static AgentRunContext Project(
        AgentRunState state, AgentDeckRevision revision, IReadOnlyDictionary<Guid, string> names)
    {
        var spec = state.RunSpec;
        var constraints = spec.Constraints;
        var authorization = spec.Authorization;
        var settings = spec.ToolSettings;

        const int contextSchemaVersion = 1;
        return new AgentRunContext(
            state.RunId, revision.RevisionId, revision.DeckHash, revision.IntentRevisionId,
            spec.Mode, spec.Format,
            spec.Commanders.Select(slot => new AgentContextCommander(
                slot.CardId, names.GetValueOrDefault(slot.CardId), slot.Slot)).ToArray(),
            OwnerText(spec.InitialStrategy),
            spec.Goals.Select(ProjectGoal).ToArray(),
            new AgentContextConstraints(
                constraints.LockedCards.Select(Quantity).ToArray(),
                constraints.ProhibitedCards.Select(Card).ToArray(),
                constraints.RequiredPackages.Select(package => new AgentContextPackage(OwnerText(package.Id),
                    package.Cards.Select(Quantity).ToArray(), package.RequiredConditions.Select(OwnerText).ToArray(),
                    package.RequiresSpellbookEvidence)).ToArray(),
                constraints.LegalQuantityExceptions.Select(Quantity).ToArray(),
                constraints.GameChangerCap,
                constraints.RemovableRequiredIntentCards.Select(Card).ToArray()),
            spec.CardIntents.Select(intent => new AgentContextCardIntent(intent.CardId,
                names.GetValueOrDefault(intent.CardId), intent.CastIntent, intent.Required, intent.Roles.Select(OwnerText).ToArray(),
                intent.IntendedZone, OwnerText(intent.IntendedUse), intent.Authority, intent.Confidence)).ToArray(),
            ProjectPool(spec, revision, names),
            spec.CandidateBoards?.Select(board => new AgentContextCandidateBoard(
                board.Kind, board.CardIds.Select(Card).ToArray())).ToArray(),
            new AgentContextPermissions(authorization.KnowledgeSource,
                authorization.Providers.Select(permission => new AgentContextProviderPermission(
                    permission.Provider, permission.AllowedData)).ToArray()),
            authorization.BatchLimits,
            new AgentContextSettings(settings.Bracket, settings.CommanderRulesetId,
                settings.GameChangerCatalogEffectiveDate),
            new AgentContextCapabilities(settings.IsAnalysisScoreEnabled()))
        {
            ContextSchemaVersion = contextSchemaVersion
        };

        AgentContextCard Card(Guid cardId) => new(cardId, names.GetValueOrDefault(cardId));

        AgentContextCardQuantity Quantity(AgentCardQuantity card) =>
            new(card.CardId, names.GetValueOrDefault(card.CardId), card.Quantity, card.Zone);
    }

    private static AgentContextGoal ProjectGoal(AgentGoal goal, int index)
    {
        var isRoleCount = goal.Kind == AgentGoalKind.RoleCount;
        return new AgentContextGoal(index, goal.Kind, isRoleCount ? goal.Subject : null,
            isRoleCount ? null : OwnerText(goal.Subject), goal.Priority, goal.Unit, goal.Direction,
            goal.IsHard, goal.Floor, goal.Ceiling, goal.MinimumImprovement, goal.RegressionTolerance);
    }

    private static AgentUntrustedText? OwnerText(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : AgentUntrustedText.FromExcerpt(ProviderTextExcerpt.FromWithLimit(text, 2000));

    private static AgentContextPool ProjectPool(
        AgentRunSpec spec, AgentDeckRevision revision, IReadOnlyDictionary<Guid, string> names)
    {
        var removalsOnly = spec.IsRemovalsOnly();
        var additionsAllowed = !removalsOnly && spec.Authorization.BatchLimits.Adds > 0;
        var limits = AgentDeckValidator.MainDeckPoolLimits(spec);
        var entries = limits?.Select(limit =>
        {
            var id = limit.Key.CardId;
            var current = revision.Entries.Where(card => card.Zone == AgentZone.MainDeck && card.CardId == id)
                .Sum(card => (long)card.Quantity);
            return new AgentContextPoolEntry(id, names.GetValueOrDefault(id), limit.Value, current,
                additionsAllowed ? Math.Max(0, limit.Value - current) : 0);
        }).ToArray();

        return new AgentContextPool(spec.Pool.Mode, removalsOnly, spec.Pool.ExplicitUserApproval,
            additionsAllowed, entries);
    }
}
