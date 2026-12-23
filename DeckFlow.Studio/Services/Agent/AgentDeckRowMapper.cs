using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Manabase;
using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Services.Agent;

internal static class AgentDeckRowMapper
{
    internal static AgentDeckCardRow[] Map(IEnumerable<AgentRunDeckEntry> entries,
        IReadOnlyDictionary<Guid, AgentRunDeckEntry> details,
        IReadOnlySet<Guid>? protectedCards, IReadOnlySet<Guid>? requiredCards) =>
        entries.Select(entry =>
        {
            var stored = details.GetValueOrDefault(entry.CardId);
            var typeLine = stored?.TypeLine;
            return new AgentDeckCardRow(entry.Name ?? entry.CardId.ToString(), entry.Quantity, entry.Zone,
                string.IsNullOrWhiteSpace(typeLine) ? "" : CardTypeLine.PrimaryType(typeLine), stored?.ManaCost ?? "",
                protectedCards?.Contains(entry.CardId), requiredCards?.Contains(entry.CardId), false)
            {
                CardId = entry.CardId,
                TypeLine = typeLine,
                ManaCostUnknown = stored?.ManaCost is null,
                Roles = stored?.Roles,
                Categories = stored?.Categories
            };
        }).ToArray();
}
