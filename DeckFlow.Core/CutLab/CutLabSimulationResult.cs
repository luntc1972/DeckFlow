namespace DeckFlow.Core.CutLab;

/// <summary>Simulation result bundle reused by page render and live UI patching.</summary>
public sealed record CutLabSimulationResult
{
    /// <summary>The seven-family metric snapshot for the simulated pool.</summary>
    public CutLabMetricSnapshot Snapshot { get; init; } = new();

    /// <summary>Per-card popup stats keyed by card name.</summary>
    public IReadOnlyDictionary<string, CutLabSimulationCardView> CastabilityByCardName { get; init; } =
        new Dictionary<string, CutLabSimulationCardView>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Actual lands counted in the current working pool.</summary>
    public int ActualLands { get; init; }

    /// <summary>Manabase target land count for the current working pool.</summary>
    public double TargetLands { get; init; }

    /// <summary>Projects cached simulation popup stats back onto the shared pool-card shape.</summary>
    internal static IReadOnlyList<CutLabPoolCard> ApplySimulationCardData(
        IReadOnlyList<CutLabPoolCard> pool,
        IReadOnlyDictionary<string, CutLabSimulationCardView> castabilityByCardName)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(castabilityByCardName);

        return pool
            .Select(card => castabilityByCardName.TryGetValue(card.Name, out CutLabSimulationCardView? popupData)
                ? card with
                {
                    LastKnownCmc = popupData.Cmc,
                    LastKnownCastPercent = popupData.CastPercent,
                }
                : card)
            .ToArray();
    }
}
