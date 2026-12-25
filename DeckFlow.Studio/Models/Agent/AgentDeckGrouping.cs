using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.CutLab;

namespace DeckFlow.Studio.Models.Agent;

internal static class AgentDeckGrouping
{
    internal sealed record Group(string? Title, IReadOnlyList<AgentDeckCardRow> Rows)
    {
        internal int Count => Rows.Sum(row => row.Quantity);
    }

    internal static IReadOnlyList<Group> Build(IEnumerable<AgentDeckCardRow> rows,
        AgentDeckGroupMode mode, AgentCardDetailState detailState)
    {
        var ordered = rows.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Zone).ThenBy(row => row.CardId).ToArray();
        if (detailState != AgentCardDetailState.Available)
        {
            return ordered.Length == 0
                ? []
                : [new Group(null, ordered.OrderByDescending(IsCommander).ToArray())];
        }

        var groups = new List<Group>();
        AddGroup(groups, "Commander", ordered.Where(IsCommander));
        if (mode == AgentDeckGroupMode.Role)
        {
            var roleKeys = CutLabRoleKeys.Floored.Concat(CutLabRoleKeys.Floorless)
                .Append(CutLabRoleKeys.Residual);
            foreach (var key in roleKeys)
            {
                AddGroup(groups, key == CutLabRoleKeys.Lands ? "Lands (playable as a land)" : CutLabRoleAssigner.RoleDisplayLabels[key],
                    ordered.Where(row => row.Roles?.Contains(key, StringComparer.Ordinal) == true));
            }

            AddGroup(groups, "Role not available", ordered.Where(row =>
                row.Roles is not { Count: > 0 } ||
                row.Roles.Any(role => role is null || !CutLabRoleAssigner.RoleDisplayLabels.ContainsKey(role))));
        }
        else if (mode == AgentDeckGroupMode.Categories)
        {
            var main = ordered.Where(row => !IsCommander(row)).ToArray();
            var categories = main.SelectMany(row => OwnerCategories(row)
                .Select(category => (Category: category, Row: row)));
            foreach (var group in categories.GroupBy(item => item.Category, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
            {
                AddGroup(groups, group.Key, group.Select(item => item.Row));
            }

            AddGroup(groups, "Uncategorized", main.Where(row => !HasOwnerCategories(row)));
        }
        else
        {
            var main = ordered.Where(row => !IsCommander(row)).ToArray();
            foreach (var type in CutLabRoleAssigner.TypeGroupOrder)
            {
                AddGroup(groups, type == "Land" ? "Land (front face)" : type, main.Where(row =>
                    string.Equals(row.TypeGroup, type, StringComparison.OrdinalIgnoreCase)));
            }

            AddGroup(groups, "Type not available", main.Where(row =>
                !CutLabRoleAssigner.TypeGroupOrder.Contains(row.TypeGroup, StringComparer.OrdinalIgnoreCase)));
        }

        return groups;
    }

    private static void AddGroup(List<Group> groups, string title, IEnumerable<AgentDeckCardRow> rows)
    {
        var cards = rows.ToArray();
        if (cards.Length > 0)
        {
            groups.Add(new Group(title, cards));
        }
    }

    internal static AgentDeckGroupMode ParseMode(string? value) => value switch
    {
        nameof(AgentDeckGroupMode.Role) => AgentDeckGroupMode.Role,
        nameof(AgentDeckGroupMode.Categories) => AgentDeckGroupMode.Categories,
        _ => AgentDeckGroupMode.Type
    };

    internal static bool HasOwnerCategories(AgentDeckCardRow row) => OwnerCategories(row).Any();

    private static IEnumerable<string> OwnerCategories(AgentDeckCardRow row) =>
        (row.Categories ?? []).Where(category => !string.IsNullOrWhiteSpace(category))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    internal static bool IsCommander(AgentDeckCardRow card) => card.Zone == AgentZone.CommandZone;

    internal static (AgentZone Zone, Guid? Id, string? Name) Identity(AgentDeckCardRow card) =>
        (card.Zone, card.CardId, card.CardId is null ? card.Name : null);
}
