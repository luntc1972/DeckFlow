using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Projects persisted role overrides onto completed analysis contexts.</summary>
internal static class CutLabRoleOverrideApplier
{
    internal static CutLabAnalysisContext Apply(CutLabAnalysisContext context, IReadOnlyList<CutLabRoleOverride> overrides)
    {
        if (overrides.Count == 0)
        {
            return context;
        }

        // Why: stored enablers overrides remain deck-independent in state and are inert on inactive decks.
        IReadOnlyList<CutLabRoleOverride> applicable = context.ActiveTriggerFamilies.Count == 0
            && overrides.Any(item => item.Added.Contains(CutLabRoleKeys.Enablers))
            ? overrides.Select(item => item with { Added = item.Added.Where(role => CutLabRoleKeys.IsApplicable(role, context.ActiveTriggerFamilies)).ToArray() }).ToArray()
            : overrides;
        var overridesByName = CutLabRoleOverrideRules.BuildLookup(applicable);
        CutLabAnalyzedCard[] cards = new CutLabAnalyzedCard[context.AnalyzedCards.Count];
        Dictionary<string, IReadOnlyList<string>> roles = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, IReadOnlyList<string>> tagSourcedRoles = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);

        for (int index = 0; index < cards.Length; index++)
        {
            CutLabAnalyzedCard card = context.AnalyzedCards[index];
            if (!card.IsCommander
                && card.Roles.Count > 0
                && overridesByName.TryGetValue(CutLabCardNames.Normalize(card.Name), out CutLabRoleOverride? item))
            {
                IReadOnlyList<string> effectiveRoles = CutLabRoleOverrideRules.ApplyToRoles(card.Roles, item);
                card = card with
                {
                    Roles = effectiveRoles,
                    TagSourcedRoles = CutLabTagRoleMerger.TagSourcedAfterOverride(card.TagSourcedRoles, effectiveRoles, item),
                };
            }

            cards[index] = card;
            roles[card.Name] = card.Roles;
            if (card.TagSourcedRoles.Count > 0)
            {
                tagSourcedRoles[card.Name] = card.TagSourcedRoles;
            }
            else if (tagSourcedRoles.Count > 0)
            {
                tagSourcedRoles.Remove(card.Name);
            }

            foreach (string role in card.Roles)
            {
                counts[role] = counts.TryGetValue(role, out int count)
                    ? count + card.Quantity
                    : card.Quantity;
            }
        }

        return context with
        {
            AnalyzedCards = cards,
            RolesByCardName = roles,
            RoleCounts = counts,
            TagSourcedRolesByCardName = tagSourcedRoles,
        };
    }
}
