using DeckFlow.Core.Models;

namespace DeckFlow.Core.Agent;

/// <summary>Projects a run snapshot into the allowlisted agent status context.</summary>
public static class AgentRunContextProjector
{
    /// <summary>Builds context from the sealed run, its current deck revision, and stored card catalog.</summary>
    /// <param name="state">Run snapshot supplying the sealed objective.</param>
    /// <param name="revision">Current deck revision of the snapshot.</param>
    /// <param name="cards">Stored catalog cards keyed by card identifier.</param>
    /// <returns>The sealed objective and revision-specific context.</returns>
    public static AgentRunContext Project(
        AgentRunState state, AgentDeckRevision revision, IReadOnlyDictionary<Guid, AgentRunCatalogCard> cards)
    {
        var spec = state.RunSpec;
        var constraints = spec.Constraints;
        var authorization = spec.Authorization;
        var settings = spec.ToolSettings;

        const int contextSchemaVersion = 1;
        return new AgentRunContext(
            state.RunId, revision.RevisionId, revision.DeckHash, revision.IntentRevisionId,
            spec.Mode, spec.Format,
            spec.Commanders.Select(slot =>
            {
                var (name, nameText) = Name(slot.CardId);
                return new AgentContextCommander(slot.CardId, name, slot.Slot) { NameText = nameText };
            }).ToArray(),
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
            spec.CardIntents.Select(intent =>
            {
                var (name, nameText) = Name(intent.CardId);
                return new AgentContextCardIntent(intent.CardId, name, intent.CastIntent, intent.Required,
                    intent.Roles.Select(OwnerText).ToArray(), intent.IntendedZone, OwnerText(intent.IntendedUse),
                    intent.Authority, intent.Confidence)
                { NameText = nameText };
            }).ToArray(),
            ProjectPool(spec, revision, cards),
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

        AgentContextCard Card(Guid cardId)
        {
            var (name, nameText) = Name(cardId);
            return new(cardId, name) { NameText = nameText };
        }

        AgentContextCardQuantity Quantity(AgentCardQuantity card)
        {
            var (name, nameText) = Name(card.CardId);
            return new(card.CardId, name, card.Quantity, card.Zone) { NameText = nameText };
        }

        (string? Name, AgentUntrustedText? NameText) Name(Guid cardId) => ProjectName(cards.GetValueOrDefault(cardId));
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

    private static (string? Name, AgentUntrustedText? NameText) ProjectName(AgentRunCatalogCard? card) =>
        card?.NameVerified is true ? (card.Name, null) : (null, OwnerText(card?.Name));

    private static AgentContextPool ProjectPool(
        AgentRunSpec spec, AgentDeckRevision revision, IReadOnlyDictionary<Guid, AgentRunCatalogCard> cards)
    {
        var removalsOnly = spec.IsRemovalsOnly();
        var additionsAllowed = !removalsOnly && spec.Authorization.BatchLimits.Adds > 0;
        var limits = AgentDeckValidator.MainDeckPoolLimits(spec);
        var entries = limits?.Select(limit =>
        {
            var id = limit.Key.CardId;
            var current = revision.Entries.Where(card => card.Zone == AgentZone.MainDeck && card.CardId == id)
                .Sum(card => (long)card.Quantity);
            var (name, nameText) = ProjectName(cards.GetValueOrDefault(id));
            return new AgentContextPoolEntry(id, name, limit.Value, current,
                additionsAllowed ? Math.Max(0, limit.Value - current) : 0)
            { NameText = nameText };
        }).ToArray();

        return new AgentContextPool(spec.Pool.Mode, removalsOnly, spec.Pool.ExplicitUserApproval,
            additionsAllowed, entries);
    }
}
