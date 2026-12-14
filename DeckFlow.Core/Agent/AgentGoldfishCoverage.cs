namespace DeckFlow.Core.Agent;

/// <summary>The deck copies whose effects the goldfish model does not fully cover.</summary>
/// <param name="Unmodeled">Copies with no modeled effects or no facts.</param>
/// <param name="PartiallyModeled">Copies with modeled effects and residual text.</param>
public sealed record AgentGoldfishCoverage(
    IReadOnlyList<AgentGoldfishCardCopy> Unmodeled,
    IReadOnlyList<AgentGoldfishCardCopy> PartiallyModeled)
{
    /// <summary>Expands quantities in deck order and lists the coverage gaps by canonical ID and copy index.</summary>
    public static AgentGoldfishCoverage Build(
        IReadOnlyList<AgentCardQuantity> deck,
        IReadOnlyList<AgentGoldfishParseResult> parsedCards)
    {
        var statusById = new Dictionary<Guid, AgentGoldfishModelingStatus>();
        foreach (AgentGoldfishParseResult parsed in parsedCards)
        {
            statusById.TryAdd(parsed.CardId, parsed.Status);
        }

        var unmodeled = new List<AgentGoldfishCardCopy>();
        var partial = new List<AgentGoldfishCardCopy>();
        var nextIndex = new Dictionary<Guid, int>();
        foreach (AgentCardQuantity entry in deck)
        {
            AgentGoldfishModelingStatus status =
                statusById.GetValueOrDefault(entry.CardId, AgentGoldfishModelingStatus.Unmodeled);
            if (status == AgentGoldfishModelingStatus.FullyModeled)
            {
                continue;
            }

            List<AgentGoldfishCardCopy> destination = status == AgentGoldfishModelingStatus.PartiallyModeled
                ? partial
                : unmodeled;
            int copyIndex = nextIndex.GetValueOrDefault(entry.CardId);
            for (int i = 0; i < entry.Quantity; i++)
            {
                destination.Add(new AgentGoldfishCardCopy(entry.CardId, copyIndex++));
            }

            nextIndex[entry.CardId] = copyIndex;
        }

        return new AgentGoldfishCoverage(unmodeled.AsReadOnly(), partial.AsReadOnly());
    }
}
